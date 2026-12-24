using System.Globalization;
using VC3000IOController.Core;
using VC3000IOController.Services;

namespace VC3000IOController.Networking;

/// <summary>
/// Parses and executes human-readable ASCII commands for Hercules / vision TCP clients.
/// </summary>
public static class TcpProtocolParser
{
    public const int DefaultPulseMs = 500;

    public static string ExecuteCommand(string rawCommand, IoCoordinatorService service)
    {
        if (string.IsNullOrWhiteSpace(rawCommand))
        {
            return "ERR:EMPTY_COMMAND";
        }

        string[] parts = rawCommand.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string cmd = parts[0].ToUpperInvariant();

        try
        {
            return cmd switch
            {
                "PING" => "OK:PONG",
                "HELP" => "OK:COMMANDS=PING,HELP,VERSION,STATUS,READ_DI,READ_DO,SET_DO,PULSE_DO,ALL_DO,SET_DO_MASK,SET_POLARITY",
                "VERSION" => $"OK:CONTROL={AppVersionInfo.ControlVersion},SDK={AppVersionInfo.GetSdkVersionString()},FW={service.DeviceInfo}",
                "STATUS" => HandleStatus(service),
                "READ_DI" => HandleReadDi(parts, service),
                "READ_DO" => HandleReadDo(parts, service),
                "SET_DO" => HandleSetDo(parts, service),
                "PULSE_DO" => HandlePulseDo(parts, service),
                "ALL_DO" => HandleAllDo(parts, service),
                "SET_DO_MASK" => HandleSetDoMask(parts, service),
                "SET_POLARITY" => HandleSetPolarity(parts, service),
                _ => $"ERR:UNKNOWN_COMMAND({cmd})"
            };
        }
        catch (Exception ex)
        {
            return $"ERR:{ex.Message}";
        }
    }

    private static string HandleStatus(IoCoordinatorService service)
    {
        string mode = service.CurrentMode switch
        {
            IoBackendMode.SerialBoard => "SERIAL",
            IoBackendMode.MainboardGpio => "GPIO",
            IoBackendMode.Simulation => "SIM",
            _ => "UNKNOWN"
        };
        int conn = service.IsConnected ? 1 : 0;
        var snap = service.GetCurrentSnapshot();
        return $"OK:MODE={mode},CONN={conn},DI={snap.FormatDiBits()},DO={snap.FormatDoBits()},DI_POL={service.DiPolarity},DO_POL={service.DoPolarity}";
    }

    private static string HandleReadDi(string[] parts, IoCoordinatorService service)
    {
        if (!service.IsConnected)
        {
            return "ERR:DEVICE_NOT_CONNECTED";
        }

        var snap = service.RefreshNow();
        if (parts.Length == 1)
        {
            return $"OK:DI={snap.FormatDiBits()}";
        }

        if (parts.Length == 2 && int.TryParse(parts[1], out int ch) && ch >= 1 && ch <= IoSnapshot.DiCount)
        {
            return $"OK:DI{ch}={(snap.DigitalInputs[ch - 1] ? 1 : 0)}";
        }

        return "ERR:USAGE_READ_DI [1-8]";
    }

    private static string HandleReadDo(string[] parts, IoCoordinatorService service)
    {
        if (!service.IsConnected)
        {
            return "ERR:DEVICE_NOT_CONNECTED";
        }

        var snap = service.GetCurrentSnapshot();
        if (parts.Length == 1)
        {
            return $"OK:DO={snap.FormatDoBits()}";
        }

        if (parts.Length == 2 && int.TryParse(parts[1], out int ch) && ch >= 1 && ch <= IoSnapshot.DoCount)
        {
            return $"OK:DO{ch}={(snap.DigitalOutputs[ch - 1] ? 1 : 0)}";
        }

        return "ERR:USAGE_READ_DO [1-16]";
    }

    private static string HandleSetDo(string[] parts, IoCoordinatorService service)
    {
        if (!service.IsConnected)
        {
            return "ERR:DEVICE_NOT_CONNECTED";
        }

        if (parts.Length != 3 ||
            !int.TryParse(parts[1], out int ch) || ch < 1 || ch > IoSnapshot.DoCount ||
            !TryParseBit(parts[2], out bool state))
        {
            return "ERR:USAGE_SET_DO <1-16> <0|1>";
        }

        service.SetDigitalOutput(ch, state);
        return $"OK:DO{ch}={(state ? 1 : 0)}";
    }

    private static string HandlePulseDo(string[] parts, IoCoordinatorService service)
    {
        if (!service.IsConnected)
        {
            return "ERR:DEVICE_NOT_CONNECTED";
        }

        if (parts.Length < 2 || parts.Length > 3 ||
            !int.TryParse(parts[1], out int ch) || ch < 1 || ch > IoSnapshot.DoCount)
        {
            return "ERR:USAGE_PULSE_DO <1-16> [ms]";
        }

        int ms = DefaultPulseMs;
        if (parts.Length == 3 && (!int.TryParse(parts[2], out ms) || ms < 10 || ms > 30000))
        {
            return "ERR:PULSE_DURATION_RANGE_10_TO_30000";
        }

        service.PulseDigitalOutput(ch, ms);
        return $"OK:DO{ch}=PULSE({ms}ms)";
    }

    private static string HandleAllDo(string[] parts, IoCoordinatorService service)
    {
        if (!service.IsConnected)
        {
            return "ERR:DEVICE_NOT_CONNECTED";
        }

        if (parts.Length != 2 || !TryParseBit(parts[1], out bool state))
        {
            return "ERR:USAGE_ALL_DO <0|1>";
        }

        service.SetAllDigitalOutputs(state);
        return $"OK:ALL_DO={(state ? 1 : 0)}";
    }

    private static string HandleSetDoMask(string[] parts, IoCoordinatorService service)
    {
        if (!service.IsConnected)
        {
            return "ERR:DEVICE_NOT_CONNECTED";
        }

        if (parts.Length != 2)
        {
            return "ERR:USAGE_SET_DO_MASK <HEX_0000_FFFF>";
        }

        string hex = parts[1].StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? parts[1][2..]
            : parts[1];

        if (!ushort.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort mask))
        {
            return "ERR:INVALID_HEX_MASK";
        }

        service.SetDigitalOutputMask(mask);
        return $"OK:DO_MASK={mask:X4}";
    }

    private static string HandleSetPolarity(string[] parts, IoCoordinatorService service)
    {
        if (parts.Length != 3)
        {
            return "ERR:USAGE_SET_POLARITY <DI|DO> <PNP|NPN>";
        }

        string target = parts[1].ToUpperInvariant();
        if (!Enum.TryParse<PolarityMode>(parts[2], ignoreCase: true, out var polarity) ||
            (polarity != PolarityMode.PNP && polarity != PolarityMode.NPN))
        {
            return "ERR:USAGE_SET_POLARITY <DI|DO> <PNP|NPN>";
        }

        switch (target)
        {
            case "DI":
                service.SetDiPolarity(polarity);
                return $"OK:DI_POL={polarity}";
            case "DO":
                service.SetDoPolarity(polarity);
                return $"OK:DO_POL={polarity}";
            default:
                return "ERR:USAGE_SET_POLARITY <DI|DO> <PNP|NPN>";
        }
    }

    private static bool TryParseBit(string token, out bool value)
    {
        if (token == "1" || token.Equals("ON", StringComparison.OrdinalIgnoreCase) || token.Equals("TRUE", StringComparison.OrdinalIgnoreCase))
        {
            value = true;
            return true;
        }
        if (token == "0" || token.Equals("OFF", StringComparison.OrdinalIgnoreCase) || token.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
        {
            value = false;
            return true;
        }
        value = false;
        return false;
    }
}
