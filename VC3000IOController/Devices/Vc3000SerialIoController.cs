using VC3000IOController.Core;
using VC3000IOController.Native;

namespace VC3000IOController.Devices;

/// <summary>
/// Controls the VC3000 Serial IO Expansion Board (8 DI / 16 DO) via MvIOInterfaceBox.dll over COM port.
/// </summary>
public sealed class Vc3000SerialIoController : IIOController
{
    private readonly object _syncLock = new();
    private readonly bool[] _doStates = new bool[IoSnapshot.DoCount];
    private readonly Dictionary<int, CancellationTokenSource> _pulseCts = new();
    private IntPtr _handle = IntPtr.Zero;
    private PolarityMode _doPolarity = PolarityMode.PNP;

    public event EventHandler<string>? DiagnosticMessage;

    public static uint GetActiveValidLevel(PolarityMode polarity) =>
        polarity == PolarityMode.NPN ? 0u : 1u;

    public static uint GetSteadyValidLevel(PolarityMode polarity, bool isOn)
    {
        // VC3000 resting pin level (outside an active pulse) is the inverse of nValidLevel.
        // Setting nValidLevel to the opposite of activeLevel with ENABLE_END holds the output steady ON.
        uint active = GetActiveValidLevel(polarity);
        return isOn ? (active == 0u ? 1u : 0u) : active;
    }

    public IoBackendMode Mode => IoBackendMode.SerialBoard;
    public bool IsConnected { get; private set; }
    public string DeviceInfo { get; private set; } = "Disconnected";

    public void Connect(IoConnectionOptions options)
    {
        lock (_syncLock)
        {
            DisconnectInternal();

            int ret = MvIoNative.MV_IO_CreateHandle(out IntPtr handle);
            if (ret != MvIoNative.MV_OK || handle == IntPtr.Zero)
            {
                throw new InvalidOperationException($"MV_IO_CreateHandle failed: {MvIoNative.FormatError(ret)}");
            }

            _handle = handle;

            try
            {
                var serial = MvIoNative.MV_IO_SERIAL.Create(options.ComPort);
                ret = MvIoNative.MV_IO_Open(_handle, ref serial);
                if (ret != MvIoNative.MV_OK)
                {
                    throw new InvalidOperationException($"MV_IO_Open({options.ComPort}) failed: {MvIoNative.FormatError(ret)}");
                }

                var fw = new MvIoNative.MV_IO_VERSION { nReserved = new uint[8] };
                ret = MvIoNative.MV_IO_GetFirmwareVersion(_handle, ref fw);
                if (ret != MvIoNative.MV_OK)
                {
                    throw new InvalidOperationException($"MV_IO_GetFirmwareVersion failed: {MvIoNative.FormatError(ret)}");
                }

                _doPolarity = options.DoPolarity;
                var pnp = _doPolarity == PolarityMode.PNP
                    ? MvIoNative.MV_IO_PNP_TYPE.MV_IO_ENABLE_PNP
                    : MvIoNative.MV_IO_PNP_TYPE.MV_IO_ENABLE_NPN;
                MvIoNative.MV_IO_ExcutePNPEnable(_handle, pnp);

                Array.Clear(_doStates);
                InitializeAllOutputsOffInternal();
                IsConnected = true;
                DeviceInfo = $"{options.ComPort} FW {fw.nMainVersion}.{fw.nSubVersion}.{fw.nModifyVersion} ({fw.nYear:D4}-{fw.nMonth:D2}-{fw.nDay:D2})";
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
            var level = MvIoNative.MV_IO_INPUT_LEVEL.Create(0xFF);
            int ret = MvIoNative.MV_IO_GetInputLevel(_handle, ref level);
            if (ret != MvIoNative.MV_OK)
            {
                throw new InvalidOperationException($"MV_IO_GetInputLevel failed: {MvIoNative.FormatError(ret)}");
            }

            return
            [
                level.nLevel0 != 0,
                level.nLevel1 != 0,
                level.nLevel2 != 0,
                level.nLevel3 != 0,
                level.nLevel4 != 0,
                level.nLevel5 != 0,
                level.nLevel6 != 0,
                level.nLevel7 != 0
            ];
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
            ApplySingleOutputInternal(channel, state, durationMs: 0);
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
                bool targetState = (mask & (1 << (ch - 1))) != 0;
                ApplySingleOutputInternal(ch, targetState, durationMs: 0);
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

            var output = MvIoNative.MV_IO_SET_OUTPUT.Create();
            output.nPort = (uint)(1 << (channel - 1));
            output.nType = (uint)MvIoNative.MV_IO_PATTERN_OUT.MV_IO_PATTERN_SINGLE;
            output.nDurationTime = (uint)clampedMs;
            output.nValidLevel = GetActiveValidLevel(_doPolarity);

            int ret = MvIoNative.MV_IO_SetOutput(_handle, ref output);
            if (ret != MvIoNative.MV_OK)
            {
                throw new InvalidOperationException($"MV_IO_SetOutput(DO{channel}) failed: {MvIoNative.FormatError(ret)}");
            }

            var enable = MvIoNative.MV_IO_OUTPUT_ENABLE.Create();
            enable.nPortNumber = (ushort)(1 << (channel - 1));
            enable.nType = (byte)MvIoNative.MV_IO_ENABLE_TYPE.MV_IO_ENABLE_START;

            ret = MvIoNative.MV_IO_SetOutputEnable(_handle, ref enable);
            if (ret != MvIoNative.MV_OK)
            {
                throw new InvalidOperationException($"MV_IO_SetOutputEnable(DO{channel}) failed: {MvIoNative.FormatError(ret)}");
            }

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
            var pnp = polarity == PolarityMode.PNP
                ? MvIoNative.MV_IO_PNP_TYPE.MV_IO_ENABLE_PNP
                : MvIoNative.MV_IO_PNP_TYPE.MV_IO_ENABLE_NPN;
            int ret = MvIoNative.MV_IO_ExcutePNPEnable(_handle, pnp);
            if (ret != MvIoNative.MV_OK)
            {
                throw new InvalidOperationException($"MV_IO_ExcutePNPEnable failed: {MvIoNative.FormatError(ret)}");
            }

            for (int ch = 1; ch <= IoSnapshot.DoCount; ch++)
            {
                CancelPulse(ch);
                ApplySingleOutputInternal(ch, _doStates[ch - 1], durationMs: 0);
            }
        }
    }

    private void InitializeAllOutputsOffInternal()
    {
        uint activeLevel = GetActiveValidLevel(_doPolarity);
        int failedCount = 0;
        for (int ch = 1; ch <= IoSnapshot.DoCount; ch++)
        {
            var output = MvIoNative.MV_IO_SET_OUTPUT.Create();
            output.nPort = (uint)(1 << (ch - 1));
            output.nType = (uint)MvIoNative.MV_IO_PATTERN_OUT.MV_IO_PATTERN_SINGLE;
            output.nDurationTime = 0;
            output.nValidLevel = activeLevel;
            int ret = MvIoNative.MV_IO_SetOutput(_handle, ref output);
            if (ret != MvIoNative.MV_OK)
            {
                failedCount++;
                if (failedCount == 1)
                {
                    DiagnosticMessage?.Invoke(this, $"Init DO{ch} SetOutput warning: {MvIoNative.FormatError(ret)}");
                }
            }
            Thread.Sleep(2);
        }

        var disableAll = MvIoNative.MV_IO_OUTPUT_ENABLE.Create();
        disableAll.nPortNumber = 0xFFFF;
        disableAll.nType = (byte)MvIoNative.MV_IO_ENABLE_TYPE.MV_IO_ENABLE_END;
        int enRet = MvIoNative.MV_IO_SetOutputEnable(_handle, ref disableAll);
        if (enRet != MvIoNative.MV_OK)
        {
            DiagnosticMessage?.Invoke(this, $"Init SetOutputEnable(END) warning: {MvIoNative.FormatError(enRet)}");
        }
    }

    private void ApplySingleOutputInternal(int channel, bool state, int durationMs)
    {
        ushort portMask = (ushort)(1 << (channel - 1));

        var output = MvIoNative.MV_IO_SET_OUTPUT.Create();
        output.nPort = portMask;
        output.nType = (uint)MvIoNative.MV_IO_PATTERN_OUT.MV_IO_PATTERN_SINGLE;
        output.nDurationTime = (uint)Math.Max(0, durationMs);
        output.nValidLevel = GetSteadyValidLevel(_doPolarity, state);

        int ret = MvIoNative.MV_IO_SetOutput(_handle, ref output);
        if (ret != MvIoNative.MV_OK)
        {
            throw new InvalidOperationException($"MV_IO_SetOutput(DO{channel}) failed: {MvIoNative.FormatError(ret)}");
        }

        var enable = MvIoNative.MV_IO_OUTPUT_ENABLE.Create();
        enable.nPortNumber = portMask;
        enable.nType = (byte)MvIoNative.MV_IO_ENABLE_TYPE.MV_IO_ENABLE_END;
        ret = MvIoNative.MV_IO_SetOutputEnable(_handle, ref enable);
        if (ret != MvIoNative.MV_OK)
        {
            throw new InvalidOperationException($"MV_IO_SetOutputEnable(END, DO{channel}) failed: {MvIoNative.FormatError(ret)}");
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

        if (_handle != IntPtr.Zero)
        {
            try
            {
                MvIoNative.MV_IO_Close(_handle);
            }
            finally
            {
                MvIoNative.MV_IO_DestroyHandle(_handle);
                _handle = IntPtr.Zero;
            }
        }

        Array.Clear(_doStates);
        IsConnected = false;
        DeviceInfo = "Disconnected";
    }

    private void EnsureConnected()
    {
        if (!IsConnected || _handle == IntPtr.Zero)
        {
            throw new InvalidOperationException("VC3000 Serial IO Board is not connected.");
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
