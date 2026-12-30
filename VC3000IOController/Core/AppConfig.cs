using System.Text.Json;
using System.Text.Json.Serialization;
using VC3000IOController.Services;

namespace VC3000IOController.Core;

public sealed class AppSettings
{
    public string ConfigVersion { get; set; } = AppVersionInfo.ControlVersion;
    public IoBackendMode BackendMode { get; set; } = IoBackendMode.SerialBoard;
    public string ComPort { get; set; } = "COM1";
    public PolarityMode DiPolarity { get; set; } = PolarityMode.PNP;
    public PolarityMode DoPolarity { get; set; } = PolarityMode.PNP;
    public int PollIntervalMs { get; set; } = 50;
    public DoActionMode DoActionMode { get; set; } = DoActionMode.Toggle;
    public int PulseDurationMs { get; set; } = 500;
    public string TcpListenIp { get; set; } = "0.0.0.0";
    public int TcpPort { get; set; } = 5000;
    public bool TcpAutoPushDi { get; set; } = true;
    public bool AutoConnectOnStartup { get; set; } = false;
    public bool AutoStartTcpOnStartup { get; set; } = false;
    public bool RunOnWindowsStartup { get; set; } = true;
    public string CameraIp { get; set; } = "127.0.0.1";
    public int CameraPort { get; set; } = 5000;
    public bool AutoStartSequenceOnConnect { get; set; } = true;
    public bool BuzzerEnabled { get; set; } = true;
    public int BuzzerIntervalMs { get; set; } = 200;
    public int BuzzerDurationMs { get; set; } = 5000;
    public string[] DiNames { get; set; } = CreateDefaultNames("DI", IoSnapshot.DiCount);
    public string[] DoNames { get; set; } = CreateDefaultNames("DO", IoSnapshot.DoCount);
    public FlowSettings Flow { get; set; } = new();

    /// <summary>
    /// 0-based display names ("DI 0".."DI 7", "DO 0".."DO 15") matching the
    /// hardware/SDK channel numbering used on the main screen.
    /// </summary>
    public static string[] CreateDefaultNames(string prefix, int count)
    {
        var names = new string[count];
        for (int i = 0; i < count; i++)
        {
            names[i] = $"{prefix} {i}";
        }
        return names;
    }
}

public static class AppConfigManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string DefaultConfigPath =>
        Path.Combine(AppContext.BaseDirectory, AppVersionInfo.ConfigFileName);

    public static AppSettings Load(string? path = null)
    {
        string targetPath = path ?? DefaultConfigPath;
        try
        {
            if (!File.Exists(targetPath))
            {
                var defaults = new AppSettings();
                Save(defaults, targetPath);
                return defaults;
            }

            string json = File.ReadAllText(targetPath);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            return Normalize(loaded ?? new AppSettings());
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings, string? path = null)
    {
        string targetPath = path ?? DefaultConfigPath;
        var normalized = Normalize(settings);
        normalized.ConfigVersion = AppVersionInfo.ControlVersion;

        string? dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(normalized, JsonOptions);
        File.WriteAllText(targetPath, json);
    }

    private static AppSettings Normalize(AppSettings s)
    {
        s.ComPort = string.IsNullOrWhiteSpace(s.ComPort) ? "COM1" : s.ComPort.Trim();
        s.TcpListenIp = string.IsNullOrWhiteSpace(s.TcpListenIp) ? "0.0.0.0" : s.TcpListenIp.Trim();
        s.TcpPort = Math.Clamp(s.TcpPort, 1, 65535);
        s.CameraIp = string.IsNullOrWhiteSpace(s.CameraIp) ? "127.0.0.1" : s.CameraIp.Trim();
        s.CameraPort = Math.Clamp(s.CameraPort, 1, 65535);
        s.BuzzerIntervalMs = Math.Clamp(s.BuzzerIntervalMs, 50, 5000);
        s.BuzzerDurationMs = Math.Clamp(s.BuzzerDurationMs, 200, 60000);
        s.PollIntervalMs = Math.Clamp(s.PollIntervalMs, IoCoordinatorService.MinPollIntervalMs, IoCoordinatorService.MaxPollIntervalMs);
        s.PulseDurationMs = Math.Clamp(s.PulseDurationMs, 10, 30000);
        s.DiNames = NormalizeNames(s.DiNames, "DI", IoSnapshot.DiCount);
        s.DoNames = NormalizeNames(s.DoNames, "DO", IoSnapshot.DoCount);
        s.Flow ??= new FlowSettings();
        s.Flow.Steps ??= FlowSettings.CreateDefaultSteps();
        s.Flow.StartTriggerDiChannel = Math.Clamp(s.Flow.StartTriggerDiChannel, 1, IoSnapshot.DiCount);
        return s;
    }

    private static string[] NormalizeNames(string[]? input, string prefix, int count)
    {
        var result = AppSettings.CreateDefaultNames(prefix, count);
        if (input == null) return result;
        for (int i = 0; i < Math.Min(input.Length, count); i++)
        {
            if (string.IsNullOrWhiteSpace(input[i])) continue;
            string name = input[i].Trim();
            // Migrate legacy 1-based default names ("DI 1".."DI 8") to the 0-based defaults.
            if (name.Equals($"{prefix} {i + 1}", StringComparison.OrdinalIgnoreCase)) continue;
            result[i] = name;
        }
        return result;
    }
}
