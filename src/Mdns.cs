using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

// Legacy unicast mDNS queries use an ephemeral source port, without owning 5353.
internal sealed class Mdns {
    const string Tcp="_adb._tcp.local", Tls="_adb-tls-connect._tcp.local";
    readonly Dictionary<string,string> hosts=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,Tuple<string,int>> endpoints=new Dictionary<string,Tuple<string,int>>(StringComparer.OrdinalIgnoreCase);

    static int Word(byte[] data,ref int pos){
        if(pos+2>data.Length)throw new InvalidDataException();
        return (data[pos++]<<8)|data[pos++];
    }
    static string Name(byte[] bytes,ref int pos){
        int i=pos,resume=-1;
        var name=new StringBuilder();
        for(int hops=0;hops<128&&i<bytes.Length;hops++){
            int n=bytes[i++];
            if(n==0){pos=resume<0?i:resume;return name.ToString();}
            if((n&192)==192&&i<bytes.Length){
                if(resume<0)resume=i+1;
                int pointer=((n&63)<<8)|bytes[i++];
                if(pointer>=i-2)throw new InvalidDataException();
                i=pointer;continue;
            }
            if(n>63||i+n>bytes.Length||name.Length+n>254)throw new InvalidDataException();
            if(name.Length>0)name.Append('.');
            name.Append(Encoding.UTF8.GetString(bytes,i,n));i+=n;
        }
        throw new InvalidDataException();
    }
    internal void Parse(byte[] packet){
        int pos=2;
        if((Word(packet,ref pos)&0x800f)!=0x8000)return;
        int questions=Word(packet,ref pos);
        int count=Word(packet,ref pos)+Word(packet,ref pos)+Word(packet,ref pos);
        if(questions>32||count>512)return;
        for(int i=0;i<questions;i++){Name(packet,ref pos);pos+=4;}
        for(int i=0;i<count;i++){
            string key=Name(packet,ref pos);
            int type=Word(packet,ref pos),kind=Word(packet,ref pos)&32767;
            int ttl=Word(packet,ref pos)|Word(packet,ref pos);
            int length=Word(packet,ref pos),end=pos+length;
            if(end>packet.Length)throw new InvalidDataException();
            if(kind==1&&ttl!=0){
                if(type==1&&length==4)
                    hosts[key]=new IPAddress(new[]{packet[pos],packet[pos+1],packet[pos+2],packet[pos+3]}).ToString();
                if(type==33&&length>=7){
                    pos+=4;
                    int port=Word(packet,ref pos);
                    string host=Name(packet,ref pos);
                    if(pos==end&&port>0)endpoints[key]=Tuple.Create(host,port);
                }
            }
            pos=end;
        }
    }
    internal string Result(string host,string serial){
        string ip;
        if(host!=null)return hosts.TryGetValue(host,out ip)?ip:null;
        foreach(var item in endpoints){
            string key=item.Key;
            foreach(string suffix in new[]{Tcp,Tls}){
                if(!key.EndsWith("."+suffix,StringComparison.OrdinalIgnoreCase))continue;
                string instance=key.Substring(0,key.Length-suffix.Length-1);
                if(Matches(instance,serial)&&hosts.TryGetValue(item.Value.Item1,out ip))
                    return ip+":"+item.Value.Item2;
            }
        }
        return null;
    }
    internal static bool Matches(string instance,string serial){
        return instance.Equals("adb-"+serial,StringComparison.OrdinalIgnoreCase)||
            instance.StartsWith("adb-"+serial+"-",StringComparison.OrdinalIgnoreCase);
    }
    static byte[] Question(string name,int type){
        var data=new List<byte>{0,0,0,0,0,1,0,0,0,0,0,0};
        foreach(string part in name.Split('.')){
            data.Add((byte)part.Length);data.AddRange(Encoding.ASCII.GetBytes(part));
        }
        data.AddRange(new byte[]{0,0,(byte)type,0,1});
        return data.ToArray();
    }
    internal static string Query(string host,string serial){
        var answers=new Mdns();
        var sockets=new List<Socket>();
        try{
            var dest=new IPEndPoint(IPAddress.Parse("224.0.0.251"),5353);
            var queries=host!=null?new[]{Question(host,1)}:new[]{Question(Tcp,12),Question(Tls,12)};
            foreach(var net in NetworkInterface.GetAllNetworkInterfaces()){
                if(net.OperationalStatus!=OperationalStatus.Up||!net.SupportsMulticast||net.NetworkInterfaceType==NetworkInterfaceType.Loopback)continue;
                foreach(var u in net.GetIPProperties().UnicastAddresses){
                    if(u.Address.AddressFamily!=AddressFamily.InterNetwork||!Devices.Address(u.Address+":5353"))continue;
                    try{
                        var socket=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);
                        sockets.Add(socket);
                        socket.Bind(new IPEndPoint(u.Address,0));
                        socket.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastInterface,u.Address.GetAddressBytes());
                        socket.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastTimeToLive,255);
                        foreach(var q in queries)socket.SendTo(q,dest);
                    }catch(SocketException){}
                }
            }
            var watch=Stopwatch.StartNew();
            byte[] buffer=new byte[9000];
            while(sockets.Count>0&&watch.ElapsedMilliseconds<850){
                var ready=new List<Socket>(sockets);
                Socket.Select(ready,null,null,100000);
                foreach(var socket in ready){
                    EndPoint from=new IPEndPoint(IPAddress.Any,0);
                    int n=socket.ReceiveFrom(buffer,ref from);
                    if(((IPEndPoint)from).Port!=5353)continue;
                    try{answers.Parse(buffer.Take(n).ToArray());}catch(InvalidDataException){continue;}
                    string result=answers.Result(host,serial);
                    if(result!=null)return result;
                }
            }
        }catch(SocketException){}catch(NetworkInformationException){}
        finally{foreach(var socket in sockets)socket.Dispose();}
        return null;
    }
}
