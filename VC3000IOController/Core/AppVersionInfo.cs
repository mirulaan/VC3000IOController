using System.Reflection;
using VC3000IOController.Native;

namespace VC3000IOController.Core;

public static class AppVersionInfo
{
    public const string ConfigFileName = "vc3000_config.json";

    public static string ControlVersion
    {
        get
        {
            var ver = Assembly.GetExecutingAssembly().GetName().Version;
            return ver is null ? "v1.1.0" : $"v{ver.Major}.{ver.Minor}.{ver.Build}";
        }
    }

    public static string GetSdkVersionString()
    {
        try
        {
            var stVersion = new MvIoNative.MV_IO_VERSION { nReserved = new uint[8] };
            int ret = MvIoNative.MV_IO_GetSDKVersion(ref stVersion);
            if (ret == MvIoNative.MV_OK)
            {
                return $"{stVersion.nMainVersion}.{stVersion.nSubVersion}.{stVersion.nModifyVersion} ({stVersion.nYear:D4}-{stVersion.nMonth:D2}-{stVersion.nDay:D2})";
            }
            return $"Err 0x{unchecked((uint)ret):X8}";
        }
        catch
        {
            return "N/A";
        }
    }
}
