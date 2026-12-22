using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace PeerDesk.Windows {
    // No DLL search by name. A build without the pinned x64 helper is JPEG-only.
    internal sealed class VideoCodec : IDisposable {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]
        static extern IntPtr GetProcAddress(IntPtr module,string name);
        delegate int Create(int width,int height,int encoder,out IntPtr codec);
        delegate int Step(IntPtr codec,IntPtr pixels,int stride,[In,Out]byte[] packet,ref int length);
        delegate int Release(IntPtr codec);
        static Create create;
        static Step step;
        static Release release;
        static readonly Lazy<bool> available=new Lazy<bool>(Load);
        internal static bool Available {get{return available.Value;}}
        internal const string ResourceName="PeerDesk.Windows.Video.x64.dll";
        static string Digest(Stream input){
            using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(input)).Replace("-","");
        }
        static bool IsLink(string path){
            return (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;
        }
        static string Materialize(Assembly assembly,string expected){
            string root=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if(string.IsNullOrEmpty(root)||!Path.IsPathRooted(root))return null;
            using(var resource=assembly.GetManifestResourceStream(ResourceName)){
                if(resource==null||resource.Length<=0||resource.Length>4194304)return null;
                string digest=Digest(resource);
                if(!String.Equals(digest,expected,StringComparison.OrdinalIgnoreCase))return null;
                foreach(var part in new[]{"RemoteBridge","Codecs",digest}){
                    root=Path.Combine(root,part);
                    Directory.CreateDirectory(root);
                    if(IsLink(root))return null;
                }
                string path=Path.Combine(root,"PeerDesk.Video.dll");
                // Create once per content hash. Never overwrite a file or follow a link.
                if(!File.Exists(path)){
                    resource.Position=0;
                    try{
                        using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                            resource.CopyTo(output);
                            output.Flush(true);
                        }
                    }catch(IOException)when(File.Exists(path)){ /* another process may have won */ }
                }
                return IsLink(path)?null:path;
            }
        }
        static FileStream OpenVerifiedSource(string path){
            for(int attempt=0;;attempt++){
                try{return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);}
                catch(IOException ex)when((ex.HResult&0xffff)==32&&attempt<5){System.Threading.Thread.Sleep(20);}
            }
        }
        static bool Load(){
            if(!Environment.Is64BitProcess)return false;
            try{
                var assembly=typeof(VideoCodec).Assembly;
                var pin=assembly.GetCustomAttributes<AssemblyMetadataAttribute>().SingleOrDefault(a=>a.Key=="VideoDigest");
                if(pin==null||String.IsNullOrEmpty(pin.Value))return false;
                string path=Materialize(assembly,pin.Value);
                if(path==null)return false;
                using(var stream=OpenVerifiedSource(path)){
                    if(stream.Length>4194304||!String.Equals(Digest(stream),pin.Value,StringComparison.OrdinalIgnoreCase))return false;
                    IntPtr module=LoadLibraryEx(path,IntPtr.Zero,0x800); // dependencies: System32 only
                    if(module==IntPtr.Zero)return false;
                    create=Marshal.GetDelegateForFunctionPointer<Create>(GetProcAddress(module,"CreateVideo"));
                    step=Marshal.GetDelegateForFunctionPointer<Step>(GetProcAddress(module,"VideoStep"));
                    release=Marshal.GetDelegateForFunctionPointer<Release>(GetProcAddress(module,"ReleaseVideo"));
                    return true;
                }
            }catch(Exception){return false;}
        }
        IntPtr handle;
        int width,height;
        readonly bool encoder;
        internal VideoCodec(bool encode){encoder=encode;}
        internal int Status {get;private set;}
        internal bool Open(int w,int h){
            if(!Available||w<64||h<64||w>1920||h>1080||w%16!=0||h%2!=0)return false;
            if(handle!=IntPtr.Zero&&width==w&&height==h)return true;
            Reset();width=w;height=h;
            Status=create(w,h,encoder?1:0,out handle);
            return Status==0&&handle!=IntPtr.Zero;
        }
        internal byte[] Encode(Bitmap bitmap,int budget){
            if(!encoder||!Open(bitmap.Width,bitmap.Height))return null;
            int n=Math.Min(524000,budget);var data=new byte[n];
            if(!Process(bitmap,data,ref n))return null;
            Array.Resize(ref data,n);return data;
        }
        // Accept only our Annex B baseline stream. Check coded dimensions and reference
        // count before Media Foundation allocates a decoder surface from an in-band SPS.
        sealed class Bits {
            readonly byte[] bytes=new byte[128];
            int count,pos;
            internal Bits(byte[] data,int begin,int end){
                for(int i=begin;i<end&&count<bytes.Length;i++){
                    if(i>=begin+2&&data[i]==3&&data[i-2]==0&&data[i-1]==0)continue;
                    bytes[count++]=data[i];
                }
            }
            internal int Read(int size){
                if(pos+size>count*8)throw new InvalidDataException();
                int n=0;
                while(size-->0){n=n*2+((bytes[pos/8]>>(7-pos%8))&1);pos++;}
                return n;
            }
            internal int Exp(){
                int zeros=0;while(Read(1)==0)if(++zeros>16)throw new InvalidDataException();
                return (1<<zeros)-1+Read(zeros);
            }
            internal bool Matches(int w,int h){
                if(Read(8)!=66)return false;
                Read(16);
                if(Exp()>31||Exp()>12)return false;
                int order=Exp();
                if(order==0){if(Exp()>12)return false;}else if(order!=2)return false;
                if(Exp()>8)return false;
                Read(1);
                int width=(Exp()+1)*16,height=(Exp()+1)*16;
                if(width!=w||height!=((h+15)&~15)||Read(1)!=1)return false;
                Read(1);
                if(Read(1)!=0){
                    if(Exp()!=0||Exp()!=0||Exp()!=0)return false;
                    height-=2*Exp();
                }
                return height==h;
            }
        }
        internal static bool ValidStream(byte[] data,int w,int h,bool start){
            if(data==null||data.Length<5||data.Length>524000)return false;
            bool sps=false,idr=false,slice=false;
            try{
                int nals=0;
                for(int i=2;i<data.Length;i++){
                    if(data[i]!=1||data[i-1]!=0||data[i-2]!=0)continue;
                    if(++nals>256||i+1>=data.Length||nals==1&&(i>3||data[0]!=0))return false;
                    int type=data[++i]&31;
                    if(type==7){
                        if(!new Bits(data,i+1,data.Length).Matches(w,h))return false;
                        sps=true;
                    }else if(type==5)idr=true;
                    else if(type==1)slice=true;
                    else if(type!=6&&type!=8&&type!=9&&type!=12)return false;
                }
                return start?sps&&idr:idr||slice;
            }catch(InvalidDataException){return false;}
        }
        internal Bitmap Decode(byte[] packet,int w,int h){
            if(encoder||!ValidStream(packet,w,h,handle==IntPtr.Zero)||!Open(w,h))return null;
            var image=new Bitmap(w,h,PixelFormat.Format32bppRgb);
            int n=packet.Length;
            try{if(Process(image,packet,ref n))return image;}catch{image.Dispose();throw;}
            image.Dispose();return null;
        }
        bool Process(Bitmap bitmap,byte[] packet,ref int size){
            var bits=bitmap.LockBits(new Rectangle(0,0,width,height),encoder?ImageLockMode.ReadOnly:ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
            try{Status=step(handle,bits.Scan0,bits.Stride,packet,ref size);return Status==0;}
            finally{bitmap.UnlockBits(bits);}
        }
        internal void Reset(){if(handle!=IntPtr.Zero){release(handle);handle=IntPtr.Zero;}}
        public void Dispose(){Reset();GC.SuppressFinalize(this);}
        ~VideoCodec(){Reset();}
    }
}
