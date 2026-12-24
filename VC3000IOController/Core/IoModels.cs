namespace VC3000IOController.Core;

public enum IoBackendMode
{
    SerialBoard,
    MainboardGpio,
    Simulation
}

public enum DoActionMode
{
    Toggle,
    Pulse
}

public enum PolarityMode
{
    PNP = 1,
    NPN = 2
}

public sealed class IoConnectionOptions
{
    public string ComPort { get; init; } = "COM1";
    public PolarityMode DiPolarity { get; init; } = PolarityMode.PNP;
    public PolarityMode DoPolarity { get; init; } = PolarityMode.PNP;
}

public sealed class IoSnapshot
{
    public const int DiCount = 8;
    public const int DoCount = 16;

    public bool[] DigitalInputs { get; }
    public bool[] DigitalOutputs { get; }
    public DateTime Timestamp { get; }

    public IoSnapshot(bool[] digitalInputs, bool[] digitalOutputs, DateTime? timestamp = null)
    {
        if (digitalInputs.Length != DiCount)
        {
            throw new ArgumentException($"Expected {DiCount} DI channels.", nameof(digitalInputs));
        }
        if (digitalOutputs.Length != DoCount)
        {
            throw new ArgumentException($"Expected {DoCount} DO channels.", nameof(digitalOutputs));
        }

        DigitalInputs = (bool[])digitalInputs.Clone();
        DigitalOutputs = (bool[])digitalOutputs.Clone();
        Timestamp = timestamp ?? DateTime.Now;
    }

    public string FormatDiBits()
    {
        char[] chars = new char[DiCount];
        for (int i = 0; i < DiCount; i++)
        {
            chars[i] = DigitalInputs[i] ? '1' : '0';
        }
        return new string(chars);
    }

    public string FormatDoBits()
    {
        char[] chars = new char[DoCount];
        for (int i = 0; i < DoCount; i++)
        {
            chars[i] = DigitalOutputs[i] ? '1' : '0';
        }
        return new string(chars);
    }

    public ushort GetDoMask()
    {
        ushort mask = 0;
        for (int i = 0; i < DoCount; i++)
        {
            if (DigitalOutputs[i])
            {
                mask |= (ushort)(1 << i);
            }
        }
        return mask;
    }
}
