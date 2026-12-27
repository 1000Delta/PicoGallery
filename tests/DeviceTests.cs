using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Web.Script.Serialization;
class DeviceTests {
    static readonly Dictionary<string,string> online=new Dictionary<string,string>();
    const string ip="192.168.1.2:5555",ip2="192.168.1.3:45678";
    static string available="A";
    static bool paired;
    static string props="\n\n\n0",wlan="inet 192.168.1.2/24";
    static int enables,connects;
    static string services="",resolved=null;
    static string Adb(string args){
        if(args=="mdns services")return services;
        if(args=="devices")return string.Join("\n",online.Keys.Select(x=>x+"\tdevice"));
        if(args.StartsWith("connect "))connects++;
        if(args=="connect "+ip)online[ip]=available;
        if(args=="connect "+ip2)online[ip2]="B";
        if(args=="connect 192.168.1.3:5555"||args=="connect 192.168.1.4:5555"||args=="connect 192.168.1.5:44500")
            online[args.Substring(8)]="A";
        if(args.StartsWith("disconnect "))online.Remove(args.Split(' ')[1]);
        if(args.StartsWith("-s ")){
            string id=online[args.Split(' ')[1]];
            if(args.Contains(";")){
                string info=id+"\nPico\nB3110";
                return args.Contains("service.adb.tcp.port")?info+"\n"+props+"\n"+wlan+"\ndone":info;
            }
            if(args.EndsWith("tcpip 5555")){enables++;props="5555\n\n\n0";}
            if(args.EndsWith("manufacturer"))return "Pico";
            if(args.EndsWith("ro.serialno"))return id;
        }
        return "";
    }
    static void Check(bool ok,string title){
        if(!ok)throw new Exception(title);Console.WriteLine("PASS "+title);
    }
    static string file;
    static Devices New(){return new Devices(file,Adb,(ip,code)=>{paired=code=="123456";},(host,serial)=>host=="pico.local"?resolved:null);}
    static void TestMdns(){
        // SRV followed by a compressed A record for pico.local.
        var bytes=new List<byte>{0,0,132,0,0,0,0,2,0,0,0,0};
        foreach(string s in new[]{"adb-A-xyz","_adb","_tcp","local"}){
            bytes.Add((byte)s.Length);bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(s));
        }
        bytes.AddRange(new byte[]{0,0,33,0,1,0,0,0,60,0,18,0,0,0,0,21,179});
        int offset=bytes.Count;
        bytes.AddRange(System.Text.Encoding.ASCII.GetBytes("\u0004pico\u0005local\0"));
        bytes.AddRange(new byte[]{192,(byte)offset,0,1,128,1,0,0,0,60,0,4,192,168,1,2});
        var mdns=new Mdns();mdns.Parse(bytes.ToArray());
        Check(mdns.Result(null,"A")==ip&&mdns.Result("PiCo.LoCaL",null)=="192.168.1.2","native mDNS compressed SRV and A");
        Check(mdns.Result(null,"B")==null,"ignore another serial");
    }
    static void TestAddresses(Devices m,string scan){
        const string edit="{\"action\":\"address\",\"serial\":\"A\",\"address\":\"";
        resolved="192.168.1.3";
        var row=Row(m.Update(edit+"Pico.LOCAL.\"}"));
        Check((string)row["hostname"]=="pico.local:5555"&&m.Active.Id=="192.168.1.3:5555","manual .local name and default port");
        online.Clear();resolved="192.168.1.4";m=New();m.Update(scan);
        Check(m.Active.Id=="192.168.1.4:5555","hostname survives DHCP change");
        string saved=File.ReadAllText(file);
        m.Update(edit+ip2+"\"}");
        Check(m.Active.serial=="A"&&File.ReadAllText(file)==saved,"manual edit rejects wrong headset");
        foreach(var name in new[]{"host.example","bad.local:0","a.local:65536","pico.local -x","8.8.8.8","a.local:1:2"})
            Check(m.Update(edit+name+"\"}").Contains("IPv4"),"reject "+name);
        resolved=null;online.Clear();services="adb-A-x _adb-tls-pairing._tcp. "+ip2+"\nadb-AB _adb._tcp. "+ip2+"\nadb-A-x _adb-tls-connect._tcp. 192.168.1.5:44500";
        m=New();m.Update(scan);
        Check(m.Active.Id=="192.168.1.5:44500","changed TLS port and ignore pairing advertisement");
        services="adb-A _adb._tcp. "+ip;
        m.Update("{\"action\":\"detect\",\"serial\":\"A\"}");
        Check(m.Active.Id==ip,"manual detect");
        m.Update(edit+"192.168.1.4\"}");
        Check(m.Active.Id=="192.168.1.4:5555"&&!File.ReadAllText(file).Contains("pico.local"),"manual IPv4 replaces alias");
        online.Clear();services="";
    }
    static Dictionary<string,object> Row(string reply){
        var data=(Dictionary<string,object>)new JavaScriptSerializer().DeserializeObject(reply);
        return (Dictionary<string,object>)((object[])data["rows"])[0];
    }
    static void CheckWireless(Devices m,string scan){
        string connect="{\"action\":\"connectUsbWifi\",\"serial\":\"A\"}";
        var row=Row(m.Update(scan));
        Check((bool)row["wireless"]==false&&(string)row["endpoint"]==ip,"USB detects wireless off");
        m.Update(connect);
        Check(enables==0&&connects==0,"polling and stale connect never enable TCP");
        props="\n\n\nnull";
        Check(Row(m.Update(scan))["wireless"]==null,"unknown status is not off");
        props="\n\n\n1";
        row=Row(m.Update(scan));
        Check((bool)row["wireless"]&&row["endpoint"]==null,"wireless debugging on without port never assumes 5555");
        props="\n\n39871\n1";
        Check((string)Row(m.Update(scan))["endpoint"]=="192.168.1.2:39871","TLS debugging port");
        props="\n5555\n\n0";
        Check((bool)Row(m.Update(scan))["wireless"],"persistent TCP port");
        props="\n\n\n0";wlan="";
        row=Row(m.Update("{\"action\":\"wifi\",\"serial\":\"A\"}"));
        Check(row["endpoint"]==null&&enables==0,"no TCP activation without Wi-Fi");
        wlan="inet 192.168.1.2/24";
    }
    static void CheckImageCopy(){
        using(var sample=new System.Drawing.Bitmap(128,72))
        using(var stream=new MemoryStream()){
            sample.SetPixel(9,13,System.Drawing.Color.Red);
            sample.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
            var bytes=stream.ToArray();
            bool wrote=false;
            ImageCopy.Publish(bytes,()=>false,data=>wrote=true);
            Check(!wrote,"device changed before clipboard write");
            ImageCopy.Publish(bytes,()=>true,data=>{
                var image=(System.Drawing.Bitmap)data.GetImage();
                Check(image.Size==sample.Size&&image.GetPixel(9,13).R==255,"full resolution bitmap");
                using(var decoded=System.Drawing.Image.FromStream((Stream)data.GetData("PNG"))){
                    Check(decoded.Size==sample.Size,"PNG clipboard format");
                }
                wrote=true;
            });
            Check(wrote,"clipboard callback");
            stream.SetLength(0);
            sample.Save(stream,System.Drawing.Imaging.ImageFormat.Jpeg);
            Check(ImageCopy.Publish(stream.ToArray(),()=>true,data=>Check(data.ContainsImage(),"JPEG decode")),"JPEG clipboard");
        }
    }
    [STAThread] static void Main(){
        CheckImageCopy();
        TestMdns();
        file=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".json");
        try{
            var m=New();
            string scan="{\"action\":\"scan\"}";
            online["A"]="A";
            m.Update(scan);Check(m.Active.usb=="A","USB discovery");
            CheckWireless(m,scan);
            m.Update("{\"action\":\"wifi\",\"serial\":\"A\"}");
            Check(enables==1&&m.Active.Id==ip&&m.Active.usb=="A","confirmed enable and USB and Wi-Fi merge");
            online.Remove(ip);wlan="inet 192.168.1.3/24";
            var row=Row(m.Update(scan));
            Check((bool)row["wireless"]&&(string)row["wifi"]=="192.168.1.3:5555"&&(string)row["address"]=="192.168.1.3:5555"&&connects==2,"USB updates changed IP, TCP on with Android toggle off");
            online.Remove("192.168.1.3:5555");
            props="\n\n\n0";m.Update(scan);
            Check(connects==2,"skip saved address while disabled");
            props="5555\n\n\n0";wlan="inet 192.168.1.2/24";
            m.Update("{\"action\":\"connectUsbWifi\",\"serial\":\"A\"}");
            Check(enables==1&&m.Active.Id==ip,"connect existing listener without restarting adb");
            online.Clear();m=New();m.Update(scan);
            Check(m.Active.Id==ip,"restart reconnect");
            TestAddresses(m,scan);
            online["A"]="A";online[ip]="A";m=New();m.Update(scan);
            online.Clear();available="B";m=New();m.Update(scan);
            Check(m.Active==null,"IP reuse rejected");
            online.Clear();available="A";
            m.Update("{\"action\":\"pair\",\"pairing\":\"192.168.1.3:45670\",\"code\":\"123456\",\"address\":\""+ip2+"\"}");
            Check(paired&&m.Active.serial=="B"&&!File.ReadAllText(file).Contains("123456"),"pair and switch, code not persisted");
            m.Update("{\"action\":\"select\",\"serial\":\"A\"}");
            Check(m.Active.serial=="A","switch back");
            m.Update("{\"action\":\"pause\",\"serial\":\"A\"}");m.Update(scan);
            Check(m.Active==null&&!online.ContainsKey(ip),"pause survives polling");
            m.Update("{\"action\":\"rename\",\"serial\":\"B\",\"label\":\"Studio\"}");
            Check(File.ReadAllText(file).Contains("Studio"),"rename persisted");
            m.Update("{\"action\":\"remove\",\"serial\":\"A\"}");
            Check(!File.ReadAllText(file).Contains(ip)&&m.Active==null,"remove without implicit switch");
            m.Update("{\"action\":\"connect\",\"address\":\"192.168.1.3:45678\"}");
            Check(m.Active.serial=="B","manual connection");
            string reply=m.Update("{\"action\":\"connect\",\"address\":\"192.168.1.2:5555 -x\"}");
            Check(reply.Contains("IPv4"),"invalid address rejected");
        }finally{if(File.Exists(file))File.Delete(file);}
    }
}
