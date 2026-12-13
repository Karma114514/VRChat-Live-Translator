// Isolated Windows Forms performance probe. Run against a local build, with no real I/O providers.
// Compile x64 using Framework64 csc /r:System.Net.Http.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll
// Usage: PerformanceProbe.exe path\VRChatTranslator.exe samples.csv [minutes, 0 for stress only, or --check-ui]
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Globalization;

static class PerformanceProbe {
    const BindingFlags All=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,int flags,int access,IntPtr attributes);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetThreadDesktop(IntPtr handle);
    [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process,int flag);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int message,IntPtr w,IntPtr l);
    sealed class Offline : HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken t) {
            throw new InvalidOperationException("No network in the performance probe");
        }
    }
    static Assembly build;
    static Type App(string name) {return build.GetType("VrLanguage."+name,true);}
    static object Make(string name,params object[] args) {return Activator.CreateInstance(App(name),All&~BindingFlags.Static,null,args,null);}
    static void Put(object obj,string field,object data) {obj.GetType().GetField(field,All).SetValue(obj,data);}
    static object Read(object obj,string field) {return obj.GetType().GetField(field,All).GetValue(obj);}
    static object Call(object obj,string name,params object[] args) {return obj.GetType().GetMethod(name,All).Invoke(obj,args);}
    static readonly Process proc=Process.GetCurrentProcess();
    static readonly Stopwatch elapsed=new Stopwatch();
    static StreamWriter log;
    static double lastTime,lastCpu;
    static int result,number;
    static object history,panel,lang,pending,ready;
    static byte[] noise=new byte[4800],silence=new byte[4800];
    static Form window;
    static void Sample(string phase,int operations,bool collect=false) {
        if(collect) {GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();}
        proc.Refresh();
        double time=elapsed.Elapsed.TotalSeconds,cpu=proc.TotalProcessorTime.TotalSeconds;
        double load=100*(cpu-lastCpu)/(Math.Max(.001,time-lastTime)*Environment.ProcessorCount);
        log.WriteLine(String.Format(CultureInfo.InvariantCulture,"{0},{1},{2:F3},{3:F4},{4:F3},{5:F2},{6:F2},{7:F2},{8},{9},{10},{11},{12},{13},{14}",
            phase,operations,time,cpu,load,proc.PrivateMemorySize64/1048576.0,proc.WorkingSet64/1048576.0,GC.GetTotalMemory(false)/1048576.0,
            proc.Threads.Count,proc.HandleCount,GetGuiResources(proc.Handle,0),GetGuiResources(proc.Handle,1),GC.CollectionCount(0),GC.CollectionCount(1),GC.CollectionCount(2)));
        lastTime=time;lastCpu=cpu;
        if(proc.PrivateMemorySize64>1200L*1024*1024||GetGuiResources(proc.Handle,0)>4000||GetGuiResources(proc.Handle,1)>4000)
            throw new Exception("Resource safety limit reached");
    }
    static void Reply(int index) {
        Call(window,"InvalidatePending");
        Call(window,"ApplyDetectedText",0,"We can go upstairs "+index,"On peut monter "+index,false,false,null,null,false);
        Call(window,"UpdateActions");
    }
    static void Hear() {
        var line=Make("ListenSession+Line",++number,DateTime.Now,"On y va "+number,0d,lang,"",0d,pending,number%3+1,"","fr",false,false);
        Call(history,"UpdateListening",1,line);
        Call(history,"UpdateListening",1,Call(line,"WithResult","Let's go "+number,0d,ready));
    }
    static void Draw() {Call(panel,"DrawFrame",Call(window,"SnapshotVr"));}
    static void Audio() {
        var turn=Make("HandsFreeTurn",Read(window,"listeningReference"));
        for(int j=0;j<15;j++)Call(turn,"Observe",j<8?noise:silence);
        if(((byte[])Call(turn,"Wave")).Length<10000)throw new Exception("Missing synthetic speech");
    }
    static void Shot(int index) {
        using(var bitmap=new Bitmap(1280,720)) {
            using(var g=Graphics.FromImage(bitmap)) {
                g.Clear(Color.FromArgb(32,54,72));
                g.DrawString("Meeting point "+index,SystemFonts.DefaultFont,Brushes.White,135,100);
            }
            var png=(byte[])App("VrCaptureInput").GetMethod("Freeze",All).Invoke(null,new object[]{bitmap});
            var cap=Make("VrCaptureInput",png,null,null,new RectangleF(0,0,1,1));
            var blocks=Array.CreateInstance(App("VrCaptureBlock"),1);
            blocks.SetValue(Make("VrCaptureBlock","Meeting point","Rendez-vous",false,false,new[]{100,120,280,190},null,null),0);
            var shot=Make("VrCaptureResult",blocks,"en","",cap,null,null);
            Call(panel,"OpenCaptureResult",shot,(int)Call(history,"AddScreenshot",shot,"fr"));
            Draw();
            Call(panel,"CloseCapture");
        }
    }
    static void Drawer() {Call(window,"ToggleTranslationDrawer");Call(window,"CloseTranslationDrawer",false);}
    static void History() {Call(window,"ToggleDesktopHistory");Call(window,"ToggleDesktopHistory");}
    static async Task Block(string name,int count,Action<int> op) {
        Sample(name+"_start",0,true);
        for(int k=1;k<=count;k++) {
            op(k);
            if(k%10==0)await Task.Delay(12);
            if(k%(count/4)==0)Sample(name,k);
        }
        await Task.Delay(500);
        Sample(name+"_gc",count,true);
    }
    static void Check(bool condition,string message) {
        if(!condition)throw new InvalidOperationException(message);
        Console.WriteLine("PASS "+message);
    }
    static async Task CheckUI() {
        var edit=(TextBox)((Array)Read(window,"editors")).GetValue(0);
        int changes=0;
        edit.GetType().GetEvent("ViewChanged",All).AddEventHandler(edit,(Action)(()=>changes++));
        edit.Focus();
        var lines=new string[120];
        for(int i=0;i<lines.Length;i++)lines[i]="昨日 上海 서울 Café Привет مرحبا "+i;
        edit.Text=String.Join("\r\n",lines);
        await Task.Delay(700);
        Call(edit,"ScrollToLine",0);
        edit.Refresh();
        changes=0;
        for(int i=0;i<20;i++)edit.Refresh();
        await Task.Delay(200);
        Check(changes==0,"Repeated static WM_PAINT does not invalidate the scroll rail");
        Call(edit,"ScrollToLine",25);
        var first=edit.GetType().GetProperty("FirstLine",All);
        Check(changes>0&&(int)first.GetValue(edit,null)==25,"Native line scrolling notifies the thumb");
        SendMessage(edit.Handle,0x20a,new IntPtr(120<<16),IntPtr.Zero);
        Check(SystemInformation.MouseWheelScrollLines==0||(int)first.GetValue(edit,null)<25,"Mouse wheel scrolls the editor");
        changes=0;
        edit.Select(0,2);
        Check(changes>0&&edit.SelectedText=="昨日","Selection is observable after scrolling");
        edit.Text="夜景";
        var item=Make("TextReading");
        Put(item,"Text",edit.Text);Put(item,"Language","ja");Put(item,"Romanization","yakei");
        var spans=Array.CreateInstance(App("RubySpan"),1);
        var span=Make("RubySpan");Put(span,"Start",0);Put(span,"Length",2);Put(span,"Reading","やけい");
        spans.SetValue(span,0);Put(item,"Spans",spans);
        ((Array)Read(window,"readings")).SetValue(item,0);
        Put(window,"currentResult",true);Call(window,"ShowReadings");
        var layer=(Control)((Array)Read(window,"rubyLayers")).GetValue(0);
        edit.Focus();edit.Select(0,2);layer.Refresh();
        Check(layer.Visible&&(string)layer.GetType().GetProperty("SelectedText",All).GetValue(layer,null)=="夜景",
            "Japanese preview shows the underlying text selection");
        SendMessage(edit.Handle,0x10d,IntPtr.Zero,IntPtr.Zero);
        Check((bool)Call(window,"IsComposing")&&!layer.Visible,"IME start exposes the native editor");
        SendMessage(edit.Handle,0x10e,IntPtr.Zero,IntPtr.Zero);
        edit.SelectAll();edit.SelectedText="再见";
        Check(!(bool)Call(window,"IsComposing")&&edit.Text=="再见"&&!layer.Visible,"IME end accepts a replacement and drops stale readings");
        // Keep the retry deadline far in the future. Never connect to the user's SteamVR.
        var vr=Call(window,"GetVrPanel");
        var config=Read(window,"settings");
        var timer=(System.Windows.Forms.Timer)Read(vr,"timer");
        Put(vr,"retryAt",((Stopwatch)Read(vr,"clock")).ElapsedMilliseconds+120000L);
        Put(config,"VrOverlayEnabled",true);
        try {
            timer.Start();Call(vr,"RefreshSize");
            Check(timer.Interval==3500,"Disconnected overlay sleeps between retries");
            Put(vr,"retryAt",((Stopwatch)Read(vr,"clock")).ElapsedMilliseconds+750L);
            Call(vr,"RefreshSize");
            Check(timer.Interval>=33&&timer.Interval<=750,"An earlier quit deadline reschedules the overlay");
        } finally {timer.Stop();Put(config,"VrOverlayEnabled",false);}
    }
    static async Task Run(int minutes) {
        history=Read(window,"vrHistory");panel=Call(window,"GetVrPanel");
        lang=App("PairLanguage").GetMethod("Get",All).Invoke(null,new object[]{"en"});
        pending=Enum.Parse(App("ListenSession+LineState"),"Pending");
        ready=Enum.Parse(App("ListenSession+LineState"),"Translated");
        new Random(42).NextBytes(noise);
        Sample("startup",0);
        for(int i=0;i<3;i++){Reply(i);Hear();Audio();Draw();Shot(i);Drawer();History();await Task.Delay(130);}
        await Task.Delay(1200);
        Sample("warm",0,true);
        await Task.Delay(15000);
        Sample("idle",0);
        if(minutes==0) {
            await Block("replies",200,i=>Reply(i));
            await Block("audio",400,i=>Audio());
            await Block("listen",240,i=>{Hear();Draw();});
            await Block("wrist",400,i=>Draw());
            await Block("shots",80,i=>Shot(i));
            await Block("drawer",120,i=>Drawer());
            await Block("history",80,i=>History());
            await Block("listening_ui",80,i=>{Call(window,"SetListeningExpanded",true);Call(window,"SetListeningExpanded",false);});
        } else {
            long start=elapsed.ElapsedMilliseconds;
            // Simulate an application left in the background during a game. Avoid
            // pinning a core for the full baseline run on builds with paint loops.
            for(int i=1;i<=minutes*6;i++) {
                window.WindowState=FormWindowState.Normal;
                Reply(i);Hear();Audio();Draw();
                if(i%3==0)Shot(i);
                if(i%6==0){History();Drawer();}
                await Task.Delay(250);
                window.WindowState=FormWindowState.Minimized;
                long next=start+10000L*i;
                await Task.Delay((int)Math.Max(1,next-elapsed.ElapsedMilliseconds));
                if(i%6==0)Sample("mixed",i);
            }
        }
        window.WindowState=FormWindowState.Normal;
        await Task.Delay(1000);
        Sample("settled",number);
        Sample("retained",number,true);
    }
    [MTAThread] static int Main(string[] args) {
        try {
            proc.PriorityClass=ProcessPriorityClass.BelowNormal;
            var desktop=CreateDesktop("VRC-Probe-"+Guid.NewGuid().ToString("N"),IntPtr.Zero,IntPtr.Zero,0,0x01ff,IntPtr.Zero);
            if(desktop==IntPtr.Zero||!SetThreadDesktop(desktop))throw new System.ComponentModel.Win32Exception();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            build=Assembly.LoadFrom(Path.GetFullPath(args[0]));
            App("Settings").GetField("Folder",All).SetValue(null,Path.Combine(Path.GetTempPath(),"vrc-probe-"+Guid.NewGuid().ToString("N")));
            var config=Make("Settings");
            Put(config,"VrOverlayEnabled",false);Put(config,"VrWorkspaceConfigured",true);
            Put(config,"InitialSetupSeen",true);Put(config,"TranslateAutomatically",false);
            Put(config,"AutoCopy",false);Put(config,"DesktopAppearance","ivory");
            Put(config,"InterfaceLanguage","en");Put(config,"MyLanguage","en");Put(config,"OtherLanguage","fr");
            var endpoint=Read(config,"Translation");
            Put(endpoint,"Url","http://127.0.0.1:1/v1/chat/completions");Put(endpoint,"Model","offline");
            bool checkUI=args.Length>2&&args[2]=="--check-ui";
            if(checkUI)Put(config,"MyLanguage","ja");
            int minutes=args.Length>2&&!checkUI?Int32.Parse(args[2]):0;
            using(log=new StreamWriter(args[1],false)) {
                log.AutoFlush=true;
                log.WriteLine("phase,count,seconds,cpu_seconds,cpu_pct_machine,private_mib,working_mib,managed_mib,threads,handles,gdi,user,gc0,gc1,gc2");
                elapsed.Start();
                using(var api=(IDisposable)Make("Api",new Offline()))
                using(window=(Form)Make("PairWindow",config,api,null,(Action<string>)(s=>{}),null)) {
                    window.ShowInTaskbar=false;
                    window.Shown+=async(s,e)=>{
                        try {await Task.Yield();if(checkUI)await CheckUI();else await Run(minutes);}
                        catch(Exception ex){result=1;Console.Error.WriteLine(ex.GetBaseException());}
                        finally {window.Close();}
                    };
                    Application.Run(window);
                }
                Sample("closed",0,true);
            }
            return result;
        } catch(Exception ex){Console.Error.WriteLine(ex.GetBaseException());return 1;}
    }
}
