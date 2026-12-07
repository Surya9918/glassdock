using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GlassDock;
public sealed class App : Application
{
    Mutex? mutex;
    EventWaitHandle? showEvent;RegisteredWaitHandle? showRegistration;
    [STAThread] public static int Main(string[] args)
    {
        if(args.Contains("--self-test"))return SelfTest.Run();
        if(args.Length==3&&args[0]=="--fps-helper"&&int.TryParse(args[2],out int parent))return Hardware.Collector(args[1],parent);
        try { var app=new App();return app.Run(); }
        catch(Exception e) { System.IO.Directory.CreateDirectory(Store.Root);System.IO.File.WriteAllText(System.IO.Path.Combine(Store.Root,"startup-error.txt"),e.ToString());return 1; }
    }
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);Store.Load();
        if(e.Args.Length==2&&e.Args[0]=="--recording-self-test")
        {
            try{await using var recorder=new Recorder();await recorder.Start(0,false,false,e.Args[1]);await System.Threading.Tasks.Task.Delay(2300);await recorder.Stop();if(recorder.Error!=null)throw new Exception(recorder.Error);var file=await global::Windows.Storage.StorageFile.GetFileFromPathAsync(e.Args[1]);var clip=await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);if(clip.OriginalDuration.TotalSeconds<1.5)throw new Exception("Encoded duration too short");File.WriteAllText(e.Args[1]+".test.txt","PASS: synthetic H.264 MP4 encodes and decodes; duration "+clip.OriginalDuration.TotalSeconds+" seconds.");Shutdown(0);}
            catch(Exception ex){File.WriteAllText(e.Args[1]+".test.txt","FAIL: "+ex);Shutdown(1);}return;
        }
        if(Environment.GetCommandLineArgs().Contains("--inspect")){Store.Settings.Pinned=true;Store.Settings.HideFullscreen=false;}
        showEvent=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\GlassDock.Show");mutex=new Mutex(true,"Local\\GlassDock.Personal",out bool created);
        if(!created) { showEvent.Set();Shutdown();return; }
        DispatcherUnhandledException+=(s,a)=> { Store.Log("Unhandled UI error",a.Exception);a.Handled=true;MessageBox.Show("GlassDock could not finish that action. Your saved settings are safe. Details are in the local diagnostic log.","GlassDock"); };
        Resources[typeof(Button)]=Theme.ButtonStyle();
        Resources[typeof(TextBox)]=Theme.TextBoxStyle();
        Resources[typeof(CheckBox)]=new Style(typeof(CheckBox)) { Setters={new Setter(Control.ForegroundProperty,Theme.Text),new Setter(Control.FontSizeProperty,14.0),new Setter(FrameworkElement.MarginProperty,new Thickness(0,8,0,8))} };
        var window=new MainWindow();window.Show();showRegistration=ThreadPool.RegisterWaitForSingleObject(showEvent,(_,_)=>Dispatcher.BeginInvoke(window.Expand),null,Timeout.Infinite,false);
    }
    protected override void OnExit(ExitEventArgs e) { showRegistration?.Unregister(null);showEvent?.Dispose();mutex?.Dispose();base.OnExit(e); }
}
public static class Theme
{
    public static SolidColorBrush Text=new(Color.FromRgb(235,244,247)),Muted=new(Color.FromRgb(157,178,191)),Accent=new(Color.FromRgb(114,229,210));
    public static SolidColorBrush Brush(string hex)=>(SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    public static Style ButtonStyle()
    {
        var style=new Style(typeof(Button));style.Setters.Add(new Setter(Control.ForegroundProperty,Text));style.Setters.Add(new Setter(Control.BackgroundProperty,Brush("#13FFFFFF")));
        style.Setters.Add(new Setter(Control.BorderBrushProperty,Brush("#25FFFFFF")));style.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(1)));style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(14,10,14,10)));
        style.Setters.Add(new Setter(Control.FontSizeProperty,13.0));style.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(0,0,8,8)));style.Setters.Add(new Setter(Control.CursorProperty,System.Windows.Input.Cursors.Hand));
        var border=new FrameworkElementFactory(typeof(Border));border.SetValue(Border.CornerRadiusProperty,new CornerRadius(12));border.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background") { RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent });border.SetBinding(Border.BorderBrushProperty,new System.Windows.Data.Binding("BorderBrush") { RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent });border.SetValue(Border.BorderThicknessProperty,new Thickness(1));
        var content=new FrameworkElementFactory(typeof(ContentPresenter));content.SetValue(FrameworkElement.MarginProperty,new Thickness(14,9,14,9));content.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);border.AppendChild(content);
        style.Setters.Add(new Setter(Control.TemplateProperty,new ControlTemplate(typeof(Button)){VisualTree=border}));
        var hover=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};hover.Setters.Add(new Setter(Control.BackgroundProperty,Brush("#35A7EAE2")));hover.Setters.Add(new Setter(Control.BorderBrushProperty,Brush("#6A8CE8DD")));style.Triggers.Add(hover);
        var pressed=new Trigger{Property=System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty,Value=true};pressed.Setters.Add(new Setter(UIElement.OpacityProperty,0.65));style.Triggers.Add(pressed);return style;
    }
    public static Style TextBoxStyle()=>new(typeof(TextBox)) { Setters={ new Setter(Control.BackgroundProperty,Brush("#800D1922")),new Setter(Control.ForegroundProperty,Text),new Setter(Control.BorderBrushProperty,Brush("#32FFFFFF")),new Setter(Control.PaddingProperty,new Thickness(12)),new Setter(Control.FontSizeProperty,14.0),new Setter(FrameworkElement.MarginProperty,new Thickness(0,6,0,12)),new Setter(TextBox.CaretBrushProperty,Accent)} };
    public static TextBlock TextBlock(string text,double size=14,Brush? color=null)=>new() { Text=text,FontSize=size,Foreground=color??Text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8),LineHeight=size*1.45 };
    public static Button Button(string label,Action action) { var b=new Button{Content=label};b.Click+=(_,_)=>action();return b; }
    public static Border Card(UIElement child)=>new() { Child=child,Padding=new Thickness(20),CornerRadius=new CornerRadius(20),Background=Brush("#3513222C"),BorderBrush=Brush("#25FFFFFF"),BorderThickness=new Thickness(1),Margin=new Thickness(0,0,0,12) };
}

