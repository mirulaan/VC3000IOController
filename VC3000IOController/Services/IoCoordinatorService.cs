using VC3000IOController.Core;
using VC3000IOController.Devices;

namespace VC3000IOController.Services;

public sealed class DigitalInputChangedEventArgs : EventArgs
{
    public int Channel { get; }
    public bool State { get; }
    public string MaskBits { get; }

    public DigitalInputChangedEventArgs(int channel, bool state, string maskBits)
    {
        Channel = channel;
        State = state;
        MaskBits = maskBits;
    }
}

public sealed class IoCoordinatorService : IDisposable
{
    public const int MinPollIntervalMs = 10;
    public const int MaxPollIntervalMs = 5000;

    private readonly object _stateLock = new();
    private IIOController? _controller;
    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;
    private int _pollIntervalMs = 50;
    private PolarityMode _diPolarity = PolarityMode.PNP;
    private PolarityMode _doPolarity = PolarityMode.PNP;
    private IoSnapshot _lastSnapshot = new(new bool[IoSnapshot.DiCount], new bool[IoSnapshot.DoCount]);

    public event EventHandler<IoSnapshot>? SnapshotUpdated;
    public event EventHandler<DigitalInputChangedEventArgs>? DigitalInputChanged;
    public event EventHandler<string>? LogMessage;
    public event EventHandler<bool>? ConnectionStateChanged;
    public event EventHandler? PolarityChanged;

    public bool IsConnected => _controller?.IsConnected ?? false;
    public IoBackendMode CurrentMode => _controller?.Mode ?? IoBackendMode.Simulation;
    public string DeviceInfo => _controller?.DeviceInfo ?? "Disconnected";
    public PolarityMode DiPolarity => _diPolarity;
    public PolarityMode DoPolarity => _doPolarity;

    public int PollIntervalMs
    {
        get => Volatile.Read(ref _pollIntervalMs);
        set => Volatile.Write(ref _pollIntervalMs, Math.Clamp(value, MinPollIntervalMs, MaxPollIntervalMs));
    }

    public IoSnapshot GetCurrentSnapshot()
    {
        lock (_stateLock)
        {
            return _lastSnapshot;
        }
    }

    public void Connect(IoBackendMode mode, IoConnectionOptions options)
    {
        Disconnect();

        IIOController controller = mode switch
        {
            IoBackendMode.SerialBoard => CreateSerialController(),
            IoBackendMode.MainboardGpio => new Vc3000GpioController(),
            IoBackendMode.Simulation => new SimulatedIoController(),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
        };

        try
        {
            _diPolarity = options.DiPolarity;
            _doPolarity = options.DoPolarity;

            controller.Connect(options);
            _controller = controller;

            var di = ApplyDiPolarity(controller.ReadDigitalInputs());
            var @do = controller.GetDigitalOutputs();
            var initial = new IoSnapshot(di, @do);
            lock (_stateLock)
            {
                _lastSnapshot = initial;
            }

            StartPolling();
            Log($"Connected [{mode}]: {controller.DeviceInfo} | DI={_diPolarity}, DO={_doPolarity}");
            ConnectionStateChanged?.Invoke(this, true);
            SnapshotUpdated?.Invoke(this, initial);
        }
        catch
        {
            controller.Dispose();
            _controller = null;
            throw;
        }
    }

    public void Disconnect()
    {
        StopPolling();

        if (_controller != null)
        {
            var mode = _controller.Mode;
            _controller.Dispose();
            _controller = null;
            Log($"Disconnected [{mode}].");
        }

        var empty = new IoSnapshot(new bool[IoSnapshot.DiCount], new bool[IoSnapshot.DoCount]);
        lock (_stateLock)
        {
            _lastSnapshot = empty;
        }

        ConnectionStateChanged?.Invoke(this, false);
        SnapshotUpdated?.Invoke(this, empty);
    }

    public IoSnapshot RefreshNow(bool logRawDetails = false)
    {
        var controller = EnsureConnected();
        var rawDi = controller.ReadDigitalInputs();
        var di = ApplyDiPolarity(rawDi);
        var @do = controller.GetDigitalOutputs();
        var snapshot = new IoSnapshot(di, @do);

        if (logRawDetails)
        {
            string rawBits = string.Concat(rawDi.Select(b => b ? '1' : '0'));
            Log($"Refresh DI -> RAW={rawBits}, LOGICAL={snapshot.FormatDiBits()} (DI_POL={_diPolarity})");
        }

        UpdateSnapshotAndDetectChanges(snapshot, forceNotify: true);
        return snapshot;
    }

    private Vc3000SerialIoController CreateSerialController()
    {
        var serial = new Vc3000SerialIoController();
        serial.DiagnosticMessage += (_, msg) => Log(msg);
        return serial;
    }

    public void SetDigitalOutput(int channel, bool state)
    {
        var controller = EnsureConnected();
        controller.WriteDigitalOutput(channel, state);
        Log($"DO{channel - 1} -> {(state ? "ON (1)" : "OFF (0)")}");
        PushImmediateOutputSnapshot(controller);
    }

    public void ToggleDigitalOutput(int channel)
    {
        var controller = EnsureConnected();
        var current = controller.GetDigitalOutputs()[channel - 1];
        bool next = !current;
        controller.WriteDigitalOutput(channel, next);
        Log($"DO{channel - 1} toggled -> {(next ? "ON (1)" : "OFF (0)")}");
        PushImmediateOutputSnapshot(controller);
    }

    public void PulseDigitalOutput(int channel, int durationMs)
    {
        var controller = EnsureConnected();
        controller.PulseDigitalOutput(channel, durationMs);
        Log($"DO{channel - 1} -> PULSE ({durationMs} ms)");
        PushImmediateOutputSnapshot(controller);
    }

    public void SetAllDigitalOutputs(bool state)
    {
        var controller = EnsureConnected();
        ushort mask = state ? (ushort)0xFFFF : (ushort)0x0000;
        controller.WriteAllDigitalOutputs(mask);
        Log($"ALL DO -> {(state ? "ON (0xFFFF)" : "OFF (0x0000)")}");
        PushImmediateOutputSnapshot(controller);
    }

    public void SetDigitalOutputMask(ushort mask)
    {
        var controller = EnsureConnected();
        controller.WriteAllDigitalOutputs(mask);
        Log($"DO MASK -> 0x{mask:X4}");
        PushImmediateOutputSnapshot(controller);
    }

    public void SetDiPolarity(PolarityMode polarity)
    {
        _diPolarity = polarity;
        Log($"DI Polarity set to {polarity} ({(polarity == PolarityMode.PNP ? "Active High" : "Active Low")})");
        PolarityChanged?.Invoke(this, EventArgs.Empty);

        if (IsConnected)
        {
            RefreshNow();
        }
    }

    public void SetDoPolarity(PolarityMode polarity)
    {
        _doPolarity = polarity;
        var controller = _controller;
        if (controller != null && controller.IsConnected)
        {
            controller.SetDoPolarity(polarity);
        }
        Log($"DO Polarity set to {polarity}");
        PolarityChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool[] ApplyDiPolarity(bool[] rawInputs)
    {
        if (_diPolarity == PolarityMode.PNP)
        {
            return rawInputs;
        }

        var inverted = new bool[rawInputs.Length];
        for (int i = 0; i < rawInputs.Length; i++)
        {
            inverted[i] = !rawInputs[i];
        }
        return inverted;
    }

    public void ToggleSimulatedInput(int channel)
    {
        if (_controller is SimulatedIoController sim && sim.IsConnected)
        {
            sim.ToggleSimulatedInput(channel);
            RefreshNow();
        }
    }

    private void PushImmediateOutputSnapshot(IIOController controller)
    {
        IoSnapshot current;
        lock (_stateLock)
        {
            current = new IoSnapshot(_lastSnapshot.DigitalInputs, controller.GetDigitalOutputs());
            _lastSnapshot = current;
        }
        SnapshotUpdated?.Invoke(this, current);
    }

    private void StartPolling()
    {
        StopPolling();
        _pollCts = new CancellationTokenSource();
        var token = _pollCts.Token;
        _pollTask = Task.Run(() => PollLoopAsync(token), token);
    }

    private void StopPolling()
    {
        if (_pollCts == null) return;
        _pollCts.Cancel();
        try
        {
            _pollTask?.Wait(1000);
        }
        catch
        {
            // Ignore cancellation/shutdown exceptions
        }
        finally
        {
            _pollCts.Dispose();
            _pollCts = null;
            _pollTask = null;
        }
    }

    private async Task PollLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(PollIntervalMs, token).ConfigureAwait(false);
                var controller = _controller;
                if (controller == null || !controller.IsConnected)
                {
                    continue;
                }

                var di = ApplyDiPolarity(controller.ReadDigitalInputs());
                var @do = controller.GetDigitalOutputs();
                var snapshot = new IoSnapshot(di, @do);
                UpdateSnapshotAndDetectChanges(snapshot, forceNotify: false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log($"Polling error: {ex.Message}");
                await Task.Delay(250, token).ConfigureAwait(false);
            }
        }
    }

    private void UpdateSnapshotAndDetectChanges(IoSnapshot next, bool forceNotify)
    {
        List<DigitalInputChangedEventArgs>? diChanges = null;
        bool changed = forceNotify;

        lock (_stateLock)
        {
            for (int i = 0; i < IoSnapshot.DiCount; i++)
            {
                if (_lastSnapshot.DigitalInputs[i] != next.DigitalInputs[i])
                {
                    changed = true;
                    diChanges ??= new List<DigitalInputChangedEventArgs>();
                    diChanges.Add(new DigitalInputChangedEventArgs(i + 1, next.DigitalInputs[i], next.FormatDiBits()));
                }
            }

            if (!changed)
            {
                for (int i = 0; i < IoSnapshot.DoCount; i++)
                {
                    if (_lastSnapshot.DigitalOutputs[i] != next.DigitalOutputs[i])
                    {
                        changed = true;
                        break;
                    }
                }
            }

            if (changed)
            {
                _lastSnapshot = next;
            }
        }

        if (diChanges != null)
        {
            foreach (var ev in diChanges)
            {
                Log($"DI{ev.Channel - 1} -> {(ev.State ? "HIGH (1)" : "LOW (0)")}");
                DigitalInputChanged?.Invoke(this, ev);
            }
        }

        if (changed)
        {
            SnapshotUpdated?.Invoke(this, next);
        }
    }

    private IIOController EnsureConnected()
    {
        var controller = _controller;
        if (controller == null || !controller.IsConnected)
        {
            throw new InvalidOperationException("Device is not connected.");
        }
        return controller;
    }

    private void Log(string message) => LogMessage?.Invoke(this, message);

    public void Dispose()
    {
        Disconnect();
    }
}
