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
