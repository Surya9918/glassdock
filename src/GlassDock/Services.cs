using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace GlassDock;

public sealed class ClipboardService
{
    public List<Clip> Items { get; private set; } = new();
    public event Action? Changed;
    bool writing;
    string FileName => Path.Combine(Store.Root,"clipboard.bin");
    public ClipboardService()
    {
        if(Store.Settings.ClipboardEnabled && File.Exists(FileName))
            try { Items=JsonSerializer.Deserialize<List<Clip>>(Store.Protect(File.ReadAllBytes(FileName),true)) ?? new(); Prune(); }
            catch(Exception e) { Store.Log("Clipboard history unavailable",e); }
    }
    public void Read()
    {
        if(!Store.Settings.ClipboardEnabled || writing) return;
        try
        {
            var data=Clipboard.GetDataObject(); if(data==null) return;
            if(data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore")) return;
            if(data.GetDataPresent("CanIncludeInClipboardHistory"))
            {
                object value=data.GetData("CanIncludeInClipboardHistory");
                if(value is MemoryStream ms && ms.ToArray().All(b=>b==0)) return;
            }
            Native.GetWindowThreadProcessId(Native.GetClipboardOwner(),out uint pid);
            try { string owner=System.Diagnostics.Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant(); if(new[]{"keepass","1password","bitwarden","dashlane","enpass"}.Any(owner.Contains)) return; } catch { }
            Clip? clip=null;
            if(Clipboard.ContainsFileDropList()) clip=new() { Kind="Files",Files=Clipboard.GetFileDropList().Cast<string>().Take(50).ToArray() };
            else if(Clipboard.ContainsImage())
            {
                var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(Clipboard.GetImage()));
                using var stream=new MemoryStream(); encoder.Save(stream);
                if(stream.Length<=4_000_000) clip=new() { Kind="Image",Image=stream.ToArray() };
            }
            else if(Clipboard.ContainsText())
            {
                string text=Clipboard.GetText(); if(text.Length==0 || text.Length>100_000) return;
                clip=new() { Text=text,Kind=Uri.TryCreate(text,UriKind.Absolute,out var uri) && uri.Scheme is "http" or "https" ? "Link" : "Text" };
            }
            if(clip==null) return;
            if(Items.FirstOrDefault() is Clip first && first.Kind==clip.Kind && first.Preview==clip.Preview && clip.Kind!="Image") return;
            Items.Insert(0,clip); Prune(); Save(); Changed?.Invoke();
        } catch(Exception e) { Store.Log("Clipboard temporarily busy",e); }
    }
    public void Copy(Clip clip)
    {
        writing=true;
        try
        {
            if(clip.Kind=="Files") { var files=new StringCollection();files.AddRange((clip.Files??Array.Empty<string>()).Where(File.Exists).ToArray());Clipboard.SetFileDropList(files); }
            else if(clip.Kind=="Image" && clip.Image!=null) Clipboard.SetImage(Image(clip.Image));
            else Clipboard.SetText(clip.Text);
        } finally { writing=false; }
    }
    public void Prune()
    {
        Items.RemoveAll(c=>!c.Pinned && c.At<DateTimeOffset.Now.AddHours(-Store.Settings.ClipboardHours));
        while(Items.Count>100) { int i=Items.FindLastIndex(c=>!c.Pinned); if(i<0) break; Items.RemoveAt(i); }
        while(Items.Sum(c=>(long)(c.Image?.Length??0))>16_000_000) { int i=Items.FindLastIndex(c=>!c.Pinned && c.Image!=null);if(i<0)break;Items.RemoveAt(i); }
    }
    public void Save() { try { Prune();Store.AtomicWrite(FileName,Store.Protect(JsonSerializer.SerializeToUtf8Bytes(Items))); } catch(Exception e) { Store.Log("Clipboard save failed",e); } }
    public void Clear() { Items.Clear();if(File.Exists(FileName))File.Delete(FileName);Changed?.Invoke(); }
    public static BitmapImage Image(byte[] bytes) { using var s=new MemoryStream(bytes);var b=new BitmapImage();b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;b.StreamSource=s;b.EndInit();b.Freeze();return b; }
}
public sealed class MediaService
{
    GlobalSystemMediaTransportControlsSessionManager? manager;
    public GlobalSystemMediaTransportControlsSession? Session { get; private set; }
    public string Title="Nothing playing",Artist="Start music in your favourite app",Lyrics="";
    public BitmapImage? Artwork;
    public bool Playing;
    public List<(double Seconds,string Text)> SyncedLyrics=new();
    public string CurrentLyric=>SyncedLyrics.LastOrDefault(l=>l.Seconds<=Position).Text??"";
    public double Position,Duration;
    bool busy;
    string lastKey="";
    public void ReloadLyrics(){lastKey="";}
    public event Action? Changed;
    public async Task Update()
    {
        if(busy)return;busy=true;
        try
        {
            manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            Session=manager.GetCurrentSession();
            if(Session==null) { Title="Nothing playing";Artist="Start music in your favourite app";Playing=false;Artwork=null;lastKey="";Changed?.Invoke();return; }
            var p=await Session.TryGetMediaPropertiesAsync();
            string key=p.Title+"|"+p.Artist;
            Title=string.IsNullOrWhiteSpace(p.Title)?"Media session":p.Title;Artist=p.Artist;
            Playing=Session.GetPlaybackInfo().PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var timeline=Session.GetTimelineProperties();Duration=timeline.EndTime.TotalSeconds;Position=timeline.Position.TotalSeconds;
            if(Playing)Position=Math.Min(Duration,Position+Math.Max(0,(DateTimeOffset.Now-timeline.LastUpdatedTime).TotalSeconds));
            if(lastKey!=key)
            {
                lastKey=key;Lyrics="";SyncedLyrics.Clear();Artwork=null;
                if(p.Thumbnail!=null)
                {
                    using var stream=await p.Thumbnail.OpenReadAsync(); using var reader=new DataReader(stream.GetInputStreamAt(0));
                    uint length=(uint)Math.Min(stream.Size,4_000_000);await reader.LoadAsync(length);byte[] bytes=new byte[length];reader.ReadBytes(bytes);Artwork=ClipboardService.Image(bytes);
                }
                if(Store.Settings.LyricsEnabled) _=FetchLyrics(key,p.Title,p.Artist);
            }
            Changed?.Invoke();
        } catch(Exception e) { Store.Log("Media unavailable",e); } finally { busy=false; }
    }
    async Task FetchLyrics(string key,string title,string artist)
    {
        try
        {
            using var response=await Online.Http.GetAsync("https://lrclib.net/api/get?track_name="+Uri.EscapeDataString(title)+"&artist_name="+Uri.EscapeDataString(artist));
            if(response.IsSuccessStatusCode)
            {
                using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                if(key==lastKey)
                {
                    Lyrics=json.RootElement.TryGetProperty("plainLyrics",out var l)?l.GetString()??"No lyrics found":"No lyrics found";
                    if(json.RootElement.TryGetProperty("syncedLyrics",out var synced)&&synced.ValueKind==JsonValueKind.String)
                    foreach(string line in (synced.GetString()??"").Split('\n'))
                    {
                        var match=System.Text.RegularExpressions.Regex.Match(line,@"^\[(\d+):(\d+(?:\.\d+)?)\]\s*(.*)$");
                        if(match.Success&&double.TryParse(match.Groups[2].Value,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double seconds))SyncedLyrics.Add((int.Parse(match.Groups[1].Value)*60+seconds,match.Groups[3].Value));
                    }
                }
            }
            else if(key==lastKey)Lyrics="No lyrics available for this track";
            Changed?.Invoke();
        } catch { if(key==lastKey)Lyrics="Lyrics service unavailable"; }
    }
    public async Task Toggle() { if(Session!=null)await Session.TryTogglePlayPauseAsync();else Native.Key(0xB3);await Update(); }
    public async Task Next() { if(Session!=null)await Session.TrySkipNextAsync();else Native.Key(0xB0); }
    public async Task Previous() { if(Session!=null)await Session.TrySkipPreviousAsync();else Native.Key(0xB1); }
    public async Task Seek(double seconds) { if(Session!=null)await Session.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(seconds).Ticks); }
}
public static class Online
{
    public static readonly HttpClient Http=new() { Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=2_000_000 };
    static Online() { Http.DefaultRequestHeaders.UserAgent.ParseAdd("GlassDock/0.1 (+personal-desktop-utility)"); }
    public static async Task<string> Weather(string city)
    {
        using var lookup=JsonDocument.Parse(await Http.GetStringAsync("https://geocoding-api.open-meteo.com/v1/search?count=1&name="+Uri.EscapeDataString(city)));
        if(!lookup.RootElement.TryGetProperty("results",out var results))return "City not found";
        var place=results[0];string lat=place.GetProperty("latitude").GetRawText(),lon=place.GetProperty("longitude").GetRawText();
        using var weather=JsonDocument.Parse(await Http.GetStringAsync($"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,weather_code,relative_humidity_2m&timezone=auto"));
        var c=weather.RootElement.GetProperty("current");int code=c.GetProperty("weather_code").GetInt32();
        string sky=code==0?"Clear":code<=3?"Cloudy":code<=48?"Fog":code<=67?"Rain":code<=77?"Snow":code<=82?"Showers":"Storms";
        return $"{place.GetProperty("name").GetString()}   {c.GetProperty("temperature_2m").GetDouble():0}°C\n{sky} · Humidity {c.GetProperty("relative_humidity_2m")} %";
    }
    public static async Task<string> Calendar(string url)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme!="https")return "Use an HTTPS calendar feed";
        string ics=await Http.GetStringAsync(uri);var lines=ics.Replace("\r\n ","").Replace("\r\n\t","").Split('\n');
        var events=new List<(string Date,string Title)>();string title="",date="";bool inside=false;
        foreach(string raw in lines)
        {
            string line=raw.Trim();if(line=="BEGIN:VEVENT"){inside=true;title="";date="";}
            else if(line=="END:VEVENT") { if(date.Length>=8 && string.CompareOrdinal(date[..8],DateTime.Today.ToString("yyyyMMdd"))>=0)events.Add((date,title));inside=false; }
            else if(inside && line.StartsWith("SUMMARY:"))title=line[8..].Replace("\\n"," ").Replace("\\,",",");
            else if(inside && line.StartsWith("DTSTART"))date=line[(line.IndexOf(':')+1)..];
        }
        return string.Join("\n\n",events.OrderBy(e=>e.Date).Take(12).Select(e=>$"{e.Date[..4]}-{e.Date.Substring(4,2)}-{e.Date.Substring(6,2)}   {e.Title}"));
    }
}
