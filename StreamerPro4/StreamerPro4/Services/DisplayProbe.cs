using System.Runtime.InteropServices;
using StreamerPro4.Core;

namespace StreamerPro4.Services;

/// <summary>
/// ¿La pantalla de una fuente Monitor está en HDR? Pregunta a DXGI (IDXGIOutput6::GetDesc1 → ColorSpace) lo mismo que
/// libobs escribe al arrancar («space=RGB_FULL_G2084_NONE_P2020»), y de paso qué tarjeta la maneja (VendorId).
/// Solo corre al crear la fuente o al cambiarle el método (unos pocos ms); nunca por cuadro.
/// </summary>
public static unsafe class DisplayProbe
{
    /// <summary>DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020 (dxgicommon.h): HDR10 prendido en Windows.</summary>
    const int ColorSpaceHdr10 = 12;
    const int DXGI_ERROR_NOT_FOUND = unchecked((int)0x887A0002);

    static readonly Guid IID_IDXGIFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    static readonly Guid IID_IDXGIOutput6 = new("068346e8-aaec-4b84-add7-137f513f77a1");

    /// <summary>
    /// Lo que se sabe de la pantalla con ese monitor_id (el de monitor_capture: el nombre de interfaz del aparato,
    /// «\\?\DISPLAY#…», o el nombre GDI «\\.\DISPLAYn»). null si no se encontró o DXGI no respondió.
    /// </summary>
    public static DisplayFacts? Probe(string? monitorId)
    {
        if (string.IsNullOrWhiteSpace(monitorId) || !OperatingSystem.IsWindows()) return null;
        try { return ProbeCore(monitorId); }
        catch (Exception ex) { AppLog.Warn($"No se pudo leer el HDR de la pantalla ({ex.GetType().Name}: {ex.Message})"); return null; }
    }

    static DisplayFacts? ProbeCore(string monitorId)
    {
        Guid iid = IID_IDXGIFactory1;
        if (CreateDXGIFactory1(&iid, out IntPtr factory) < 0 || factory == IntPtr.Zero) return null;
        try
        {
            for (uint a = 0; ; a++)
            {
                IntPtr adapter;
                // IDXGIFactory1::EnumAdapters1 (vtable 12)
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vtbl(factory, 12))(factory, a, &adapter);
                if (hr == DXGI_ERROR_NOT_FOUND || hr < 0) return null;
                try
                {
                    uint vendor = AdapterVendor(adapter);
                    for (uint o = 0; ; o++)
                    {
                        IntPtr output;
                        // IDXGIAdapter::EnumOutputs (vtable 7)
                        hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vtbl(adapter, 7))(adapter, o, &output);
                        if (hr == DXGI_ERROR_NOT_FOUND || hr < 0) break;
                        try
                        {
                            var facts = Matches(output, monitorId, vendor);
                            if (facts != null) return facts;
                        }
                        finally { Release(output); }
                    }
                }
                finally { Release(adapter); }
            }
        }
        finally { Release(factory); }
    }

    /// <summary>Si la salida es la pantalla buscada, su HDR y bits (IDXGIOutput6::GetDesc1).</summary>
    static DisplayFacts? Matches(IntPtr output, string monitorId, uint vendor)
    {
        Guid iid = IID_IDXGIOutput6;
        IntPtr o6;
        // IUnknown::QueryInterface (vtable 0). Sin IDXGIOutput6 (Windows viejo) no hay HDR que mirar.
        if (((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Vtbl(output, 0))(output, &iid, &o6) < 0 || o6 == IntPtr.Zero) return null;
        try
        {
            DXGI_OUTPUT_DESC1 d;
            // IDXGIOutput6::GetDesc1 (vtable 27: IUnknown 0–2, IDXGIObject 3–6, IDXGIOutput 7–18, Output1 19–22, 2: 23, 3: 24, 4: 25, 5: 26)
            if (((delegate* unmanaged[Stdcall]<IntPtr, DXGI_OUTPUT_DESC1*, int>)Vtbl(o6, 27))(o6, &d) < 0) return null;
            string gdi = new string(d.DeviceName, 0, 32).TrimEnd('\0');
            if (!SameDisplay(gdi, monitorId)) return null;
            return new DisplayFacts(d.ColorSpace == ColorSpaceHdr10, vendor, (int)d.BitsPerColor);
        }
        finally { Release(o6); }
    }

    /// <summary>
    /// Como find_monitor de duplicator-monitor-capture.c: el id es el nombre de interfaz que da
    /// EnumDisplayDevices(szDevice, 0, EDD_GET_DEVICE_INTERFACE_NAME); si no, el nombre GDI.
    /// </summary>
    internal static bool SameDisplay(string gdiName, string monitorId)
    {
        if (string.Equals(gdiName, monitorId, StringComparison.OrdinalIgnoreCase)) return true;
        var dd = new DISPLAY_DEVICEW { cb = Marshal.SizeOf<DISPLAY_DEVICEW>() };
        return EnumDisplayDevicesW(gdiName, 0, ref dd, 1 /* EDD_GET_DEVICE_INTERFACE_NAME */)
            && string.Equals(dd.DeviceID, monitorId, StringComparison.OrdinalIgnoreCase);
    }

    static uint AdapterVendor(IntPtr adapter)
    {
        DXGI_ADAPTER_DESC1 d;
        // IDXGIAdapter1::GetDesc1 (vtable 10)
        return ((delegate* unmanaged[Stdcall]<IntPtr, DXGI_ADAPTER_DESC1*, int>)Vtbl(adapter, 10))(adapter, &d) < 0 ? 0 : d.VendorId;
    }

    static IntPtr Vtbl(IntPtr com, int slot) => (*(IntPtr**)com)[slot];

    static void Release(IntPtr com)
    {
        if (com != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Vtbl(com, 2))(com);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DXGI_OUTPUT_DESC1
    {
        public fixed char DeviceName[32];
        public int Left, Top, Right, Bottom;   // DesktopCoordinates
        public int AttachedToDesktop;           // BOOL
        public int Rotation;
        public IntPtr Monitor;                  // HMONITOR
        public uint BitsPerColor;
        public int ColorSpace;                  // DXGI_COLOR_SPACE_TYPE
        public fixed float Primaries[8];        // Red, Green, Blue, White (x, y)
        public float MinLuminance, MaxLuminance, MaxFullFrameLuminance;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DXGI_ADAPTER_DESC1
    {
        public fixed char Description[128];
        public uint VendorId, DeviceId, SubSysId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow; public int LuidHigh;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICEW
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(Guid* riid, out IntPtr factory);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevicesW(string device, uint devNum, ref DISPLAY_DEVICEW dd, uint flags);
}
