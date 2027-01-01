using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;

namespace ApexCam
{
    public sealed class PhoneDeviceInfo
    {
        public string Id, Name, Host, Version;
    }

    // One bounded latest-frame decoder and command channel per phone.
    public sealed class VideoReceiver : IDisposable
    {
        private sealed class Entry { public PhoneDeviceInfo Info; public VideoReceiverCore Core; public long Ticket; public volatile string Catalog; }
        private readonly object gate=new object();
        private readonly Dictionary<string,Entry> devices=new Dictionary<string,Entry>();
        private readonly HashSet<TcpClient> pending=new HashSet<TcpClient>();
        private TcpListener listener;
        private volatile bool running;
        private string activeId;
        private long connectionSerial;
        private readonly int port;
        private readonly bool securePhones;
        private X509Certificate2 certificate;
        private string pairingSecret;
        internal string WebBridgeSecret { get; private set; }
        public string AndroidPairingCode { get; private set; }
        private static string Hex(byte[] bytes) { return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant(); }
        private static bool MatchesSecret(string actual,string expected) {
            if(actual==null || expected==null || actual.Length!=expected.Length)return false;
            int difference=0;
            for(int i=0;i<expected.Length;i++)difference|=actual[i]^expected[i];
            return difference==0;
        }
        private void CreateAndroidIdentity() {
            using(var key=new RSACng(2048))
            using(var hash=SHA256.Create())
            using(var random=RandomNumberGenerator.Create()) {
                var request=new CertificateRequest("CN=LensioStudio",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
                var token=new byte[16];random.GetBytes(token);pairingSecret=Hex(token);
                random.GetBytes(token);WebBridgeSecret=Hex(token);
                // Schannel needs a user key container on .NET Framework. Import without PersistKeySet.
                using(var generated=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),DateTimeOffset.UtcNow.AddYears(2))) {
                    random.GetBytes(token);
                    string password=Hex(token);
                    byte[] pfx=generated.Export(X509ContentType.Pfx,password);
                    try{certificate=new X509Certificate2(pfx,password,X509KeyStorageFlags.UserKeySet);}
                    finally{Array.Clear(pfx,0,pfx.Length);}
                }
                Array.Clear(token,0,token.Length);
                AndroidPairingCode=Hex(hash.ComputeHash(certificate.RawData))+"."+pairingSecret;
            }
        }
        public string CameraCatalog(string id) {
            lock(gate){Entry entry;return id!=null&&devices.TryGetValue(id,out entry)?entry.Catalog:null;}
        }
        public int BoundPort {get; private set;}
        public string ActiveDeviceId { get {lock(gate)return activeId;} set {lock(gate)activeId=value;} }
        public string DeviceCodec(string id){lock(gate){Entry e;return id!=null&&devices.TryGetValue(id,out e)?e.Core.ActiveCodec:"JPEG";}}
        public int DeviceReceivedFps(string id){lock(gate){Entry e;return id!=null&&devices.TryGetValue(id,out e)?e.Core.ReceivedFps:0;}}
        public int CurrentFps {get {lock(gate){Entry e; return activeId!=null && devices.TryGetValue(activeId,out e)?e.Core.CurrentFps:0;}}}
        public bool IsConnected {get {lock(gate)return devices.Count>0;}}
        public event Action<PhoneDeviceInfo> OnDeviceConnected;
        public event Action<string,bool> OnDeviceConnectionStateChanged;
        public event Action<string,Bitmap,int,bool,float,int,int> OnDeviceFrameReceived;
        public event Action<Bitmap,int,bool,float,int,int> OnFrameReceived;
        public event Action<bool> OnConnectionStateChanged;
        public event Action<string,int> OnClientConnected;
        [DllImport("kernel32.dll",SetLastError=true)]
        private static extern bool SetHandleInformation(IntPtr handle,uint mask,uint flags);
        public VideoReceiver(int port=8556,bool securePhones=false) {this.port=port;this.securePhones=securePhones;}
        public void Start() {
            if(running)return;
            if(securePhones && certificate==null)CreateAndroidIdentity();
            listener=new TcpListener(IPAddress.Any,port);
            listener.Server.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.ReuseAddress,true);
            SetHandleInformation(listener.Server.Handle,1,0);
            listener.Start(8); BoundPort=((IPEndPoint)listener.LocalEndpoint).Port; running=true;
            new Thread(AcceptLoop){IsBackground=true,Name="Lensio-devices"}.Start();
        }
        private void AcceptLoop() {
            while(running) {
                try {
                    var client=listener.AcceptTcpClient();
                    SetHandleInformation(client.Client.Handle,1,0);
                    client.NoDelay=true; client.ReceiveBufferSize=256*1024;
                    client.ReceiveTimeout=5000; client.SendTimeout=2500;
                    client.Client.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.KeepAlive,true);
                    lock(gate) {
                        if(!running || pending.Count>=8) {client.Close();continue;}
                        pending.Add(client);
                    }
                    long ticket=Interlocked.Increment(ref connectionSerial);
                    ThreadPool.QueueUserWorkItem(_ => Register(client,ticket));
                } catch { if(!running)return; Thread.Sleep(100); }
            }
        }
        private static byte[] ReadExact(Stream stream,int length) {
            var result=new byte[length]; int at=0;
            while(at<length) {int n=stream.Read(result,at,length-at);if(n==0)throw new EndOfStreamException();at+=n;}
            return result;
        }
        private bool Owns(Entry entry) { lock(gate){Entry current;return running && devices.TryGetValue(entry.Info.Id,out current) && object.ReferenceEquals(current,entry);} }
        private void Register(TcpClient client,long ticket) {
            Entry entry=null;
            Stream stream=null;
            try {
                var endpoint=(IPEndPoint)client.Client.RemoteEndPoint;
                string host=endpoint.Address.ToString();
                stream=client.GetStream();
                var magic=ReadExact(stream,4);
                bool secure=securePhones && magic[0]==76 && magic[1]==83 && magic[2]==84 && magic[3]==49;
                if(secure) {
                    var tls=new SslStream(stream,false);
                    stream=tls;
                    tls.AuthenticateAsServer(certificate,false,SslProtocols.Tls12,false);
                    magic=ReadExact(stream,4);
                } else if(securePhones && !IPAddress.IsLoopback(endpoint.Address))throw new InvalidDataException();
                client.ReceiveTimeout=15000;
                string id="legacy:"+host, name="Phone "+host;
                byte[] first=magic;bool offersAvc=false;string version="unknown";
                if(magic[0]==65 && magic[1]==80 && magic[2]==67 && magic[3]==73) {
                    int length=BitConverter.ToInt32(ReadExact(stream,4),0);
                    if(length<1 || length>4096)throw new InvalidDataException();
                    var json=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(System.Text.Encoding.UTF8.GetString(ReadExact(stream,length)));
                    object value;
                    if(!json.TryGetValue("id",out value) || !(value is string) || ((string)value).Length<1 || ((string)value).Length>128)throw new InvalidDataException();
                    id=(string)value;
                    if(secure) {
                        if(id.StartsWith("web:",StringComparison.OrdinalIgnoreCase) || id.StartsWith("local:",StringComparison.OrdinalIgnoreCase) ||
                            !json.TryGetValue("pairing",out value) || !MatchesSecret(value as string,pairingSecret))
                            throw new InvalidDataException();
                    } else if(securePhones && (!id.StartsWith("web:",StringComparison.Ordinal) ||
                        !json.TryGetValue("bridge",out value) || !MatchesSecret(value as string,WebBridgeSecret)))
                        throw new InvalidDataException();
                    if(json.TryGetValue("name",out value) && value is string)name=((string)value).Substring(0,Math.Min(80,((string)value).Length));
                    if(json.TryGetValue("version",out value) && value is string && ((string)value).Length<=32 && System.Text.RegularExpressions.Regex.IsMatch((string)value,@"\A[0-9.]+\z"))version=(string)value;
                    object protocol,codecs;
                    if(json.TryGetValue("videoProtocol",out protocol)&&Convert.ToInt32(protocol)==1&&json.TryGetValue("codecs",out codecs)){
                        var list=codecs as System.Collections.IEnumerable;
                        if(list!=null&&!(codecs is string))foreach(var codec in list)if(Convert.ToString(codec)=="h264")offersAvc=true;
                    }
                    first=null;
                } else if(securePhones || magic[0]!=65 || magic[1]!=80 || magic[2]!=67 || magic[3]!=77)throw new InvalidDataException();
                entry=new Entry {Info=new PhoneDeviceInfo{Id=id,Name=name,Host=host,Version=version},Core=new VideoReceiverCore(),Ticket=ticket};
                Entry old=null;
                lock(gate) {
                    pending.Remove(client);
                    if(!running || (!devices.ContainsKey(id) && devices.Count>=4))throw new InvalidOperationException("Four phones maximum");
                    devices.TryGetValue(id,out old);
                    if(old!=null && old.Ticket>ticket)throw new InvalidDataException("Superseded handshake");
                    devices[id]=entry;
                    if(activeId==null)activeId=id;
                }
                if(old!=null)old.Core.Dispose();
                var owner=entry;
                owner.Core.OnFrameReceived += (bmp,battery,charging,temp,fps,rtt) => {
                    if(!Owns(owner))return;
                    var all=OnDeviceFrameReceived;if(all!=null)all(id,bmp,battery,charging,temp,fps,rtt);
                    if(ActiveDeviceId==id) {var selected=OnFrameReceived;if(selected!=null)selected(bmp,battery,charging,temp,fps,rtt);}
                };
                owner.Core.OnConnectionStateChanged += connected => {
                    if(connected)return;
                    bool removed=false, any=false;
                    lock(gate) {
                        Entry current;
                        if(devices.TryGetValue(id,out current) && object.ReferenceEquals(current,owner)) {
                            devices.Remove(id);removed=true;
                            // Keep control ownership pinned to the selected phone, even while it is offline.
                        }
                        any=devices.Count>0;
                    }
                    owner.Core.Stop();
                    if(removed) {
                        var change=OnDeviceConnectionStateChanged;if(change!=null)change(id,false);
                        var state=OnConnectionStateChanged;if(state!=null)state(any);
                    }
                };
                if(secure) {
                    owner.Core.OnCameraCatalog += catalog => owner.Catalog=catalog;
                    stream.WriteByte(1);
                    stream.Flush();
                }
                owner.Core.Adopt(client,first,stream,secure);
                if(offersAvc&&AvcVideoDecoder.Available)owner.Core.SendControl("{\"videoCodec\":\"h264\",\"videoProtocol\":1}");
                StudioLog.Event("Video", "Camera connected. AVC offered=" + offersAvc + ", decoder available=" + AvcVideoDecoder.Available);
                var added=OnDeviceConnected;if(added!=null)added(owner.Info);
                var connectedEvent=OnDeviceConnectionStateChanged;if(connectedEvent!=null)connectedEvent(id,true);
                var legacy=OnClientConnected;if(legacy!=null)legacy(host,endpoint.Port);
                var connection=OnConnectionStateChanged;if(connection!=null)connection(true);
            } catch {
                lock(gate)pending.Remove(client);
                try{client.Close();}catch{}
                try{if(stream!=null)stream.Dispose();}catch{}
                if(entry!=null) {
                    lock(gate) {
                        Entry registered;
                        if(devices.TryGetValue(entry.Info.Id,out registered) && object.ReferenceEquals(entry,registered))
                            devices.Remove(entry.Info.Id);
                    }
                    entry.Core.Dispose();
                }
            }
        }
        public void SendControl(string payload) {SendControl(ActiveDeviceId,payload);}
        public void SendControl(string id,string payload) {
            Entry entry;
            lock(gate){if(id==null || !devices.TryGetValue(id,out entry))return;}
            entry.Core.SendControl(payload);
        }
        public void SendControlToAll(string payload) {
            string[] ids;lock(gate){ids=new string[devices.Count];devices.Keys.CopyTo(ids,0);}
            foreach(string id in ids)SendControl(id,payload);
        }
        public void Stop() {
            running=false;try{if(listener!=null)listener.Stop();}catch{}
            Entry[] entries;
            lock(gate){
                foreach(var client in pending)try{client.Close();}catch{}
                pending.Clear();
                entries=new Entry[devices.Count];devices.Values.CopyTo(entries,0);
                devices.Clear();activeId=null;
            }
            foreach(var entry in entries)entry.Core.Dispose();
        }
        public void Dispose(){Stop();if(certificate!=null)certificate.Dispose();certificate=null;AndroidPairingCode=null;pairingSecret=null;WebBridgeSecret=null;}
    }
}
