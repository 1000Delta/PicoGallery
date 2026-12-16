using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

public class Devices {
    public class Entry {
        public string serial, label, address;
        public bool paused;
    }
    public class Store {
        public string selected="";
        public List<Entry> saved=new List<Entry>();
    }
    public class Command {
        public string action, serial, label, address, pairing, code;
    }
    public class Link {
        public string serial, usb, wifi, model;
        public string Id {get{return wifi??usb;}}
    }
    readonly string file;
    readonly Func<string,string> adb;
    readonly Action<string,string> pair;
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    readonly Dictionary<string,Link> online=new Dictionary<string,Link>();
    readonly Dictionary<string,DateTime> retries=new Dictionary<string,DateTime>();
    Store store;
    bool unauthorized,first;
    public volatile Link Active;
    public Devices(string path,Func<string,string> read,Action<string,string> pairing){
        file=path;adb=read;pair=pairing;
    }
    static bool Valid(string s){return s!=null&&Regex.IsMatch(s,@"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,95}\z")&&s!="unknown";}
    static bool Address(string s){
        if(s==null||!Regex.IsMatch(s,@"^\d{1,3}(\.\d{1,3}){3}:[0-9]{1,5}\z"))return false;
        string[] a=s.Split(':');IPAddress ip;
        if(!IPAddress.TryParse(a[0],out ip)||ip.ToString()!=a[0]||int.Parse(a[1])<1||int.Parse(a[1])>65535)return false;
        byte[] b=ip.GetAddressBytes();
        return b[0]==10||b[0]==192&&b[1]==168||b[0]==172&&b[1]>=16&&b[1]<=31;
    }
    static void Require(bool test,string msg){if(!test)throw new InvalidOperationException(msg);}
    Entry Find(string serial){return store.saved.Find(x=>x.serial==serial);}
    void Load(){
        if(store!=null)return;
        first=!File.Exists(file);
        var next=first?new Store():json.Deserialize<Store>(File.ReadAllText(file));
        Require(next!=null&&next.saved!=null&&next.saved.All(x=>x!=null&&Valid(x.serial)),"设备配置无效，请检查 devices.json");
        store=next;
    }
    void Save(){
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string temp=file+"."+Guid.NewGuid().ToString("N");
        File.WriteAllText(temp,json.Serialize(store));
        if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
        first=false;
    }
    void Scan(){
        online.Clear(); unauthorized=false;
        foreach(var line in adb("devices").Split('\n')){
            var p=line.Trim().Split('\t');
            if(p.Length!=2)continue;
            if(p[1]=="unauthorized")unauthorized=true;
            string id=p[0];
            if(p[1]!="device"||(!Valid(id)&&!Address(id)))continue;
            try{
                var info=adb("-s "+id+" shell \"getprop ro.serialno; getprop ro.product.manufacturer; getprop ro.product.model\"").Replace("\r","").Split('\n');
                if(info.Length<3||!Valid(info[0])||!info[1].StartsWith("pico",StringComparison.OrdinalIgnoreCase))continue;
                Link link;
                if(!online.TryGetValue(info[0],out link))
                    online[info[0]]=link=new Link{serial=info[0],model=info[2]};
                if(Address(id)||id.Contains("_adb-tls-connect")){
                    if(link.wifi==null||Address(id))link.wifi=id;
                }else link.usb=id;
            }catch(IOException){}
        }
    }
    void Select(string serial){
        var entry=Find(serial);
        if(entry==null){
            Require(online.ContainsKey(serial),"头显已离线，请重新连接");
            entry=new Entry{serial=serial,label="PICO "+online[serial].model};
            store.saved.Add(entry);
        }
        entry.paused=false;store.selected=serial;retries.Remove(serial);
        Save();
    }
    void Connect(string addr,string expected){
        Require(Address(addr),"请输入局域网 IPv4 地址和端口，如 192.168.1.20:5555");
        adb("connect "+addr);
        Scan();
        string serial=adb("-s "+addr+" shell getprop ro.serialno");
        Require(online.ContainsKey(serial)&&adb("-s "+addr+" shell getprop ro.product.manufacturer").StartsWith("pico",StringComparison.OrdinalIgnoreCase),"未找到已授权的 PICO，请在头显确认授权");
        Require(expected==null||expected==serial,"该地址对应其他设备，已停止切换");
        online[serial].wifi=addr;
        if(expected==null)Select(serial);
    }
    string Apply(Command cmd){
        string id=cmd.serial??"";
        var entry=Find(id);
        if(cmd.action=="scan")return "";
        if(cmd.action=="select"){Select(id);return "已选择设备";}
        if(cmd.action=="connect"){Connect(cmd.address,null);return "已连接";}
        if(cmd.action=="pair"){
            Require(Address(cmd.pairing)&&Regex.IsMatch(cmd.code??"",@"^[0-9]{6}\z"),"请填写配对地址和六位配对码");
            pair(cmd.pairing,cmd.code);
            if(!String.IsNullOrEmpty(cmd.address)){
                try{Connect(cmd.address,null);return "已配对并连接";}
                catch(Exception){return "配对成功，请核对无线调试主页的连接端口，再点连接";}
            }
            Scan();return "已配对，请在列表中选择设备或输入连接地址";
        }
        if(cmd.action=="wifi"){
            Require(online.ContainsKey(id)&&online[id].usb!=null,"请先用 USB 连接并授权");
            string usb=online[id].usb;
            var m=Regex.Match(adb("-s "+usb+" shell ip -4 addr show wlan0"),@"inet ([0-9.]+)/");
            string addr=m.Groups[1].Value+":5555";
            Require(Address(addr),"请先让头显接入局域网 Wi-Fi");
            Require(adb("-s "+usb+" shell getprop ro.serialno")==id,"USB 设备已变化");
            Select(id);Find(id).address=addr;Save();
            adb("-s "+usb+" tcpip 5555");
            System.Threading.Thread.Sleep(1800);
            Connect(addr,id);return "无线连接已就绪";
        }
        Require(entry!=null,"请先选择设备");
        switch(cmd.action){
            case "rename":
                string label=(cmd.label??"").Trim();
                Require(label.Length>0&&label.Length<=32,"设备名称需为 1 到 32 个字符");
                entry.label=label;break;
            case "pause":
                entry.paused=true;Save();
                if(online.ContainsKey(id)&&online[id].wifi!=null)adb("disconnect "+online[id].wifi);
                Scan();break;
            case "remove":
                store.saved.Remove(entry);if(store.selected==id)store.selected="";break;
            default:throw new InvalidOperationException("未知操作");
        }
        Save();
        return cmd.action=="remove"?"已移除本机记录，头显授权未撤销":"已更新";
    }
    void Resolve(){
        if(first&&online.Count==1&&!unauthorized)Select(online.Keys.First());
        var entry=Find(store.selected);
        if(entry==null||entry.paused){Active=null;return;}
        Link link;
        online.TryGetValue(entry.serial,out link);
        if((link==null||link.wifi==null)&&Address(entry.address)){
            DateTime after;
            if(!retries.TryGetValue(entry.serial,out after)||after<=DateTime.UtcNow){
                retries[entry.serial]=DateTime.UtcNow.AddSeconds(15);
                try{Connect(entry.address,entry.serial);}catch(Exception){}
                online.TryGetValue(entry.serial,out link);
            }
        }
        if(link!=null&&Address(link.wifi)&&entry.address!=link.wifi){
            entry.address=link.wifi;Save();
        }
        if(Active==null||link==null||Active.serial!=link.serial||Active.Id!=link.Id)Active=link;
    }
    public string Update(string request){
        string message="";
        try{
            Load();Scan();
            try{message=Apply(json.Deserialize<Command>(request));}
            catch(IOException){message="连接失败，请核对地址、端口和头显授权";}
            finally{Resolve();}
        }catch(InvalidOperationException ex){message=ex.Message;}
        catch(Exception){Active=null;message="连接失败，请检查 ADB、网络和头显授权";}
        var state=store??new Store();
        var rows=state.saved.Select(x=>x.serial).Union(online.Keys).Select(id=>{
            var entry=state.saved.Find(x=>x.serial==id);
            Link link;online.TryGetValue(id,out link);
            return new {serial=id,label=entry==null?"PICO "+link.model:entry.label,saved=entry!=null,
                paused=entry!=null&&entry.paused,usb=link!=null&&link.usb!=null,
                wifi=link==null?null:link.wifi,address=entry==null?null:entry.address};
        }).ToArray();
        return json.Serialize(new {kind="devices",selected=state.selected,active=Active==null?"":Active.serial,rows=rows,message=message,unauthorized=unauthorized});
    }
}
