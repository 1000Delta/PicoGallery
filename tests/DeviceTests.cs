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
    static string Adb(string args){
        if(args=="devices")return string.Join("\n",online.Keys.Select(x=>x+"\tdevice"));
        if(args=="connect "+ip)online[ip]=available;
        if(args=="connect "+ip2)online[ip2]="B";
        if(args.StartsWith("disconnect "))online.Remove(args.Split(' ')[1]);
        if(args.StartsWith("-s ")){
            string id=online[args.Split(' ')[1]];
            if(args.Contains(";"))return id+"\nPico\nB3110";
            if(args.EndsWith("manufacturer"))return "Pico";
            if(args.EndsWith("ro.serialno"))return id;
            if(args.Contains("addr show"))return "inet 192.168.1.2/24";
        }
        return "";
    }
    static void Check(bool ok,string title){
        if(!ok)throw new Exception(title);Console.WriteLine("PASS "+title);
    }
    static string file;
    static Devices New(){return new Devices(file,Adb,(ip,code)=>{paired=code=="123456";});}
    static void Main(){
        file=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".json");
        try{
            var m=New();
            string scan="{\"action\":\"scan\"}";
            online["A"]="A";
            m.Update(scan);Check(m.Active.usb=="A","USB discovery");
            m.Update("{\"action\":\"wifi\",\"serial\":\"A\"}");
            Check(m.Active.Id==ip&&m.Active.usb=="A","USB and Wi-Fi merge");
            online.Clear();m=New();m.Update(scan);
            Check(m.Active.Id==ip,"restart reconnect");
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
