// SPDX-License-Identifier: GPL-3.0-only
// Read-only session and display observations. The only driver check uses CDS_TEST.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class SessionHealth {
    const uint InvalidSession=0xffffffff;
    const int CurrentSettings=-1, MonitorCount=80;
    const uint CdsTest=2, DmWidth=0x80000, DmHeight=0x100000, DmFrequency=0x400000;

    // Fixed offsets for the Unicode DEVMODEW layout. No private driver bytes.
    [StructLayout(LayoutKind.Explicit,Size=220)]
    struct Mode {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(72)] public uint Fields;
        [FieldOffset(168)] public uint Bits;
        [FieldOffset(172)] public uint Width;
        [FieldOffset(176)] public uint Height;
        [FieldOffset(180)] public uint Flags;
        [FieldOffset(184)] public uint Hz;
    }

    [DllImport("kernel32.dll")]
    static extern uint WTSGetActiveConsoleSessionId();
    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll",ExactSpelling=true)]
    static extern bool EnumDisplaySettingsW(IntPtr device,int mode,ref Mode value);
    [DllImport("user32.dll",ExactSpelling=true)]
    static extern int ChangeDisplaySettingsExW(IntPtr device,ref Mode value,IntPtr window,uint flags,IntPtr parameter);

    enum Kind { Unknown, Background, Remote, Detached, OtherUser, Console }

    static Kind Classify(bool interactive,uint session,uint active,bool remote) {
        if(!interactive || session==0) return Kind.Background;
        if(remote) return Kind.Remote;
        if(active==InvalidSession) return Kind.Detached;
        return session==active?Kind.Console:Kind.OtherUser;
    }

    static string Explain(Kind value) {
        switch(value) {
            case Kind.Background: return "Background session. Open WarpU Home after signing in on the PC.";
            case Kind.Remote: return "Remote session. Return to the local PC to verify the gaming display.";
            case Kind.Detached: return "Console disconnected or switching. Wait for sign-in and refresh.";
            case Kind.OtherUser: return "Different console session. Return to the user who launched WarpU Home.";
            case Kind.Console: return "Local Windows session. Lock state and game access are unverified.";
            default: return "Could not read Windows session state. Refresh after signing in.";
        }
    }

    struct State {
        public Kind Session;
        public int Count;
        public Mode Primary;

        public bool CanProbe {
            get { return Session==Kind.Console && Count==1 && Primary.Width>0 && Primary.Height>0; }
        }

        public bool Same(State other) {
            return Session==other.Session && Count==other.Count &&
                Primary.Width==other.Primary.Width && Primary.Height==other.Primary.Height &&
                Primary.Hz==other.Primary.Hz && Primary.Bits==other.Primary.Bits &&
                Primary.Flags==other.Primary.Flags;
        }

        public string Description() {
            if(Count<0) return "Monitor count unavailable. Try refreshing.";
            if(Count==0) return "No display detected. Connect or wake a monitor and refresh.";
            if(Primary.Width==0 || Primary.Height==0) return "No readable display mode. Wake the monitor and refresh.";
            return Count+" display"+(Count==1?"":"s")+"   /   Primary    "+Primary.Width+" × "+Primary.Height+
                (Primary.Hz>1?"   /   "+Primary.Hz+" Hz":"   /   Refresh unknown");
        }
    }

    static State Sample() {
        var state=new State { Count=-1 };
        try {
            using(var process=Process.GetCurrentProcess()) {
                state.Session=Classify(Environment.UserInteractive,(uint)process.SessionId,
                    WTSGetActiveConsoleSessionId(),SystemInformation.TerminalServerSession);
            }
            state.Count=GetSystemMetrics(MonitorCount);
            var mode=new Mode { Size=(ushort)Marshal.SizeOf(typeof(Mode)) };
            if(state.Count>0 && EnumDisplaySettingsW(IntPtr.Zero,CurrentSettings,ref mode)) state.Primary=mode;
        } catch(Exception) { state.Session=Kind.Unknown; }
        return state;
    }

    static Mode Candidate(uint height) {
        if(height!=720 && height!=1080) throw new ArgumentOutOfRangeException("height");
        return new Mode { Size=(ushort)Marshal.SizeOf(typeof(Mode)), Fields=DmWidth|DmHeight|DmFrequency,
            Width=height==720?1280u:1920u, Height=height, Hz=60 };
    }

    static string Result(State before,State after,uint height,int code) {
        if(!before.Same(after)) return "Windows display or session changed during the check. Refresh and retry.";
        string title=height+"p at 60 Hz";
        if(code==0) return title+" accepted for testing. Current mode unchanged. Streaming still needs a client test.";
        if(code==-2) return title+" rejected by the display driver. Keep your current mode.";
        return title+" could not be verified. Windows returned "+code+".";
    }

    static Label Caption(Form window,int y,int height,bool title) {
        var label=new Label { Left=22, Top=y, Width=526, Height=height, UseMnemonic=false,
            ForeColor=title?Color.FromArgb(8,103,95):Color.FromArgb(20,46,74) };
        window.Controls.Add(label);
        return label;
    }

    static Button ActionButton(Form window,int x,string text) {
        var button=new Button { Left=x, Top=302, Width=164, Height=44, Text=text };
        window.Controls.Add(button);
        return button;
    }

    internal static void Show(Form owner) {
        using(var window=new Form {Text="Session and display", Font=owner.Font,
            AutoScaleDimensions=new SizeF(96,96), AutoScaleMode=AutoScaleMode.Dpi, AutoScroll=true,
            FormBorderStyle=FormBorderStyle.FixedDialog, MaximizeBox=false, MinimizeBox=false,
            StartPosition=FormStartPosition.CenterParent, ClientSize=new Size(572,478), BackColor=Color.White})
        using(var poll=new System.Windows.Forms.Timer { Interval=1500 }) {
            Caption(window,18,28,true).Text="WINDOWS SESSION";
            var session=Caption(window,48,57,false);
            var display=Caption(window,108,52,false);
            Caption(window,167,28,true).Text="SINCE OPENING THIS WINDOW";
            var changes=Caption(window,195,54,false);
            var advice=Caption(window,251,48,false);
            var refresh=ActionButton(window,22,"Refresh now");
            var hd=ActionButton(window,202,"Check 720p60");
            var full=ActionButton(window,382,"Check 1080p60");
            var result=Caption(window,363,100,false);
            int suspends=0,resumes=0,displayEvents=0;
            bool observing=false;
            PowerModeChangedEventHandler power=delegate(object sender,PowerModeChangedEventArgs e) {
                if(e.Mode==PowerModes.Suspend) Interlocked.Increment(ref suspends);
                if(e.Mode==PowerModes.Resume) Interlocked.Increment(ref resumes);
            };
            EventHandler displayEvent=delegate { Interlocked.Increment(ref displayEvents); };
            State previous=Sample();
            int transitions=0,seenResume=0,seenDisplay=0;
            Action update=delegate {
                State now=Sample();
                int wake=Volatile.Read(ref resumes), changed=Volatile.Read(ref displayEvents);
                if(!previous.Same(now)) ++transitions;
                if(!previous.Same(now) || wake!=seenResume || changed!=seenDisplay) {
                    result.Text=now.CanProbe?"Display or power event. Retry the check and reconnect your client to verify video.":
                        "Display or power event. Check the local Windows session and monitor.";
                }
                previous=now;
                seenResume=wake;
                seenDisplay=changed;
                session.Text=Explain(now.Session);
                display.Text=now.Description();
                changes.Text="Observed state changes   "+transitions+"\r\n"+(observing?
                    "Sleep   "+Volatile.Read(ref suspends)+"      Resume   "+wake+"      Display events   "+changed:
                    "Windows event notifications unavailable. Polling is active.");
                hd.Enabled=full.Enabled=now.CanProbe;
                advice.Text=now.CanProbe?"These checks ask the driver about a mode. They never switch the display.":
                    "Mode checks require one active display and the local console session.";
            };
            EventHandler check=delegate(object sender,EventArgs args) {
                update();
                State before=previous;
                if(!before.CanProbe) return;
                uint target=sender==hd?720u:1080u;
                var mode=Candidate(target);
                try {
                    int code=ChangeDisplaySettingsExW(IntPtr.Zero,ref mode,IntPtr.Zero,CdsTest,IntPtr.Zero);
                    update();
                    result.Text=Result(before,previous,target,code);
                } catch(Exception) { result.Text="Windows could not test this display mode. No switch was requested."; }
            };
            refresh.Click+=delegate { update(); };
            hd.Click+=check;
            full.Click+=check;
            poll.Tick+=delegate { update(); };
            bool watchingPower=false;
            try {
                try {
                    SystemEvents.PowerModeChanged+=power;
                    watchingPower=true;
                    SystemEvents.DisplaySettingsChanged+=displayEvent;
                    observing=true;
                } catch(InvalidOperationException) {} catch(System.Runtime.InteropServices.ExternalException) {}
                update();
                poll.Start();
                window.ShowDialog(owner);
            } finally {
                poll.Stop();
                if(observing) SystemEvents.DisplaySettingsChanged-=displayEvent;
                if(watchingPower) SystemEvents.PowerModeChanged-=power;
            }
        }
    }

    internal static void SelfTest() {
        if(Classify(true,0,0,false)!=Kind.Background || Classify(false,1,1,false)!=Kind.Background ||
            Classify(true,1,1,true)!=Kind.Remote || Classify(true,1,2,false)!=Kind.OtherUser ||
            Classify(true,1,InvalidSession,false)!=Kind.Detached || Classify(true,1,1,false)!=Kind.Console)
            throw new Exception("Console state classification failed.");
        var state=new State { Session=Kind.Console, Count=1, Primary=Candidate(720) };
        if(!state.CanProbe || state.Primary.Size!=220 || state.Primary.Width!=1280 || state.Primary.Hz!=60 ||
            state.Primary.Fields!=0x580000 || CdsTest!=2 || !Result(state,state,720,0).Contains("unchanged"))
            throw new Exception("Display policy failed.");
        var changed=state;
        changed.Primary=Candidate(1080);
        if(changed.Primary.Width!=1920 || state.Same(changed) || !Result(state,changed,720,0).Contains("retry"))
            throw new Exception("Stale display check accepted.");
        changed.Count=2;
        if(changed.CanProbe) throw new Exception("Multiple displays must suppress mode testing.");
        changed.Count=0;
        if(changed.CanProbe) throw new Exception("No monitor must suppress mode testing.");
        changed.Count=1;
        changed.Session=Kind.Remote;
        if(changed.CanProbe) throw new Exception("Remote mode testing must be disabled.");
        try { Candidate(800); throw new Exception("Unexpected display profile."); }
        catch(ArgumentOutOfRangeException) {}
    }
}
