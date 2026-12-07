using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Wpf;

namespace GlassDock;
public sealed class MainWindow : Window
{
    readonly Grid shell=new();readonly StackPanel expanded=new();readonly StackPanel body=new();
    readonly TextBlock mini=Theme.TextBlock("GlassDock",13),status=Theme.TextBlock("LOCAL BY DESIGN",10,Theme.Muted);
    readonly TextBlock head=Theme.TextBlock("Your day, within reach.",25);
    readonly TextBlock sub=Theme.TextBlock("A quieter place for everything you do.",13,Theme.Muted);
    readonly WrapPanel navigation=new();readonly ScrollViewer scroller=new();
    readonly DispatcherTimer tick=new(){Interval=TimeSpan.FromSeconds(1)},hover=new(){Interval=TimeSpan.FromMilliseconds(220)},leave=new(){Interval=TimeSpan.FromMilliseconds(700)};
    readonly MediaService media=new();readonly ClipboardService clips=new();readonly DeckServer deck;
    readonly System.Windows.Forms.NotifyIcon tray=new();
    readonly List<Window> widgets=new();readonly HashSet<string> fired=new();
    WebView2? web;
    readonly Recorder recorder=new();readonly Hardware hardware=new();
    IntPtr hwnd;bool opened=true,closing,glass,mediaSeek,userHidden;int beats;
    readonly List<string> conflicts=new();
    string page="Overview";DateTimeOffset? timerEnd;TimeSpan timerRemaining=TimeSpan.FromMinutes(25);
    TextBlock? cpuLabel,ramLabel,timeLabel,timerLabel,trackLabel,artistLabel,lyricsLabel;Image? art;Slider? seek;
    string note="";
    public MainWindow()
    {
        deck=new(media);Title="GlassDock";Width=Store.Settings.PanelWidth;Height=590;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;Topmost=true;Background=Brushes.Transparent;FontFamily=new FontFamily("Segoe UI Variable Text");Foreground=Theme.Text;
        UseLayoutRounding=true;SnapsToDevicePixels=true;Content=shell;
        var backdrop=new Border{CornerRadius=new CornerRadius(24),BorderThickness=new Thickness(1),BorderBrush=new LinearGradientBrush(Color.FromArgb(150,220,255,250),Color.FromArgb(20,220,255,250),45),Background=new LinearGradientBrush(Color.FromArgb(115,41,66,79),Color.FromArgb(170,13,23,34),65)};
        shell.Children.Add(backdrop);
        var glint=new Border{Height=1,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(26,1,26,0),Background=new LinearGradientBrush(Colors.Transparent,Color.FromArgb(220,220,255,249),0),IsHitTestVisible=false};shell.Children.Add(glint);
        expanded.Margin=new Thickness(26,18,26,16);shell.Children.Add(expanded);
        var header=new DockPanel{Margin=new Thickness(0,0,0,14)};
        var close=Theme.Button("×",()=>Collapse());close.ToolTip="Collapse · Ctrl+Alt+N";DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
        var pin=Theme.Button("◇",()=>{Store.Settings.Pinned=!Store.Settings.Pinned;Store.Save();Toast(Store.Settings.Pinned?"Island pinned open":"Hover to open · move away to close");});pin.ToolTip="Keep island open";DockPanel.SetDock(pin,Dock.Right);header.Children.Add(pin);
        var logo=new StackPanel{Orientation=Orientation.Horizontal};logo.Children.Add(Theme.TextBlock("◉",27,Theme.Accent));logo.Children.Add(new TextBlock{Text="GlassDock",FontSize=18,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,0,0)});header.Children.Add(logo);expanded.Children.Add(header);
        expanded.Children.Add(head);expanded.Children.Add(sub);navigation.Margin=new Thickness(0,6,0,8);expanded.Children.Add(navigation);
        foreach(string name in new[]{"Overview","Music","Clipboard","Shelf","Widgets","Tools","Settings"}) { var b=Theme.Button(name,()=>Navigate(name));b.Padding=new Thickness(8);b.FontSize=12;navigation.Children.Add(b); }
        scroller.Content=body;scroller.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;scroller.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;scroller.Height=330;expanded.Children.Add(scroller);
        status.Margin=new Thickness(0,8,0,0);expanded.Children.Add(status);
        mini.HorizontalAlignment=HorizontalAlignment.Center;mini.VerticalAlignment=VerticalAlignment.Center;mini.Margin=new Thickness(10,0,10,0);mini.Visibility=Visibility.Collapsed;shell.Children.Add(mini);
        MouseEnter+=(_,_)=> {leave.Stop();if(!opened)hover.Start();};MouseLeave+=(_,_)=>{hover.Stop();if(opened&&!Store.Settings.Pinned)leave.Start();};
        hover.Tick+=(_,_)=>{hover.Stop();Expand();};leave.Tick+=(_,_)=>{leave.Stop();if(!IsMouseOver&&!Store.Settings.Pinned&&!IsKeyboardFocusWithin)Collapse();};
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){Collapse();e.Handled=true;}};
        AllowDrop=true;Drop+=(_,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop)){AddShelf((string[])e.Data.GetData(DataFormats.FileDrop));Expand();Navigate("Shelf");}};
        SourceInitialized+=(_,_)=>InitializeNative();Loaded+=(_,_)=>{Position();ApplyAppearance();Navigate("Overview");ShowInTaskbar=true;tick.Start();};
        tick.Tick+=async(_,_)=>await Tick();clips.Changed+=()=>{if(page=="Clipboard"&&opened)RenderClipboard();};
        media.Changed+=UpdateMedia;
        Closing+=async(_,e)=>{if(recorder.Running){e.Cancel=true;await recorder.Stop();Close();return;}closing=true;tick.Stop();hover.Stop();leave.Stop();hardware.Dispose();tray.Visible=false;tray.Dispose();for(int i=1;i<=6;i++)Native.UnregisterHotKey(hwnd,i);Native.RemoveClipboardFormatListener(hwnd);web?.Dispose();foreach(var w in widgets.ToArray())w.Close();await deck.DisposeAsync();Store.Save();};
        tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??System.Drawing.SystemIcons.Application;tray.Text="GlassDock";tray.Visible=true;
        var menu=new System.Windows.Forms.ContextMenuStrip();menu.Items.Add("Open GlassDock",null,(_,_)=>Dispatcher.Invoke(Expand));menu.Items.Add("Settings",null,(_,_)=>Dispatcher.Invoke(()=>{Expand();Navigate("Settings");}));menu.Items.Add("Quit",null,(_,_)=>Dispatcher.Invoke(()=>Application.Current.Shutdown()));tray.ContextMenuStrip=menu;tray.DoubleClick+=(_,_)=>Dispatcher.Invoke(Expand);
    }
    void InitializeNative()
    {
        hwnd=new WindowInteropHelper(this).Handle;glass=Native.Glass(this,Store.Settings.Theme=="Liquid glass");
        HwndSource.FromHwnd(hwnd).AddHook(Hook);Native.AddClipboardFormatListener(hwnd);
        RegisterShortcuts();
    }
    void RegisterShortcuts(){conflicts.Clear();for(int i=0;i<6;i++){Native.UnregisterHotKey(hwnd,i+1);string key=Store.Settings.Hotkeys.ElementAtOrDefault(i)??"";if(key.Length!=1||!char.IsAsciiLetterOrDigit(key[0])){conflicts.Add("Invalid key "+(i+1));continue;}if(!Native.RegisterHotKey(hwnd,i+1,(uint)(0x4000|Store.Settings.HotkeyModifiers),(uint)char.ToUpperInvariant(key[0])))conflicts.Add(key);}}
    void ApplyAppearance(){bool enabled=Store.Settings.Theme=="Liquid glass"&&!SystemParameters.HighContrast;glass=Native.Glass(this,enabled);var panel=(Border)shell.Children[0];panel.Opacity=enabled?Store.Settings.TintOpacity:1;panel.Background=SystemParameters.HighContrast?Brushes.Black:Store.Settings.Theme=="Graphite"?Theme.Brush("#25282D"):Store.Settings.Theme=="Midnight"?Theme.Brush("#08111E"):new LinearGradientBrush(Color.FromArgb(115,41,66,79),Color.FromArgb(170,13,23,34),65);panel.CornerRadius=Store.Settings.NotchShape?new CornerRadius(0,0,24,24):new CornerRadius(24);Position();}
    IntPtr Hook(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled)
    {
        if(msg==0x031D)Dispatcher.BeginInvoke(clips.Read);
        if(msg==0x0312){handled=true;switch(w.ToInt32()){case 1:if(opened&&IsVisible)Collapse();else Expand();break;case 2:_=media.Toggle();break;case 3:ToggleMic();break;case 4:Collapse();userHidden=true;Hide();break;case 5:_=Screenshot();break;case 6:PickColour();break;}}
        return IntPtr.Zero;
    }
    void Position()
    {
        var screens=System.Windows.Forms.Screen.AllScreens;var screen=screens[Math.Clamp(Store.Settings.Monitor,0,screens.Length-1)];
        var dpi=VisualTreeHelper.GetDpi(this);Left=screen.WorkingArea.Left/dpi.DpiScaleX+(screen.WorkingArea.Width/dpi.DpiScaleX-Width)/2;Top=screen.WorkingArea.Top/dpi.DpiScaleY+(Store.Settings.NotchShape?0:12);
    }
    void Animate(double width,double height)
    {
        bool reduce=Store.Settings.ReducedMotion||!SystemParameters.ClientAreaAnimation;
        double center=Left+ActualWidth/2;
        if(reduce){BeginAnimation(WidthProperty,null);BeginAnimation(HeightProperty,null);BeginAnimation(LeftProperty,null);Width=width;Height=height;Left=center-width/2;return;}
        var ease=new CubicEase{EasingMode=EasingMode.EaseOut};var d=TimeSpan.FromMilliseconds(Math.Clamp(Store.Settings.AnimationMs,80,800));
        BeginAnimation(WidthProperty,new DoubleAnimation(width,d){EasingFunction=ease});BeginAnimation(HeightProperty,new DoubleAnimation(height,d){EasingFunction=ease});BeginAnimation(LeftProperty,new DoubleAnimation(center-width/2,d){EasingFunction=ease});
    }
    public void Expand(){userHidden=false;Show();opened=true;mini.Visibility=Visibility.Collapsed;expanded.Visibility=Visibility.Visible;Animate(Store.Settings.PanelWidth,590);}
    void Collapse(){opened=false;Keyboard.ClearFocus();expanded.Visibility=Visibility.Collapsed;mini.Visibility=Visibility.Visible;Animate(260,52);}
    void Navigate(string name)
    {
        web?.Dispose();web=null;page=name;cpuLabel=ramLabel=timeLabel=timerLabel=trackLabel=artistLabel=lyricsLabel=null;art=null;seek=null;body.Children.Clear();
        head.Text=name switch{"Overview"=>"Your day, within reach.","Music"=>"Make room for the music.","Clipboard"=>"Pick up where you copied.","Shelf"=>"A little space between apps.","Widgets"=>"Small things. Clearer days.","Tools"=>"One place. More possibilities.",_=>"Make it yours."};
        sub.Text=name switch{"Overview"=>DateTime.Now.ToString("dddd, d MMMM")+"  ·  Your personal desktop companion","Music"=>"Windows media sessions · artwork, controls and optional lyrics","Clipboard"=>"Private history, encrypted for your Windows account","Shelf"=>"Drop files anywhere on the island. Originals stay in place.","Widgets"=>"Focus, reminders, world clocks and everyday essentials","Tools"=>"Phone remote, web drawer, streaming and connected tools",_=>"Appearance, privacy and the way GlassDock works for you"};
        foreach(Button b in navigation.Children)b.Background=Theme.Brush(b.Content.ToString()==name?"#3D64D7C5":"#13FFFFFF");
        switch(name){case "Overview":RenderHome();break;case "Music":RenderMusic();break;case "Clipboard":RenderClipboard();break;case "Shelf":RenderShelf();break;case "Widgets":RenderWidgets();break;case "Tools":RenderTools();break;default:RenderSettings();break;}
        scroller.ScrollToTop();if(!Store.Settings.ReducedMotion)body.BeginAnimation(OpacityProperty,new DoubleAnimation(.25,1,TimeSpan.FromMilliseconds(180)));
    }
    static StackPanel Stack(params UIElement[] children){var s=new StackPanel();foreach(var c in children)s.Children.Add(c);return s;}
    static WrapPanel Row(params UIElement[] children){var s=new WrapPanel();foreach(var c in children)s.Children.Add(c);return s;}
    void AddCard(string title,string detail,params UIElement[] actions){var s=Stack(Theme.TextBlock(title,17),Theme.TextBlock(detail,13,Theme.Muted));foreach(var a in actions)s.Children.Add(a);body.Children.Add(Theme.Card(s));}
    void Toast(string text){note=text;status.Text=text;}
    void RenderHome()
    {
        var tiles=new Grid();tiles.ColumnDefinitions.Add(new());tiles.ColumnDefinitions.Add(new());
        cpuLabel=Theme.TextBlock($"{Native.Cpu:0}%",32);ramLabel=Theme.TextBlock($"{Native.Ram:0}%",32);
        var a=Theme.Card(Stack(Theme.TextBlock("PROCESSOR",10,Theme.Accent),cpuLabel,Theme.TextBlock("Live system utilization",12,Theme.Muted)));a.Margin=new Thickness(0,0,6,12);
        var b=Theme.Card(Stack(Theme.TextBlock("MEMORY",10,Theme.Accent),ramLabel,Theme.TextBlock("Physical RAM in use",12,Theme.Muted)));b.Margin=new Thickness(6,0,0,12);Grid.SetColumn(b,1);tiles.Children.Add(a);tiles.Children.Add(b);body.Children.Add(tiles);
        AddCard("A moment of focus","Close the noise. Start a 25-minute session.",Row(Theme.Button("Start focus →",()=>{timerEnd=DateTimeOffset.Now.AddMinutes(25);Navigate("Widgets");}),Theme.Button("Open music",()=>Navigate("Music"))));
        body.Children.Add(Row(Theme.Button("Mute / unmute mic",ToggleMic),Theme.Button("Screenshot",()=>_=Screenshot()),Theme.Button("Quick controls",RenderControls)));
        var due=Store.Settings.Reminders.Where(r=>!r.Done).OrderBy(r=>r.Due).FirstOrDefault();if(due!=null)AddCard("Up next",$"{due.Text} · {due.Due.LocalDateTime:g}");
    }
    void RenderMusic()
    {
        art=new Image{Width=112,Height=112,Stretch=Stretch.UniformToFill,Margin=new Thickness(0,0,20,0)};
        trackLabel=Theme.TextBlock(media.Title,23);artistLabel=Theme.TextBlock(media.Artist,14,Theme.Muted);
        var display=new DockPanel();DockPanel.SetDock(art,Dock.Left);display.Children.Add(art);display.Children.Add(Stack(Theme.TextBlock("NOW PLAYING",10,Theme.Accent),trackLabel,artistLabel));body.Children.Add(Theme.Card(display));
        seek=new Slider{Minimum=0,Maximum=Math.Max(1,media.Duration),Value=media.Position,Margin=new Thickness(4,8,4,12)};seek.PreviewMouseLeftButtonDown+=(_,_)=>mediaSeek=true;seek.PreviewMouseLeftButtonUp+=async(_,_)=>{await media.Seek(seek.Value);mediaSeek=false;};body.Children.Add(seek);
        body.Children.Add(Row(Theme.Button("⏮  Previous",()=>_=media.Previous()),Theme.Button("▶  Play / pause",()=>_=media.Toggle()),Theme.Button("Next  ⏭",()=>_=media.Next())));
        lyricsLabel=Theme.TextBlock(Store.Settings.LyricsEnabled?media.Lyrics:"Enable lyrics in Settings to fetch song words from LRCLIB.",14,Theme.Muted);body.Children.Add(lyricsLabel);UpdateMedia();
    }
    void UpdateMedia()
    {
        if(closing)return;if(trackLabel!=null)trackLabel.Text=media.Title;if(artistLabel!=null)artistLabel.Text=media.Artist;if(art!=null)art.Source=media.Artwork;
        if(seek!=null&&!mediaSeek){seek.Maximum=Math.Max(1,media.Duration);seek.Value=Math.Min(seek.Maximum,media.Position);}
        if(lyricsLabel!=null&&Store.Settings.LyricsEnabled)lyricsLabel.Text=media.SyncedLyrics.Count>0?"♫  "+media.CurrentLyric:media.Lyrics;
    }
    void RenderClipboard()
    {
        body.Children.Clear();if(!Store.Settings.ClipboardEnabled){AddCard("Your clipboard is yours.","History is off. Turn it on in Settings to keep text, links, pictures and file references on this PC.",Theme.Button("Open privacy settings",()=>Navigate("Settings")));return;}
        var search=new TextBox{Tag="Search",ToolTip="Search clipboard history"};body.Children.Add(search);var items=new StackPanel();body.Children.Add(items);
        void Fill(){items.Children.Clear();foreach(var clip in clips.Items.Where(c=>c.Preview.Contains(search.Text,StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            var c=Stack(Theme.TextBlock(clip.Kind.ToUpperInvariant()+" · "+clip.At.ToString("t"),10,Theme.Accent),Theme.TextBlock(clip.Preview.Length>220?clip.Preview[..220]+"…":clip.Preview));
            if(clip.Image!=null)c.Children.Add(new Image{Source=ClipboardService.Image(clip.Image),Height=100,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left});
            c.Children.Add(Row(Theme.Button("Copy",()=>{try{clips.Copy(clip);Toast("Copied to clipboard");}catch{Toast("Clipboard is busy. Try again.");}}),Theme.Button(clip.Pinned?"Unpin":"Pin",()=>{clip.Pinned=!clip.Pinned;clips.Save();Fill();}),Theme.Button("Remove",()=>{clips.Items.Remove(clip);clips.Save();Fill();})));items.Children.Add(Theme.Card(c));
        }if(items.Children.Count==0)items.Children.Add(Theme.TextBlock("Copy something in another app to see it here.",14,Theme.Muted));}
        search.TextChanged+=(_,_)=>Fill();Fill();body.Children.Add(Theme.Button("Clear history",()=>{clips.Clear();RenderClipboard();}));
    }
    void AddShelf(IEnumerable<string> paths){foreach(string path in paths.Where(File.Exists))if(!Store.Settings.Shelf.Contains(path))Store.Settings.Shelf.Add(path);Store.Save();}
    void RenderShelf()
    {
        body.Children.Add(Row(Theme.Button("＋ Add files",()=>{var d=new OpenFileDialog{Multiselect=true};if(d.ShowDialog()==true){AddShelf(d.FileNames);Navigate("Shelf");}}),Theme.Button("Send to phone",RenderDeck)));
        foreach(string path in Store.Settings.Shelf.ToArray())
        {
            var line=Stack(Theme.TextBlock(Path.GetFileName(path),16),Theme.TextBlock(File.Exists(path)?$"{new FileInfo(path).Length/1024.0:0.#} KB · Drag this card into another app":"Original file no longer exists",12,Theme.Muted));
            line.Children.Add(Row(Theme.Button("Show in folder",()=>{if(File.Exists(path))Process.Start("explorer.exe","/select,\""+path+"\"");}),Theme.Button("Remove from shelf",()=>{Store.Settings.Shelf.Remove(path);Store.Save();Navigate("Shelf");})));
            var card=Theme.Card(line);Point start=default;card.PreviewMouseLeftButtonDown+=(_,e)=>start=e.GetPosition(card);card.MouseMove+=(_,e)=>{if(e.LeftButton==MouseButtonState.Pressed&&(e.GetPosition(card)-start).Length>8&&File.Exists(path))DragDrop.DoDragDrop(card,new DataObject(DataFormats.FileDrop,new[]{path}),DragDropEffects.Copy);};body.Children.Add(card);
        }
        if(Store.Settings.Shelf.Count==0)AddCard("Drop it here. Find it later.","The shelf holds references to your files. Removing a shelf item never deletes the original file.");
    }
    void RenderWidgets()
    {
        timerLabel=Theme.TextBlock("25:00",38,Theme.Accent);body.Children.Add(Theme.Card(Stack(Theme.TextBlock("FOCUS TIMER",10,Theme.Muted),timerLabel,Row(Theme.Button("Start / pause",()=>{if(timerEnd==null)timerEnd=DateTimeOffset.Now+timerRemaining;else{timerRemaining=timerEnd.Value-DateTimeOffset.Now;timerEnd=null;}}),Theme.Button("Reset 25 min",()=>{timerEnd=null;timerRemaining=TimeSpan.FromMinutes(25);}),Theme.Button("5 min break",()=>{timerRemaining=TimeSpan.FromMinutes(5);timerEnd=DateTimeOffset.Now+timerRemaining;})))));
        body.Children.Add(Row(Theme.Button("＋ Reminder",RenderReminders),Theme.Button("To-do list",RenderTodos),Theme.Button("Weather",RenderWeather),Theme.Button("Calendar",RenderCalendar),Theme.Button("World clocks",RenderClocks),Theme.Button("Pin desktop clock",()=>PinWidget("Clock")),Theme.Button("Pin PC stats",()=>PinWidget("PC stats")),Theme.Button("Photo widget",PinPhoto)));
        foreach(var r in Store.Settings.Reminders.Where(r=>!r.Done).OrderBy(r=>r.Due).Take(5))AddCard(r.Text,r.Due.LocalDateTime.ToString("f"),Row(Theme.Button("Done",()=>{r.Done=true;Store.Save();Navigate("Widgets");}),Theme.Button("Snooze 10 min",()=>{r.Due=DateTimeOffset.Now.AddMinutes(10);fired.Remove(r.Id);Store.Save();Navigate("Widgets");})));
    }
    void RenderReminders()
    {
        body.Children.Clear();var text=new TextBox{ToolTip="Reminder text"};var minutes=new TextBox{Text="30",ToolTip="Minutes from now"};var repeat=new CheckBox{Content="Repeat daily"};
        AddCard("A nudge for later","GlassDock must be running for reminders to appear.",Theme.TextBlock("Remind me to"),text,Theme.TextBlock("In how many minutes?"),minutes,repeat,Theme.Button("Save reminder",()=>{if(!double.TryParse(minutes.Text,out double m)||m<1||m>525600||string.IsNullOrWhiteSpace(text.Text)){Toast("Enter a reminder and 1–525600 minutes.");return;}Store.Settings.Reminders.Add(new(){Text=text.Text.Trim(),Due=DateTimeOffset.Now.AddMinutes(m),RepeatMinutes=repeat.IsChecked==true?1440:0});Store.Save();Navigate("Widgets");}));
    }
    void RenderTodos()
    {
        body.Children.Clear();var input=new TextBox{ToolTip="New task"};body.Children.Add(input);body.Children.Add(Theme.Button("Add task",()=>{if(!string.IsNullOrWhiteSpace(input.Text)){Store.Settings.Todos.Add(new(){Text=input.Text.Trim()});Store.Save();RenderTodos();}}));
        foreach(var todo in Store.Settings.Todos.ToArray()){var cb=new CheckBox{Content=todo.Text,IsChecked=todo.Done};cb.Click+=(_,_)=>{todo.Done=cb.IsChecked==true;Store.Save();};body.Children.Add(Row(cb,Theme.Button("Remove",()=>{Store.Settings.Todos.Remove(todo);Store.Save();RenderTodos();})));}
    }
    void RenderWeather()
    {
        body.Children.Clear();var city=new TextBox{Text=Store.Settings.City};var result=Theme.TextBlock("Enter a city to get its current weather.",20);
        AddCard("A little outside perspective","City lookup and weather are provided by Open-Meteo. The city you enter is sent to that service.",city,Theme.Button("Get weather",async()=>{Store.Settings.City=city.Text.Trim();Store.Save();result.Text="Checking the sky…";try{result.Text=await Online.Weather(city.Text);}catch{result.Text="Weather unavailable. Check your connection.";}}),result);
    }
    void RenderCalendar()
    {
        body.Children.Clear();var url=new TextBox{Text=Store.Settings.CalendarUrl};var events=Theme.TextBlock("Add a read-only HTTPS .ics calendar feed.");
        AddCard("Calendar feed","Basic event list. Recurrence expansion and timezone conversion are not supported in this preview. Keep private feed links private.",url,Theme.Button("Load events",async()=>{Store.Settings.CalendarUrl=url.Text.Trim();Store.Save();try{events.Text=await Online.Calendar(url.Text);}catch{events.Text="Could not load this calendar.";}}),events);
    }
    void RenderClocks()
    {
        body.Children.Clear();foreach(string id in Store.Settings.TimeZones)try{var zone=TimeZoneInfo.FindSystemTimeZoneById(id);AddCard(zone.DisplayName,TimeZoneInfo.ConvertTime(DateTimeOffset.Now,zone).ToString("ddd, d MMM · HH:mm"));}catch{}
        var zones=new ComboBox{ItemsSource=TimeZoneInfo.GetSystemTimeZones(),DisplayMemberPath="DisplayName",Margin=new Thickness(0,8,0,12)};body.Children.Add(zones);body.Children.Add(Theme.Button("Add timezone",()=>{if(zones.SelectedItem is TimeZoneInfo z){Store.Settings.TimeZones.Add(z.Id);Store.Save();RenderClocks();}}));
    }
    void PinWidget(string kind)
    {
        var label=Theme.TextBlock("",kind=="Clock"?38:22);label.Margin=new Thickness(22);
        var w=new Window{Title="GlassDock · "+kind,Width=kind=="Clock"?280:330,Height=130,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.CanResizeWithGrip,ShowInTaskbar=false,Background=Theme.Brush("#182731"),Foreground=Theme.Text,Content=label};
        w.SourceInitialized+=(_,_)=>Native.Glass(w,true);w.MouseLeftButtonDown+=(_,e)=>{if(e.ClickCount==1)w.DragMove();};var menu=new ContextMenu();var remove=new MenuItem{Header="Close widget"};remove.Click+=(_,_)=>w.Close();menu.Items.Add(remove);w.ContextMenu=menu;
        var t=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};void Update()=>label.Text=kind=="Clock"?DateTime.Now.ToString("HH:mm\nddd, d MMM"):$"CPU {Native.Cpu:0}%   RAM {Native.Ram:0}%";t.Tick+=(_,_)=>Update();w.Closed+=(_,_)=>{t.Stop();widgets.Remove(w);};widgets.Add(w);Update();w.Show();t.Start();
    }
    void PinPhoto()
    {
        var d=new OpenFileDialog{Filter="Pictures|*.png;*.jpg;*.jpeg;*.bmp"};if(d.ShowDialog()!=true)return;
        try{var image=new Image{Source=new BitmapImage(new Uri(d.FileName)),Stretch=Stretch.UniformToFill};var w=new Window{Title="GlassDock · Photo",Width=300,Height=240,Content=image};widgets.Add(w);w.Closed+=(_,_)=>widgets.Remove(w);w.Show();}catch{Toast("Could not open that image.");}
    }
    void RenderTools()
    {
        AddCard("Your phone, an extension of your desktop","A paired local remote for the pointer, music, slides and shelf downloads.",Theme.Button("Open PC Deck →",RenderDeck));
        body.Children.Add(Row(Theme.Button("Web drawer",RenderWeb),Theme.Button("Stream chat",RenderStream),Theme.Button("OBS recording",RenderObs),Theme.Button("Agent status",RenderAgents),Theme.Button("Quick controls",RenderControls),Theme.Button("App launcher",RenderLauncher),Theme.Button("Game monitor",RenderGaming),Theme.Button("Feature status",RenderStatus)));
        body.Children.Add(Row(Theme.Button("Screenshot",()=>_=Screenshot()),Theme.Button("Pick colour",PickColour),Theme.Button("Camera mirror",RenderCamera),Theme.Button("Screen recording",RenderRecording)));
    }
    void RenderControls()
    {
        body.Children.Clear();double volume=50;try{volume=Audio.Volume;}catch{}
        var v=new Slider{Minimum=0,Maximum=100,Value=volume,Margin=new Thickness(0,8,0,16)};v.ValueChanged+=(_,_)=>{try{Audio.SetVolume(v.Value);}catch{Toast("No default audio output is available.");}};
        AddCard("Sound & microphone","Controls the Windows default playback device and communications microphone.",Theme.TextBlock("Volume"),v,Theme.Button("Mute / unmute microphone",ToggleMic));
        var bright=new Slider{Minimum=10,Maximum=100,Value=70};bright.PreviewMouseLeftButtonUp+=(_,_)=>{try{Native.Brightness((byte)bright.Value);}catch{Toast("This display does not expose brightness control.");}};AddCard("Display brightness","Built-in displays with WMI brightness support.",bright);
        body.Children.Add(Row(Theme.Button("Wi-Fi",()=>Native.Open("ms-settings:network-wifi")),Theme.Button("Bluetooth",()=>Native.Open("ms-settings:bluetooth")),Theme.Button("Night light",()=>Native.Open("ms-settings:nightlight")),Theme.Button("Focus",()=>Native.Open("ms-settings:quiethours")),Theme.Button("Power mode",()=>Native.Open("ms-settings:powersleep"))));
    }
    void ToggleMic(){try{Toast(Audio.ToggleMic()?"Microphone muted":"Microphone unmuted");}catch{Toast("No default communications microphone is available.");}}
    void RenderDeck()
    {
        body.Children.Clear();AddCard("PC Deck · private network only","An encrypted local connection. No relay service or account. This preview uses a self-signed local certificate; your phone must trust it before the browser can connect. Never disable browser security to use it.");
        if(!deck.Running)body.Children.Add(Theme.Button("Enable PC Deck",async()=>{try{await deck.Start();RenderDeck();}catch(Exception e){Toast(e.Message);Store.Log("Deck start failed",e);}}));
        else
        {
            using var generator=new QRCoder.QRCodeGenerator();using var data=generator.CreateQrCode(deck.Address,QRCoder.QRCodeGenerator.ECCLevel.Q);using var qr=new QRCoder.PngByteQRCode(data);body.Children.Add(new Image{Source=ClipboardService.Image(qr.GetGraphic(8)),Height=180,Margin=new Thickness(0,8,0,8)});
            body.Children.Add(Theme.TextBlock(deck.Address,12));body.Children.Add(Theme.TextBlock("Pairing code expires after 2 minutes. Certificate SHA-256:\n"+deck.Fingerprint,11,Theme.Muted));
            body.Children.Add(Row(Theme.Button("Open certificate folder",()=>Native.Open(Store.Root)),Theme.Button("Disable and revoke phones",async()=>{await deck.DisposeAsync();RenderDeck();})));
        }
    }
    void RenderWeb()
    {
        body.Children.Clear();var url=new TextBox{Text="https://",ToolTip="HTTPS website address"};body.Children.Add(url);body.Children.Add(Row(Theme.Button("Open drawer",()=>OpenWeb(url.Text)),Theme.Button("Pin site",()=>{if(ValidWeb(url.Text)){Store.Settings.Sites.Add(url.Text);Store.Save();RenderWeb();}})));
        foreach(string site in Store.Settings.Sites.ToArray())body.Children.Add(Row(Theme.Button(site,()=>OpenWeb(site)),Theme.Button("Unpin",()=>{Store.Settings.Sites.Remove(site);Store.Save();RenderWeb();})));
    }
    static bool ValidWeb(string url)=>Uri.TryCreate(url,UriKind.Absolute,out var u)&&u.Scheme=="https";
    async void OpenWeb(string url)
    {
        if(!ValidWeb(url)){Toast("Enter a valid HTTPS address.");return;}web?.Dispose();body.Children.Clear();body.Children.Add(Theme.Button("← Back to sites",()=>Navigate("Tools")));
        web=new WebView2{Height=460};body.Children.Add(web);
        try{var environment=await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null,Path.Combine(Store.Root,"WebView"));await web.EnsureCoreWebView2Async(environment);web.CoreWebView2.PermissionRequested+=(_,e)=>e.State=Microsoft.Web.WebView2.Core.CoreWebView2PermissionState.Deny;web.CoreWebView2.NewWindowRequested+=(_,e)=>{e.Handled=true;if(ValidWeb(e.Uri))Native.Open(e.Uri);};web.Source=new Uri(url);}catch(Exception e){Store.Log("Web drawer unavailable",e);Toast("Install Microsoft Edge WebView2 Runtime to use the drawer.");}
    }
    void RenderStream()
    {
        body.Children.Clear();var channel=new TextBox{Text=Store.Settings.TwitchChannel};AddCard("Stream chat","Open a Twitch pop-out chat, or paste a YouTube live-chat HTTPS link in the web drawer. Website privacy policies apply.",channel,Theme.Button("Open Twitch chat",()=>{string name=channel.Text.Trim();if(name.Length==0||name.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_')){Toast("Enter a Twitch channel name.");return;}Store.Settings.TwitchChannel=name;Store.Save();OpenWeb("https://www.twitch.tv/popout/"+name+"/chat?popout=");}));
    }
    void RenderLauncher()
    {
        body.Children.Clear();body.Children.Add(Theme.Button("＋ Add application",()=>{var d=new OpenFileDialog{Filter="Applications|*.exe;*.lnk"};if(d.ShowDialog()==true){Store.Settings.Launchers.Add(d.FileName);Store.Save();RenderLauncher();}}));
        foreach(string app in Store.Settings.Launchers.ToArray())body.Children.Add(Row(Theme.Button(Path.GetFileNameWithoutExtension(app),()=>Native.Open(app)),Theme.Button("Remove",()=>{Store.Settings.Launchers.Remove(app);Store.Save();RenderLauncher();})));
        body.Children.Add(Theme.Button("Show desktop dock",ShowDock));
    }
    void ShowDock()
    {
        var row=new WrapPanel{Margin=new Thickness(12)};row.Children.Add(Theme.Button("Apps",()=>Native.Open("shell:AppsFolder")));foreach(string p in Store.Settings.Launchers)row.Children.Add(Theme.Button(Path.GetFileNameWithoutExtension(p),()=>Native.Open(p)));
        row.Children.Add(Theme.Button("Sound",()=>Native.Open("ms-settings:sound")));
        var w=new Window{Title="GlassDock · Desktop dock",SizeToContent=SizeToContent.WidthAndHeight,WindowStyle=WindowStyle.ToolWindow,ResizeMode=ResizeMode.NoResize,Topmost=true,ShowInTaskbar=false,Background=Theme.Brush("#172833"),Content=row};w.Loaded+=(_,_)=>{w.Left=(SystemParameters.WorkArea.Width-w.ActualWidth)/2;w.Top=SystemParameters.WorkArea.Bottom-w.ActualHeight-8;};widgets.Add(w);w.Closed+=(_,_)=>widgets.Remove(w);w.Show();
    }
    void RenderGaming()
    {
        body.Children.Clear();AddCard("Game monitor",$"CPU {Native.Cpu:0}% · RAM {Native.Ram:0}% · GPU {(hardware.Gpu.HasValue?hardware.Gpu.Value.ToString("0")+"%":"unavailable")}\nDXGI present rate: {(hardware.Fps.HasValue?hardware.Fps.Value.ToString("0")+" / sec":"not enabled")}\nTemperature: no supported sensor provider.\n\nThe strip requires borderless fullscreen. The optional helper counts DXGI present events for the foreground process; it is not a displayed-frame latency measurement.",Theme.Button("Enable FPS helper (administrator)",()=>{try{Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"--fps-helper \""+Path.Combine(Store.Root,"fps.json")+"\" "+Environment.ProcessId){UseShellExecute=true,Verb="runas"});}catch{Toast("FPS helper was not started.");}}));
    }
    void RenderAgents()
    {
        body.Children.Clear();var folder=new TextBox{Text=Store.Settings.AgentFolder};AddCard("Local agent status","Reads *.json status files from a folder you choose. This is an explicit local adapter, not automatic access to Codex or Claude conversations. Expected fields: name, status, detail.",folder,Theme.Button("Read status folder",()=>{Store.Settings.AgentFolder=folder.Text;Store.Save();ReadAgents(folder.Text);}));
    }
    void ReadAgents(string folder)
    {
        try{foreach(string path in Directory.EnumerateFiles(folder,"*.json").Take(20)){if(new FileInfo(path).Length>64000)continue;using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));var r=doc.RootElement;AddCard(r.GetProperty("name").GetString()??"Agent",r.GetProperty("status").GetString()+"\n"+(r.TryGetProperty("detail",out var detail)?detail.GetString():""));}}catch{Toast("Could not read agent status files. Check folder and JSON format.");}
    }
    void RenderSettings()
    {
        var appearance=Stack(Theme.TextBlock("Appearance",18));var themes=new ComboBox{ItemsSource=new[]{"Liquid glass","Graphite","Midnight"},SelectedItem=Store.Settings.Theme,Margin=new Thickness(0,8,0,12)};
        themes.SelectionChanged+=(_,_)=>{Store.Settings.Theme=themes.SelectedItem?.ToString()??"Liquid glass";ApplyAppearance();Store.Save();};appearance.Children.Add(themes);
        appearance.Children.Add(Toggle("Reduce motion",Store.Settings.ReducedMotion,v=>Store.Settings.ReducedMotion=v));appearance.Children.Add(Toggle("Keep the island open",Store.Settings.Pinned,v=>Store.Settings.Pinned=v));
        appearance.Children.Add(Toggle("Attach to top edge as a notch",Store.Settings.NotchShape,v=>{Store.Settings.NotchShape=v;ApplyAppearance();}));
        var speed=new Slider{Minimum=80,Maximum=600,Value=Store.Settings.AnimationMs,Margin=new Thickness(0,8,0,14)};speed.ValueChanged+=(_,_)=>{Store.Settings.AnimationMs=(int)speed.Value;Store.Save();};appearance.Children.Add(Theme.TextBlock("Animation duration · fast to gentle",12,Theme.Muted));appearance.Children.Add(speed);
        var tint=new Slider{Minimum=.2,Maximum=1,Value=Store.Settings.TintOpacity,Margin=new Thickness(0,8,0,14)};tint.ValueChanged+=(_,_)=>{Store.Settings.TintOpacity=tint.Value;((Border)shell.Children[0]).Opacity=tint.Value;Store.Save();};appearance.Children.Add(Theme.TextBlock("Glass tint strength",12,Theme.Muted));appearance.Children.Add(tint);
        var monitor=new ComboBox{ItemsSource=System.Windows.Forms.Screen.AllScreens.Select((s,i)=>$"Display {i+1} · {s.Bounds.Width} × {s.Bounds.Height}").ToArray(),SelectedIndex=Math.Clamp(Store.Settings.Monitor,0,System.Windows.Forms.Screen.AllScreens.Length-1),Margin=new Thickness(0,8,0,12)};monitor.SelectionChanged+=(_,_)=>{Store.Settings.Monitor=monitor.SelectedIndex;Store.Save();Position();};appearance.Children.Add(monitor);body.Children.Add(Theme.Card(appearance));
        var privacy=Stack(Theme.TextBlock("Privacy & connections",18),Toggle("Keep clipboard history on this PC",Store.Settings.ClipboardEnabled,v=>{Store.Settings.ClipboardEnabled=v;if(!v)clips.Clear();}),Toggle("Fetch lyrics from LRCLIB (sends song title and artist)",Store.Settings.LyricsEnabled,v=>{Store.Settings.LyricsEnabled=v;media.ReloadLyrics();}),Theme.TextBlock("Clipboard data is protected with Windows account encryption. Web drawer sites keep their own browser data. PC Deck stays off until enabled.",12,Theme.Muted));body.Children.Add(Theme.Card(privacy));
        body.Children.Add(Theme.Card(Stack(Theme.TextBlock("Behaviour",18),Toggle("Hide over fullscreen apps",Store.Settings.HideFullscreen,v=>Store.Settings.HideFullscreen=v),Toggle("Show CPU / RAM strip in fullscreen",Store.Settings.GameStrip,v=>Store.Settings.GameStrip=v),Toggle("Start GlassDock when I sign in",Store.Settings.StartWithWindows,SetStartup))));
        var mods=new ComboBox{ItemsSource=new[]{"Ctrl + Alt + Shift","Ctrl + Alt","Ctrl + Shift"},SelectedIndex=Store.Settings.HotkeyModifiers==7?0:Store.Settings.HotkeyModifiers==3?1:2};var inputs=new List<TextBox>();var hotkeyPanel=Stack(mods);string[] labels={"Open / close","Play / pause","Microphone mute","Hide island","Screenshot","Colour picker"};for(int i=0;i<6;i++){hotkeyPanel.Children.Add(Theme.TextBlock(labels[i],12,Theme.Muted));var input=new TextBox{Text=Store.Settings.Hotkeys.ElementAtOrDefault(i)??"",MaxLength=1,Width=60,HorizontalAlignment=HorizontalAlignment.Left};inputs.Add(input);hotkeyPanel.Children.Add(input);}hotkeyPanel.Children.Add(Theme.Button("Apply shortcuts",()=>{var keys=inputs.Select(i=>i.Text.ToUpperInvariant()).ToArray();if(keys.Any(k=>k.Length!=1||!char.IsAsciiLetterOrDigit(k[0]))||keys.Distinct().Count()!=6){Toast("Choose six different letters or numbers.");return;}Store.Settings.Hotkeys=keys;Store.Settings.HotkeyModifiers=mods.SelectedIndex==0?7:mods.SelectedIndex==1?3:6;RegisterShortcuts();Store.Save();Toast(conflicts.Count==0?"Shortcuts registered":"Shortcuts in use by another app: "+string.Join(", ",conflicts));}));AddCard("Keyboard shortcuts","Defaults include Shift to avoid conflicts with other island apps.",hotkeyPanel);
        body.Children.Add(Row(Theme.Button("Feature status",RenderStatus),Theme.Button("Open local data",()=>Native.Open(Store.Root)),Theme.Button("Quit GlassDock",()=>Application.Current.Shutdown())));
    }
    CheckBox Toggle(string text,bool value,Action<bool> action){var c=new CheckBox{Content=text,IsChecked=value};c.Click+=(_,_)=>{action(c.IsChecked==true);Store.Save();};return c;}
    void SetStartup(bool value){try{using var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true);if(value)key?.SetValue("GlassDock","\""+Environment.ProcessPath+"\"");else key?.DeleteValue("GlassDock",false);Store.Settings.StartWithWindows=value;}catch{Toast("Could not change startup registration.");}}
    void RenderStatus()
    {
        body.Children.Clear();AddCard("GlassDock · engineering preview","Version 0.1.0 · "+System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture+"\nThis build is not a production-certified replacement for NotchPixel.");
        AddCard("Native desktop tools","Implemented: media controls, encrypted clipboard, file shelf, reminders, focus timer, clocks, weather, to-do, screenshot, colour picker, mic/volume, launchers, web drawer. Hardware and external service availability varies.");
        AddCard("Glass rendering",glass?"Windows accepted the acrylic composition effect. Gloss highlights and eased expansion are enabled. This is acrylic glass, not a validated refractive Liquid Glass renderer.":"Windows did not accept the glass effect. The tinted fallback is active.");
        AddCard("Not complete","Windows notification aggregation, hardware temperature sensors, full taskbar/tray replacement, automatic agent adapters, a refractive Liquid Glass renderer, and production testing are outstanding.");
        AddCard("Requires manual integration testing","Phone TLS pairing, OBS connection, audio recording devices, FPS helper, GPU counters, camera permissions, multi-monitor DPI, and graphics-driver behavior. The remote uses a temporary certificate and session-only pairing.");
    }
    async Task Tick()
    {
        if(closing)return;Native.Metrics();beats++;if(cpuLabel!=null)cpuLabel.Text=$"{Native.Cpu:0}%";if(ramLabel!=null)ramLabel.Text=$"{Native.Ram:0}%";
        mini.Text=media.Playing?"♫  "+(media.Title.Length>23?media.Title[..23]+"…":media.Title):"◉  GlassDock   ·   "+DateTime.Now.ToString("HH:mm");
        if(timerEnd.HasValue){timerRemaining=timerEnd.Value-DateTimeOffset.Now;if(timerRemaining<=TimeSpan.Zero){timerEnd=null;timerRemaining=TimeSpan.Zero;Notify("Focus complete","Take a breath. Your focus session is finished.");}}
        if(timerLabel!=null)timerLabel.Text=$"{Math.Max(0,(int)timerRemaining.TotalMinutes):00}:{Math.Max(0,timerRemaining.Seconds):00}";
        foreach(var r in Store.Settings.Reminders.Where(r=>!r.Done&&r.Due<=DateTimeOffset.Now).ToArray())if(fired.Add(r.Id)){Notify("Reminder",r.Text);if(r.RepeatMinutes>0){do{r.Due=r.Due.AddMinutes(r.RepeatMinutes);}while(r.Due<=DateTimeOffset.Now);fired.Remove(r.Id);}else r.Done=true;Store.Save();}
        if(!userHidden&&!opened&&Native.Fullscreen(hwnd)){if(Store.Settings.GameStrip){Show();mini.Text=$"CPU {Native.Cpu:0}% · RAM {Native.Ram:0}%"+(hardware.Fps.HasValue?$" · {hardware.Fps:0} FPS":"");}else if(Store.Settings.HideFullscreen)Hide();}else if(!userHidden&&!IsVisible&&!opened)Show();
        if(beats%3==0)_=Task.Run(hardware.Sample);
        if(recorder.Running)status.Text="● REC  "+recorder.Elapsed.ToString(@"mm\:ss")+" · Recording display";
        if(beats%2==0)await media.Update();if(beats%60==0&&Store.Settings.ClipboardEnabled){clips.Prune();clips.Save();}
    }
    void Notify(string title,string message){tray.ShowBalloonTip(6000,title,message,System.Windows.Forms.ToolTipIcon.Info);Toast(message);}
    async Task Screenshot()
    {
        bool visible=IsVisible;Hide();await Task.Delay(180);
        try{var screen=System.Windows.Forms.Screen.AllScreens[Math.Clamp(Store.Settings.Monitor,0,System.Windows.Forms.Screen.AllScreens.Length-1)];var bounds=screen.Bounds;using var bitmap=new System.Drawing.Bitmap(bounds.Width,bounds.Height);using(var g=System.Drawing.Graphics.FromImage(bitmap))g.CopyFromScreen(bounds.Location,System.Drawing.Point.Empty,bounds.Size);string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),"GlassDock");Directory.CreateDirectory(dir);string file=Path.Combine(dir,$"Screenshot-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");bitmap.Save(file,System.Drawing.Imaging.ImageFormat.Png);AddShelf(new[]{file});Toast("Screenshot saved to Pictures / GlassDock and added to Shelf");}
        catch(Exception e){Store.Log("Screenshot failed",e);Toast("Screenshot could not be saved.");}finally{if(visible)Show();}
    }
    void PickColour(){Toast("Place your pointer over a colour. Capturing in 3 seconds…");var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};timer.Tick+=(_,_)=>{timer.Stop();try{Native.GetCursorPos(out var p);using var bitmap=new System.Drawing.Bitmap(1,1);using(var g=System.Drawing.Graphics.FromImage(bitmap))g.CopyFromScreen(p.X,p.Y,0,0,new System.Drawing.Size(1,1));var c=bitmap.GetPixel(0,0);string hex=$"#{c.R:X2}{c.G:X2}{c.B:X2}";Clipboard.SetText(hex);Toast(hex+" copied");}catch{Toast("Could not capture that pixel.");}};timer.Start();}
    void RenderCamera(){body.Children.Clear();AddCard("Camera mirror","A live, mirrored camera preview. Frames stay in memory and are not recorded or sent. Closing the mirror releases the camera. Windows camera permissions apply.",Theme.Button("Open camera mirror",()=>{var w=new CameraMirror();widgets.Add(w);w.Closed+=(_,_)=>widgets.Remove(w);w.Show();}));}
    void RenderRecording(){body.Children.Clear();var sound=new CheckBox{Content="Include system audio",IsChecked=true};var mic=new CheckBox{Content="Include microphone",IsChecked=false};AddCard("Screen recording","Records the selected display to Videos / GlassDock as MP4 at 20 fps. System audio and microphone are mixed locally. Protected video may appear black.",sound,mic,recorder.Running?Theme.Button("Stop and save",async()=>{await recorder.Stop();if(recorder.Error==null){AddShelf(new[]{recorder.Path});Toast("Recording saved and added to Shelf");}else Toast("Recording error: "+recorder.Error);RenderRecording();}):Theme.Button("Start recording",async()=>{try{await recorder.Start(Store.Settings.Monitor,sound.IsChecked==true,mic.IsChecked==true);RenderRecording();}catch(Exception e){Toast("Recording could not start: "+e.Message);Store.Log("Recording start failed",e);}}));}
    void RenderObs(){body.Children.Clear();var password=new PasswordBox{Margin=new Thickness(0,8,0,12),Padding=new Thickness(10)};var result=Theme.TextBlock("Enable WebSocket Server in OBS → Tools. Default port: 4455.");AddCard("OBS recording status","Connects only to OBS on this PC. Password stays in memory for the request.",Theme.TextBlock("OBS WebSocket password"),password,Theme.Button("Check recording status",async()=>{try{result.Text=await Obs.Status(password.Password);}catch(Exception e){Store.Log("OBS connection failed",e);result.Text="Cannot connect. Check that OBS is running, WebSocket is enabled, and the password matches.";}}),result);}
}
