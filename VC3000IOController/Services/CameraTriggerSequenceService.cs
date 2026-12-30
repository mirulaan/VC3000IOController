using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using VC3000IOController.Core;

namespace VC3000IOController.Services;

public sealed record CameraTriggerStateSnapshot(
    bool IsRunning,
    bool TcpConnected,
    int Step,
    string StepName,
    string DebugMessage,
    bool ResetLampActive,
    bool BuzzActive,
    string LastRx);

public sealed class CameraTriggerSequenceService : IDisposable
{
    public const int DiStartChannel = 1;   // DI_0: PB.Start
    public const int DiRetestChannel = 2;  // DI_1: PB.Retest / Reset
    public const int DiSensorChannel = 3;  // DI_2: Sen.Present

    public const int DoGreenChannel = 1;   // DO_0: TL.Green
    public const int DoRedChannel = 2;     // DO_1: TL.Red
    public const int DoBuzzerChannel = 3;  // DO_2: TL.Buzzer

    private readonly IoCoordinatorService _ioService;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    private string _cameraIp = "127.0.0.1";
    private int _cameraPort = 5000;

    private TcpClient? _tcpClient;
    private NetworkStream? _tcpStream;
    private readonly StringBuilder _rxBuffer = new();

    // State machine variables (matching VC3000-CAMERA-TRIGGER-ST.md)
    private int _step;
    private bool _prevStart;
    private bool _prevRetest;
    private bool _buzzActive;
    private bool _buzzOut;
    private readonly Stopwatch _buzzTotalSw = new();
    private readonly Stopwatch _buzzBlinkSw = new();

    private readonly Stopwatch _resetHoldSw = new();
    private bool _prevResetQ;
    private bool _resetLampActive;
    private readonly Stopwatch _resetLampSw = new();

    private string _lastDbgMsg = string.Empty;
    private string _lastRx = string.Empty;

    private bool _lastDo0;
    private bool _lastDo2;
    private bool _lastDo3;
    private bool _doInitialized;

    private int _buzzerEnabled = 1;
    private int _buzzerIntervalMs = 200;
    private int _buzzerDurationMs = 5000;

    public bool BuzzerEnabled
    {
        get => Volatile.Read(ref _buzzerEnabled) == 1;
        set => Volatile.Write(ref _buzzerEnabled, value ? 1 : 0);
    }

    public int BuzzerIntervalMs
    {
        get => Volatile.Read(ref _buzzerIntervalMs);
        set => Volatile.Write(ref _buzzerIntervalMs, Math.Clamp(value, 50, 5000));
    }

    public int BuzzerDurationMs
    {
        get => Volatile.Read(ref _buzzerDurationMs);
        set => Volatile.Write(ref _buzzerDurationMs, Math.Clamp(value, 200, 60000));
    }

    public event EventHandler<CameraTriggerStateSnapshot>? StateChanged;
    public event EventHandler<string>? LogMessage;

    public bool IsRunning => _loopTask is { IsCompleted: false };
    public bool IsTcpConnected => _tcpClient?.Connected ?? false;

    public CameraTriggerSequenceService(IoCoordinatorService ioService)
    {
        _ioService = ioService;
    }

    public void Start(string cameraIp, int cameraPort)
    {
        if (IsRunning) return;
        if (!_ioService.IsConnected)
        {
            throw new InvalidOperationException("Connect the VC3000 IO device before starting the sequence.");
        }

        _cameraIp = string.IsNullOrWhiteSpace(cameraIp) ? "127.0.0.1" : cameraIp.Trim();
        _cameraPort = Math.Clamp(cameraPort, 1, 65535);

        ResetInternalState();

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _loopTask = Task.Run(() => RunLoopAsync(token), token);
        Log($"Camera Trigger Sequence started (TCP target {_cameraIp}:{_cameraPort}).");
    }

    public void Stop()
    {
        if (!IsRunning)
        {
            CloseTcp();
            return;
        }

        try
        {
            _cts?.Cancel();
            _loopTask?.Wait(1000);
        }
        catch
        {
            // Ignore cancellation exceptions
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            _loopTask = null;
            CloseTcp();
            ClearOutputsSafe();
            ResetInternalState();
            PublishState(false);
            Log("Camera Trigger Sequence stopped.");
        }
    }

    private void ResetInternalState()
    {
        _step = 0;
        _prevStart = false;
        _prevRetest = false;
        _buzzActive = false;
        _buzzOut = false;
        _buzzTotalSw.Reset();
        _buzzBlinkSw.Reset();
        _resetHoldSw.Reset();
        _prevResetQ = false;
        _resetLampActive = false;
        _resetLampSw.Reset();
        _lastDbgMsg = string.Empty;
        _lastRx = string.Empty;
        _doInitialized = false;
        _rxBuffer.Clear();
    }

    private async Task RunLoopAsync(CancellationToken token)
    {
        DateTime nextReconnectUtc = DateTime.MinValue;

        while (!token.IsCancellationRequested)
        {
            try
            {
                if (!_ioService.IsConnected)
                {
                    await Task.Delay(100, token).ConfigureAwait(false);
                    continue;
                }

                // 1. Maintain TCP Client connection
                if (!IsTcpConnected && DateTime.UtcNow >= nextReconnectUtc)
                {
                    await TryConnectTcpAsync(token).ConfigureAwait(false);
                    nextReconnectUtc = DateTime.UtcNow.AddSeconds(2);
                }

                // 2. Read incoming TCP data
                await PollTcpReceiveAsync(token).ConfigureAwait(false);

                // 3. Evaluate ST sequence tick
                await EvaluateTickAsync(token).ConfigureAwait(false);

                PublishState(true);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log($"Sequence error: {ex.Message}");
            }

            try
            {
                await Task.Delay(25, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task TryConnectTcpAsync(CancellationToken token)
    {
        CloseTcp();
        try
        {
            var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeoutCts.CancelAfter(1000);
            await client.ConnectAsync(_cameraIp, _cameraPort, timeoutCts.Token).ConfigureAwait(false);
            _tcpClient = client;
            _tcpStream = client.GetStream();
            _lastDbgMsg = string.Empty;
            Log($"Camera TCP connected to {_cameraIp}:{_cameraPort}");
        }
        catch
        {
            CloseTcp();
        }
    }

    private async Task PollTcpReceiveAsync(CancellationToken token)
    {
        var stream = _tcpStream;
        var client = _tcpClient;
        if (stream == null || client == null || !client.Connected) return;

        try
        {
            if (client.Available <= 0) return;

            byte[] buf = new byte[1024];
            int read = await stream.ReadAsync(buf.AsMemory(0, buf.Length), token).ConfigureAwait(false);
            if (read <= 0)
            {
                CloseTcp();
                return;
            }

            string chunk = Encoding.UTF8.GetString(buf, 0, read);
            _rxBuffer.Append(chunk);

            string full = _rxBuffer.ToString();
            int nlIdx;
            while ((nlIdx = full.IndexOf('\n')) >= 0)
            {
                string line = full[..nlIdx].Trim('\r', ' ', '\t');
                full = full[(nlIdx + 1)..];
                if (!string.IsNullOrEmpty(line))
                {
                    HandleIncomingTcpLine(line);
                }
            }

            // Also handle replies without trailing newline if they match a result line
            if (MatchesResult(full, "OK") || MatchesResult(full, "NG"))
            {
                HandleIncomingTcpLine(full.Trim());
                full = string.Empty;
            }

            _rxBuffer.Clear();
            _rxBuffer.Append(full);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            CloseTcp();
        }
    }

    private void HandleIncomingTcpLine(string line)
    {
        _lastRx = line;
        Log($"Camera RX <- {line}");
        if (_step == 20)
        {
            if (MatchesResult(line, "OK"))
            {
                _step = 30;
            }
            else if (MatchesResult(line, "NG"))
            {
                if (BuzzerEnabled)
                {
                    _buzzActive = true;
                    _buzzOut = true;
                    _buzzTotalSw.Restart();
                    _buzzBlinkSw.Restart();
                }
                else
                {
                    _buzzActive = false;
                    _buzzOut = false;
                }
                _step = 40;
            }
        }
    }

    /// <summary>
    /// Matches camera result lines in any of the observed wire formats:
    /// "Result-OK" / "Result-NG" and "Result-Result : OK" / "Result-Result : NG".
    /// </summary>
    public static bool MatchesResult(string line, string expected)
    {
        string norm = line.Replace(" ", string.Empty)
                          .Replace("-", string.Empty)
                          .ToUpperInvariant();
        return norm.Contains("RESULT" + expected) || norm.EndsWith(":" + expected);
    }

    private async Task EvaluateTickAsync(CancellationToken token)
    {
        var snap = _ioService.GetCurrentSnapshot();
        bool di0 = snap.DigitalInputs[DiStartChannel - 1];
        bool di1 = snap.DigitalInputs[DiRetestChannel - 1];
        bool di2 = snap.DigitalInputs[DiSensorChannel - 1];

        // 2. Rising-edge detection
        bool startEdge = di0 && !_prevStart;
        bool retestEdge = di1 && !_prevRetest;
        _prevStart = di0;
        _prevRetest = di1;

        // 3. Manual Reset: hold PB.Start and PB.Retest together for 3 seconds
        if (di0 && di1)
        {
            if (!_resetHoldSw.IsRunning) _resetHoldSw.Restart();
        }
        else
        {
            _resetHoldSw.Reset();
        }

        bool resetQ = _resetHoldSw.IsRunning && _resetHoldSw.ElapsedMilliseconds >= 3000;
        bool resetTrig = resetQ && !_prevResetQ;
        _prevResetQ = resetQ;

        // 4. Reset sequence if Sen.Present turns OFF or Manual Reset triggers
        bool do0 = _lastDo0;
        bool do2 = _lastDo2;

        if (!di2 || resetTrig)
        {
            _step = 0;
            _buzzActive = false;
            _buzzOut = false;
            _buzzTotalSw.Reset();
            _buzzBlinkSw.Reset();
            do0 = false;
            do2 = false;
        }

        if (resetTrig)
        {
            _resetLampActive = true;
            _resetLampSw.Restart();
            Log("Manual Reset triggered (Start + Reset held 3s).");
        }

        // 5. Sequence State Machine
        switch (_step)
        {
            case 0: // Ready / Idle
                do0 = false;
                do2 = false;
                _buzzActive = false;

                if (di2 && startEdge && !di1 && !_resetLampActive)
                {
                    _step = 10;
                    if (await TrySendTcpLineAsync("camTrig", token).ConfigureAwait(false))
                    {
                        _step = 20;
                    }
                    else
                    {
                        _step = 0;
                    }
                }
                break;

            case 30: // Result-OK: Green ON until Sen.Present turns OFF
                do0 = true;
                do2 = false;
                _buzzActive = false;
                break;

            case 40: // Result-NG: Red ON, Buzzer 200ms for 5s, PB.Retest enabled
                do0 = false;
                do2 = true;

                if (di2 && retestEdge && !di0 && !_resetLampActive)
                {
                    _buzzActive = false;
                    _step = 11;
                    if (await TrySendTcpLineAsync("retestcamTrig", token).ConfigureAwait(false))
                    {
                        _step = 20;
                    }
                    else
                    {
                        _step = 0;
                    }
                }
                break;
        }

        // 7. Buzzer ON/OFF pulse for configured duration & interval
        if (_buzzActive)
        {
            if (!BuzzerEnabled || _buzzTotalSw.ElapsedMilliseconds >= BuzzerDurationMs)
            {
                _buzzActive = false;
                _buzzOut = false;
            }
            else if (_buzzBlinkSw.ElapsedMilliseconds >= BuzzerIntervalMs)
            {
                _buzzBlinkSw.Restart();
                _buzzOut = !_buzzOut;
            }
        }
        bool do3 = _buzzActive && _buzzOut;

        // 8. Post-reset 2s lamp indicator (Green & Red ON)
        if (_resetLampActive && _resetLampSw.ElapsedMilliseconds >= 2000)
        {
            _resetLampActive = false;
            _resetLampSw.Reset();
        }

        if (_resetLampActive)
        {
            do0 = true;
            do2 = true;
        }

        ApplyDigitalOutputs(do0, do2, do3);

        // 9. Debug Mode (Always ON): send expected process over TCP when state changes
        string dbgMsg = BuildDebugMessage(di2);
        if (!IsTcpConnected)
        {
            _lastDbgMsg = string.Empty;
        }
        else if (!string.Equals(dbgMsg, _lastDbgMsg, StringComparison.Ordinal))
        {
            _lastDbgMsg = dbgMsg;
            await TrySendTcpLineAsync(dbgMsg, token).ConfigureAwait(false);
        }
    }

    private string BuildDebugMessage(bool di2)
    {
        if (_resetLampActive) return "debug;reset lamp test 2s";
        return _step switch
        {
            0 => di2 ? "debug;waiting PB.Start" : "debug;waiting Sen.Present",
            10 => "debug;sending camTrig",
            11 => "debug;sending retestcamTrig",
            20 => "debug;waiting TCP reply",
            30 => "debug;Result-OK waiting Sen.Present OFF",
            40 => "debug;Result-NG waiting PB.Retest or Sen.Present OFF",
            _ => "debug;idle"
        };
    }

    private async Task<bool> TrySendTcpLineAsync(string message, CancellationToken token)
    {
        var stream = _tcpStream;
        var client = _tcpClient;
        if (stream == null || client == null || !client.Connected) return false;

        try
        {
            byte[] data = Encoding.UTF8.GetBytes(message + "\r\n");
            await stream.WriteAsync(data, token).ConfigureAwait(false);
            await stream.FlushAsync(token).ConfigureAwait(false);
            Log($"Camera TX -> {message}");
            return true;
        }
        catch
        {
            CloseTcp();
            return false;
        }
    }

    private void ApplyDigitalOutputs(bool do0, bool do2, bool do3)
    {
        if (!_ioService.IsConnected) return;

        if (!_doInitialized || do0 != _lastDo0)
        {
            _ioService.SetDigitalOutput(DoGreenChannel, do0);
            _lastDo0 = do0;
        }
        if (!_doInitialized || do2 != _lastDo2)
        {
            _ioService.SetDigitalOutput(DoRedChannel, do2);
            _lastDo2 = do2;
        }
        if (!_doInitialized || do3 != _lastDo3)
        {
            _ioService.SetDigitalOutput(DoBuzzerChannel, do3);
            _lastDo3 = do3;
        }
        _doInitialized = true;
    }

    private void ClearOutputsSafe()
    {
        if (!_ioService.IsConnected) return;
        try
        {
            _ioService.SetDigitalOutput(DoGreenChannel, false);
            _ioService.SetDigitalOutput(DoRedChannel, false);
            _ioService.SetDigitalOutput(DoBuzzerChannel, false);
        }
        catch
        {
            // Ignore errors during shutdown
        }
    }

    private void PublishState(bool running)
    {
        string stepName = _step switch
        {
            0 => "Ready (Step 0)",
            10 => "Send camTrig (Step 10)",
            11 => "Send retestcamTrig (Step 11)",
            20 => "Wait Reply (Step 20)",
            30 => "Result-OK (Step 30)",
            40 => "Result-NG (Step 40)",
            _ => $"Step {_step}"
        };

        var snap = _ioService.IsConnected
            ? _ioService.GetCurrentSnapshot()
            : new IoSnapshot(new bool[IoSnapshot.DiCount], new bool[IoSnapshot.DoCount]);
        bool di2 = snap.DigitalInputs[DiSensorChannel - 1];

        StateChanged?.Invoke(this, new CameraTriggerStateSnapshot(
            running,
            IsTcpConnected,
            _step,
            stepName,
            BuildDebugMessage(di2),
            _resetLampActive,
            _buzzActive,
            _lastRx));
    }

    private void CloseTcp()
    {
        try { _tcpStream?.Dispose(); } catch { }
        try { _tcpClient?.Dispose(); } catch { }
        _tcpStream = null;
        _tcpClient = null;
    }

    private void Log(string message) => LogMessage?.Invoke(this, message);

    public void Dispose() => Stop();
}
