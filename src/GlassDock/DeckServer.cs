using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace GlassDock;

public sealed class DeckServer : IAsyncDisposable
{
    WebApplication? server;
    readonly MediaService media;
    readonly ConcurrentDictionary<string,DateTimeOffset> sessions=new();
    string pairing="";
    DateTimeOffset expires;
    public string Address { get; private set; }="";
    public string Fingerprint { get; private set; }="";
    public bool Running => server!=null;
    public int Paired => sessions.Count;
    public DeckServer(MediaService media) { this.media=media; }
    public async Task Start()
    {
        if(server!=null)return;
        var profiles=Windows.Networking.Connectivity.NetworkInformation.GetConnectionProfiles();
        if(!profiles.Any(p=>p.GetNetworkConnectivityLevel()!=Windows.Networking.Connectivity.NetworkConnectivityLevel.None && p.GetNetworkNames().Count>0 && p.NetworkAdapter!=null))throw new Exception("Connect to your private home network first.");
        // NetworkCategory is read via the Windows network-list COM API before opening a LAN listener.
        Type? networkType=Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"));
        dynamic? manager=null;var privateAdapters=new System.Collections.Generic.HashSet<Guid>();
        try
        {
            manager=Activator.CreateInstance(networkType!);bool privateNetwork=false;
            foreach(dynamic network in manager!.GetNetworks(1)) { if((int)network.GetCategory()==1){privateNetwork=true;foreach(dynamic connection in network.GetNetworkConnections())privateAdapters.Add((Guid)connection.GetAdapterId());} }
            if(!privateNetwork)throw new Exception("PC Deck only runs on a Private Windows network. Review your network settings before enabling it.");
        }
        finally { if(manager!=null)System.Runtime.InteropServices.Marshal.ReleaseComObject(manager); }
        string ip=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up && Guid.TryParse(n.Id,out var adapter)&&privateAdapters.Contains(adapter) && n.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet)
            .SelectMany(n=>n.GetIPProperties().UnicastAddresses).Select(a=>a.Address).FirstOrDefault(a=>a.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))?.ToString() ?? throw new Exception("No Wi-Fi or Ethernet IPv4 address found.");
        using var key=RSA.Create(2048);var req=new CertificateRequest("CN=GlassDock local remote",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var san=new SubjectAlternativeNameBuilder();san.AddIpAddress(IPAddress.Parse(ip));req.CertificateExtensions.Add(san.Build());
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,false));
        using var generated=req.CreateSelfSigned(DateTimeOffset.Now.AddMinutes(-5),DateTimeOffset.Now.AddDays(30));
        var certificate=new X509Certificate2(generated.Export(X509ContentType.Pfx));
        Fingerprint=certificate.GetCertHashString(HashAlgorithmName.SHA256);
        File.WriteAllBytes(Path.Combine(Store.Root,"GlassDock-Local.cer"),certificate.Export(X509ContentType.Cert));
        var builder=WebApplication.CreateSlimBuilder();builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k=> { k.Limits.MaxRequestBodySize=8192;k.Listen(IPAddress.Parse(ip),47931,o=>o.UseHttps(certificate)); });
        var app=builder.Build();
        app.Use(async(ctx,next)=>
        {
            ctx.Response.Headers["Cache-Control"]="no-store";ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
            ctx.Response.Headers["X-Frame-Options"]="DENY";
            if(ctx.Request.Host.Host!=ip){ctx.Response.StatusCode=400;return;}
            if(ctx.Request.Path=="/" || ctx.Request.Path=="/pair"){await next(ctx);return;}
            string header=ctx.Request.Headers.Authorization.ToString();string token=header.StartsWith("Bearer ",StringComparison.Ordinal)?header[7..]:"";
            if(!sessions.TryGetValue(token,out var until)||until<DateTimeOffset.UtcNow){ctx.Response.StatusCode=401;return;}
            await next(ctx);
        });
        app.MapGet("/",()=>Results.Content(Page,"text/html"));
        int pending=0;
        app.MapPost("/pair",async(HttpContext ctx)=>
        {
            using var json=await JsonDocument.ParseAsync(ctx.Request.Body);
            string code=json.RootElement.GetProperty("code").GetString()??"";
            if(expires<DateTimeOffset.UtcNow || !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(code),System.Text.Encoding.UTF8.GetBytes(pairing)))return Results.Unauthorized();
            if(Interlocked.CompareExchange(ref pending,1,0)!=0)return Results.StatusCode(429);
            try
            {
                bool allow=await Application.Current.Dispatcher.InvokeAsync(()=>MessageBox.Show("Allow this phone to control the pointer, media and volume, and download files you place on the Shelf?\n\nOnly approve the phone you are pairing now.","GlassDock · Pair phone",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes);
                if(!allow)return Results.Unauthorized();
                pairing="";string token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));sessions[token]=DateTimeOffset.UtcNow.AddHours(8);
                return Results.Json(new { token });
            } finally { Interlocked.Exchange(ref pending,0); }
        });
        app.MapGet("/state",()=>Results.Json(new { title=media.Title,artist=media.Artist,cpu=Math.Round(Native.Cpu),ram=Math.Round(Native.Ram),files=Store.Settings.Shelf.Where(File.Exists).Select((p,i)=>new { id=i,name=Path.GetFileName(p) }).ToArray() }));
        app.MapPost("/action",async(HttpContext ctx)=>
        {
            using var json=await JsonDocument.ParseAsync(ctx.Request.Body);var root=json.RootElement;string action=root.GetProperty("action").GetString()??"";
            await Application.Current.Dispatcher.InvokeAsync(async()=>
            {
                switch(action)
                {
                    case "play": await media.Toggle();break;case "next":await media.Next();break;case "previous":await media.Previous();break;
                    case "volume": Audio.SetVolume(root.GetProperty("value").GetDouble());break;
                    case "move": Native.GetCursorPos(out var p);Native.SetCursorPos(p.X+Math.Clamp(root.GetProperty("x").GetInt32(),-200,200),p.Y+Math.Clamp(root.GetProperty("y").GetInt32(),-200,200));break;
                    case "click":Native.mouse_event(2,0,0,0,UIntPtr.Zero);Native.mouse_event(4,0,0,0,UIntPtr.Zero);break;
                    case "right":Native.mouse_event(8,0,0,0,UIntPtr.Zero);Native.mouse_event(16,0,0,0,UIntPtr.Zero);break;
                    case "slideNext":Native.Key(0x27);break;case "slidePrevious":Native.Key(0x25);break;
                }
            }).Task.Unwrap();
            return Results.Ok();
        });
        app.MapGet("/file/{id:int}",(int id)=>
        {
            var files=Store.Settings.Shelf.Where(File.Exists).ToArray();
            return id<0||id>=files.Length?Results.NotFound():Results.File(files[id],"application/octet-stream",Path.GetFileName(files[id]),enableRangeProcessing:true);
        });
        await app.StartAsync();server=app;pairing=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));expires=DateTimeOffset.UtcNow.AddMinutes(2);Address=$"https://{ip}:47931/#{pairing}";
    }
    public async ValueTask DisposeAsync() { if(server!=null){await server.StopAsync();await server.DisposeAsync();server=null;}sessions.Clear();Address=""; }
    const string Page="""
<!doctype html><html><meta name="viewport" content="width=device-width,initial-scale=1"><title>GlassDock Remote</title><style>
*{box-sizing:border-box}body{margin:0;background:#101d25;color:#e9f7f4;font:16px system-ui;padding:24px;max-width:640px;margin:auto}h1{font-size:30px}small{color:#87aaa8}button{border:1px solid #ffffff25;border-radius:18px;background:#ffffff10;color:inherit;padding:16px;margin:5px;font:inherit}button:active{background:#327b72}.card{padding:20px;border:1px solid #ffffff20;border-radius:24px;margin:16px 0;background:linear-gradient(130deg,#ffffff12,#ffffff03)}#pad{height:220px;touch-action:none;display:grid;place-items:center;color:#84b1aa}input{width:100%}#error{color:#ffb6a8;white-space:pre-wrap}</style>
<small>YOUR PC, WITHIN REACH</small><h1>GlassDock</h1><div id="error"></div><button id="pair">Pair with this PC</button><main hidden id="main"><div class="card"><small>NOW PLAYING</small><h2 id="track">—</h2><div id="artist"></div><p><button data-a="previous">⏮</button><button data-a="play">Play / pause</button><button data-a="next">⏭</button></p><label>Volume<input id="vol" type="range" min="0" max="100" value="50"></label></div><div class="card" id="pad">Drag here to move the pointer</div><button data-a="click">Left click</button><button data-a="right">Right click</button><div class="card"><small>PRESENTATION</small><p><button data-a="slidePrevious">← Previous</button><button data-a="slideNext">Next →</button></p><p id="stats"></p></div><div class="card"><h3>Your shelf</h3><div id="files"></div></div><button id="disconnect">Disconnect</button></main><script>
let token=sessionStorage.getItem('glassdock')||'',code=location.hash.slice(1);history.replaceState(null,'',location.pathname);const $=s=>document.querySelector(s);
async function api(path,body){let r=await fetch(path,{method:body?'POST':'GET',headers:{Authorization:'Bearer '+token,'Content-Type':'application/json'},body:body?JSON.stringify(body):undefined});if(!r.ok)throw Error(r.status===401?'Pairing expired. Pair again from your PC.':'Request failed');return r}
async function action(action,extra={}){try{await api('/action',{action,...extra})}catch(e){$('#error').textContent=e.message}}
$('#pair').onclick=async()=>{try{let r=await api('/pair',{code});token=(await r.json()).token;sessionStorage.setItem('glassdock',token);show()}catch(e){$('#error').textContent=e.message}};
document.querySelectorAll('[data-a]').forEach(b=>b.onclick=()=>action(b.dataset.a));$('#vol').onchange=e=>action('volume',{value:+e.target.value});let last=null,busy=false;$('#pad').onpointerdown=e=>{last=e; e.target.setPointerCapture(e.pointerId)};$('#pad').onpointerup=()=>last=null;$('#pad').onpointermove=async e=>{if(!last||busy)return;let x=Math.round((e.clientX-last.clientX)*1.6),y=Math.round((e.clientY-last.clientY)*1.6);last=e;busy=true;await action('move',{x,y});busy=false};
async function refresh(){if(!token)return;try{let s=await(await api('/state')).json();$('#track').textContent=s.title;$('#artist').textContent=s.artist;$('#stats').textContent='CPU '+s.cpu+'% · RAM '+s.ram+'%';$('#files').replaceChildren(...s.files.map(f=>{let b=document.createElement('button');b.textContent=f.name;b.onclick=async()=>{let r=await api('/file/'+f.id),blob=await r.blob(),a=document.createElement('a');a.href=URL.createObjectURL(blob);a.download=f.name;a.click();setTimeout(()=>URL.revokeObjectURL(a.href),1000)};return b}))}catch(e){$('#error').textContent=e.message}}
function show(){$('#main').hidden=false;$('#pair').hidden=true;refresh()}$('#disconnect').onclick=()=>{sessionStorage.clear();location.reload()};if(token)show();setInterval(refresh,2500);
</script></html>
""";
}
