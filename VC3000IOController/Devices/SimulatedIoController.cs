using VC3000IOController.Core;

namespace VC3000IOController.Devices;

/// <summary>
/// Virtual 8 DI / 16 DO controller for testing UI and Hercules TCP communication without hardware.
/// </summary>
public sealed class SimulatedIoController : IIOController
{
    private readonly object _syncLock = new();
    private readonly bool[] _diStates = new bool[IoSnapshot.DiCount];
    private readonly bool[] _doStates = new bool[IoSnapshot.DoCount];
    private readonly Dictionary<int, CancellationTokenSource> _pulseCts = new();
    private PolarityMode _doPolarity = PolarityMode.PNP;

    public IoBackendMode Mode => IoBackendMode.Simulation;
    public bool IsConnected { get; private set; }
    public string DeviceInfo { get; private set; } = "Disconnected";

    public void Connect(IoConnectionOptions options)
    {
        lock (_syncLock)
        {
            _doPolarity = options.DoPolarity;
            Array.Clear(_diStates);
            Array.Clear(_doStates);
            IsConnected = true;
            DeviceInfo = $"Virtual VC3000 Simulator (DO: {_doPolarity})";
        }
    }

    public void Disconnect()
    {
        lock (_syncLock)
        {
            foreach (var cts in _pulseCts.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }
            _pulseCts.Clear();
            IsConnected = false;
            DeviceInfo = "Disconnected";
        }
    }

    public bool[] ReadDigitalInputs()
    {
        lock (_syncLock)
        {
            EnsureConnected();
            return (bool[])_diStates.Clone();
        }
    }

    public bool[] GetDigitalOutputs()
    {
        lock (_syncLock)
        {
            return (bool[])_doStates.Clone();
        }
    }

    public void SetSimulatedInput(int channel, bool state)
    {
        if (channel < 1 || channel > IoSnapshot.DiCount)
        {
            throw new ArgumentOutOfRangeException(nameof(channel), $"DI channel must be 1..{IoSnapshot.DiCount}.");
        }
        lock (_syncLock)
        {
            EnsureConnected();
            _diStates[channel - 1] = state;
        }
    }

    public void ToggleSimulatedInput(int channel)
    {
        if (channel < 1 || channel > IoSnapshot.DiCount)
        {
            throw new ArgumentOutOfRangeException(nameof(channel), $"DI channel must be 1..{IoSnapshot.DiCount}.");
        }
        lock (_syncLock)
        {
            EnsureConnected();
            _diStates[channel - 1] = !_diStates[channel - 1];
        }
    }

    public void WriteDigitalOutput(int channel, bool state)
    {
        ValidateDoChannel(channel);
        lock (_syncLock)
        {
            EnsureConnected();
            CancelPulse(channel);
            _doStates[channel - 1] = state;
        }
    }

    public void WriteAllDigitalOutputs(ushort mask)
    {
        lock (_syncLock)
        {
            EnsureConnected();
            for (int ch = 1; ch <= IoSnapshot.DoCount; ch++)
            {
                CancelPulse(ch);
                _doStates[ch - 1] = (mask & (1 << (ch - 1))) != 0;
            }
        }
    }

    public void PulseDigitalOutput(int channel, int durationMs)
    {
        ValidateDoChannel(channel);
        int clampedMs = Math.Clamp(durationMs, 10, 30000);

        CancellationTokenSource cts;
        lock (_syncLock)
        {
            EnsureConnected();
            CancelPulse(channel);
            _doStates[channel - 1] = true;
            cts = new CancellationTokenSource();
            _pulseCts[channel] = cts;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(clampedMs, cts.Token).ConfigureAwait(false);
                lock (_syncLock)
                {
                    if (!cts.IsCancellationRequested && IsConnected)
                    {
                        _doStates[channel - 1] = false;
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    public void SetDoPolarity(PolarityMode polarity)
    {
        lock (_syncLock)
        {
            EnsureConnected();
            _doPolarity = polarity;
            DeviceInfo = $"Virtual VC3000 Simulator (DO: {_doPolarity})";
        }
    }

    private void CancelPulse(int channel)
    {
        if (_pulseCts.Remove(channel, out var oldCts))
        {
            oldCts.Cancel();
            oldCts.Dispose();
        }
    }

    private void EnsureConnected()
    {
        if (!IsConnected)
        {
            throw new InvalidOperationException("Simulator is not connected.");
        }
    }

    private static void ValidateDoChannel(int channel)
    {
        if (channel < 1 || channel > IoSnapshot.DoCount)
        {
            throw new ArgumentOutOfRangeException(nameof(channel), $"DO channel must be 1..{IoSnapshot.DoCount}.");
        }
    }

    public void Dispose()
    {
        Disconnect();
    }
}
