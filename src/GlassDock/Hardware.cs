using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Diagnostics.Tracing.Session;

namespace GlassDock;
public sealed class Hardware : IDisposable
{
    readonly List<PerformanceCounter> gpu=new();bool queried;
    public double? Gpu { get; private set; }
    public double? Fps { get; private set; }
    public void Sample()
    {
        try
        {
            if(!queried){queried=true;var category=new PerformanceCounterCategory("GPU Engine");foreach(string name in category.GetInstanceNames().Where(n=>n.Contains("engtype_3D")))gpu.Add(new PerformanceCounter("GPU Engine","Utilization Percentage",name,true));}
            if(gpu.Count>0)Gpu=Math.Clamp(gpu.Sum(c=>(double)c.NextValue()),0,100);
        }catch{Gpu=null;}
        try{using var doc=JsonDocument.Parse(File.ReadAllText(System.IO.Path.Combine(Store.Root,"fps.json")));if(DateTimeOffset.UtcNow-doc.RootElement.GetProperty("at").GetDateTimeOffset()<TimeSpan.FromSeconds(3))Fps=doc.RootElement.GetProperty("fps").GetDouble();else Fps=null;}catch{Fps=null;}
    }
    public void Dispose(){foreach(var c in gpu)c.Dispose();}
    public static int Collector(string outputFile,int parentId)
    {
        // A separate, explicitly elevated helper: ETW reads only DXGI present events.
        try
        {
            using var session=new TraceEventSession("GlassDock.Presents."+parentId);session.StopOnDispose=true;
            var counts=new System.Collections.Concurrent.ConcurrentDictionary<int,int>();
            session.Source.Dynamic.All+=e=>{if((int)e.ID==43&&e.ProviderGuid==new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"))counts.AddOrUpdate(e.ProcessID,1,(_,count)=>count+1);};
            session.EnableProvider(new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"));
            using var timer=new Timer(_=>
            {
                try{using var parent=Process.GetProcessById(parentId);if(parent.HasExited){session.Stop();return;}Native.GetWindowThreadProcessId(Native.GetForegroundWindow(),out uint pid);counts.TryGetValue((int)pid,out int frames);counts.Clear();Store.AtomicWrite(outputFile,JsonSerializer.SerializeToUtf8Bytes(new{fps=frames,at=DateTimeOffset.UtcNow}));}
                catch{session.Stop();}
            },null,1000,1000);
            session.Source.Process();return 0;
        }catch(Exception e){Store.Log("ETW capture unavailable",e);return 1;}
    }
}
