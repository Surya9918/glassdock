using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;

namespace GlassDock;

public sealed class Preferences
{
    public string Theme { get; set; } = "Liquid glass";
    public string Accent { get; set; } = "#72E5D2";
    public bool ReducedMotion { get; set; }
    public bool ClipboardEnabled { get; set; }
    public bool LyricsEnabled { get; set; }
    public bool HideFullscreen { get; set; } = true;
    public bool GameStrip { get; set; }
    public bool StartWithWindows { get; set; }
    public bool Pinned { get; set; }
    public bool NotchShape { get; set; }
    public int AnimationMs { get; set; } = 260;
    public double TintOpacity { get; set; } = .75;
    public int HotkeyModifiers { get; set; } = 7;
    public string[] Hotkeys { get; set; } = new[] { "N", "P", "M", "H", "S", "C" };
    public int Monitor { get; set; }
    public int ClipboardHours { get; set; } = 10;
    public double PanelWidth { get; set; } = 720;
    public string City { get; set; } = "";
    public string CalendarUrl { get; set; } = "";
    public string TwitchChannel { get; set; } = "";
    public string AgentFolder { get; set; } = "";
    public List<string> Sites { get; set; } = new();
    public List<string> Shelf { get; set; } = new();
    public List<string> Launchers { get; set; } = new();
    public List<Reminder> Reminders { get; set; } = new();
    public List<Todo> Todos { get; set; } = new();
    public List<string> TimeZones { get; set; } = new() { "UTC", "India Standard Time", "Pacific Standard Time" };
}
public sealed class Reminder
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Text { get; set; } = "";
    public DateTimeOffset Due { get; set; }
    public int RepeatMinutes { get; set; }
    public bool Done { get; set; }
}
public sealed class Todo { public string Text { get; set; } = ""; public bool Done { get; set; } }
public sealed class Clip
{
    public string Kind { get; set; } = "Text";
    public string Text { get; set; } = "";
    public byte[]? Image { get; set; }
    public string[]? Files { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.Now;
    public bool Pinned { get; set; }
    public string Preview => Kind == "Image" ? "Copied image" : Kind == "Files" ? string.Join(", ", (Files ?? Array.Empty<string>()).Select(Path.GetFileName)) : Text;
}
public static class Store
{
    public static string Root = Environment.GetEnvironmentVariable("GLASSDOCK_DATA") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GlassDock", "Data");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static Preferences Settings = new();
    public static event Action? Changed;
    public static void Load()
    {
        Directory.CreateDirectory(Root);
        try { Settings = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Path.Combine(Root, "settings.json"))) ?? new(); }
        catch (FileNotFoundException) { }
        catch (Exception e) { Log("Settings could not be read", e); }
    }
    public static void Save()
    {
        try { AtomicWrite(Path.Combine(Root,"settings.json"), JsonSerializer.SerializeToUtf8Bytes(Settings, Json)); Changed?.Invoke(); }
        catch (Exception e) { Log("Settings could not be saved", e); }
    }
    public static void AtomicWrite(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".new";
        using (var f = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)) { f.Write(data); f.Flush(true); }
        File.Move(temp, path, true);
    }
    public static void Log(string message, Exception? e = null)
    {
        try
        {
            Directory.CreateDirectory(Root);
            string file = Path.Combine(Root, "diagnostic.log");
            if (File.Exists(file) && new FileInfo(file).Length > 1_000_000) File.Move(file, file + ".old", true);
            File.AppendAllText(file, $"{DateTimeOffset.Now:O} {message}: {e?.GetType().Name} {e?.HResult}\n");
        } catch { }
    }
    public static byte[] Protect(byte[] plain, bool decrypt = false)
    {
        Blob input = new() { Size = plain.Length, Data = Marshal.AllocHGlobal(plain.Length) };
        Marshal.Copy(plain, 0, input.Data, plain.Length);
        try
        {
            Blob output;
            bool ok = decrypt ? CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output)
                              : CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!ok) throw new System.ComponentModel.Win32Exception();
            try { byte[] result = new byte[output.Size]; Marshal.Copy(output.Data,result,0,result.Length); return result; }
            finally { LocalFree(output.Data); }
        } finally { Marshal.FreeHGlobal(input.Data); }
    }
    [StructLayout(LayoutKind.Sequential)] struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool CryptProtectData(ref Blob input,string? description,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
    [DllImport("crypt32", SetLastError=true)] static extern bool CryptUnprotectData(ref Blob input,IntPtr description,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
    [DllImport("kernel32")] static extern IntPtr LocalFree(IntPtr pointer);
}
