using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using ApexCam;

internal static class SecureCameraSmoke {
    private static void Check(bool success,string message) { if(!success)throw new Exception(message); }

    private static void Hello(Stream stream,string id,string secret) {
        byte[] body=Encoding.UTF8.GetBytes("{\"id\":\""+id+"\",\"pairing\":\""+secret+"\"}");
        stream.Write(Encoding.ASCII.GetBytes("APCI"),0,4);
        stream.Write(BitConverter.GetBytes(body.Length),0,4);
        stream.Write(body,0,body.Length);
        stream.Flush();
    }

    private static void SendCatalog(Stream stream) {
        byte[] body=Encoding.UTF8.GetBytes("{\"cameras\":[]}");
        stream.Write(Encoding.ASCII.GetBytes("LJON"),0,4);
        stream.Write(BitConverter.GetBytes(body.Length),0,4);
        stream.Write(body,0,body.Length);
        stream.Flush();
    }

    private static TcpClient Dial(VideoReceiver receiver) {
        var client=new TcpClient { ReceiveTimeout=5000,SendTimeout=5000 };
        client.Connect(IPAddress.Loopback,receiver.BoundPort);
        return client;
    }

    private static SslStream Secure(TcpClient client,string fingerprint) {
        var stream=client.GetStream();
        stream.Write(Encoding.ASCII.GetBytes("LST1"),0,4);
        var tls=new SslStream(stream,false,(sender,certificate,chain,errors)=>{
            if(certificate==null)return false;
            using(var sha=SHA256.Create()){
                var actual=BitConverter.ToString(sha.ComputeHash(certificate.GetRawCertData())).Replace("-","").ToLowerInvariant();
                return actual==fingerprint;
            }
        });
        try{tls.AuthenticateAsClient("LensioStudio",null,SslProtocols.Tls12,false);return tls;}
        catch{tls.Dispose();throw;}
    }

    private static void Rejected(Stream stream) {
        try{Check(stream.ReadByte()==-1,"Unauthenticated connection was accepted.");}
        catch(IOException){ }
    }

    public static void Main() {
        using(var receiver=new VideoReceiver(0,true)) {
            receiver.Start();
            string[] code=receiver.AndroidPairingCode.Split('.');
            using(var plain=Dial(receiver)){Hello(plain.GetStream(),"phone-test",code[1]);Rejected(plain.GetStream());}
            using(var plain=Dial(receiver)){Hello(plain.GetStream(),"web:test",code[1]);Rejected(plain.GetStream());}
            Check(!receiver.IsConnected,"Rejected phone was registered.");
            using(var client=Dial(receiver)){
                bool rejected=false;
                try{using(var tls=Secure(client,new string('0',64))){}}
                catch(AuthenticationException){rejected=true;}
                catch(IOException){rejected=true;}
                Check(rejected,"Wrong PC certificate was accepted.");
            }
            using(var client=Dial(receiver))
            using(var tls=Secure(client,code[0])) {
                Hello(tls,"phone-test",new string('0',32));Rejected(tls);
            }
            Check(!receiver.IsConnected,"Wrong code registered a camera.");
            using(var client=Dial(receiver))
            using(var tls=Secure(client,code[0])) {
                Hello(tls,"phone-test",code[1]);
                Check(tls.ReadByte()==1,"Paired Android was rejected.");
                SendCatalog(tls);
                Check(SpinWait.SpinUntil(()=>receiver.CameraCatalog("phone-test")!=null,3000),"Encrypted camera catalog was not delivered.");
                Check(receiver.CameraCatalog("phone-test")=="{\"cameras\":[]}","Wrong catalog payload.");
            }
        }
        Console.WriteLine("PASS: TLS pairing, certificate pinning, denied plaintext and wrong code, encrypted catalog");
    }
}
