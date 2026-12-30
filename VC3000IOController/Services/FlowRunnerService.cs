using VC3000IOController.Core;
using VC3000IOController.Networking;

namespace VC3000IOController.Services;

public sealed class FlowRunnerService : IDisposable
{
    private readonly IoCoordinatorService _ioService;
    private readonly TcpIoServer? _tcpServer;
    private CancellationTokenSource? _cts;
    private Task? _runTask;

    public bool IsRunning { get; private set; }

    public event EventHandler<bool>? RunningStateChanged;
    public event EventHandler<int>? ActiveStepChanged;
    public event EventHandler<string>? StatusTextChanged;
    public event EventHandler<string>? LogMessage;
    public event EventHandler<string>? FlowError;

    public FlowRunnerService(IoCoordinatorService ioService, TcpIoServer? tcpServer = null)
    {
        _ioService = ioService;
        _tcpServer = tcpServer;
    }

    public void Start(FlowSettings config)
    {
        if (IsRunning) return;
        if (!_ioService.IsConnected)
        {
            throw new InvalidOperationException("Device must be connected before running a flow.");
        }
        if (config.Steps.Count == 0)
        {
            throw new InvalidOperationException("Flow has no steps.");
        }

        var stepsSnapshot = config.Steps.Select(s => s.Clone()).ToList();
        var flowCopy = new FlowSettings
        {
            WaitStartTrigger = config.WaitStartTrigger,
            StartTriggerDiChannel = Math.Clamp(config.StartTriggerDiChannel, 1, IoSnapshot.DiCount),
            StartTriggerHigh = config.StartTriggerHigh,
            LoopEnabled = config.LoopEnabled,
            Steps = stepsSnapshot
        };

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        SetRunning(true);
        _runTask = Task.Run(() => ExecuteFlowAsync(flowCopy, token), token);
    }

    public void Stop()
    {
        if (_cts == null) return;
        _cts.Cancel();
        try
        {
            _runTask?.Wait(1500);
        }
        catch
        {
            // Ignore cancellation
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            _runTask = null;
            SetRunning(false);
            ActiveStepChanged?.Invoke(this, -1);
            StatusTextChanged?.Invoke(this, "Stopped");
        }
    }

    private async Task ExecuteFlowAsync(FlowSettings config, CancellationToken token)
    {
        try
        {
            do
            {
                if (config.WaitStartTrigger)
                {
                    StatusTextChanged?.Invoke(this, $"Waiting DI{config.StartTriggerDiChannel - 1} == {(config.StartTriggerHigh ? "HIGH" : "LOW")}...");
                    Log($"Flow waiting for DI{config.StartTriggerDiChannel - 1} {(config.StartTriggerHigh ? "HIGH" : "LOW")}");
                    await WaitForDiAsync(config.StartTriggerDiChannel, config.StartTriggerHigh, timeoutMs: 0, token).ConfigureAwait(false);
                }

                for (int i = 0; i < config.Steps.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var step = config.Steps[i];
                    ActiveStepChanged?.Invoke(this, i);
                    StatusTextChanged?.Invoke(this, $"Step {i + 1}/{config.Steps.Count}: {step.StepType}");

                    await ExecuteStepAsync(step, token).ConfigureAwait(false);
                }

                ActiveStepChanged?.Invoke(this, -1);

                if (config.LoopEnabled && config.WaitStartTrigger)
                {
                    // Wait for trigger release before next cycle so a held input doesn't re-trigger immediately
                    await WaitForDiAsync(config.StartTriggerDiChannel, !config.StartTriggerHigh, timeoutMs: 0, token).ConfigureAwait(false);
                }
            } while (config.LoopEnabled && !token.IsCancellationRequested);

            StatusTextChanged?.Invoke(this, "Completed");
            Log("Flow completed.");
        }
        catch (OperationCanceledException)
        {
            StatusTextChanged?.Invoke(this, "Stopped");
            Log("Flow stopped.");
        }
        catch (Exception ex)
        {
            StatusTextChanged?.Invoke(this, $"Error: {ex.Message}");
            Log($"Flow error: {ex.Message}");
            FlowError?.Invoke(this, ex.Message);
        }
        finally
        {
            ActiveStepChanged?.Invoke(this, -1);
            SetRunning(false);
        }
    }

    private async Task ExecuteStepAsync(FlowStep step, CancellationToken token)
    {
        switch (step.StepType)
        {
            case FlowStepType.SetDo:
                _ioService.SetDigitalOutput(Math.Clamp(step.Channel, 1, IoSnapshot.DoCount), step.TargetState);
                break;

            case FlowStepType.PulseDo:
                int pulseMs = Math.Clamp(step.DurationMs, 10, 30000);
                _ioService.PulseDigitalOutput(Math.Clamp(step.Channel, 1, IoSnapshot.DoCount), pulseMs);
                await Task.Delay(pulseMs, token).ConfigureAwait(false);
                break;

            case FlowStepType.WaitDi:
                await WaitForDiAsync(
                    Math.Clamp(step.Channel, 1, IoSnapshot.DiCount),
                    step.TargetState,
                    Math.Max(0, step.DurationMs),
                    token).ConfigureAwait(false);
                break;

            case FlowStepType.CheckDi:
                await ExecuteCheckDiAsync(step, token).ConfigureAwait(false);
                break;

            case FlowStepType.Delay:
                int delayMs = Math.Clamp(step.DurationMs, 1, 60000);
                await Task.Delay(delayMs, token).ConfigureAwait(false);
                break;

            case FlowStepType.AllDo:
                _ioService.SetAllDigitalOutputs(step.TargetState);
                break;

            case FlowStepType.TcpOut:
                await ExecuteTcpOutAsync(step).ConfigureAwait(false);
                break;

            case FlowStepType.TcpIn:
                await ExecuteTcpInAsync(step, token).ConfigureAwait(false);
                break;
        }
    }

    private async Task ExecuteCheckDiAsync(FlowStep step, CancellationToken token)
    {
        string expr = step.Payload?.Trim() ?? string.Empty;
        int timeoutMs = Math.Max(0, step.DurationMs);
        var start = Environment.TickCount64;

        while (!token.IsCancellationRequested)
        {
            var snap = _ioService.RefreshNow();
            if (DiLogicEvaluator.Evaluate(expr, snap.DigitalInputs))
            {
                Log($"Flow CheckDi PASS: [{expr}]");
                return;
            }

            if (timeoutMs == 0 || Environment.TickCount64 - start >= timeoutMs)
            {
                string msg = string.IsNullOrWhiteSpace(step.Note)
                    ? $"DI Logic Failed: [{expr}] (DI={snap.FormatDiBits()})"
                    : $"{step.Note} (Condition: [{expr}], DI={snap.FormatDiBits()})";
                throw new InvalidOperationException(msg);
            }

            await Task.Delay(15, token).ConfigureAwait(false);
        }
    }

    private async Task ExecuteTcpOutAsync(FlowStep step)
    {
        if (_tcpServer == null || !_tcpServer.IsRunning)
        {
            throw new InvalidOperationException("TCP Server is not running for TcpOut step.");
        }

        string payload = step.Payload ?? string.Empty;
        await _tcpServer.BroadcastAsync(payload).ConfigureAwait(false);
        Log($"Flow TcpOut (CRLF) -> \"{payload}\"");
    }

    private async Task ExecuteTcpInAsync(FlowStep step, CancellationToken token)
    {
        if (_tcpServer == null || !_tcpServer.IsRunning)
        {
            throw new InvalidOperationException("TCP Server is not running for TcpIn step.");
        }

        string expected = step.Payload?.Trim() ?? string.Empty;
        int timeoutMs = Math.Max(0, step.DurationMs);
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        _tcpServer.FlowLineInterceptor = line =>
        {
            if (string.IsNullOrEmpty(expected) ||
                line.Contains(expected, StringComparison.OrdinalIgnoreCase))
            {
                tcs.TrySetResult(line);
                return true;
            }
            return false;
        };

        try
        {
            using var reg = token.Register(() => tcs.TrySetCanceled(token));
            if (timeoutMs > 0)
            {
                var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs, token)).ConfigureAwait(false);
                if (completed != tcs.Task)
                {
                    throw new TimeoutException($"TcpIn timed out after {timeoutMs}ms (expected: \"{(string.IsNullOrEmpty(expected) ? "*" : expected)}\").");
                }
            }

            string received = await tcs.Task.ConfigureAwait(false);
            Log($"Flow TcpIn <- \"{received}\"");
        }
        finally
        {
            _tcpServer.FlowLineInterceptor = null;
        }
    }

    private async Task WaitForDiAsync(int channel, bool targetState, int timeoutMs, CancellationToken token)
    {
        var start = Environment.TickCount64;
        while (!token.IsCancellationRequested)
        {
            var snap = _ioService.GetCurrentSnapshot();
            if (snap.DigitalInputs[channel - 1] == targetState)
            {
                return;
            }

            if (timeoutMs > 0 && Environment.TickCount64 - start >= timeoutMs)
            {
                throw new TimeoutException($"WAIT_DI DI{channel - 1}={(targetState ? "HIGH" : "LOW")} timed out after {timeoutMs}ms.");
            }

            await Task.Delay(15, token).ConfigureAwait(false);
        }
    }

    private void SetRunning(bool running)
    {
        IsRunning = running;
        RunningStateChanged?.Invoke(this, running);
    }

    private void Log(string msg) => LogMessage?.Invoke(this, msg);

    public void Dispose()
    {
        Stop();
    }
}
