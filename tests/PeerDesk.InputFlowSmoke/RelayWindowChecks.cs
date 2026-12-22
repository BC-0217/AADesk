using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PeerDesk.Windows;

internal static class RelayWindowChecks
{
    static readonly CaptureProofBinding Binding=new CaptureProofBinding("s","h","d","t",2,"u","p",1,7,"test");
    static CaptureProof NewProof(){return CaptureProof.Create(7,Binding,Stopwatch.GetTimestamp());}

    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    // No HWND, desktop or network access; both device contexts are memory bitmaps.
    internal static void Images(Action<bool,string> check)
    {
        using(var desktop=new Bitmap(1920,1080,PixelFormat.Format24bppRgb))
        using(var encoder=new StillFrameEncoder()){
            using(var g=Graphics.FromImage(desktop)){
                g.Clear(Color.White);
                for(int y=12;y<1060;y+=22)g.DrawString("RemoteBridge 0123456789    12345.67    Black text / blue highlights",SystemFonts.DefaultFont,Brushes.Blue,30,y);
            }
            var times=new double[40];int bytes=0;
            for(int i=0;i<times.Length;i++){
                desktop.SetPixel(100+i,0,Color.Red);
                var watch=Stopwatch.StartNew();
                if(encoder.Observe(desktop))throw new Exception("missed motion");
                var item=MediaSharingSession.EncodeAuto(desktop,1,i+1,85,524000);
                times[i]=watch.Elapsed.TotalMilliseconds;bytes=item.Jpeg.Length;
            }
            Array.Sort(times);
            for(int i=0;i<3;i++)encoder.Observe(desktop);
            var stillWatch=Stopwatch.StartNew();
            var packet=encoder.Refine(1,41,524000);
            double packMs=stillWatch.Elapsed.TotalMilliseconds;
            check(packet!=null&&packet.Width==1920&&packet.Height==1080,"1080p text fits lossless budget");
            stillWatch.Restart();
            using(var result=StillFrameEncoder.Decode(packet))
                check(result.GetPixel(139,0).ToArgb()==Color.Red.ToArgb(),"1080p text last pixel retained");
            Console.WriteLine("SYNTHETIC1080 40 compare+jpeg_ms p50={0:F2} p95={1:F2} bytes={2} deflate_ms={3:F2} restore_ms={4:F2} still_bytes={5}",times[19],times[37],bytes,packMs,stillWatch.Elapsed.TotalMilliseconds,packet.Jpeg.Length);
        }
        using(var source=new Bitmap(320,180,PixelFormat.Format24bppRgb))
        using(var target=new Bitmap(100,60,PixelFormat.Format24bppRgb))
        {
            using(var g=Graphics.FromImage(source))
            {
                g.Clear(Color.Red);
                g.FillRectangle(Brushes.Blue,160,0,160,180);
            }
            using(var output=Graphics.FromImage(target))
            {
                // A GDI+ bitmap Graphics.GetHdc() may return a temporary write-only surface.
                var dc=CreateCompatibleDC(IntPtr.Zero);
                var handle=source.GetHbitmap();
                var old=SelectObject(dc,handle);
                try {
                    check(old!=IntPtr.Zero&&old!=new IntPtr(-1),"selected readable fixture DIB");
                    check(CaptureScope.TryScaleCopy(output,dc,new Rectangle(60,30,200,120),100,60),"scaled memory DC copy");
                }
                finally {SelectObject(dc,old);DeleteObject(handle);DeleteDC(dc);}
                check(!CaptureScope.TryScaleCopy(output,IntPtr.Zero,Rectangle.Empty,100,60),"no source falls back");
            }
            Console.WriteLine("Memory sample: "+target.GetPixel(5,20)+" / "+target.GetPixel(90,20));
            check(target.GetPixel(5,20).R>200&&target.GetPixel(90,20).B>200,"halftone preserves source area");
            using(var encoder=new StillFrameEncoder())
            using(var sample=new Bitmap(319,179,System.Drawing.Imaging.PixelFormat.Format24bppRgb)){
                using(var graphics=Graphics.FromImage(sample)){graphics.Clear(Color.White);graphics.DrawString("Remote 123",SystemFonts.DefaultFont,Brushes.Blue,10,10);}
                check(!encoder.Observe(sample)&&encoder.Refine(1,1,524000)==null,"no stale picture on first sample");
                for(int i=0;i<3;i++)encoder.Observe(sample);
                var exact=encoder.Refine(7,6,524000);
                check(exact!=null&&exact.Lossless&&exact.Width==319&&exact.Sequence==6,"lossless still with padded stride");
                using(var decoded=StillFrameEncoder.Decode(exact)){
                    bool matching=true;
                    for(int y=0;y<sample.Height;y++)for(int x=0;x<sample.Width;x++)matching&=sample.GetPixel(x,y)==decoded.GetPixel(x,y);
                    check(matching,"lossless every pixel");
                }
                exact.Width--;bool overflow=false;
                try{using(StillFrameEncoder.Decode(exact)){} }catch(System.IO.InvalidDataException){overflow=true;}
                check(overflow,"expansion beyond declared dimensions rejected");
                sample.SetPixel(318,178,Color.Red);
                check(!encoder.Observe(sample)&&encoder.Refine(7,7,524000)==null,"single changed pixel cancels refinement");
            }
            var random=new Random(421);
            for(int y=0;y<source.Height;y++)for(int x=0;x<source.Width;x++)
                source.SetPixel(x,y,Color.FromArgb(random.Next(256),random.Next(256),random.Next(256)));
            var frame=MediaSharingSession.EncodeAuto(source,7,41,70,8000);
            check(frame.Generation==7&&frame.Sequence==41&&frame.Jpeg.Length<=8000&&frame.Width==160&&frame.Height==90,"bounded same-frame resize");
            MediaWire.ValidateJpeg(frame.Jpeg,160,90);
            bool rejected=false;
            try{MediaSharingSession.EncodeAuto(source,7,42,70,1);}catch(InvalidOperationException){rejected=true;}
            check(rejected,"impossible budget stays closed");
        }
    }
    internal static async Task Run(Action<bool,string> check)
    {
        var started=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ack=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var count=0;
        var p=NewProof();
        var window=new CaptureRelayWindow(token=>{count++;started.TrySetResult(true);return Task.FromResult(p);},CancellationToken.None);
        var clock=Stopwatch.StartNew();
        try {
            var send=window.UploadAsync(ack.Task,clock,100,true);
            check(await Task.WhenAny(started.Task,Task.Delay(1500))==started.Task&&clock.ElapsedMilliseconds>=100,"no early request");
            check(!send.IsCompleted&&count==1,"one lease overlaps pending ACK");
            ack.SetResult(true);
            await send;
            var lease=await window.TakeAsync(clock,100);
            check(count==1&&ReferenceEquals(lease.Proof,p),"original proof not refreshed");
            var older=CaptureProof.Create(7,Binding,Stopwatch.GetTimestamp()-Stopwatch.Frequency);
            bool expired=false;try{older.Check(Binding);}catch(CaptureProofExpiredException){expired=true;}
            check(expired,"old proof rejected");
            var direct=new TaskCompletionSource<bool>();
            var pending=window.UploadAsync(direct.Task,clock,100,false);
            check(count==1,"direct does not speculate");
            direct.SetResult(true);await pending;
        } finally {await window.CloseAsync();}
        bool canceled=false;
        var failed=new CaptureRelayWindow(async token=>{
            try {await Task.Delay(2000,token);return NewProof();}
            finally {canceled=token.IsCancellationRequested;}
        },CancellationToken.None);
        try {
            var fault=new TaskCompletionSource<bool>();
            var sent=failed.UploadAsync(fault.Task,clock,100,true);
            fault.SetException(new IOException("upload"));
            bool original=false;
            try {await sent;} catch(IOException ex){original=ex.Message=="upload";}
            check(original,"preserve send error");
        } finally {await failed.CloseAsync();}
        check(canceled,"drain pending GET on failure");
        long serial=await Sample(false),overlap=await Sample(true);
        Console.WriteLine("MODEL 8 frames lease=75 work=15 ack=75 cadence=100 serial_ms="+serial+" overlap_ms="+overlap);
    }
    static async Task<long> Sample(bool overlap)
    {
        var w=new CaptureRelayWindow(async token=>{var proof=NewProof();await Task.Delay(75,token);return proof;},CancellationToken.None);
        var total=Stopwatch.StartNew();
        Stopwatch previous=null,last=null;
        try {
            for(int i=0;i<8;i++){
                var lease=await w.TakeAsync(previous,100);previous=lease.Attempt;
                while(last!=null&&last.ElapsedMilliseconds<100)await Task.Delay((int)Math.Max(1,100-last.ElapsedMilliseconds));
                lease.Proof.Check(Binding);
                last=Stopwatch.StartNew();await Task.Delay(15);
                lease.Proof.Check(Binding);
                await w.UploadAsync(Task.Delay(75),previous,100,overlap&&i<7);
            }
            return total.ElapsedMilliseconds;
        } finally {await w.CloseAsync();}
    }
}
