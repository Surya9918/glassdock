using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NAudio.CoreAudioApi;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.Streams;

namespace GlassDock;
public sealed class Recorder : IAsyncDisposable
{
    volatile bool stopping;
    Task? job;
    WasapiLoopbackCapture? output;
    WasapiCapture? mic;
    SampleToWaveProvider16? audio;
    IRandomAccessStream? stream;
    readonly Stopwatch clock=new();
    public bool Running { get; private set; }
    public string Path { get; private set; }="";
    public string? Error { get; private set; }
    public TimeSpan Elapsed=>clock.Elapsed;
    public async Task Start(int monitor,bool systemAudio,bool microphone,string? testOutput=null)
    {
        if(Running)return;stopping=false;Error=null;
        var bounds=System.Windows.Forms.Screen.AllScreens[Math.Clamp(monitor,0,System.Windows.Forms.Screen.AllScreens.Length-1)].Bounds;
        int width=testOutput==null?bounds.Width/2*2:640,height=testOutput==null?bounds.Height/2*2:360;
        var video=new VideoStreamDescriptor(VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8,(uint)width,(uint)height));
        var inputs=new System.Collections.Generic.List<ISampleProvider>();
        void AddAudio(WasapiCapture capture)
        {
            var buffer=new BufferedWaveProvider(capture.WaveFormat){BufferDuration=TimeSpan.FromSeconds(3),DiscardOnBufferOverflow=true,ReadFully=true};
            capture.DataAvailable+=(_,e)=>buffer.AddSamples(e.Buffer,0,e.BytesRecorded);
            ISampleProvider source=buffer.ToSampleProvider();if(source.WaveFormat.Channels==1)source=new MonoToStereoSampleProvider(source);
            if(source.WaveFormat.Channels!=2)throw new NotSupportedException("Recording currently requires mono or stereo audio devices.");
            if(source.WaveFormat.SampleRate!=48000)source=new WdlResamplingSampleProvider(source,48000);inputs.Add(source);
        }
        try
        {
            if(systemAudio){output=new WasapiLoopbackCapture();AddAudio(output);}if(microphone){mic=new WasapiCapture();AddAudio(mic);}
            MediaStreamSource source;
            if(inputs.Count>0){var mixer=new MixingSampleProvider(inputs){ReadFully=true};audio=new SampleToWaveProvider16(mixer);source=new MediaStreamSource(video,new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(48000,2,16)));}
            else source=new MediaStreamSource(video);
            source.BufferTime=TimeSpan.Zero;source.CanSeek=false;long frames=0,audioFrames=0;
            source.Starting+=(_,e)=>e.Request.SetActualStartPosition(TimeSpan.Zero);
            source.SampleRequested+=async(_,e)=>
            {
                var deferral=e.Request.GetDeferral();
                try
                {
                    if(stopping){e.Request.Sample=null;return;}
                    bool isVideo=e.Request.StreamDescriptor is VideoStreamDescriptor;
                    var time=isVideo?TimeSpan.FromSeconds(frames/20.0):TimeSpan.FromSeconds(audioFrames/48000.0);
                    double delay=(time-clock.Elapsed).TotalMilliseconds;if(delay>1)await Task.Delay((int)Math.Min(delay,100));
                    if(stopping){e.Request.Sample=null;return;}
                    byte[] bytes;
                    if(isVideo)
                    {
                        using var bitmap=new System.Drawing.Bitmap(width,height,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                        using(var g=System.Drawing.Graphics.FromImage(bitmap)){if(testOutput==null)g.CopyFromScreen(bounds.Left,bounds.Top,0,0,new System.Drawing.Size(width,height));else {g.Clear(System.Drawing.Color.FromArgb((int)(frames*7%255),90,160));g.FillRectangle(System.Drawing.Brushes.White,(int)(frames*5%500),80,60,60);}}
                        var data=bitmap.LockBits(new System.Drawing.Rectangle(0,0,width,height),System.Drawing.Imaging.ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                        try{bytes=new byte[width*height*4];Marshal.Copy(data.Scan0,bytes,0,bytes.Length);}finally{bitmap.UnlockBits(data);}frames++;
                    }
                    else{bytes=new byte[1920*4];audio!.Read(bytes,0,bytes.Length);audioFrames+=1920;}
                    var sample=MediaStreamSample.CreateFromBuffer(bytes.AsBuffer(),time);sample.Duration=TimeSpan.FromSeconds(isVideo?.05:.04);sample.KeyFrame=isVideo;e.Request.Sample=sample;
                }
                catch(Exception ex){Error=ex.Message;stopping=true;e.Request.Sample=null;Store.Log("Recording frame failed",ex);}
                finally{deferral.Complete();}
            };
            string folder=testOutput==null?System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"GlassDock"):System.IO.Path.GetDirectoryName(testOutput)!;Directory.CreateDirectory(folder);
            Path=testOutput??System.IO.Path.Combine(folder,$"Recording-{DateTime.Now:yyyyMMdd-HHmmss}.mp4");
            var file=await StorageFile.GetFileFromPathAsync(CreateEmpty(Path));stream=await file.OpenAsync(FileAccessMode.ReadWrite);
            var profile=MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);profile.Video.Width=(uint)width;profile.Video.Height=(uint)height;profile.Video.FrameRate.Numerator=20;profile.Video.FrameRate.Denominator=1;profile.Video.Bitrate=6_000_000;if(inputs.Count==0)profile.Audio=null;
            var transcoder=new MediaTranscoder{HardwareAccelerationEnabled=true};var prepared=await transcoder.PrepareMediaStreamSourceTranscodeAsync(source,stream,profile);
            if(!prepared.CanTranscode)throw new Exception("Windows encoder unavailable: "+prepared.FailureReason);
            Running=true;clock.Restart();output?.StartRecording();mic?.StartRecording();
            job=Run(prepared);
        }
        catch{Cleanup();throw;}
    }
    static string CreateEmpty(string path){using(var f=File.Create(path)){}return path;}
    async Task Run(PrepareTranscodeResult prepared)
    {
        try{await prepared.TranscodeAsync();}catch(Exception e){Error=e.Message;Store.Log("Recording encoder failed",e);}finally{Cleanup();}
    }
    void Cleanup(){Running=false;clock.Stop();try{output?.StopRecording();mic?.StopRecording();}catch{}output?.Dispose();mic?.Dispose();output=null;mic=null;stream?.Dispose();stream=null;}
    public async Task Stop(){stopping=true;if(job!=null)await job;else Cleanup();}
    public async ValueTask DisposeAsync()=>await Stop();
}
