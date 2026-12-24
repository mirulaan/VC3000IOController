using System.Runtime.InteropServices;

namespace VC3000IOController.Native;

/// <summary>
/// P/Invoke bindings for Hikvision VC3000/VB2000 MvIOInterfaceBox.dll (v1.2.0, x64).
/// Derived from Includes/MvIOInterfaceBox.h, MvIOInterfaceBoxDefine.h, and MvErrorDefine.h.
/// </summary>
public static class MvIoNative
{
    private const string DllName = "MvIOInterfaceBox.dll";

    public const int MV_OK = 0x00000000;
    public const int MV_E_HANDLE = unchecked((int)0x80000000);
    public const int MV_E_SUPPORT = unchecked((int)0x80000001);
    public const int MV_E_BUFOVER = unchecked((int)0x80000002);
    public const int MV_E_CALLORDER = unchecked((int)0x80000003);
    public const int MV_E_PARAMETER = unchecked((int)0x80000004);
    public const int MV_E_RESOURCE = unchecked((int)0x80000006);
    public const int MV_E_NODATA = unchecked((int)0x80000007);
    public const int MV_E_PRECONDITION = unchecked((int)0x80000008);
    public const int MV_E_VERSION = unchecked((int)0x80000009);
    public const int MV_E_UNKNOW = unchecked((int)0x800000FF);

    public enum MV_IO_PATTERN_OUT : uint
    {
        MV_IO_PATTERN_PWM = 0x05,
        MV_IO_PATTERN_SINGLE = 0x06
    }

    public enum MV_IO_EDGE_TYPE : uint
    {
        MV_IO_EDGE_UNKNOW = 0x00,
        MV_IO_EDGE_RISING = 0x01,
        MV_IO_EDGE_FALLING = 0x02
    }

    public enum MV_IO_ENABLE_TYPE : byte
    {
        MV_IO_ENABLE_START = 0x00,
        MV_IO_ENABLE_END = 0x01
    }

    public enum MV_IO_PNP_TYPE : uint
    {
        MV_IO_ENABLE_PNP = 0x01,
        MV_IO_ENABLE_NPN = 0x02
    }

    public enum MV_GIO_LEVEL : uint
    {
        MV_GIO_LOW = 0x00,
        MV_GIO_HIGH = 0x01
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct MV_IO_SERIAL
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string strComName;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public uint[] nReserved;

        public static MV_IO_SERIAL Create(string comName) => new()
        {
            strComName = comName,
            nReserved = new uint[8]
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MV_IO_VERSION
    {
        public uint nMainVersion;
        public uint nSubVersion;
        public uint nModifyVersion;
        public uint nYear;
        public uint nMonth;
        public uint nDay;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public uint[] nReserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MV_IO_SET_INPUT
    {
        public uint nPort;
        public uint nEnable;
        public uint nEdge;
        public uint nDelayTime;
        public uint nGlitch;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public uint[] nReserved;

        public static MV_IO_SET_INPUT Create() => new() { nReserved = new uint[8] };
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MV_IO_SET_OUTPUT
    {
        public uint nPort;
        public uint nType;
        public uint nPulseWidth;
        public uint nPulsePeriod;
        public uint nDurationTime;
        public uint nValidLevel;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public uint[] nReserved;

        public static MV_IO_SET_OUTPUT Create() => new() { nReserved = new uint[8] };
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MV_IO_OUTPUT_ENABLE
    {
        public ushort nPortNumber;
        public byte nType;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public uint[] nReserved;

        public static MV_IO_OUTPUT_ENABLE Create() => new() { nReserved = new uint[4] };
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MV_IO_INPUT_LEVEL
    {
        public byte nPortNumber;
        public byte nLevel0;
        public byte nLevel1;
        public byte nLevel2;
        public byte nLevel3;
        public byte nLevel4;
        public byte nLevel5;
        public byte nLevel6;
        public byte nLevel7;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public uint[] nReserved;

        public static MV_IO_INPUT_LEVEL Create(byte portMask = 0xFF) => new()
        {
            nPortNumber = portMask,
            nReserved = new uint[8]
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MV_IO_INPUT_EDGE_TYPE
    {
        public byte nPortNumber;
        public ushort nTriggerTimes;
        public MV_IO_EDGE_TYPE enEdgeType;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public uint[] nReserved;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate void DetectFunType(IntPtr handle, ref MV_IO_INPUT_EDGE_TYPE stParam, IntPtr pUser);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_CreateHandle(out IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_DestroyHandle(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_GetSDKVersion(ref MV_IO_VERSION pstVersion);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern int MV_IO_Open(IntPtr handle, ref MV_IO_SERIAL pstSerial);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_Close(IntPtr handle);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_GetFirmwareVersion(IntPtr handle, ref MV_IO_VERSION pstVersion);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_SetInput(IntPtr handle, ref MV_IO_SET_INPUT pstInput);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_SetOutput(IntPtr handle, ref MV_IO_SET_OUTPUT pstOutput);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_SetOutputEnable(IntPtr handle, ref MV_IO_OUTPUT_ENABLE pstEnable);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_GetPortOutputParam(IntPtr handle, ref MV_IO_SET_OUTPUT pstOutput);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_GetPNPEnable(IntPtr handle, ref MV_IO_PNP_TYPE pnType);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_ExcutePNPEnable(IntPtr handle, MV_IO_PNP_TYPE nType);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_GetInputLevel(IntPtr handle, ref MV_IO_INPUT_LEVEL pstInputLevel);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_RegisterEdgeDetectionCallBack(IntPtr handle, DetectFunType? cbOutput, IntPtr pUser);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_WinIO_Init();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_WinIO_DeInit();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_MainIOInit();

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_GetMainInputLevel([Out] byte[] pStatus);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_SetMainOutputLevel(uint nPort, MV_GIO_LEVEL nStatus);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern int MV_IO_SetMainGPO_NPN(uint nEnable);

    [DllImport(DllName, CallingConvention = CallingConvention.StdCall)]
    public static extern void MV_IO_SetDebugView(uint nFlag);

    public static string FormatError(int code)
    {
        string name = code switch
        {
            MV_OK => "MV_OK",
            MV_E_HANDLE => "MV_E_HANDLE (Invalid handle)",
            MV_E_SUPPORT => "MV_E_SUPPORT (Unsupported)",
            MV_E_BUFOVER => "MV_E_BUFOVER (Buffer full)",
            MV_E_CALLORDER => "MV_E_CALLORDER (Wrong call order)",
            MV_E_PARAMETER => "MV_E_PARAMETER (Invalid parameter)",
            MV_E_RESOURCE => "MV_E_RESOURCE (Resource allocation failed)",
            MV_E_NODATA => "MV_E_NODATA (No data)",
            MV_E_PRECONDITION => "MV_E_PRECONDITION (Precondition failed)",
            MV_E_VERSION => "MV_E_VERSION (Version mismatch)",
            MV_E_UNKNOW => "MV_E_UNKNOW (Unknown error)",
            _ => "SDK_ERROR"
        };
        return $"{name} [0x{unchecked((uint)code):X8}]";
    }
}
