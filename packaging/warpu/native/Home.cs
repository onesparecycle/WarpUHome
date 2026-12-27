// SPDX-License-Identifier: GPL-3.0-only
// Windows desktop owner of one private WarpUHost process. No network listener.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Map = System.Collections.Generic.Dictionary<string, object>;

internal sealed class Home : Form {
    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Host = Path.Combine(Root, "WarpUHost.exe");
    static readonly string Driver = Path.Combine(Root, "ViGEmBus.exe");
    const string DriverHash = "89220A7865076B342892F98865F3499FB7C4CFD673159E89D352C360FD014C6A";
    const string Rule = "WarpU Home - Private LAN";
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly Timer timer = new Timer { Interval = 1200 };
    readonly Label heading = TextLine(670, 40, 17);
    readonly Label detail = TextLine(670, 60, 10);
    readonly Label result = TextLine(665, 58, 10);
    readonly Panel doctor = new Panel();
    readonly Panel pair = new Panel();
    readonly ComboBox pending = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox nameBox = new ComboBox { MaxLength = 32, DropDownStyle=ComboBoxStyle.DropDown };
    readonly TextBox pin = new TextBox { MaxLength = 4, UseSystemPasswordChar = true };
    readonly Button send = ActionButton("Pair device");
    readonly Button skip = ActionButton("Continue without extras");
    readonly Button check = ActionButton("Check again");
    readonly Button showDoctor = ActionButton("Doctor");
    readonly ComboBox paired = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly Button forget = ActionButton("Remove access");
    readonly Button hide = ActionButton("Hide to tray");
    readonly CheckBox startup = new CheckBox { Text="Start in the tray when I sign in", AutoSize=true };
    readonly Label hint = TextLine(655,62,10);
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string RunCommand = "\"" + Application.ExecutablePath + "\" --background";
    string[] pairedIds = new string[0];
    bool trayReady;
    bool asking;
    bool minimizedTip;
    DateTime nextNotice;
    readonly bool background;
    readonly Label[] rows = new Label[6];
    readonly Button[] fixes = new Button[6];
    Process host;
    string[] ids = new string[0];
    bool busy, stopping, started, repairing;
    bool[] ok;
    bool firewall, privateNetwork;

    static Label TextLine(int w, int h, float size) {
        return new Label { Size = new Size(w,h), Font = new Font("Segoe UI",size),
            ForeColor = Color.FromArgb(22,48,70), UseMnemonic = false, AutoEllipsis = true };
    }
    static Button ActionButton(string caption) {
        return new Button { Text=caption, BackColor=Color.FromArgb(9,100,93),
            ForeColor=Color.White, FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand };
    }
    static void Add(Control parent, Control c, int x, int y, int width, int height) {
        c.SetBounds(x,y,width,height);
        parent.Controls.Add(c);
    }
    Home(bool startHidden=false) {
        background=startHidden;
        Text = "WarpU Home";
        Font = new Font("Segoe UI",10);
        BackColor = Color.White;
        ClientSize = new Size(720,626);
        AutoScaleDimensions = new SizeF(96,96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        var banner = TextLine(720,64,16);
        banner.Text = "    WarpU Home";
        banner.TextAlign = ContentAlignment.MiddleLeft;
        banner.BackColor = Color.FromArgb(16,41,68);
        banner.ForeColor = Color.White;
        Controls.Add(banner);
        Add(this,showDoctor,570,13,120,38);
        showDoctor.BringToFront();
        var tune=ActionButton("LAN pacing");
        Add(this,tune,277,13,130,38);
        tune.BringToFront();
        tune.Enabled=false;
        tune.Click+=async delegate { await Tune(); };
        timer.Tick+=delegate { tune.Enabled=started && !stopping && !repairing && !asking; };
        Add(this,hide,418,13,138,38);
        hide.BringToFront();
        hide.Click += delegate { ToTray(); };
        Add(this,startup,30,581,378,28);
        Add(this,new Label {Text="Windows   /   "+Safe(Environment.UserName), TextAlign=ContentAlignment.MiddleRight,AutoEllipsis=true,UseMnemonic=false},412,578,273,28);
        try { startup.Checked=StartsAtLogin(); }
        catch(Exception) { startup.Enabled=false; startup.Text="Startup settings unavailable"; }
        startup.CheckedChanged += ChangeStartup;
        showDoctor.Visible = false;
        Add(this,heading,28,78,670,40);
        Add(this,detail,30,121,660,56);
        Add(this,doctor,28,180,665,320);
        Add(this,pair,28,180,665,320);
        Add(this,result,30,506,660,65);
        heading.Text="Checking this PC…";
        detail.Text="Doctor is testing capture, H.264, audio and input. The first GPU probe can take a moment.";
        pair.Visible=false;
        for (int i=0;i<6;i++) {
            int n=i;
            rows[i]=TextLine(450,31,11);
            Add(doctor,rows[i],0,i*43+4,448,33);
            fixes[i]=ActionButton(new[]{"Display settings","Graphics settings","Sound settings","Install gamepad driver","Network settings","Repair firewall"}[i]);
            Add(doctor,fixes[i],455,i*43,202,36);
            fixes[i].Visible=false;
            fixes[i].Click += delegate { Repair(n); };
        }
        Add(doctor,check,0,270,156,40);
        Add(doctor,skip,375,270,282,40);
        check.Visible=skip.Visible=false;
        check.Click += async delegate { await Restart(); };
        skip.Click += delegate { ShowPair(); };
        showDoctor.Click += delegate { ShowChecks(); };
        Add(pair,new Label {Text="1    Select the request from your device"},0,0,645,24);
        Add(pair,pending,0,26,650,34);
        Add(pair,new Label {Text="2    Choose or type a device name"},0,70,260,23);
        Add(pair,nameBox,0,96,260,34);
        Add(pair,new Label {Text="3    4-digit PIN"},280,70,145,23);
        Add(pair,pin,280,96,145,34);
        Add(pair,send,450,90,200,40);
        Add(pair,new Label {Text="Only approve your own device. It can view and control this PC."},0,141,655,32);
        Add(pair,new Label {Text="Paired devices   ·   Allowed to view and control this PC"},0,178,650,23);
        Add(pair,paired,0,204,428,32);
        Add(pair,forget,450,199,200,36);
        forget.BackColor=Color.FromArgb(146,49,59);
        forget.Enabled=false;
        forget.Click += async delegate { await Revoke(); };
        paired.SelectedIndexChanged += delegate { ValidatePin(); };
        nameBox.Items.AddRange(new object[]{"Wii U","MacBook 12","iPhone","iPad","Apple TV","Android"});
        nameBox.Text="Wii U";
        nameBox.TextChanged += delegate { Advice(); };
        Advice();
        Add(pair,hint,0,254,655,62);
        pending.SelectedIndexChanged += delegate { pin.Clear(); ValidatePin(); };
        pin.TextChanged += delegate { ValidatePin(); };
        nameBox.TextChanged += delegate { ValidatePin(); };
        send.Click += async delegate { await Approve(); };
        send.Enabled=false;
        timer.Tick += async delegate { await Poll(); };
        Shown += async delegate {
            InitTray();
            if(background) ToTray();
            await StartHost();
        };
        Resize += delegate { if(trayReady && WindowState==FormWindowState.Minimized) ToTray(); };
        FormClosed += delegate { tray.Visible=false; };
        Disposed += delegate { timer.Dispose(); tray.Dispose(); trayMenu.Dispose(); };
        FormClosing += ClosingHome;
    }

    void Advice() {
        string mode=nameBox.Text=="Wii U"?"GamePad   854 × 480   •   3.5 Mbps":
            nameBox.Text=="MacBook 12"?"MacBook   1280 × 720   •   7 Mbps":"Start with the client defaults";
        hint.Text="On the client, open Desktop.   "+mode+"\r\nSuggested client settings   •   H.264   •   60 FPS";
    }
    static bool PrivatePeer(string value) {
        System.Net.IPAddress ip;
        if(!System.Net.IPAddress.TryParse(value,out ip) || ip.ToString()!=value) return false;
        byte[] b=ip.GetAddressBytes();
        return b.Length==4 && (b[0]==10 || (b[0]==192 && b[1]==168) ||
            (b[0]==172 && b[1]>=16 && b[1]<=31));
    }
    static string Setting(string line) {
        int split=line.IndexOf('=');
        return split<0?"":line.Substring(0,split).Trim();
    }
    static string ReadOption(string[] lines,string key) {
        string line=lines.FirstOrDefault(x=>Setting(x)==key);
        return line==null?"":line.Substring(line.IndexOf('=')+1).Split('#')[0].Trim();
    }
    static string[] WithProfile(string[] lines,int mode,string peer) {
        if(mode<0 || mode>2 || (mode!=0 && !PrivatePeer(peer))) throw new ArgumentException("Enter a private IPv4 address for the client.");
        var edited=lines.Where(x=>Setting(x)!="warpu_pacing" && Setting(x)!="warpu_peer").ToList();
        if(mode!=0) {
            edited.Add("warpu_pacing = "+mode);
            edited.Add("warpu_peer = "+peer);
        }
        return edited.ToArray();
    }
    async Task Tune() {
        if(!started || asking || stopping || busy || repairing) return;
        asking=true;
        bool saved=false;
        try {
            string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WarpU Home","config","sunshine.conf");
            var utf8=new UTF8Encoding(false,true);
            string[] original=File.ReadAllLines(path,utf8);
            using(var dialog=new Form { Text="LAN pacing · Experimental", Font=Font, BackColor=Color.White,
                StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
                ClientSize=new Size(500,290),MinimizeBox=false,MaximizeBox=false }) {
                var mode=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList };
                mode.Items.AddRange(new object[]{"Standard · All clients","Wii U","MacBook 12"});
                var address=new TextBox { MaxLength=15 };
                var apply=ActionButton("Apply and restart");
                var reset=ActionButton("Reset and restart");
                var info=TextLine(450,60,10);
                Add(dialog,new Label {Text="Use experimental timing for one LAN address only."},22,20,456,30);
                Add(dialog,mode,22,55,455,32);
                Add(dialog,new Label {Text="Client IPv4 address"},22,105,185,31);
                Add(dialog,address,210,101,267,32);
                Add(dialog,info,22,149,455,70);
                Add(dialog,reset,22,229,212,40);
                Add(dialog,apply,258,229,219,40);
                EventHandler update=delegate {
                    address.Enabled=mode.SelectedIndex>0;
                    apply.Enabled=!address.Enabled || PrivatePeer(address.Text.Trim());
                    info.Text=apply.Enabled?"Restarting interrupts active streams. Pairings are kept. If DHCP changes this address, update it here.":"Enter the client's private IPv4 address, for example 192.168.1.35. Restarting interrupts active streams.";
                };
                mode.SelectedIndexChanged+=update; address.TextChanged+=update;
                string current=ReadOption(original,"warpu_pacing");
                mode.SelectedIndex=current=="1"?1:current=="2"?2:0;
                address.Text=ReadOption(original,"warpu_peer");
                if(address.Text=="" && pending.SelectedIndex>=0 && pending.SelectedIndex<ids.Length)
                    address.Text=pending.Text.Split(' ')[0];
                reset.Click+=delegate { mode.SelectedIndex=0; dialog.DialogResult=DialogResult.OK; };
                apply.DialogResult=DialogResult.OK;
                if(dialog.ShowDialog(this)!=DialogResult.OK) return;
                var changed=WithProfile(original,mode.SelectedIndex,address.Text.Trim());
                if(!File.ReadAllLines(path,utf8).SequenceEqual(original)) throw new IOException("Settings changed. Reopen LAN pacing.");
                string temp=path+"."+Guid.NewGuid().ToString("N");
                try {
                    File.WriteAllLines(temp,changed,utf8);
                    File.Replace(temp,path,null);
                    saved=true;
                } finally { if(File.Exists(temp)) File.Delete(temp); }
            }
        } catch(Exception e) { result.Text=e.Message; }
        finally { asking=false; }
        if(saved) { pin.Clear(); await Restart(); }
    }

    static bool StartsAtLogin() {
        using(var key=Registry.CurrentUser.OpenSubKey(RunKey))
            return key!=null && String.Equals(key.GetValue("WarpU Home") as string,RunCommand,StringComparison.OrdinalIgnoreCase);
    }
    void ChangeStartup(object sender, EventArgs e) {
        try {
            using(var key=Registry.CurrentUser.CreateSubKey(RunKey)) {
                if(startup.Checked) key.SetValue("WarpU Home",RunCommand);
                else key.DeleteValue("WarpU Home",false);
            }
            result.Text=startup.Checked?"Starts after you sign in. Paired devices can access this desktop.":"Automatic start is off.";
        } catch(Exception ex) {
            startup.CheckedChanged-=ChangeStartup;
            startup.Checked=!startup.Checked;
            startup.CheckedChanged+=ChangeStartup;
            result.Text=ex.Message;
        }
    }
    void InitTray() {
        trayMenu.Items.Add("Open WarpU Home",null,delegate { RestoreHome(); });
        trayMenu.Items.Add("Stop streaming and exit",null,delegate { RestoreHome(); Close(); });
        tray.ContextMenuStrip=trayMenu;
        tray.Icon=Icon;
        tray.Text="WarpU Home · Checking this PC";
        tray.DoubleClick+=delegate { RestoreHome(); };
        tray.BalloonTipClicked+=delegate { RestoreHome(); };
        tray.Visible=true;
        trayReady=true;
    }
    void ToTray() {
        if(!trayReady || stopping || asking) return;
        pin.Clear();
        Hide();
        timer.Interval=4000;
        if(!minimizedTip && !background) {
            minimizedTip=true;
            tray.ShowBalloonTip(3000,"WarpU Home","Still running. Double-click here to open or right-click to stop.",ToolTipIcon.Info);
        }
    }
    void RestoreHome() {
        if(stopping || IsDisposed) return;
        timer.Interval=1200;
        Show();
        WindowState=FormWindowState.Normal;
        Activate();
        if(pair.Visible && ids.Length==1) pin.Focus();
    }
    void UpdateClients(Map[] devices) {
        string[] current=devices.Select(c=>(string)c["id"]).ToArray();
        if(paired.Items.Count!=0 && pairedIds.SequenceEqual(current)) return;
        int i=paired.SelectedIndex;
        string last=i>=0 && i<pairedIds.Length?pairedIds[i]:null;
        paired.Items.Clear(); pairedIds=current;
        foreach(var c in devices) {
            string key=(string)c["id"];
            paired.Items.Add(Safe(c["name"])+"   ·   "+key.Substring(Math.Max(0,key.Length-8)));
        }
        if(current.Length==0) paired.Items.Add("No paired devices yet");
        paired.Enabled=current.Length!=0;
        paired.SelectedIndex=Math.Max(0,Array.IndexOf(current,last));
    }
    async Task Revoke() {
        int i=paired.SelectedIndex;
        if(asking || busy || stopping || repairing || i<0 || i>=pairedIds.Length) return;
        string id=pairedIds[i];
        asking=true;
        try {
            if(MessageBox.Show(this,"Disconnect "+paired.Text+" and remove its access? It will need a new PIN to return.",
                "Remove this device",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            busy=true; pair.Enabled=false;
            var reply=await Exchange(new { forget=id });
            result.Text=(bool)reply["removed"]?"Access removed. Other pairings were kept.":"Could not confirm removal. Check the host log before restarting.";
            UpdateState(await Exchange("status"));
        } catch(Exception e) { if(!stopping) Failure(e); }
        finally { asking=false; busy=false; pair.Enabled=true; ValidatePin(); }
    }

    static string Safe(object value) {
        string text = Convert.ToString(value);
        return new string(text.Where(c => !Char.IsControl(c) &&
            Char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).Take(64).ToArray());
    }
    static bool ValidPin(string s) {
        return s.Length==4 && s.All(c => c>='0' && c<='9');
    }
    void ValidatePin() {
        forget.Enabled=!busy && !asking && paired.SelectedIndex>=0 && paired.SelectedIndex<pairedIds.Length;
        send.Enabled=!busy && !repairing && pending.SelectedIndex>=0 && pending.SelectedIndex<ids.Length && ValidPin(pin.Text) && nameBox.Text.Trim().Length>0;
    }
    static object[] Items(Map state,string key) { return (object[])state[key]; }
    static bool[] Checks(Map probe,bool lan,bool rules) {
        string backend=(string)probe["encoder"];
        return new[]{(bool)probe["display"],new[]{"nvenc","quicksync","amdvce"}.Contains(backend),
            (bool)probe["audio"],(bool)probe["controller"],lan,rules};
    }
    void ShowChecks() {
        pair.Visible=false; doctor.Visible=true; showDoctor.Visible=false;
        check.Visible=true; AcceptButton=null;
        if(ok==null) return;
        skip.Visible=ok[0] && (string)rows[1].Tag!="";
        heading.Text=ok.All(x=>x)?"Doctor · Ready to stream":"Doctor · Check this PC";
        detail.Text="Use the action beside a warning, then check again. A new check restarts the host and stops ongoing streams.";
        result.Text=skip.Visible?"You can pair now if you do not need the missing features.":"An active display and a working H.264 encoder are required.";
    }
    void ShowPair() {
        doctor.Visible=false; pair.Visible=true; showDoctor.Visible=true;
        heading.Text="Connect with WarpU or Moonlight";
        detail.Text=(string)pair.Tag;
        result.Text="Select this PC on your device. Enter the PIN shown there.";
        AcceptButton=send;
    }

    // Only the two protocol-specific private-subnet rules belonging to this executable are managed.
    static dynamic Policy() { return Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true)); }
    static string RuleName(int protocol) { return Rule + (protocol==6?" TCP":" UDP"); }
    static bool RulesPresent(dynamic policy) {
        foreach(int protocol in new[]{6,17}) {
            dynamic rule=policy.Rules.Item(RuleName(protocol));
            if (!(bool)rule.Enabled || (int)rule.Direction!=1 || (int)rule.Action!=1 || (int)rule.Profiles!=2 ||
                (int)rule.Protocol!=protocol || !String.Equals((string)rule.ApplicationName,Host,StringComparison.OrdinalIgnoreCase) ||
                !String.Equals((string)rule.RemoteAddresses,"LocalSubnet",StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }
    static int ConfigureFirewall(bool remove) {
        if(!String.Equals(Root.TrimEnd('\\'),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WarpU Home"),StringComparison.OrdinalIgnoreCase)) return 3;
        dynamic policy=Policy();
        foreach(int protocol in new[]{6,17}) {
            string key=RuleName(protocol);
            try { policy.Rules.Remove(key); } catch(COMException) {}
            if(remove) continue;
            dynamic rule=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule",true));
            rule.Name=key; rule.ApplicationName=Host; rule.Protocol=protocol;
            rule.Direction=1; rule.Action=1; rule.Profiles=2; rule.RemoteAddresses="LocalSubnet"; rule.Enabled=true;
            policy.Rules.Add(rule);
        }
        return remove || RulesPresent(policy) ? 0 : 1;
    }
    static bool DriverValid() {
        using(var hash=SHA256.Create())
        using(var stream=File.OpenRead(Driver))
            return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","")==DriverHash;
    }
    async void Repair(int index) {
        if(repairing || stopping) return;
        try {
            if(index!=3 && index!=5) {
                Process.Start(new[]{"ms-settings:display","ms-settings:display-advancedgraphics","ms-settings:sound","","ms-settings:network-status"}[index]);
                result.Text="Check Windows settings, then return here and choose Check again.";
                return;
            }
            if(index==3 && !DriverValid()) throw new InvalidDataException("Driver verification failed. Reinstall WarpU Home.");
            if(MessageBox.Show(index==3 ?
                "Open the archived ViGEmBus 1.22 installer? It installs a system driver. You can skip it for video-only use." :
                "Restore WarpU Home firewall rules for local devices on private networks only?",
                Text, MessageBoxButtons.OKCancel)!=DialogResult.OK) return;
            repairing=true; doctor.Enabled=false; timer.Stop();
            using(var p=Process.Start(new ProcessStartInfo(index==3?Driver:Application.ExecutablePath,index==3?"":"--firewall") { UseShellExecute=true,Verb="runas" })) {
                await Task.Run(()=>p.WaitForExit());
                if(p.ExitCode!=0 && p.ExitCode!=3010) throw new Exception("Repair was cancelled or failed. Check again if needed.");
            }
            if(!stopping) {
                result.Text="Repair finished. Check again to restart the host and verify.";
                if(index==5) { ReadNetwork(); ok[5]=firewall; DrawRows(); ShowChecks(); }
            }
        } catch(Exception e) { result.Text=e.Message; }
        finally { repairing=false; doctor.Enabled=true; if(!stopping && started) timer.Start(); }
    }
    void ReadNetwork() {
        privateNetwork=firewall=false;
        try {
            dynamic policy=Policy();
            privateNetwork=((int)policy.CurrentProfileTypes & 2)!=0;
            firewall=RulesPresent(policy);
        } catch { /* Missing rules and unreadable policy must never be shown as passing. */ }
    }
    void DrawRows() {
        string backend=(string)rows[1].Tag;
        string[] labels={"Active Windows display", "Hardware H.264   " + (backend==""?"Unavailable":backend),
            "Active audio output","Virtual gamepad backend","Private LAN address","Local firewall rules"};
        for(int i=0;i<rows.Length;i++) {
            rows[i].Text=(ok[i]?"OK     ":"Check    ")+labels[i];
            rows[i].ForeColor=ok[i]?Color.DarkGreen:Color.SaddleBrown;
            fixes[i].Visible=!ok[i];
        }
    }
    void UpdateState(Map state) {
        string[] ips=Items(state,"ips").Select(Safe).ToArray();
        pair.Tag="Select "+Safe(state["pc"])+" on your home network.\r\n"+
            (ips.Length==0?"No LAN IPv4 address found.":"Add manually if needed    "+String.Join("   /   ",ips));
        if(!started) {
            var probe=(Map)state["doctor"];
            ReadNetwork();
            ok=Checks(probe,ips.Length>0 && privateNetwork,firewall);
            rows[1].Tag=probe["encoder"];
            DrawRows();
            if(ok.All(x=>x)) ShowPair(); else ShowChecks();
            started=true;
            if(trayReady && !Visible && !ok.All(x=>x)) tray.ShowBalloonTip(4000,"WarpU Home","Doctor found issues. Open WarpU Home for details.",ToolTipIcon.Warning);
        }
        if(pair.Visible) detail.Text=(string)pair.Tag;
        UpdateClients(Items(state,"paired").Cast<Map>().ToArray());
        var requests=Items(state,"requests").Cast<Map>().ToArray();
        var next=requests.Select(x=>(string)x["id"]).ToArray();
        if(!ids.SequenceEqual(next) || pending.Items.Count==0) {
            string previous=pending.SelectedIndex<0 || pending.SelectedIndex>=ids.Length?null:ids[pending.SelectedIndex];
            pending.Items.Clear(); ids=next;
            foreach(var r in requests) pending.Items.Add(Safe(r["address"])+"    "+Safe(r["name"]));
            pending.SelectedIndex=ids.Length==1?0:Array.IndexOf(ids,previous);
            if(pending.SelectedIndex<0) pending.Text=ids.Length>0?"Select a request":"Waiting for a device…";
            if(ids.Length==0) { pending.Items.Add("Waiting for a device…"); pending.SelectedIndex=0; }
            pending.Enabled=ids.Length>0;
            if(pair.Visible && ids.Length==1) pin.Focus();
            if(trayReady) {
                tray.Text=ids.Length>0?"WarpU Home · Pairing request":"WarpU Home · Running";
                if(!Visible && ids.Length>0 && DateTime.UtcNow>=nextNotice) {
                    tray.ShowBalloonTip(4000,"WarpU Home","New pairing request. Open WarpU Home to check the address.",ToolTipIcon.Info);
                    nextNotice=DateTime.UtcNow.AddSeconds(30);
                }
            }
        }
    }

    async Task<Map> Exchange(object request) {
        var current=host;
        if(current==null || current.HasExited) throw new IOException("Host stopped. Check for another Sunshine instance.");
        string wire=String.Concat(json.Serialize(request).Select(c=>c<128?c.ToString():"\\u"+((int)c).ToString("x4")));
        current.StandardInput.WriteLine(wire);
        var read=current.StandardOutput.ReadLineAsync();
        if(await Task.WhenAny(read,Task.Delay(60000))!=read) throw new IOException("Host did not respond. Check the graphics driver.");
        var response=await read;
        if(response==null) throw new IOException("Host stopped. Check for another Sunshine instance and inspect sunshine.log.");
        return (Map)json.DeserializeObject(response);
    }
    void Failure(Exception e) {
        if(trayReady) {
            tray.Text="WarpU Home · Host stopped";
            if(!Visible) tray.ShowBalloonTip(4000,"WarpU Home","Host stopped. Open WarpU Home to check this PC.",ToolTipIcon.Error);
        }
        timer.Stop(); started=false; ok=null; pair.Visible=false; showDoctor.Visible=false;
        doctor.Visible=true; check.Visible=true; skip.Visible=false;
        foreach(var c in rows) c.Text="";
        foreach(var c in fixes) c.Visible=false;
        heading.Text="Doctor · Host unavailable";
        detail.Text=e.Message;
        result.Text=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WarpU Home","config","sunshine.log");
    }
    async Task StartHost() {
        try {
            if(Process.GetProcessesByName("sunshine").Length>0 || Process.GetProcessesByName("WarpUHost").Length>0)
                throw new IOException("Another streaming host is running. Close it and click Check again.");
            host=Process.Start(new ProcessStartInfo(Host) { WorkingDirectory=Root,UseShellExecute=false,
                CreateNoWindow=true, RedirectStandardInput=true,RedirectStandardOutput=true });
            await Poll();
            if(started && !stopping) timer.Start();
        } catch(Exception e) { Failure(e); }
    }
    async Task Poll() {
        if(busy || stopping || repairing || asking) return;
        busy=true;
        try {
            var state=await Exchange("status");
            if(!stopping) UpdateState(state);
        } catch(Exception e) { if(!stopping) Failure(e); }
        finally { busy=false; ValidatePin(); }
    }
    async Task Approve() {
        if(busy || asking || stopping || !send.Enabled || pending.SelectedIndex<0 || pending.SelectedIndex>=ids.Length) return;
        busy=true; send.Enabled=false; pending.Enabled=false;
        var request=new { id=ids[pending.SelectedIndex], pin=pin.Text, name=nameBox.Text.Trim() };
        pin.Clear(); result.Text="Waiting for your device to finish pairing…";
        try {
            var response=await Exchange(request);
            if(!stopping) result.Text=(bool)response["approved"]?"Paired. Open Desktop on your device.":"Pairing failed. Request a fresh PIN on the client.";
        } catch(Exception e) { if(!stopping) Failure(e); }
        finally { busy=false; pending.Enabled=true; ValidatePin(); }
    }
    async Task StopHost() {
        timer.Stop();
        var old=host;
        if(old==null) return;
        try {
            if(!old.HasExited) {
                try { old.StandardInput.Close(); } catch(IOException) {}
                await Task.Run(()=>old.WaitForExit(12000));
                if(!old.HasExited) throw new IOException("Host is still closing. Wait a moment and try again.");
            }
        } finally { old.Dispose(); host=null; }
    }
    async Task Restart() {
        if(stopping || busy || repairing || asking) return;
        stopping=true; check.Enabled=false; started=false; skip.Visible=false;
        heading.Text="Checking this PC…"; detail.Text="Restarting the local host.";
        try {
            await StopHost(); stopping=false; await StartHost();
        } catch(Exception e) { Failure(e); }
        finally { stopping=false; check.Enabled=true; }
    }
    async void ClosingHome(object sender,FormClosingEventArgs e) {
        if(e.CloseReason==CloseReason.WindowsShutDown) return;
        e.Cancel=true;
        if(stopping || repairing || asking) return;
        if(started && MessageBox.Show("Closing WarpU Home stops streaming. Minimize to keep playing. Exit?",Text,MessageBoxButtons.YesNo)!=DialogResult.Yes) return;
        stopping=true;
        try { await StopHost(); }
        catch(Exception ex) { stopping=false; Failure(ex); return; }
        FormClosing-=ClosingHome;
        BeginInvoke(new Action(Close));
    }

    static int CheckLogic() {
        var probe=new Map { {"display",true},{"audio",true},{"controller",true},{"encoder","nvenc"} };
        if(!Checks(probe,true,true).All(x=>x) || Checks(probe,false,true)[4] || Checks(probe,true,false)[5]) return 10;
        probe["encoder"]="software"; probe["controller"]=false;
        if(Checks(probe,true,true)[1] || Checks(probe,true,true)[3]) return 11;
        if(!ValidPin("0021") || ValidPin("123") || ValidPin("12a4")) return 12;
        if(!PrivatePeer("172.16.0.2") || !PrivatePeer("10.0.0.1") || PrivatePeer("127.0.0.1") ||
           PrivatePeer("192.168.1.3\nupnp=on") || PrivatePeer("172.32.0.1") || PrivatePeer("8.8.8.8")) return 19;
        var keep=new[]{"# warpu_peer = ignored","encoder = nvenc",""};
        var tuned=WithProfile(WithProfile(keep,1,"10.0.0.3"),2,"192.168.1.35");
        if(tuned.Length!=5 || ReadOption(tuned,"warpu_peer")!="192.168.1.35" ||
           ReadOption(tuned,"warpu_pacing")!="2" || !WithProfile(tuned,0,"").SequenceEqual(keep)) return 20;
        using(var form=new Home()) {
            var info=(Map)form.json.DeserializeObject("{\"pc\":\"Lab\",\"ips\":[],\"paired\":[],\"requests\":[]}");
            form.started=true;
            form.UpdateState(info); form.ValidatePin();
            if(form.send.Enabled) return 13;
            info["requests"]=new object[]{new Map{{"id","first"},{"address","192.168.1.1"},{"name","Remote"}}};
            form.UpdateState(info); form.pin.Text="0123";
            if(!form.send.Enabled) return 14;
            info["requests"]=new object[0]; form.UpdateState(info);
            if(form.pin.Text!="") return 15;
            form.UpdateClients(new[]{new Map{{"name","TV"},{"id","a"}},new Map{{"name","TV"},{"id","b"}}});
            form.paired.SelectedIndex=1;
            form.UpdateClients(new[]{new Map{{"name","TV"},{"id","b"}}});
            if(form.paired.SelectedIndex!=0 || form.pairedIds[0]!="b") return 16;
            form.UpdateClients(new Map[0]);
            if(form.forget.Enabled) return 17;
            form.nameBox.Text="MacBook 12";
            if(!form.hint.Text.Contains("1280")) return 18;
        }
        return 0;
    }

    [STAThread]
    static int Main(string[] args) {
        try {
            if(args.Length==1 && args[0]=="--firewall") return ConfigureFirewall(false);
            if(args.Length==1 && args[0]=="--remove-firewall") return ConfigureFirewall(true);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length==1 && args[0]=="--test") return CheckLogic();
            bool background=args.Length==1 && args[0]=="--background";
            if(!background && args.Length!=0) return 4;
            bool first;
            using(var signal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,@"Local\WarpUHomeShow",out first)) {
                if(!first) { if(!background) signal.Set(); return 0; }
                using(var form=new Home(background)) {
                    var restore=new Timer { Interval=600 };
                    restore.Tick+=delegate { if(signal.WaitOne(0)) form.RestoreHome(); };
                    restore.Start();
                    Application.Run(form);
                    restore.Dispose();
                }
            }
            return 0;
        } catch(Exception e) {
            if(args.Length==0) MessageBox.Show(e.Message,"WarpU Home");
            return 1;
        }
    }
}
