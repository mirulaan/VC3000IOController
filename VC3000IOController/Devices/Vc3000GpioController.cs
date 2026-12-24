using VC3000IOController.Core;
using VC3000IOController.Native;

namespace VC3000IOController.Devices;

/// <summary>
/// Controls VC3000 Mainboard GPIO via WinIO + paraCfg.xml (requires Administrator privileges).
/// Note: Default VC3000 paraCfg.xml maps GPI1..GPI7 (bits 0..6) and GPO1..GPO16.
/// </summary>
public sealed class Vc3000GpioController : IIOController
{
    private readonly object _syncLock = new();
    private readonly bool[] _doStates = new bool[IoSnapshot.DoCount];
    private readonly Dictionary<int, CancellationTokenSource> _pulseCts = new();
    private bool _winIoInitialized;

    public IoBackendMode Mode => IoBackendMode.MainboardGpio;
    public bool IsConnected { get; private set; }
    public string DeviceInfo { get; private set; } = "Disconnected";

    public void Connect(IoConnectionOptions options)
    {
        lock (_syncLock)
        {
            DisconnectInternal();

            int ret = MvIoNative.MV_IO_WinIO_Init();
            if (ret != MvIoNative.MV_OK)
            {
                throw new InvalidOperationException($"MV_IO_WinIO_Init failed (run as Administrator): {MvIoNative.FormatError(ret)}");
            }
            _winIoInitialized = true;

            try
            {
                ret = MvIoNative.MV_IO_MainIOInit();
                if (ret != MvIoNative.MV_OK)
                {
                    throw new InvalidOperationException($"MV_IO_MainIOInit failed (verify VC3000 paraCfg.xml): {MvIoNative.FormatError(ret)}");
                }

                MvIoNative.MV_IO_SetMainGPO_NPN((uint)options.DoPolarity);
                Array.Clear(_doStates);
                IsConnected = true;
                DeviceInfo = "VC3000 Mainboard GPIO (WinIO)";
            }
            catch
            {
                DisconnectInternal();
                throw;
            }
        }
    }

    public void Disconnect()
    {
        lock (_syncLock)
        {
            DisconnectInternal();
        }
    }

    public bool[] ReadDigitalInputs()
    {
        lock (_syncLock)
        {
            EnsureConnected();
            byte[] buf = new byte[16];
            int ret = MvIoNative.MV_IO_GetMainInputLevel(buf);
            if (ret != MvIoNative.MV_OK)
            {
                throw new InvalidOperationException($"MV_IO_GetMainInputLevel failed: {MvIoNative.FormatError(ret)}");
            }

            int mask = BitConverter.ToInt32(buf, 0);
            bool[] inputs = new bool[IoSnapshot.DiCount];
            for (int i = 0; i < IoSnapshot.DiCount; i++)
            {
                inputs[i] = (mask & (1 << i)) != 0;
            }
            return inputs;
        }
    }

    public bool[] GetDigitalOutputs()
    {
        lock (_syncLock)
        {
            return (bool[])_doStates.Clone();
        }
    }

    public void WriteDigitalOutput(int channel, bool state)
    {
        ValidateDoChannel(channel);
        lock (_syncLock)
        {
            EnsureConnected();
            CancelPulse(channel);
            SetGpoInternal(channel, state);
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
                bool state = (mask & (1 << (ch - 1))) != 0;
                SetGpoInternal(ch, state);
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
            SetGpoInternal(channel, true);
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
                        SetGpoInternal(channel, false);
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
            int ret = MvIoNative.MV_IO_SetMainGPO_NPN((uint)polarity);
            if (ret != MvIoNative.MV_OK)
            {
                throw new InvalidOperationException($"MV_IO_SetMainGPO_NPN failed: {MvIoNative.FormatError(ret)}");
            }
        }
    }

    private void SetGpoInternal(int channel, bool state)
    {
        uint portBit = (uint)(1 << (channel - 1));
        var level = state ? MvIoNative.MV_GIO_LEVEL.MV_GIO_HIGH : MvIoNative.MV_GIO_LEVEL.MV_GIO_LOW;
        int ret = MvIoNative.MV_IO_SetMainOutputLevel(portBit, level);
        if (ret != MvIoNative.MV_OK)
        {
            throw new InvalidOperationException($"MV_IO_SetMainOutputLevel(GPO{channel}) failed: {MvIoNative.FormatError(ret)}");
        }
        _doStates[channel - 1] = state;
    }

    private void CancelPulse(int channel)
    {
        if (_pulseCts.Remove(channel, out var oldCts))
        {
            oldCts.Cancel();
            oldCts.Dispose();
        }
    }

    private void DisconnectInternal()
    {
        foreach (var cts in _pulseCts.Values)
        {
            cts.Cancel();
            cts.Dispose();
        }
        _pulseCts.Clear();

        if (_winIoInitialized)
        {
            MvIoNative.MV_IO_WinIO_DeInit();
            _winIoInitialized = false;
        }

        Array.Clear(_doStates);
        IsConnected = false;
        DeviceInfo = "Disconnected";
    }

    private void EnsureConnected()
    {
        if (!IsConnected || !_winIoInitialized)
        {
            throw new InvalidOperationException("VC3000 Mainboard GPIO is not initialized.");
        }
    }

    private static void ValidateDoChannel(int channel)
    {
        if (channel < 1 || channel > IoSnapshot.DoCount)
        {
            throw new ArgumentOutOfRangeException(nameof(channel), $"DO channel must be between 1 and {IoSnapshot.DoCount}.");
        }
    }

    public void Dispose()
    {
        Disconnect();
    }
}
