using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Management;

namespace GlassDock;

public static class Native
{
    [DllImport("user32")] public static extern bool RegisterHotKey(IntPtr h,int id,uint modifiers,uint key);
    [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32")] public static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32")] public static extern bool RemoveClipboardFormatListener(IntPtr h);
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] public static extern IntPtr GetClipboardOwner();
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h,out RectI r);
    [DllImport("user32")] static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
    [DllImport("user32")] public static extern bool GetCursorPos(out PointI point);
    [DllImport("user32")] public static extern bool SetCursorPos(int x,int y);
    [DllImport("user32")] public static extern void mouse_event(uint flags,uint dx,uint dy,uint data,UIntPtr extra);
    [DllImport("user32")] static extern int SetWindowCompositionAttribute(IntPtr h,ref Composition data);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h,int attr,ref int value,int length);
    [DllImport("dwmapi")] static extern int DwmExtendFrameIntoClientArea(IntPtr h,ref Margins margins);
    [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    [DllImport("kernel32",CharSet=CharSet.Auto)] static extern bool GlobalMemoryStatusEx(ref MemoryStatus state);
    [StructLayout(LayoutKind.Sequential)] public struct PointI { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RectI { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct Accent { public int State, Flags; public uint Color; public int Animation; }
    [StructLayout(LayoutKind.Sequential)] struct Composition { public int Attribute; public IntPtr Data; public int Size; }
    [StructLayout(LayoutKind.Sequential)] struct Margins { public int Left,Right,Top,Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MemoryStatus { public uint Length,Load; public ulong Total,Available,TotalPage,AvailablePage,TotalVirtual,AvailableVirtual,Extended; }
    static long lastIdle,lastKernel,lastUser;
    public static double Cpu { get; private set; }
    public static double Ram { get; private set; }
    public static double RamUsedGb { get; private set; }
    public static void Metrics()
    {
        GetSystemTimes(out long idle,out long kernel,out long user);
        long total = kernel-lastKernel + user-lastUser;
        if (lastKernel != 0 && total > 0) Cpu = Math.Clamp(100.0*(total-(idle-lastIdle))/total,0,100);
        lastIdle=idle; lastKernel=kernel; lastUser=user;
        MemoryStatus mem = new() { Length=(uint)Marshal.SizeOf<MemoryStatus>() };
        if(GlobalMemoryStatusEx(ref mem)) { Ram=mem.Load; RamUsedGb=(mem.Total-mem.Available)/1073741824.0; }
    }
    public static bool Glass(Window window,bool enabled)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        HwndSource.FromHwnd(hwnd)?.CompositionTarget?.GetType();
        if(HwndSource.FromHwnd(hwnd)?.CompositionTarget is HwndTarget target) target.BackgroundColor=Colors.Transparent;
        var margins=new Margins { Left=-1,Right=-1,Top=-1,Bottom=-1 }; DwmExtendFrameIntoClientArea(hwnd,ref margins);
        int dark=1; DwmSetWindowAttribute(hwnd,20,ref dark,4);
        int corner=2; DwmSetWindowAttribute(hwnd,33,ref corner,4);
        Accent accent = new() { State=enabled ? 4 : 0,Flags=2,Color=0xAA251C16 };
        IntPtr p=Marshal.AllocHGlobal(Marshal.SizeOf<Accent>());
        try { Marshal.StructureToPtr(accent,p,false); Composition data=new() { Attribute=19,Data=p,Size=Marshal.SizeOf<Accent>() }; return SetWindowCompositionAttribute(hwnd,ref data)!=0; }
        finally { Marshal.FreeHGlobal(p); }
    }
    public static bool Fullscreen(IntPtr self)
    {
        IntPtr foreground=GetForegroundWindow();
        if(foreground==IntPtr.Zero || foreground==self || !GetWindowRect(foreground,out var r)) return false;
        var bounds=System.Windows.Forms.Screen.FromHandle(foreground).Bounds;
        GetWindowThreadProcessId(foreground,out uint id);
        try { if(Process.GetProcessById((int)id).ProcessName is "explorer" or "ShellExperienceHost") return false; } catch { }
        return r.Left<=bounds.Left && r.Top<=bounds.Top && r.Right>=bounds.Right && r.Bottom>=bounds.Bottom;
    }
    public static void Key(byte key) { keybd_event(key,0,0,UIntPtr.Zero); keybd_event(key,0,2,UIntPtr.Zero); }
    public static void Open(string target) { try { Process.Start(new ProcessStartInfo(target) { UseShellExecute=true }); } catch(Exception e) { Store.Log("Could not open destination",e); } }
    public static void Brightness(byte value)
    {
        using var search=new ManagementObjectSearcher("root\\WMI","SELECT * FROM WmiMonitorBrightnessMethods");
        foreach(ManagementObject device in search.Get()) { using(device) device.InvokeMethod("WmiSetBrightness",new object[] { 1u,value }); }
    }
}

[ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator { }
[ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int flow,int mask,out IDeviceCollection devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow,int role,out IDevice endpoint);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)]string id,out IDevice endpoint);
    [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client); [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
}
[ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-C0A4F96A1D2F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDeviceCollection
{
    [PreserveSig] int GetCount(out uint count);[PreserveSig] int Item(uint index,out IDevice device);
}
[ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevice
{
    [PreserveSig] int Activate(ref Guid iid,int context,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)]out object result);
    [PreserveSig] int OpenPropertyStore(int access,out IntPtr properties); [PreserveSig] int GetId(out IntPtr id); [PreserveSig] int GetState(out int state);
}
[ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IEndpointVolume
{
    [PreserveSig] int RegisterControlChangeNotify(IntPtr p); [PreserveSig] int UnregisterControlChangeNotify(IntPtr p); [PreserveSig] int GetChannelCount(out uint count);
    [PreserveSig] int SetMasterVolumeLevel(float level,Guid context); [PreserveSig] int SetMasterVolumeLevelScalar(float level,Guid context);
    [PreserveSig] int GetMasterVolumeLevel(out float level); [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    [PreserveSig] int SetChannelVolumeLevel(uint channel,float level,Guid context); [PreserveSig] int SetChannelVolumeLevelScalar(uint channel,float level,Guid context);
    [PreserveSig] int GetChannelVolumeLevel(uint channel,out float level); [PreserveSig] int GetChannelVolumeLevelScalar(uint channel,out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)]bool mute,Guid context); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)]out bool mute);
    [PreserveSig] int GetVolumeStepInfo(out uint step,out uint count); [PreserveSig] int VolumeStepUp(Guid context); [PreserveSig] int VolumeStepDown(Guid context); [PreserveSig] int QueryHardwareSupport(out uint mask); [PreserveSig] int GetVolumeRange(out float min,out float max,out float increment);
}
public static class Audio
{
    static T With<T>(bool mic,Func<IEndpointVolume,T> action)
    {
        var enumerator=(IDeviceEnumerator)new DeviceEnumerator(); IDevice? device=null; object? instance=null;
        try
        {
            Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(mic?1:0,mic?2:0,out device));
            Guid iid=typeof(IEndpointVolume).GUID; Marshal.ThrowExceptionForHR(device.Activate(ref iid,23,IntPtr.Zero,out instance));
            return action((IEndpointVolume)instance);
        }
        finally { if(instance!=null) Marshal.ReleaseComObject(instance); if(device!=null) Marshal.ReleaseComObject(device); Marshal.ReleaseComObject(enumerator); }
    }
    public static bool Muted => With(true,e=>{e.GetMute(out bool muted);return muted;});
    public static bool ToggleMic()
    {
        bool desired=!Muted;var enumerator=(IDeviceEnumerator)new DeviceEnumerator();IDeviceCollection? devices=null;
        try{Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(1,1,out devices));devices.GetCount(out uint count);for(uint i=0;i<count;i++){devices.Item(i,out var device);object? instance=null;try{Guid iid=typeof(IEndpointVolume).GUID;Marshal.ThrowExceptionForHR(device.Activate(ref iid,23,IntPtr.Zero,out instance));Marshal.ThrowExceptionForHR(((IEndpointVolume)instance).SetMute(desired,Guid.Empty));}finally{if(instance!=null)Marshal.ReleaseComObject(instance);Marshal.ReleaseComObject(device);}}return desired;}
        finally{if(devices!=null)Marshal.ReleaseComObject(devices);Marshal.ReleaseComObject(enumerator);}
    }
    public static double Volume => With(false,e=>{e.GetMasterVolumeLevelScalar(out float v);return v*100;});
    public static void SetVolume(double value) => With(false,e=>e.SetMasterVolumeLevelScalar((float)Math.Clamp(value/100,0,1),Guid.Empty));
}

