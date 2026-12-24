namespace VC3000IOController.Core;

public interface IIOController : IDisposable
{
    IoBackendMode Mode { get; }
    bool IsConnected { get; }
    string DeviceInfo { get; }

    void Connect(IoConnectionOptions options);
    void Disconnect();

    /// <summary>
    /// Reads all 8 digital inputs (index 0..7 corresponds to DI1..DI8).
    /// </summary>
    bool[] ReadDigitalInputs();

    /// <summary>
    /// Returns the current known state of all 16 digital outputs (index 0..15 corresponds to DO1..DO16).
    /// </summary>
    bool[] GetDigitalOutputs();

    /// <summary>
    /// Sets a single digital output channel (1..16) ON (true) or OFF (false).
    /// </summary>
    void WriteDigitalOutput(int channel, bool state);

    /// <summary>
    /// Sets all 16 digital output channels using a 16-bit mask (bit 0 = DO1, bit 15 = DO16).
    /// </summary>
    void WriteAllDigitalOutputs(ushort mask);

    /// <summary>
    /// Outputs a single pulse on the specified channel (1..16) for durationMs milliseconds.
    /// </summary>
    void PulseDigitalOutput(int channel, int durationMs);

    /// <summary>
    /// Configures DO hardware PNP or NPN polarity if supported by the backend.
    /// </summary>
    void SetDoPolarity(PolarityMode polarity);
}
