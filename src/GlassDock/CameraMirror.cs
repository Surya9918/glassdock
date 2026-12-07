using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Graphics.Imaging;

namespace GlassDock;
public sealed class CameraMirror : Window
{
    readonly Image image=new(){Stretch=Stretch.Uniform,RenderTransformOrigin=new Point(.5,.5),RenderTransform=new ScaleTransform(-1,1)};
    MediaCapture? capture;MediaFrameReader? reader;int busy;bool disposed;
    public CameraMirror()
    {
        Title="GlassDock · Camera mirror";Width=640;Height=440;Background=Theme.Brush("#101D25");Content=image;
        Loaded+=async(_,_)=>
        {
            try
            {
                capture=new MediaCapture();await capture.InitializeAsync(new MediaCaptureInitializationSettings{StreamingCaptureMode=StreamingCaptureMode.Video,MemoryPreference=MediaCaptureMemoryPreference.Cpu,SharingMode=MediaCaptureSharingMode.SharedReadOnly});
                if(disposed){capture.Dispose();return;}
                var source=capture.FrameSources.Values.FirstOrDefault(f=>f.Info.SourceKind==MediaFrameSourceKind.Color)??throw new Exception("No colour camera found.");
                reader=await capture.CreateFrameReaderAsync(source,"BGRA8");reader.FrameArrived+=Frame;var status=await reader.StartAsync();if(status!=MediaFrameReaderStartStatus.Success)throw new Exception("Camera preview could not start: "+status);
            }
            catch(Exception e){Content=Theme.TextBlock("Camera unavailable. Check Windows camera access and other apps using the device.\n"+e.Message);Store.Log("Camera unavailable",e);}
        };
        Closed+=async(_,_)=>{disposed=true;if(reader!=null){reader.FrameArrived-=Frame;await reader.StopAsync();reader.Dispose();}capture?.Dispose();};
    }
    async void Frame(MediaFrameReader sender,MediaFrameArrivedEventArgs e)
    {
        if(Interlocked.Exchange(ref busy,1)!=0)return;
        try
        {
            using var frame=sender.TryAcquireLatestFrame();using var original=frame?.VideoMediaFrame?.SoftwareBitmap;if(original==null||disposed)return;
            using var bitmap=SoftwareBitmap.Convert(original,BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore);byte[] pixels=new byte[bitmap.PixelWidth*bitmap.PixelHeight*4];bitmap.CopyToBuffer(pixels.AsBuffer());
            var source=BitmapSource.Create(bitmap.PixelWidth,bitmap.PixelHeight,96,96,PixelFormats.Bgra32,null,pixels,bitmap.PixelWidth*4);source.Freeze();
            await Dispatcher.InvokeAsync(()=>{if(!disposed)image.Source=source;});
        }catch(Exception ex){Store.Log("Camera frame unavailable",ex);}finally{Interlocked.Exchange(ref busy,0);}
    }
}
