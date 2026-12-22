using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace PeerDesk.Windows
{
    internal sealed class RoomProfile
    {
        public string Binding {get;set;}
        public string Name {get;set;}
        public string Nickname {get;set;}
        public string Password {get;set;}
        public string RoomId {get;set;}
        public bool Auto {get;set;}
        private static readonly byte[] Entropy=Encoding.UTF8.GetBytes("RemoteBridge.RoomProfile.v1");
        internal void Save(string path)
        {
            byte[] clear=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this));
            try {
                var data=ProtectedData.Protect(clear,Entropy,DataProtectionScope.CurrentUser);
                var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    stream.Write(data,0,data.Length);stream.Flush(true);
                }
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
            } finally {Array.Clear(clear,0,clear.Length);}
        }
        internal static RoomProfile Load(string path,string binding)
        {
            if(!File.Exists(path))return null;
            byte[] data;
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(file.Length<1||file.Length>16384)throw new InvalidDataException("Invalid room settings size.");
                using(var reader=new BinaryReader(file))data=reader.ReadBytes((int)file.Length);
            }
            var clear=ProtectedData.Unprotect(data,Entropy,DataProtectionScope.CurrentUser);
            try {
                var p=new JavaScriptSerializer().Deserialize<RoomProfile>(Encoding.UTF8.GetString(clear));
                if(p==null||p.Binding!=binding)return null;
                if(!RoomRoster.ValidName(p.Name)||!RoomRoster.ValidName(p.Nickname)||!RoomRoster.ValidId(p.RoomId)||
                   String.IsNullOrWhiteSpace(p.Password)||p.Password.Length<8||p.Password.Length>128)throw new InvalidDataException("Invalid room settings.");
                return p;
            } finally {Array.Clear(clear,0,clear.Length);}
        }
    }

    internal sealed class RoomPeer
    {
        public string deviceId {get;set;}
        public string nickname {get;set;}
        internal bool Self;
        public override string ToString(){return nickname+(Self?"  ·  "+UiLocalization.Text("나"):"");}
    }
    internal sealed class RoomRoster
    {
        public string roomId {get;set;}
        public string name {get;set;}
        public RoomPeer[] peers {get;set;}
        internal static bool ValidName(string s){return !String.IsNullOrEmpty(s)&&s.Length<=24&&s.Trim()==s&&s.All(c=>char.IsLetterOrDigit(c)||c=='-'||c=='_'||c==' ');}
        internal static bool ValidId(string s){return s!=null&&s.Length==32&&s.All(Uri.IsHexDigit);}
        internal static RoomRoster Parse(string raw,string own,string name,string expectedId)
        {
            var r=new JavaScriptSerializer{MaxJsonLength=16384,RecursionLimit=6}.Deserialize<RoomRoster>(raw);
            if(r==null||!ValidId(r.roomId)||expectedId!=null&&r.roomId!=expectedId||
               !ValidName(r.name)||!String.Equals(name,r.name,StringComparison.OrdinalIgnoreCase)||
               r.peers==null||r.peers.Length<1||r.peers.Length>32||
               r.peers.Any(p=>p==null||!ValidName(p.nickname)||!CredentialFormat.IsNewDeviceId(p.deviceId))||
               r.peers.Select(p=>p.deviceId).Distinct().Count()!=r.peers.Length||
               r.peers.Select(p=>p.nickname).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=r.peers.Length||
               !r.peers.Any(p=>p.deviceId==own))throw new InvalidDataException("Invalid room roster.");
            foreach(var p in r.peers)p.Self=p.deviceId==own;
            return r;
        }
    }
}