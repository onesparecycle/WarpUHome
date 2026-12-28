// SPDX-License-Identifier: GPL-3.0-only
// One temporary SDR mode on the sole active Windows indirect virtual display.
// The child owns both the write and undo. No network or saved driver settings.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class Headless {
    // Windows SDK x64 layouts. QueryDisplayConfig without virtual-mode awareness.
    [StructLayout(LayoutKind.Explicit,Size=72)]
    struct Path {
        [FieldOffset(0)] public long SourceAdapter;
        [FieldOffset(8)] public uint Source;
        [FieldOffset(20)] public long TargetAdapter;
        [FieldOffset(28)] public uint Target;
        [FieldOffset(36)] public int Technology;
        [FieldOffset(40)] public int Rotation;
        [FieldOffset(60)] public int Available;
        [FieldOffset(68)] public uint Flags;
    }
    [StructLayout(LayoutKind.Explicit,Size=220)]
    struct Mode {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(72)] public uint Fields;
        [FieldOffset(168)] public uint Bits;
        [FieldOffset(172)] public uint Width;
        [FieldOffset(176)] public uint Height;
        [FieldOffset(180)] public uint Flags;
        [FieldOffset(184)] public uint Hz;
        public override string ToString() { return Width+" × "+Height+" at "+Hz+" Hz"; }
        public bool Same(Mode other) {
            return Width==other.Width && Height==other.Height && Hz==other.Hz && Bits==other.Bits && Flags==other.Flags;
        }
    }

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags,ref uint paths,out Path path,
        ref uint modes,[Out] byte[] buffer,IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo([In,Out] byte[] packet);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool EnumDisplaySettings(string name,int index,ref Mode mode);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string name,ref Mode mode,
        IntPtr window,uint flags,IntPtr param);
    [DllImport("kernel32.dll")] static extern uint WTSGetActiveConsoleSessionId();
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr handle,int index,
        StringBuilder text,int bytes,out int needed);

    static bool Unlocked() {
        IntPtr desktop=OpenInputDesktop(0,false,1); // DESKTOP_READOBJECTS
        if(desktop==IntPtr.Zero) return false;
        try {
            int needed;
            var text=new StringBuilder(128);
            return GetUserObjectInformation(desktop,2,text,256,out needed) &&
                String.Equals(text.ToString(),"Default",StringComparison.OrdinalIgnoreCase);
        } finally { CloseDesktop(desktop); }
    }

    static byte[] Packet(int type,int size,long adapter,uint id) {
        var bytes=new byte[size];
        BitConverter.GetBytes(type).CopyTo(bytes,0);
        BitConverter.GetBytes(size).CopyTo(bytes,4);
        BitConverter.GetBytes(adapter).CopyTo(bytes,8);
        BitConverter.GetBytes(id).CopyTo(bytes,16);
        return DisplayConfigGetDeviceInfo(bytes)==0?bytes:null;
    }

    sealed class ScreenState {
        public string Name,Key;
        public Mode Current;
        public string Token { get { return Key+"|"+Current.Width+"/"+Current.Height+"/"+Current.Hz; } }
        public bool Matches(string key,Mode mode) { return Key==key && Current.Same(mode); }
    }

    static bool Eligible(uint paths,Path p) {
        // DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INDIRECT_VIRTUAL, identity rotation.
        return paths==1 && p.Technology==17 && p.Rotation==1 && p.Available!=0 && (p.Flags&1)!=0;
    }

    static ScreenState Read() {
        using(var self=Process.GetCurrentProcess()) {
            if(!Environment.UserInteractive || self.SessionId==0 || SystemInformation.TerminalServerSession ||
                WTSGetActiveConsoleSessionId()!=(uint)self.SessionId) return null;
        }
        uint paths,modes;
        Path path;
        if(GetDisplayConfigBufferSizes(2,out paths,out modes)!=0 || paths!=1 || modes==0 || modes>256 ||
            QueryDisplayConfig(2,ref paths,out path,ref modes,new byte[64*modes],IntPtr.Zero)!=0 || !Eligible(paths,path)) return null;
        var source=Packet(1,84,path.SourceAdapter,path.Source);
        var target=Packet(2,420,path.TargetAdapter,path.Target);
        var color=Packet(9,32,path.TargetAdapter,path.Target);
        if(source==null || target==null || color==null || (color[20]&2)!=0) return null;
        string name=Encoding.Unicode.GetString(source,20,64).TrimEnd('\0');
        string identity=Encoding.Unicode.GetString(target,164,256).TrimEnd('\0');
        var current=new Mode { Size=220 };
        if(!name.StartsWith(@"\\.\DISPLAY",StringComparison.Ordinal) || identity.Length==0 ||
            !EnumDisplaySettings(name,-1,ref current) || current.Width==0 || current.Height==0 ||
            current.Bits!=32 || current.Flags!=0 || current.Hz<2) return null;
        return new ScreenState { Name=name, Current=current,
            Key=Convert.ToBase64String(source)+"."+Convert.ToBase64String(target) };
    }

    static Mode Candidate(string stream) {
        string[] fields=(stream??"").Split('/');
        uint width,height;
        if(fields.Length!=4 || fields[0].Length==0 || fields[3]!="60" ||
            !UInt32.TryParse(fields[1],out width) || !UInt32.TryParse(fields[2],out height)) return new Mode();
        if(!(width==854 && height==480 || width==1280 && height==720 || width==1920 && height==1080 ||
             width==1440 && height==900 || width==1680 && height==1050)) return new Mode();
        return new Mode { Size=220,Width=width,Height=height,Hz=60,Bits=32 };
    }

    static bool Change(string name,Mode mode,bool test) {
        // Only width, height and frequency. No CDS_UPDATEREGISTRY.
        var request=new Mode { Size=220, Fields=0x580000, Width=mode.Width, Height=mode.Height, Hz=mode.Hz };
        return ChangeDisplaySettingsEx(name,ref request,IntPtr.Zero,test?2u:0u,IntPtr.Zero)==0;
    }

    sealed class Lease {
        public Func<ScreenState> Sample=Read;
        public Func<string,Mode,bool,bool> Set=Change;
        public Func<bool> Local=Unlocked;
        public Func<bool> Confirm=ConfirmOwner;
        public ScreenState Before;
        public Mode Wanted;
        public bool Owns;
        public bool Active() {
            var now=Sample();
            return Owns && now!=null && now.Matches(Before.Key,Wanted);
        }
        public bool Apply() {
            if(Before==null || Wanted.Width==0 || Before.Current.Same(Wanted) || !Local() ||
                !Set(Before.Name,Before.Current,true) || !Set(Before.Name,Wanted,true) || !Confirm()) return false;
            var now=Sample();
            if(now==null || !now.Matches(Before.Key,Before.Current) || !Local()) return false;
            Owns=Set(Before.Name,Wanted,false);
            return Owns && Active();
        }
        public bool Undo() {
            if(!Owns) return true;
            var now=Sample();
            if(now==null || now.Key!=Before.Key) return false;
            if(now.Current.Same(Before.Current)) return true;
            if(!now.Current.Same(Wanted) || !Set(Before.Name,Before.Current,true) || !Active() ||
                !Set(Before.Name,Before.Current,false)) return false;
            var result=Sample();
            return result!=null && result.Matches(Before.Key,Before.Current);
        }
    }

    // A hung UI cannot renew the lease. Closing its stdin pipe also revokes it.
    static string Next(int timeout=5000) {
        var line=Task.Run(()=>Console.ReadLine());
        return line.Wait(timeout)?line.Result:null;
    }
    static bool ConfirmOwner() {
        // A queued launch command cannot authorize a mode write by itself.
        Console.WriteLine("ready");
        Console.Out.Flush();
        return Next(10000)=="confirm";
    }
    internal static int Watch() {
        bool first;
        using(var exclusive=new Mutex(true,@"Local\WarpUHomeDisplayLease",out first)) {
            if(!first || !Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
            var lease=new Lease();
            int exit=2;
            try {
                string stream=Next(), key=Next();
                if(stream=="pipe-test" && key=="no-display") {
                    if(!ConfirmOwner()) return 4;
                    Console.WriteLine("active");
                    Console.Out.Flush();
                    return Next()=="keep" && Next()==null?0:4;
                }
                lease.Before=Read();
                lease.Wanted=Candidate(stream);
                if(lease.Before!=null && key==lease.Before.Token && lease.Apply()) {
                    Console.WriteLine("active");
                    Console.Out.Flush();
                    while(Next()=="keep" && Unlocked() && lease.Active()) {}
                    exit=0;
                }
            } catch(Exception) { exit=2; }
            finally {
                try { if(!lease.Undo()) exit=3; }
                catch(Exception) { exit=3; }
            }
            return exit;
        }
    }

    // A responsive control connection alone cannot prove capture survived the switch.
    internal sealed class VideoLease {
        string key;
        long count, advanced=-1;
        public string Observe(string stream,long frames,long now) {
            if(stream==null || stream!=key || frames<=0 || frames<count) advanced=-1;
            else if(frames>count) advanced=now;
            key=stream;
            count=frames;
            return Current(now);
        }
        public string Current(long now) {
            return advanced>=0 && now>=advanced && now-advanced<12000 ? key : null;
        }
    }

    static Process StartHelper() {
        return Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--display-watchdog") {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true });
    }

    internal static void Show(Home home) {
        using(var window=new Form { Text="Virtual display lab", Font=home.Font, BackColor=Color.White,
            AutoScaleDimensions=new SizeF(96,96), AutoScaleMode=AutoScaleMode.Dpi, AutoScroll=true,
            StartPosition=FormStartPosition.CenterParent, ClientSize=new Size(572,345),
            FormBorderStyle=FormBorderStyle.FixedDialog, MaximizeBox=false, MinimizeBox=false })
        using(var timer=new System.Windows.Forms.Timer { Interval=800 }) {
            var info=new Label { Left=20,Top=18,Width=530,Height=88,UseMnemonic=false };
            var note=new Label { Left=20,Top=112,Width=530,Height=105,Text=
                "This changes the Windows desktop for everyone in this session. The game may flicker or disconnect. Keep this window open while playing. Closing it requests the previous mode." };
            var status=new Label { Left=20,Top=221,Width=530,Height=54,ForeColor=Color.DarkSlateBlue };
            var apply=new Button { Left=20,Top=280,Width=255,Height=45,Text="Match this stream temporarily" };
            var stop=new Button { Left=295,Top=280,Width=255,Height=45,Text="Restore previous mode",Enabled=false };
            window.Controls.AddRange(new Control[]{ info,note,status,apply,stop });
            Process child=null;
            Task<string> message=null;
            string bound=null;
            ScreenState shown=null;
            bool ending=false,confirmed=false;
            long readyAt=-1;
            Action release=delegate {
                if(child==null || ending) return;
                ending=true;
                stop.Enabled=false;
                status.Text="Checking the previous mode…";
                try { child.StandardInput.Close(); } catch(Exception) {}
            };
            Action update=delegate {
                apply.Enabled=false;
                try {
                    if(child!=null) {
                        if(child.HasExited) {
                            int code=child.ExitCode;
                            child.Dispose(); child=null; stop.Enabled=false;
                            status.Text=code==0?"Previous mode verified.":code==3?
                                "Could not verify restoration. Check Settings → System → Display.":
                                "Mode unavailable or helper stopped. Check Windows display settings.";
                        } else {
                            if(!ending) {
                                if(!home.HostAlive || home.DisplayStream!=bound) release();
                                else if(message.IsCompleted) {
                                    if(message.Status!=TaskStatus.RanToCompletion) release();
                                    else if(!confirmed && message.Result=="ready") {
                                        // Require a new host request after the driver checks, even on a slow tray timer.
                                        if(readyAt<0) readyAt=home.DisplayClock;
                                        if(home.StatusAfter(readyAt)) {
                                            child.StandardInput.WriteLine("confirm");
                                            confirmed=true;
                                            message=child.StandardOutput.ReadLineAsync();
                                        }
                                    } else if(confirmed && message.Result=="active") {
                                        child.StandardInput.WriteLine("keep");
                                        status.Text="Temporary mode verified. Disconnect to restore.";
                                    } else release();
                                }
                            }
                            return;
                        }
                    }
                    if(!home.HostAlive || !home.ManualDisplayAllowed) {
                        shown=null;
                        info.Text=!home.HostAlive?"Waiting for a fresh host status.":
                            "Manual mode requires Sunshine display automation to be disabled and a compatible WarpU Home host.";
                        return;
                    }
                    shown=Read();
                    bound=home.DisplayStream;
                    var wanted=Candidate(bound);
                    if(shown==null || !Unlocked()) {
                        info.Text="Requires one active, unrotated SDR virtual monitor and an unlocked local session. Physical screens and cloned desktops are excluded.";
                        return;
                    }
                    info.Text=shown.Name+"    "+shown.Current+"\r\n"+
                        (wanted.Width==0?"Waiting for one supported 60 FPS stream with advancing video.":
                        shown.Current.Same(wanted)?"Already matches the client target.":"Client target    "+wanted);
                    apply.Enabled=home.HostAlive && wanted.Width!=0 && !shown.Current.Same(wanted);
                } catch(Exception) { release(); status.Text="Unable to check the display. Verify Windows display settings."; }
            };
            apply.Click+=delegate {
                if(child!=null || shown==null || home.DisplayStream!=bound || !home.HostAlive) return;
                apply.Enabled=false;
                try {
                    child=StartHelper();
                    ending=false; confirmed=false; readyAt=-1;
                    message=child.StandardOutput.ReadLineAsync();
                    child.StandardInput.WriteLine(bound);
                    child.StandardInput.WriteLine(shown.Token);
                    status.Text="Testing both modes with the driver…";
                    stop.Enabled=true;
                } catch(Exception) { release(); status.Text="Could not start the display helper."; }
            };
            stop.Click+=delegate { release(); };
            timer.Tick+=delegate { update(); };
            update(); timer.Start();
            try { window.ShowDialog(home); }
            finally {
                timer.Stop();
                release();
                if(child!=null) {
                    var closing=child;
                    Task.Run(delegate {
                        using(closing) {
                            if(!closing.WaitForExit(10000) || (closing.ExitCode!=0 && closing.ExitCode!=2))
                                MessageBox.Show("Could not verify restoration. Check Settings → System → Display.",
                                    "WarpU Home",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                        }
                    });
                }
            }
        }
    }

    internal static void SelfTest() {
        foreach(bool confirm in new[]{ false,true }) using(var helper=StartHelper()) {
            helper.StandardInput.WriteLine("pipe-test");
            helper.StandardInput.WriteLine("no-display");
            var ready=helper.StandardOutput.ReadLineAsync();
            if(!ready.Wait(10000) || ready.Result!="ready") throw new Exception("Display watchdog handshake");
            if(confirm) {
                helper.StandardInput.WriteLine("confirm");
                var active=helper.StandardOutput.ReadLineAsync();
                if(!active.Wait(10000) || active.Result!="active") throw new Exception("Display watchdog confirmation");
                helper.StandardInput.WriteLine("keep");
            }
            helper.StandardInput.Close();
            if(!helper.WaitForExit(10000) || helper.ExitCode!=(confirm?0:4)) throw new Exception("Display watchdog disconnect");
        }
        var video=new VideoLease();
        if(video.Observe("a",0,0)!=null || video.Observe("a",1,4000)!="a" ||
            video.Observe("a",1,12000)!="a" || video.Current(16000)!=null ||
            video.Observe("a",2,17000)!="a" || video.Observe("b",30,18000)!=null ||
            video.Observe("b",31,19000)!="b" || video.Observe("b",1,20000)!=null ||
            video.Observe(null,0,21000)!=null) throw new Exception("Stalled capture lease");
        var path=new Path { Technology=17,Rotation=1,Available=1,Flags=1 };
        if(!Eligible(1,path) || Eligible(2,path) || Eligible(0,path)) throw new Exception("Display count policy");
        path.Technology=16;
        if(Eligible(1,path)) throw new Exception("Physical monitor");
        foreach(string value in new[]{ null,"","a/1280/720/30","a/999/720/60","a/1280/720/60/0" })
            if(Candidate(value).Width!=0) throw new Exception("Invalid target");
        foreach(string value in new[]{ "1/854/480/60","2/1440/900/60","3/1680/1050/60","4/1920/1080/60","5/1280/720/60" })
            if(Candidate(value).Width==0) throw new Exception("Missing target");
        var before=new ScreenState { Name="virtual",Key="A",Current=Candidate("1/1920/1080/60") };
        var current=before;
        var lease=new Lease { Before=before,Wanted=Candidate("2/1280/720/60"),Sample=()=>current,Local=()=>true };
        int writes=0;
        bool reject=true,ignore=false;
        lease.Set=delegate(string name,Mode mode,bool test) {
            if(test) return !reject;
            writes++;
            if(!ignore) current=new ScreenState { Name=name,Key="A",Current=mode };
            return true;
        };
        if(lease.Apply() || writes!=0) throw new Exception("Driver refusal");
        reject=false;
        lease.Confirm=()=>false;
        if(lease.Apply() || writes!=0 || lease.Owns) throw new Exception("Owner disconnected before confirmation");
        lease.Confirm=()=>true;
        lease.Local=()=>false;
        if(lease.Apply() || writes!=0) throw new Exception("Locked session");
        lease.Local=()=>true;
        current=null;
        if(lease.Apply() || writes!=0) throw new Exception("Removed before apply");
        current=before;
        var normal=lease.Set;
        lease.Set=(name,mode,test)=>test;
        if(lease.Apply() || lease.Owns) throw new Exception("Failed mode write");
        current=new ScreenState { Key="A",Current=lease.Wanted };
        lease.Set=normal;
        if(!lease.Undo() || writes!=0) throw new Exception("Foreign mode ownership");
        current=before;
        ignore=true;
        if(lease.Apply() || !lease.Undo() || writes!=1) throw new Exception("Ignored write");
        ignore=false;
        if(!lease.Apply() || !lease.Active() || writes!=2) throw new Exception("Apply failed");
        var ours=current;
        current=null;
        if(lease.Undo()) throw new Exception("Display missing");
        current=new ScreenState { Key="B",Current=lease.Wanted };
        if(lease.Undo()) throw new Exception("Replaced monitor");
        current=new ScreenState { Key="A",Current=Candidate("3/854/480/60") };
        if(lease.Undo() || writes!=2) throw new Exception("User changed mode");
        current=ours;
        lease.Local=()=>false;
        if(!lease.Undo() || !lease.Undo() || writes!=3 || !current.Current.Same(before.Current))
            throw new Exception("Restore on lock");
    }
}
