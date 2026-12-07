using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace GlassDockSetup;
public sealed class Program : Application
{
    public static readonly string DefaultRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","GlassDock");
    const string Marker=".glassdock-install.json",UninstallKey=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\GlassDock.Personal";
    const string ProductId="5d2bf792-9db5-4a0f-8ef2-089287763eed";
    static string Root=DefaultRoot;
    [STAThread] public static int Main(string[] args)
    {
        if(args.Length==2&&args[0] is "--verify-install" or "--verify-remove")
        {
            try{Root=Path.GetFullPath(args[1]);if(args[0]=="--verify-install")Install(Root,false,Console.WriteLine);else Remove(Root,false);return 0;}catch(Exception e){File.WriteAllText(args[1]+".error.txt",e.ToString());return 1;}
        }
        if(args.Length==1&&args[0]=="--uninstall")
        {
            string temp=Path.Combine(Path.GetTempPath(),"GlassDock-uninstall-"+Guid.NewGuid().ToString("N")+".exe");File.Copy(Environment.ProcessPath!,temp);Process.Start(new ProcessStartInfo(temp,"--remove-ui"){UseShellExecute=true});return 0;
        }
        var app=new Program();app.Startup+=(_,_)=>new InstallerWindow(args.Contains("--remove-ui")).Show();return app.Run();
    }
    static void Validate(string root,bool existing)
    {
        string full=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        if(full.Length<12||Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar)==full||File.Exists(full))throw new IOException("Unsafe installation directory.");
        for(DirectoryInfo? d=new(full);d!=null;d=d.Parent)if(d.Exists&&(d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Installation through a directory link is not supported.");
        if(existing)
        {
            using var marker=JsonDocument.Parse(File.ReadAllText(Path.Combine(full,Marker)));
            if(marker.RootElement.GetProperty("product").GetString()!=ProductId)throw new IOException("This is not a GlassDock installation.");
        }
        else if(Directory.Exists(full)&&Directory.EnumerateFileSystemEntries(full).Any())throw new IOException("The target folder is not empty and is not a GlassDock installation.");
    }
    static void StopInstalled(string root)
    {
        foreach(var process in Process.GetProcessesByName("GlassDock"))
        {
            using(process)try{if(string.Equals(process.MainModule?.FileName,Path.Combine(root,"GlassDock.exe"),StringComparison.OrdinalIgnoreCase)){process.CloseMainWindow();if(!process.WaitForExit(10000))throw new IOException("Close GlassDock before continuing. A recording may still be saving.");}}catch(System.ComponentModel.Win32Exception){throw new IOException("Could not close GlassDock. Close it manually and try again.");}
        }
    }
    public static void Install(string root,bool register,Action<string> progress)
    {
        bool exists=File.Exists(Path.Combine(root,Marker));Validate(root,exists);StopInstalled(root);
        string staging=root+".staging-"+Guid.NewGuid().ToString("N"),backup=root+".previous-"+Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(staging);bool moved=false,committed=false;
        try
        {
            progress("Unpacking the native Windows app…");
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("GlassDock.Payload")??throw new IOException("Installer payload missing."))
            using(var archive=new ZipArchive(stream,ZipArchiveMode.Read))
            {
                foreach(var entry in archive.Entries)
                {
                    string destination=Path.GetFullPath(Path.Combine(staging,entry.FullName));if(!destination.StartsWith(staging+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Invalid installer entry.");
                    if(entry.FullName.EndsWith('/')){Directory.CreateDirectory(destination);continue;}Directory.CreateDirectory(Path.GetDirectoryName(destination)!);entry.ExtractToFile(destination);
                }
            }
            if(!File.Exists(Path.Combine(staging,"GlassDock.exe")))throw new IOException("Application file missing.");
            progress("Verifying the installed files…");
            var files=Directory.EnumerateFiles(staging,"*",SearchOption.AllDirectories).Select(p=>new {path=Path.GetRelativePath(staging,p),sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)))}).ToArray();
            File.Copy(Environment.ProcessPath!,Path.Combine(staging,"Uninstall.exe"));
            File.WriteAllText(Path.Combine(staging,Marker),JsonSerializer.Serialize(new{product=ProductId,version="0.1.0",files}));
            if(Directory.Exists(root)){Directory.Move(root,backup);moved=true;}Directory.Move(staging,root);committed=true;
            if(register)
            {
                progress("Adding Start menu and uninstall entries…");
                using var key=Registry.CurrentUser.CreateSubKey(UninstallKey);key.SetValue("DisplayName","GlassDock Preview");key.SetValue("DisplayVersion","0.1.0");key.SetValue("Publisher","GlassDock Personal Build");key.SetValue("InstallLocation",root);key.SetValue("DisplayIcon",Path.Combine(root,"GlassDock.exe"));key.SetValue("UninstallString","\""+Path.Combine(root,"Uninstall.exe")+"\" --uninstall");key.SetValue("NoModify",1);key.SetValue("NoRepair",1);
                Type type=Type.GetTypeFromProgID("WScript.Shell")!;dynamic shell=Activator.CreateInstance(type)!;try{string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"GlassDock");Directory.CreateDirectory(folder);dynamic shortcut=shell.CreateShortcut(Path.Combine(folder,"GlassDock.lnk"));shortcut.TargetPath=Path.Combine(root,"GlassDock.exe");shortcut.WorkingDirectory=root;shortcut.Description="GlassDock personal desktop companion";shortcut.Save();System.Runtime.InteropServices.Marshal.ReleaseComObject(shortcut);}finally{System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);}
            }
            if(moved){Validate(backup,true);Directory.Delete(backup,true);}progress("GlassDock is installed.");
        }
        catch
        {
            if(committed&&Directory.Exists(root)){Validate(root,true);Directory.Delete(root,true);}if(moved&&Directory.Exists(backup))Directory.Move(backup,root);
            throw;
        }
        finally{if(Directory.Exists(staging)){string full=Path.GetFullPath(staging);if(full.StartsWith(root+".staging-",StringComparison.OrdinalIgnoreCase))Directory.Delete(full,true);}}
    }
    public static void Remove(string root,bool registered)
    {
        Validate(root,true);StopInstalled(root);
        // Only the validated installation directory is removed. User data is preserved.
        Directory.Delete(root,true);
        if(registered)
        {
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey,false);using var run=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true);run?.DeleteValue("GlassDock",false);
            string shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"GlassDock","GlassDock.lnk");if(File.Exists(shortcut))File.Delete(shortcut);
        }
    }
    sealed class InstallerWindow : Window
    {
        readonly TextBlock status;readonly Button button;readonly bool uninstall;
        public InstallerWindow(bool uninstall)
        {
            this.uninstall=uninstall;Title=uninstall?"Uninstall GlassDock":"Install GlassDock";Width=560;Height=460;ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterScreen;Background=new SolidColorBrush(Color.FromRgb(16,28,38));Foreground=Brushes.White;FontFamily=new FontFamily("Segoe UI");
            var panel=new StackPanel{Margin=new Thickness(34)};Content=panel;panel.Children.Add(new TextBlock{Text="◉  GlassDock",FontSize=30,FontWeight=FontWeights.SemiBold,Foreground=new SolidColorBrush(Color.FromRgb(114,229,210)),Margin=new Thickness(0,0,0,20)});
            panel.Children.Add(new TextBlock{Text=uninstall?"Remove the app from this account.":"A glass island for your Windows desktop.",FontSize=18,Margin=new Thickness(0,0,0,16)});
            panel.Children.Add(new TextBlock{Text=uninstall?"Your saved settings, clipboard and captured files will be kept. Close any active recording before uninstalling.":"Personal preview · unsigned · ARM64\n\nIncludes a native interface and working desktop tools. This is not production-certified; notification aggregation, full taskbar replacement and refractive glass are not complete.\n\nInstalls for your account. No subscription or account required.",TextWrapping=TextWrapping.Wrap,LineHeight=23,Foreground=new SolidColorBrush(Color.FromRgb(174,193,207)),Margin=new Thickness(0,0,0,20)});
            status=new TextBlock{Text=DefaultRoot,TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(0,0,0,16)};panel.Children.Add(status);
            button=new Button{Content=uninstall?"Uninstall GlassDock":"Install GlassDock",Padding=new Thickness(20,12,20,12),Background=new SolidColorBrush(Color.FromRgb(114,229,210)),Foreground=Brushes.Black,FontSize=15,BorderThickness=new Thickness(0)};panel.Children.Add(button);button.Click+=Run;
        }
        async void Run(object sender,RoutedEventArgs args)
        {
            button.IsEnabled=false;
            try
            {
                await Task.Run(()=>{if(uninstall)Remove(DefaultRoot,true);else Install(DefaultRoot,true,s=>Dispatcher.Invoke(()=>status.Text=s));});
                status.Text=uninstall?"GlassDock removed. Your personal data has been kept.":"Installed. Find GlassDock in your Start menu.";button.Content=uninstall?"Close":"Launch GlassDock";button.Click-=Run;button.Click+=(_,_)=>{if(!uninstall)Process.Start(new ProcessStartInfo(Path.Combine(DefaultRoot,"GlassDock.exe")){UseShellExecute=true});Close();};button.IsEnabled=true;
            }
            catch(Exception e){status.Text="Installation could not finish: "+e.Message;button.IsEnabled=true;}
        }
    }
}

