using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

public class Devices {
    public class Entry {
        public string serial, label, address, hostname;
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
        public bool? wireless;
        public string endpoint;
        public string Id {get{return wifi??usb;}}
    }
    readonly string file;
    readonly Func<string,string> adb;
    readonly Action<string,string> pair;
    readonly Func<string,string,string> discover;
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    readonly Dictionary<string,Link> online=new Dictionary<string,Link>();
    readonly Dictionary<string,DateTime> retries=new Dictionary<string,DateTime>();
    Store store;
    bool unauthorized,first;
    public volatile Link Active;
    public Devices(string path,Func<string,string> read,Action<string,string> pairing,Func<string,string,string> query=null){
        file=path;adb=read;pair=pairing;discover=query??Mdns.Query;
    }
    static bool Valid(string s){return s!=null&&Regex.IsMatch(s,@"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,95}\z")&&s!="unknown";}
    internal static bool Address(string s){
        if(s==null||!Regex.IsMatch(s,@"^\d{1,3}(\.\d{1,3}){3}:[0-9]{1,5}\z"))return false;
        string[] a=s.Split(':');IPAddress ip;
        if(!IPAddress.TryParse(a[0],out ip)||ip.ToString()!=a[0]||int.Parse(a[1])<1||int.Parse(a[1])>65535)return false;
        byte[] b=ip.GetAddressBytes();
        return b[0]==10||b[0]==192&&b[1]==168||b[0]==172&&b[1]>=16&&b[1]<=31;
    }
    static void Require(bool test,string msg){if(!test)throw new InvalidOperationException(msg);}
    static string Normalize(string raw,bool defaultPort=true){
        string s=(raw??"").Trim().ToLowerInvariant();
        if(defaultPort&&!s.Contains(":"))s+=":5555";
        if(Address(s))return s;
        var m=Regex.Match(s,@"^([a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.local)\.?:(\d{1,5})\z");
        Require(m.Success&&Port(m.Groups[2].Value)>0,"请填写局域网 IPv4 或 .local 主机名和有效端口");
        return m.Groups[1].Value+":"+Port(m.Groups[2].Value);
    }
    string ResolveName(string value){
        if(Address(value))return value;
        string[] parts=Normalize(value).Split(':');
        string result=discover(parts[0],null)+":"+parts[1];
        Require(Address(result),"未解析到局域网地址，请检查 .local 名称和 Wi-Fi");
        return result;
    }
    string Advertised(string serial){
        try{
            foreach(string line in adb("mdns services").Split('\n')){
                var fields=Regex.Split(line.Trim(),@"\s+");
                if(fields.Length!=3||!Mdns.Matches(fields[0],serial))continue;
                string type=fields[1].TrimEnd('.');
                if((type=="_adb._tcp"||type=="_adb-tls-connect._tcp")&&Address(fields[2]))return fields[2];
            }
        }catch(IOException){}
        var addr=discover(null,serial);
        return Address(addr)?addr:null;
    }
    string Detect(Entry entry,Link link){
        if(link!=null&&link.wireless==true&&Address(link.endpoint))return link.endpoint;
        if(!String.IsNullOrEmpty(entry.hostname)){
            try{return ResolveName(entry.hostname);}catch(InvalidOperationException){}
        }
        return Advertised(entry.serial);
    }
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
    static int Port(string value){
        int port;
        return int.TryParse(value,out port)&&port>0&&port<=65535?port:0;
    }
    static void ReadWireless(Link link,string[] info){
        // Missing/partial diagnostics must not turn into an "off" notification.
        if(info.Length<8||info.Last()!="done")return;
        int tcp=Port(info[3]==""?info[4]:info[3]),tls=Port(info[5]);
        if(tcp>0||tls>0||info[6]=="1")link.wireless=true;
        else if(info[6]=="0"&&info.Skip(3).Take(3).All(x=>x==""||x=="0"||x=="-1"))link.wireless=false;
        var ip=Regex.Match(string.Join("\n",info.Skip(7)),@"\binet\s+([0-9.]+)/");
        if(!ip.Success)return;
        int port=tcp>0?tcp:tls;
        if(port==0&&link.wireless!=true)port=5555;
        string addr=ip.Groups[1].Value+":"+port;
        if(Address(addr))link.endpoint=addr;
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
                bool wifi=Address(id)||id.Contains("_adb-tls-connect");
                string probe=wifi?"":"; getprop service.adb.tcp.port; getprop persist.adb.tcp.port; getprop service.adb.tls.port"+
                    "; settings get global adb_wifi_enabled; ip -4 addr show wlan0 2>/dev/null; echo done";
                var info=adb("-s "+id+" shell \"getprop ro.serialno; getprop ro.product.manufacturer; getprop ro.product.model"+probe+"\"").Replace("\r","").TrimEnd().Split('\n');
                if(info.Length<3||!Valid(info[0])||!info[1].StartsWith("pico",StringComparison.OrdinalIgnoreCase))continue;
                Link link;
                if(!online.TryGetValue(info[0],out link))
                    online[info[0]]=link=new Link{serial=info[0],model=info[2]};
                if(wifi){
                    if(link.wifi==null||Address(id))link.wifi=id;
                }else{
                    link.usb=id;
                    ReadWireless(link,info);
                }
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
        if(cmd.action=="connect"){
            string specified=Normalize(cmd.address);
            Connect(ResolveName(specified),null);
            Find(store.selected).hostname=Address(specified)?null:specified;Save();
            return "已连接";
        }
        if(cmd.action=="pair"){
            Require(Regex.IsMatch(cmd.code??"",@"^[0-9]{6}\z"),"请填写配对地址和六位配对码");
            pair(ResolveName(Normalize(cmd.pairing,false)),cmd.code);
            if(!String.IsNullOrEmpty(cmd.address)){
                try{
                    string specified=Normalize(cmd.address);
                    Connect(ResolveName(specified),null);
                    Find(store.selected).hostname=Address(specified)?null:specified;Save();
                    return "已配对并连接";
                }
                catch(Exception){return "配对成功，请核对无线调试主页的连接端口，再点连接";}
            }
            Scan();return "已配对，请在列表中选择设备或输入连接地址";
        }
        if(cmd.action=="wifi"||cmd.action=="connectUsbWifi"){
            Require(online.ContainsKey(id)&&online[id].usb!=null,"请先用 USB 连接并授权");
            var link=online[id];
            if(link.wifi!=null)return "无线连接已就绪";
            string usb=link.usb,addr=link.endpoint;
            if(link.wireless==true){
                Require(Address(addr),"请检查头显 Wi-Fi，或在添加无线设备中填写无线调试地址");
                Connect(addr,id);Select(id);return "无线连接已就绪";
            }
            Require(cmd.action=="wifi","无线调试状态已变化，请重新检测");
            Require(Address(addr),"请先让头显接入局域网 Wi-Fi");
            Require(adb("-s "+usb+" shell getprop ro.serialno")==id,"USB 设备已变化");
            Select(id);Find(id).address=addr;Save();
            adb("-s "+usb+" tcpip 5555");
            System.Threading.Thread.Sleep(1800);
            Connect(addr,id);return "无线连接已就绪";
        }
        Require(entry!=null,"请先选择设备");
        switch(cmd.action){
            case "address":
            case "detect":
                Link current;online.TryGetValue(id,out current);
                string manual=cmd.action=="address"?Normalize(cmd.address):null;
                string candidate=manual==null?Detect(entry,current):ResolveName(manual);
                Require(Address(candidate),"未发现该头显的无线服务，请检查无线调试、连接 USB 或修改地址");
                Connect(candidate,id);
                if(manual!=null)entry.hostname=Address(manual)?null:manual;
                entry.address=candidate;
                Select(id);
                return "已验证并连接 "+candidate;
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
        bool retry=link==null||(link.wifi==null&&link.wireless!=false);
        if(retry&&(Address(entry.address)||entry.hostname!=null)){
            DateTime after;
            if(!retries.TryGetValue(entry.serial,out after)||after<=DateTime.UtcNow){
                retries[entry.serial]=DateTime.UtcNow.AddSeconds(15);
                var target=Detect(entry,link);
                if(target==null&&link==null)target=entry.address;
                if(Address(target)){
                    try{Connect(target,entry.serial);}catch(IOException){}catch(InvalidOperationException){}
                }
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
                wifi=link==null?null:link.wifi,address=entry==null?null:entry.address,hostname=entry==null?null:entry.hostname,
                wireless=link==null?null:link.wireless,endpoint=link==null?null:link.endpoint};
        }).ToArray();
        return json.Serialize(new {kind="devices",selected=state.selected,active=Active==null?"":Active.serial,rows=rows,message=message,unauthorized=unauthorized});
    }
}
