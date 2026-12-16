using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Drawing;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: System.Reflection.AssemblyTitle("PicoGallery")]
[assembly: System.Reflection.AssemblyProduct("PicoGallery")]
class Gallery : Form {

    static readonly string Adb=FindAdb();
    static string FindAdb(){
        var sdk=Environment.GetEnvironmentVariable("ANDROID_HOME")??Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT");
        var folders=new List<string>{
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Android\Sdk\platform-tools")
        };
        if(!String.IsNullOrWhiteSpace(sdk))folders.Insert(0,Path.Combine(sdk,"platform-tools"));
        folders.AddRange((Environment.GetEnvironmentVariable("PATH")??"").Split(';'));
        foreach(var dir in folders){
            string folder=dir.Trim().Trim('"');
            if(!Path.IsPathRooted(folder))continue;
            string path=Path.Combine(folder,"adb.exe");
            if(File.Exists(path))return path;
        }
        return null;
    }
    static readonly Regex NameRule=new Regex(@"^(Screenshot_[0-9._-]+\.(jpeg|jpg|png)|ScreenRecording_[0-9._-]+\.mp4)\z");
    static readonly string Prefix="/"+Guid.NewGuid().ToString("N")+"/";
    static string origin;
    static readonly Devices manager=new Devices(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PicoGallery","devices.json"),Read,Pair);
    static readonly System.Threading.SemaphoreSlim queue=new System.Threading.SemaphoreSlim(1);
    static void Pair(string address,string code){
        using(var p=Process.Start(new ProcessStartInfo(Adb,"pair "+address){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true})){
            var output=p.StandardOutput.ReadToEndAsync();
            p.StandardError.ReadToEndAsync();
            p.StandardInput.WriteLine(code);p.StandardInput.Close();
            if(!p.WaitForExit(15000)){p.Kill();throw new IOException();}
            if(p.ExitCode!=0||!output.Result.Contains("Successfully paired"))
                throw new InvalidOperationException("配对失败，请重新获取配对码并核对端口");
        }
    }
    static async void HandleMessage(CoreWebView2 core,CoreWebView2WebMessageReceivedEventArgs e,string url){
        if(e.Source!=url)return;
        string msg;
        try{msg=e.TryGetWebMessageAsString();}catch(Exception){return;}
        if(msg.StartsWith("copy|")&&probe==null){
            var parts=msg.Split('|');
            if(parts.Length!=3||!IsScreenshot(parts[1]))return;
            var link=manager.Active;
            bool copied=false;
            try{
                if(link!=null&&link.serial==parts[2]){
                    copied=await ImageCopy.Copy(url+link.serial+"/"+parts[1],
                        ()=>!view.IsDisposed&&core.Source==url&&manager.Active==link);
                }
            }catch(Exception){copied=false;}
            if(!view.IsDisposed&&core.Source==url)
                core.PostWebMessageAsString((copied?"copied|":"copyFailed|")+parts[1]+"|"+parts[2]);
            return;
        }
        if(!msg.StartsWith("devices|")){HandleDelete(core,e,url);return;}
        if(probe!=null&&msg!="devices|{\"action\":\"scan\"}")return;
        await queue.WaitAsync();
        try{
            string reply=await Task.Run(()=>manager.Update(msg.Substring(8)));
            if(!view.IsDisposed&&core.Source==url)core.PostWebMessageAsJson(reply);
        }finally{queue.Release();}
    }
    static string Guard(Devices.Link link){
        return "test $(getprop ro.serialno) = "+link.serial+" && ";
    }
    static readonly TcpListener server=new TcpListener(IPAddress.Loopback,0);
    static WebView2 view;
    static bool dpiCheck;
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool AreDpiAwarenessContextsEqual(IntPtr a,IntPtr b);
    static string probe;
    static Gallery window;
    static string Dir(string n){return "/sdcard/DCIM/"+(n.EndsWith(".mp4")?"ScreenRecording/":"Screenshots/");}
    static bool deleting;
    static bool IsScreenshot(string name){
        return name.StartsWith("Screenshot_",StringComparison.Ordinal)&&NameRule.IsMatch(name);
    }
    static bool DeleteScreenshot(Devices.Link link,string name,long size,long time){
        if(!IsScreenshot(name)||size<=0||time<=0||time%1000!=0||link==null)return false;
        string path=Dir(name)+name;
        // One shell session binds the identity check and the operation to one transport.
        string check=Guard(link)+"test -f "+path+" && test ! -L "+path+
            " && test $(stat -c %s:%Y "+path+") = "+size+":"+(time/1000);
        return Read("-s "+link.Id+" shell \"if "+check+" && unlink "+path+
            " && test ! -e "+path+"; then echo removed; else echo unchanged; fi\"")=="removed";
    }
    static async void HandleDelete(CoreWebView2 core,CoreWebView2WebMessageReceivedEventArgs e,string url){
        if(deleting||e.Source!=url||probe!=null)return;
        string[] a;
        try{a=e.TryGetWebMessageAsString().Split('|');}catch(Exception){return;}
        long size,time;
        if(a.Length!=5||a[0]!="delete"||!IsScreenshot(a[1])||
           !long.TryParse(a[2],out size)||!long.TryParse(a[3],out time))return;
        var link=manager.Active;
        string name=a[1],result="cancel";
        if(link==null||link.serial!=a[4]){core.PostWebMessageAsString("failed|"+name);return;}
        deleting=true;
        try{
            if(MessageBox.Show(window,"从头显 "+link.serial+" 永久删除这张截图？\n\n"+name+
                "\n\n删除后无法撤销。电脑上已下载的副本会保留。","删除头显截图",
                MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                result=await Task.Run(()=>manager.Active==link&&DeleteScreenshot(link,name,size,time))?"removed":"failed";
            }
        }catch(Exception){result="failed";}
        finally{deleting=false;}
        if(!view.IsDisposed&&core.Source==url)core.PostWebMessageAsString(result+"|"+name);
    }
    static Process Run(string args){
        return Process.Start(new ProcessStartInfo(Adb,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true});
    }
    static string Read(string args){
        using(var p=Run(args)){
            var result=p.StandardOutput.ReadToEndAsync();
            p.StandardError.ReadToEndAsync();
            if(!p.WaitForExit(3500)){p.Kill();throw new IOException();}
            if(p.ExitCode!=0)throw new IOException();
            return result.Result.Trim();
        }
    }
    static string ListFiles(Devices.Link link){
        string result=Read("-s "+link.Id+" shell \""+Guard(link)+"{ stat -c '%s %Y %n' /sdcard/DCIM/Screenshots/* /sdcard/DCIM/ScreenRecording/* 2>/dev/null; true; }\"");
        var rows=new List<string>();
        foreach(string line in result.Split('\n')){
            var a=line.Trim().Split(' ');
            long size,t;
            if(a.Length!=3||!long.TryParse(a[0],out size)||!long.TryParse(a[1],out t)||size<=0)continue;
            string n=Path.GetFileName(a[2]);
            if(NameRule.IsMatch(n)&&a[2]==Dir(n)+n)rows.Add("[\""+n+"\","+size+","+(t*1000)+"]");
        }
        return "["+string.Join(",",rows)+"]";
    }
    static void Header(Stream s,string status,string mime,long length,string extra=""){
        var bytes=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+"\r\nContent-Type: "+mime+"\r\nContent-Length: "+length+
            "\r\nConnection: close\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Frame-Options: DENY\r\nX-Content-Type-Options: nosniff\r\n"+extra+"\r\n");
        s.Write(bytes,0,bytes.Length);
    }
    static void Serve(TcpClient c){
        using(c)try{
            c.ReceiveTimeout=4000;c.SendTimeout=15000;
            var s=c.GetStream();
            var buf=new byte[65536];int used=0;
            while(used<16384){
                int b=s.ReadByte();if(b<0)return;buf[used++]=(byte)b;
                if(used>=4&&b==10&&buf[used-2]==13&&buf[used-3]==10&&buf[used-4]==13)break;
            }
            string[] lines=Encoding.ASCII.GetString(buf,0,used).Split(new[]{"\r\n"},StringSplitOptions.None);
            var req=lines[0].Split(' ');
            if(req.Length!=3||!(req[0]=="GET"||req[0]=="HEAD")||!req[1].StartsWith(Prefix,StringComparison.Ordinal)
                ||!lines.Any(x=>x.Equals("Host: "+origin,StringComparison.OrdinalIgnoreCase))){
                Header(s,"404 Not Found","text/plain",0);return;
            }
            bool head=req[0]=="HEAD";
            string name=req[1].Substring(Prefix.Length);
            var link=manager.Active;
            if(name!=""){
                if(link==null||!name.StartsWith(link.serial+"/",StringComparison.Ordinal)){
                    Header(s,"409 Conflict","text/plain",0);return;
                }
                name=name.Substring(link.serial.Length+1);
            }
            if(name==""||name=="list"){
                byte[] data;
                try{
                    if(name==""){
                        using(var reader=new StreamReader(typeof(Gallery).Assembly.GetManifestResourceStream("index.html")))
                            {string html=reader.ReadToEnd();
                            using(var ui=new StreamReader(typeof(Gallery).Assembly.GetManifestResourceStream("devices.html")))
                                html=html.Replace("<!--devices-->",ui.ReadToEnd());
                             if(probe!=null)html=html.Replace("preload=\"metadata\"","preload=\"none\"");data=Encoding.UTF8.GetBytes(html);}
                    }else data=Encoding.UTF8.GetBytes(ListFiles(link));
                }catch(Exception){Header(s,"503 Unavailable","text/plain",0);return;}
                Header(s,"200 OK",name==""?"text/html; charset=utf-8":"application/json",data.Length,
                    "X-Transport: "+(link==null||link.wifi==null?"USB":"Wi-Fi")+"\r\n");
                if(!head)s.Write(data,0,data.Length);return;
            }
            string id=link.Id;
            if(!NameRule.IsMatch(name)||id==null){Header(s,"404 Not Found","text/plain",0);return;}
            string path=Dir(name)+name;
            long size=long.Parse(Read("-s "+id+" shell \""+Guard(link)+"stat -c %s "+path+"\""));
            long start=0,end=size-1;
            string range=lines.FirstOrDefault(x=>x.StartsWith("Range:",StringComparison.OrdinalIgnoreCase));
            string extra="Accept-Ranges: bytes\r\n";
            if(range!=null){
                var m=Regex.Match(range,@"^Range:\s*bytes=(\d*)-(\d*)$",RegexOptions.IgnoreCase);
                long a,b;
                if(!m.Success)start=size;
                else if(m.Groups[1].Length==0)start=long.TryParse(m.Groups[2].Value,out b)?Math.Max(0,size-b):size;
                else if(!long.TryParse(m.Groups[1].Value,out a))start=size;
                else {start=a;if(m.Groups[2].Length>0)end=long.TryParse(m.Groups[2].Value,out b)?Math.Min(end,b):-1;}
                if(start>end){Header(s,"416 Invalid Range","text/plain",0,"Content-Range: bytes */"+size+"\r\n");return;}
                extra+="Content-Range: bytes "+start+"-"+end+"/"+size+"\r\n";
            }
            long left=end-start+1;
            Header(s,range==null?"200 OK":"206 Partial Content",name.EndsWith(".mp4")?"video/mp4":name.EndsWith(".png")?"image/png":"image/jpeg",left,extra);
            if(head)return;
            using(var proc=Run("-s "+id+" exec-out \""+Guard(link)+"dd if="+path+" bs=65536 iflag=skip_bytes,count_bytes skip="+start+" count="+left+" status=none 2>/dev/null\"")){
                try{
                    while(left>0){
                        int n=proc.StandardOutput.BaseStream.Read(buf,0,(int)Math.Min(left,buf.Length));
                        if(n==0)break;
                        s.Write(buf,0,n);left-=n;
                    }
                }finally{if(!proc.HasExited)proc.Kill();}
            }
        }catch(Exception ex){if(probe!=null)File.AppendAllText(probe+".log",ex.Message+"\n");}
    }
    static async Task Listen(){
        while(true){
            var client=await server.AcceptTcpClientAsync().ConfigureAwait(false);
            System.Threading.ThreadPool.QueueUserWorkItem(state=>Serve((TcpClient)state),client);
        }
    }
    static void Finish(string result){
        File.WriteAllText(probe,result);
        Application.ExitThread();
    }
    static async void Boot(){
        try{
            server.Start();
            origin=server.LocalEndpoint.ToString();
            Task listener=Listen();
            string url="http://"+origin+Prefix;
            if(probe!=null)Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS","--disable-background-media-suspend --disable-renderer-backgrounding --disable-backgrounding-occluded-windows --disable-background-timer-throttling");
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PicoGallery",probe==null?"WebView":"CheckWebView"));
            await view.EnsureCoreWebView2Async(env);
            var core=view.CoreWebView2;
            if(dpiCheck){
                core.NavigationCompleted+=async(o,e)=>{
                    string ratio=await core.ExecuteScriptAsync("window.devicePixelRatio");
                    bool pm=AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(window.Handle),new IntPtr(-4));
                    Finish("PerMonitorV2="+pm+" WinForms="+window.DeviceDpi+" WebView2="+ratio+
                        " Zoom="+view.ZoomFactor+" Window="+window.Size+" Client="+window.ClientSize+" View="+view.Size);
                };
                core.NavigateToString("<!doctype html><title>DPI</title>");
                return;
            }
            core.Settings.AreDefaultContextMenusEnabled=false;
            core.Settings.IsStatusBarEnabled=false;
            core.Settings.AreDevToolsEnabled=false;
            core.NavigationStarting+=(o,e)=>{if(e.Uri!=url)e.Cancel=true;};
            core.NewWindowRequested+=(o,e)=>e.Handled=true;
            core.WebMessageReceived+=(o,e)=>HandleMessage(core,e,url);
            if(probe!=null){
                core.NavigationCompleted+=async(o,e)=>{
                    try{
                        string report="";
                        await core.ExecuteScriptAsync(@"(async()=>{
                            try {
                                for(let i=0;i<50&&!active;i++)await new Promise(r=>setTimeout(r,100)); const items=await (await fetch(media('list'))).json();
                                const pic=items.find(x=>x[0].endsWith('jpeg'));
                                const movie=items.filter(x=>x[0].endsWith('mp4')).sort((a,b)=>a[1]-b[1])[0];
                                window.result='fetching';const raw=await (await fetch(media(pic[0]))).arrayBuffer();
                                window.result='image bytes '+raw.byteLength;
                                const img=await createImageBitmap(new Blob([raw],{type:'image/jpeg'}));
                                window.result+=' width '+img.width;
                                const v=document.createElement('video');window.testVideo=v;document.body.append(v);v.muted=true;v.preload='auto';
                                const wait=event=>new Promise((ok,fail)=>{v.addEventListener(event,ok,{once:true});v.onerror=()=>fail(Error(v.error.message))});
                                const r=await fetch(media(movie[0]),{headers:{Range:'bytes=100-299'}});window.result+=' range '+r.status+' '+(await r.arrayBuffer()).byteLength;
                                for(const row of [pic,movie]){
                                    const data=await (await fetch(media(row[0]))).arrayBuffer();
                                    if(data.byteLength!==row[1])throw Error('size');
                                    window.result+=' bytes '+data.byteLength;
                                }
                                const ready=wait('loadedmetadata');v.src=media(movie[0]);v.onprogress=()=>window.testProgress=v.readyState;v.load();v.play().catch(e=>window.result+=e.message);await ready;
                                window.result+=' video '+v.videoWidth;
                                const seek=wait('seeked');v.currentTime=v.duration*.55;await seek;
                                window.result+=' seek '+v.currentTime;
                                window.result+=' OK';
                            }catch(e){window.result+=' error '+e.message}
                        })()");
                        for(int i=0;i<40;i++){
                            await Task.Delay(500);
                            report=await core.ExecuteScriptAsync("JSON.stringify([document.querySelector('#status')?.textContent,document.querySelectorAll('article a[download]').length,window.result,window.testVideo?.networkState,window.testVideo?.readyState])");
                            if(report.Contains(" OK")||report.Contains(" error "))break;
                        }
                        Finish(report);
                    }catch(Exception ex){Finish(ex.ToString());}
                };
            }
            core.Navigate(url);
        }catch(Exception ex){
            if(probe!=null)Finish(ex.ToString());
            else{MessageBox.Show(ex.Message,"PicoGallery");window.Close();}
        }
    }
    internal static void StartGallery(string[] args){
        dpiCheck=args.Length==1&&args[0]=="--check-dpi";
        if(dpiCheck||args.Length==1&&args[0]=="--check")probe=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,dpiCheck?"dpi.txt":"check.txt");
        Application.EnableVisualStyles();
        if(Adb==null&&probe==null){
            MessageBox.Show("未找到 adb.exe。请安装 Android SDK Platform-Tools，将 platform-tools 文件夹加入 PATH 后重新启动。","PicoGallery");
            return;
        }
        window=new Gallery{Text="PicoGallery",StartPosition=FormStartPosition.CenterScreen,BackColor=Color.FromArgb(16,19,23)};
        window.AutoScaleMode=AutoScaleMode.Dpi;
        var area=Screen.FromControl(window).WorkingArea;
        window.MinimumSize=window.LogicalToDeviceUnits(new Size(580,480));
        var preferred=window.LogicalToDeviceUnits(new Size(1200,820));
        window.Size=new Size(Math.Min(preferred.Width,area.Width*95/100),Math.Min(preferred.Height,area.Height*95/100));
        view=new WebView2();
        window.Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        view.Dock=DockStyle.Fill;view.DefaultBackgroundColor=window.BackColor;window.Controls.Add(view);
        if(probe==null){window.Shown+=(o,e)=>Boot();Application.Run(window);}
        else{
            var parentHandle=window.Handle;var handle=view.Handle;
            window.BeginInvoke(new Action(Boot));Application.Run();
        }
        view.Dispose();server.Stop();
    }
}
