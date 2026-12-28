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
    readonly Headless.VideoLease displayVideo=new Headless.VideoLease();
    internal string DisplayStream { get { return displayVideo.Current(DisplayClock); } }
    internal bool ManualDisplayAllowed { get; private set; }
    internal long DisplayClock { get { return startupClock.ElapsedMilliseconds; } }
    long displayStatusAt=-1;
    internal bool StatusAfter(long threshold) {
        return !stopping && displayStatusAt>threshold && DisplayClock-displayStatusAt<10000;
    }
    internal bool HostAlive { get { return StatusAfter(-1) && host!=null && !host.HasExited; } }
    void ClearDisplay() {
        displayStatusAt=-1; displayVideo.Observe(null,0,DisplayClock); ManualDisplayAllowed=false;
    }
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
    Home(bool startHidden=false, int setupSeconds=0) {
        background=startHidden;
        installerSeconds=setupSeconds;
        Text = "WarpU Home";
        Font = new Font("Segoe UI",10);
        BackColor = Color.White;
        ClientSize = new Size(800,520);
        AutoScaleDimensions = new SizeF(96,96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScroll=true;
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;
        var rail=new Panel {BackColor=Ink};
        Add(this,rail,0,0,248,520);
        var brand=TextLine(200,40,18);
        brand.Text="WarpU Home"; brand.Font=new Font("Segoe UI",18,FontStyle.Bold);
        brand.ForeColor=Color.White;
        Add(rail,brand,25,24,216,42);
        var illustration=new Panel();
        illustration.Paint+=DrawDevice;
        Add(rail,illustration,13,87,222,162);
        var label=TextLine(184,25,9);
        label.ForeColor=Mint; label.Text="PLAY ON";
        Add(rail,label,26,278,191,25);
        Add(rail,device,26,305,196,32);
        var install=Link("Get the client app");
        install.LinkColor=install.VisitedLinkColor=Color.White;
        install.Click+=delegate { ClientHelp(); };
        Add(rail,install,26,352,202,36);
        var local=TextLine(205,32,9);
        local.ForeColor=Color.FromArgb(184,207,220);
        local.Text="Windows   /   "+Safe(Environment.UserName);
        Add(rail,local,26,470,205,32);
        Add(this,phase,282,30,300,30);
        phase.ForeColor=Teal;
        phase.Font=new Font("Segoe UI",10,FontStyle.Bold);
        var settings=Link("Settings");
        Add(this,settings,694,28,92,32);
        settings.Click+=delegate { OpenSettings(settings); };
        Add(this,heading,280,75,495,52);
        heading.Font=new Font("Segoe UI",21,FontStyle.Bold);
        Add(this,detail,284,136,481,65);
        detail.Font=new Font("Segoe UI",11);
        Add(this,progress,284,225,475,7);

        welcome.Text="Checking the display, video, sound, controller and home network. The first graphics test may take a moment.";
        Add(this,welcome,284,256,468,94);

        Add(this,doctor,282,202,490,242);
        Add(this,pair,282,205,490,230);
        Add(this,result,284,448,480,63);
        Add(this,live,284,211,478,90);
        live.BackColor=Color.FromArgb(232,247,243);
        live.ForeColor=Teal;
        live.TextAlign=ContentAlignment.MiddleLeft;
        live.Padding=new Padding(12,0,8,0);
        Add(this,hint,284,316,480,72);
        Add(this,hide,284,391,215,42);
        hide.Click+=delegate { ToTray(); };
        Add(this,testPlay,284,316,262,46);
        testPlay.Click+=delegate { PlayTest.Show(this); };
        Add(this,stats,567,316,192,46);
        stats.Click+=delegate { MessageBox.Show(this,streamDetails,"Stream measurements"); };
        testPlay.Visible=stats.Visible=false;
        Add(this,manual,284,390,472,42);
        manual.Click+=delegate { ShowFindPC(); };
        try { startup.Checked=StartsAtLogin(); }
        catch(Exception) { startup.Enabled=false; }
        startup.CheckedChanged+=ChangeStartup;
        heading.Text="Getting ready";
        phase.Text="01    /    CHECKING YOUR PC";
        pair.Visible=doctor.Visible=manual.Visible=hide.Visible=hint.Visible=live.Visible=false;
        for(int i=0;i<6;i++) {
            int n=i;
            rows[i]=TextLine(302,31,10);
            Add(doctor,rows[i],0,i*33,290,31);
            fixes[i]=ActionButton(new[]{"Display settings","Graphics settings","Sound settings","Install driver","Network settings","Repair firewall"}[i]);
            Add(doctor,fixes[i],294,i*33,192,32);
            fixes[i].Visible=false;
            fixes[i].Click+=delegate { Repair(n); };
        }
        Add(doctor,check,0,202,120,38);
        Add(doctor,skip,130,202,356,38);
        skip.BackColor=Color.White;
        skip.ForeColor=Teal;
        skip.FlatAppearance.BorderSize=0;
        Add(doctor,restoreState,132,202,245,38);
        restoreState.Visible=false;
        restoreState.Click+=async delegate { await RestorePairings(); };
        recovery.Tick+=async delegate { recovery.Stop(); waitingRetry=false; await Restart(); };
        check.Visible=skip.Visible=false;
        check.Click+=async delegate { await Restart(); };
        skip.Click+=delegate { ShowPair(); };
        Add(pair,pending,2,0,476,34);
        pin.Font=new Font("Consolas",24,FontStyle.Bold);
        pin.TextAlign=HorizontalAlignment.Center;
        pin.UseSystemPasswordChar=true;
        pin.ShortcutsEnabled=true;
        send.Text="Connect";
        send.EnabledChanged+=delegate {
            send.BackColor=send.Enabled?Teal:Color.FromArgb(221,232,233);
        };
        Add(pair,pin,2,55,196,50);
        Add(pair,send,214,54,264,49);
        var warning=TextLine(479,53,10);
        warning.Text="Only approve a device you recognize. It will be able to see your screen and control this PC.";
        Add(pair,warning,2,122,476,58);
        var edit=Link("Change device name");
        Add(pair,edit,2,185,188,36);
        Add(pair,nameBox,196,188,280,32);
        nameBox.Visible=false;
        edit.Click+=delegate { nameBox.Visible=!nameBox.Visible; if(nameBox.Visible) nameBox.Focus(); else if(String.IsNullOrWhiteSpace(nameBox.Text)) nameBox.Text=device.Text; };
        forget.BackColor=Color.FromArgb(146,49,59);
        forget.Enabled=false;
        forget.Click+=async delegate { await Revoke(); };
        paired.SelectedIndexChanged+=delegate { ValidatePin(); };
        device.Items.AddRange(new object[]{"Wii U GamePad","MacBook 12","Wii U TV","iPhone","iPad","Apple TV","Android","Other"});
        device.SelectedIndexChanged+=delegate {
            SelectDevice();
            illustration.Invalidate();
            install.Text=device.Text.StartsWith("Wii U")?"Get WarpU for Wii U":"Get Moonlight";
            if(started && !busy && !repairing && page!=Page.Doctor) RenderPage();
        };
        device.SelectedIndex=0;
        pin.AccessibleName="Four digit PIN shown on the client";
        pending.AccessibleName="Incoming pairing requests";
        paired.AccessibleName="Allowed devices";
        nameBox.AccessibleName="Name this device";
        nameBox.TabIndex=4; pin.TabIndex=1; send.TabIndex=2; pending.TabIndex=0;
        pending.SelectedIndexChanged+=delegate { pin.Clear(); ValidatePin(); };
        pin.TextChanged+=delegate { ValidatePin(); };
        nameBox.TextChanged+=delegate { ValidatePin(); };
        send.Click+=async delegate { await Approve(); };
        send.Enabled=false;
        timer.Tick+=async delegate { await Poll(); };
        Shown += async delegate {
            InitTray();
            try {
                using(var key=Registry.CurrentUser.OpenSubKey(DeviceKey)) {
                    if(key!=null && Convert.ToString(key.GetValue("Dark"))=="1") Theme(true);
                    string value=key==null?null:key.GetValue("Client") as string;
                    if(value=="Wii U") value="Wii U GamePad";
                    if(value!=null && device.Items.Contains(value)) device.SelectedItem=value;
                }
            } catch(Exception) {}
            if(background) ToTray();
            await StartHost();
        };
        Resize += delegate { if(trayReady && WindowState==FormWindowState.Minimized) ToTray(); };
        FormClosed += delegate { tray.Visible=false; paired.Dispose(); forget.Dispose(); startup.Dispose(); };
        Disposed += delegate { watcher.Dispose(); timer.Dispose(); recovery.Dispose(); tray.Dispose(); trayMenu.Dispose(); };
        FormClosing += ClosingHome;
    }

    enum Page { Checking, Doctor, Waiting, Request, Ready, Playing }
    Page page;
    bool exitRequested, manualDoctor;
    string pcName="";
    static readonly Color Ink=Color.FromArgb(21,35,60), Mint=Color.FromArgb(110,236,198), Teal=Color.FromArgb(4,106,94);
    readonly Button testPlay=ActionButton("Test sound and gamepad");
    readonly LinkLabel stats=Link("Stream details");
    string streamDetails="";
    readonly Label welcome=TextLine(470,90,11);
    readonly Label phase=TextLine(300,30,10);
    readonly ProgressBar progress=new ProgressBar { Style=ProgressBarStyle.Marquee,MarqueeAnimationSpeed=28 };
    readonly LinkLabel manual=Link("Can't find this PC?");
    static LinkLabel Link(string text) {
        return new LinkLabel {Text=text,LinkColor=Teal,VisitedLinkColor=Teal,TextAlign=ContentAlignment.MiddleLeft,Cursor=Cursors.Hand};
    }
    void ClientHelp() {
        bool wii=device.Text.StartsWith("Wii U");
        string steps=wii?
            "1. On Aroma choose the Aroma ZIP (.wuhb). For Homebrew Launcher choose the HBL ZIP (.rpx). Use only one package.\r\n\r\n2. Back up your SD card. For a fresh install, copy the wiiu folder to the card root. For upgrades preserve your configuration and keys.\r\n\r\n3. Open WarpU, select this PC under Computers and press A to pair.":
            "1. Install Moonlight on your "+device.Text+".\r\n\r\n2. Connect your controller to that device. On a Mac, use Bluetooth or USB.\r\n\r\n3. Open Moonlight on the same home network and select this PC.";
        if(MessageBox.Show(this,steps+"\r\n\r\nOpen the download page in your browser?","Get the client app",MessageBoxButtons.YesNo)==DialogResult.Yes)
            OpenPage(wii?"https://github.com/onesparecycle/moonlight-wiiu/releases":"https://moonlight-stream.org/");
    }
    bool dark;
    void Theme(bool night) {
        dark=night;
        BackColor=night?Color.FromArgb(29,46,70):Color.White;
        Color text=night?Color.White:Ink, accent=night?Mint:Teal;
        foreach(Control item in Controls.Cast<Control>().Concat(pair.Controls.Cast<Control>()).Concat(doctor.Controls.Cast<Control>())) {
            var link=item as LinkLabel;
            if(link!=null) link.LinkColor=link.VisitedLinkColor=accent;
            else if(item is Label) item.ForeColor=text;
        }
        live.BackColor=night?Color.FromArgb(20,66,73):Color.FromArgb(232,247,243);
        live.ForeColor=phase.ForeColor=skip.ForeColor=accent;
        skip.BackColor=BackColor;
        if(ok!=null) DrawRows();
    }
    void OpenPage(string url) {
        try { Process.Start(new ProcessStartInfo(url){UseShellExecute=true}); }
        catch(Exception) { result.Text="Open "+url; }
    }
    void DrawDevice(object sender,PaintEventArgs e) {
        var g=e.Graphics;
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float scale=((Control)sender).Width/222f;
        g.ScaleTransform(scale,scale);
        using(var line=new Pen(Mint,3))
        using(var sea=new SolidBrush(Color.FromArgb(31,72,97)))
        using(var light=new SolidBrush(Mint))
        using(var deep=new SolidBrush(Ink)) {
            g.FillEllipse(sea,40,5,142,142);
            bool pad=device.Text=="Wii U GamePad", mac=device.Text=="MacBook 12";
            int x=pad?51:31, w=222-2*x;
            if(pad) {
                g.FillEllipse(light,7,37,49,91); g.FillEllipse(light,166,37,49,91);
                g.FillRectangle(light,31,37,160,91);
                g.FillEllipse(deep,23,56,14,14); g.FillEllipse(deep,185,56,14,14);
                g.FillRectangle(deep,23,92,18,6); g.FillRectangle(deep,29,86,6,18);
                for(int j=0;j<4;j++) g.FillEllipse(deep,new[]{180,189,189,198}[j],new[]{91,82,100,91}[j],6,6);
            } else {
                g.FillRectangle(light,x-5,29,w+10,99);
                if(mac) g.FillPolygon(light,new Point[]{new Point(11,132),new Point(211,132),new Point(200,139),new Point(22,139)});
                else g.FillRectangle(light,86,129,50,6);
            }
            int y=pad?43:34;
            g.FillRectangle(deep,x,y,w,2*(82-y));
            g.FillEllipse(Brushes.Gold,126,56,19,19);
            g.FillPolygon(sea,new Point[]{new Point(x+4,110),new Point(83,61),new Point(121,110)});
            g.FillPolygon(light,new Point[]{new Point(80,110),new Point(125,77),new Point(x+w-4,110)});
            g.DrawLine(line,19,22,29,22); g.DrawLine(line,24,17,24,27);
            g.DrawLine(line,190,13,196,13);
        }
    }
    void OpenSettings(Control anchor) {
        var menu=new ContextMenuStrip();
        menu.Items.Add("Check this PC",null,delegate { manualDoctor=true; DrawRows(); ShowChecks(); }).Enabled=started && ok!=null && !busy;
        menu.Items.Add("Paired devices",null,delegate { Devices(); }).Enabled=started;
        menu.Items.Add("Test picture, sound and gamepad",null,delegate { PlayTest.Show(this); });
        menu.Items.Add("Game lists by device",null,async delegate { await EditGameLists(); }).Enabled=started && !busy;
        menu.Items.Add("Add games",null,delegate {
            try { Process.Start(Path.Combine(Root,"WarpULibrary.exe")); }
            catch(Exception e) { result.Text=e.Message; }
        });
        menu.Items.Add("Maintenance and updates",null,delegate { Maintenance.Show(this,ConfigRoot); });
        menu.Items.Add("Session and displays",null,delegate { SessionHealth.Show(this); });
        menu.Items.Add("Virtual display lab",null,delegate { Headless.Show(this); });
        menu.Items.Add("Device profiles",null,delegate { Profiles.Show(this,ConfigRoot); }).Enabled=started;
        bool perDevice=File.Exists(Path.Combine(ConfigRoot,"warpu-profiles-v1.txt"));
        menu.Items.Add(perDevice?"Manual IP disabled by device profiles":"Manual IP timing (advanced)",null,async delegate { await Tune(); }).Enabled=!perDevice && started && !busy && !repairing;
        var login=new ToolStripMenuItem("Start in tray when I sign in") {Checked=startup.Checked,Enabled=startup.Enabled};
        login.Click+=delegate { startup.Checked=!startup.Checked; };
        menu.Items.Add(login);
        var night=new ToolStripMenuItem("Dark home screen") {Checked=dark};
        night.Click+=delegate {
            Theme(!dark);
            try { using(var key=Registry.CurrentUser.CreateSubKey(DeviceKey)) key.SetValue("Dark",dark?1:0); }
            catch(Exception) { result.Text="Theme applies until the next launch."; }
        };
        menu.Items.Add(night);
        menu.Items.Add("Hide to tray",null,delegate { ToTray(); });
        menu.Items.Add("Stop host and exit",null,delegate { ExitHome(); });
        menu.Closed+=delegate { BeginInvoke(new Action(menu.Dispose)); };
        menu.Show(anchor,0,anchor.Height);
    }
    async Task EditGameLists() {
        if(!started || busy || asking || repairing || stopping) return;
        busy=true;
        Map catalog;
        try { catalog=await Exchange("games"); }
        catch(Exception e) { if(!stopping) Failure(e); return; }
        finally { busy=false; ValidatePin(); }
        if(!stopping && !IsDisposed) GameLists.Show(this,ConfigRoot,catalog);
    }
    void Devices() {
        using(var dialog=new Form {Text="Paired devices",StartPosition=FormStartPosition.CenterParent,Font=Font,ClientSize=new Size(504,165),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}) {
            Add(dialog,new Label {Text="These devices can see your screen and control this PC."},18,18,470,35);
            Add(dialog,paired,18,56,465,32);
            Add(dialog,forget,18,98,184,44);
            dialog.FormClosing+=delegate(object o,FormClosingEventArgs a) { if(asking) a.Cancel=true; };
            try { dialog.ShowDialog(this); }
            finally { dialog.Controls.Remove(paired); dialog.Controls.Remove(forget); }
        }
    }
    void ExitHome() {
        exitRequested=true;
        try { Close(); } finally { exitRequested=false; }
    }
    void RenderPage() {
        if(page==Page.Doctor || page==Page.Checking) return;
        var next=ids.Length>0?Page.Request:streaming?Page.Playing:pairedIds.Length>0?Page.Ready:Page.Waiting;
        bool changed=page!=next;
        page=next;
        bool request=next==Page.Request, play=next==Page.Playing, ready=next==Page.Ready;
        welcome.Visible=progress.Visible=doctor.Visible=false;
        pair.Visible=request;
        live.Visible=!request;
        manual.Visible=next==Page.Waiting || ready;
        manual.Left=ready?hide.Right+15:hide.Left;
        manual.Width=ready?hint.Right-manual.Left:hint.Width;
        hint.Visible=!request && !play;
        hide.Visible=play || ready;
        stats.Visible=testPlay.Visible=play;
        AcceptButton=request?send:null;
        if(!request) { pin.Clear(); nameBox.Visible=false; if(String.IsNullOrWhiteSpace(nameBox.Text)) nameBox.Text=device.Text; }
        phase.Text=request?"03    /    PAIRING":play?"NOW PLAYING":ready?"CONNECTED DEVICES":"02    /    FIND YOUR PC";
        heading.Text=request?"Enter the four-digit PIN":play?"Streaming now":ready?"Ready to play":"Connect your device";
        if(!request && !play && result.Text.StartsWith("Pairing failed")) {
            phase.Text="PAIRING INCOMPLETE";
            heading.Text="Try a new PIN";
        }
        string app=device.Text.StartsWith("Wii U")?"WarpU":"Moonlight";
        detail.Text=request?"Check the request below. Enter the code shown on your "+device.Text+".":
            play?"Your game session is open. Check the picture, sound and controller on your device.":
            ready?"In "+app+", choose "+pcName+" and start a game. For a first check, open Desktop if available.":
            "Open "+app+" on your "+device.Text+" and select the PC shown below.";
        if(!request && !play && result.Text.StartsWith("Pairing failed"))
            detail.Text="Choose this PC again on the device you want to add. Existing pairings are unchanged.";
        if(!request && !play) live.Text=ready?"PAIRED DEVICES    /    "+pairedIds.Length+"\r\n"+paired.Text.Split('·')[0].Trim():"PC NAME\r\n"+pcName;
        if(changed) {
            if(!request && !result.Text.StartsWith("Pairing failed")) result.Text="";
            if(request) { result.Text=""; if(ids.Length==1) pin.Focus(); else pending.Focus(); }
        }
    }
    static readonly string ConfigRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WarpU Home","config");
    readonly ComboBox device=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList, AccessibleName="Gaming device" };
    readonly Label live=TextLine(665,52,10);
    readonly Button restoreState=ActionButton("Restore pairings");
    readonly Stopwatch startupClock=Stopwatch.StartNew();
    readonly Queue<DateTime> crashes=new Queue<DateTime>();
    readonly Timer recovery=new Timer();
    readonly Recovery watcher=new Recovery(PrivateAddresses,CapturePixel);
    readonly HashSet<string> addresses=new HashSet<string>();
    string lastDevice="Wii U", backend="", lastVideo="";
    bool streamVisible, listenersReady, sampleSeen, hasDriver, captureOk, streaming, waitingRetry;
    readonly int installerSeconds;
    long firstVideo=-1;
    DateTime lastFrame;
    const string DeviceKey=@"Software\WarpU Home";

    void SelectDevice() {
        if(String.IsNullOrWhiteSpace(nameBox.Text) || nameBox.Text==lastDevice) nameBox.Text=device.Text;
        lastDevice=device.Text;
        Advice();
        if(page==Page.Checking) detail.Text=Preflight();
        if(ids.Length==1 && pair.Visible) pin.Focus();
    }
    string Preflight() {
        return device.Text=="MacBook 12" ? "Connect your controller (for example a DualShock 4) to the Mac. Open Moonlight while we check this PC." :
            device.Text=="Wii U TV" ? "Open WarpU on the same home network. For TV, press +, then ZR on Resolution and A to apply in the new client." :
            device.Text=="Wii U GamePad" ? "Open WarpU on the same home network. For GamePad only, press +, then ZL on Resolution and A to apply in the new client." :
            "Connect your controller to the client and open Moonlight on the same home network.";
    }
    void Advice() {
        hint.Text=device.Text=="MacBook 12" ? "Connect your gamepad to the Mac (DS4 supported by compatible clients).\r\nIn Moonlight try 1280 × 720, H.264, 60 FPS, 7 Mbps." :
            device.Text=="Wii U TV" ? "On Wii U choose 1280 × 720 with GamePad only off.\r\nSuggested   /   1280 × 720   /   H.264   /   60 FPS   /   7 Mbps" :
            device.Text=="Wii U GamePad" ? "In WarpU press X on Home for games. Press A to play.\r\nGamePad   •   854 × 480   •   H.264   •   60 FPS   •   3.5 Mbps" :
            "Connect the gamepad to your client. Select this PC in Moonlight.\r\nStart with client defaults and choose an available game.";
    }
    void RememberDevice() {
        try { using(var key=Registry.CurrentUser.CreateSubKey(DeviceKey)) key.SetValue("Client",device.Text); }
        catch(Exception) { /* A successful pairing does not depend on saving a UI preference. */ }
    }
    static string Describe(Map stream) {
        string[] codecs={"H.264","HEVC","AV1","MPEG-2","H.263+"};
        int format=Convert.ToInt32(stream["codec"]);
        string name=Safe(stream["name"]);
        return (name.Length==0?"Moonlight":name.Substring(0,Math.Min(name.Length,20)))+"  ·  "+
            stream["width"]+" × "+stream["height"]+"  ·  "+stream["fps"]+" FPS target  ·  "+
            (format>=0 && format<codecs.Length?codecs[format]:"Video")+"  ·  "+stream["kbps"]+" kbps";
    }
    static string Playback(Map s,bool compact) {
        string[] transport={"network_window","data_shards","fec_repaired","fec_residual","frame_gaps","idr_requests","frame_jitter_us","jitter_samples"};
        string network="";
        if(transport.All(s.ContainsKey) && Convert.ToInt64(s["network_window"])>0) {
            if(compact) {
                if(Convert.ToInt64(s["fec_residual"])>0 || Convert.ToInt64(s["frame_gaps"])>0) network="  ·  Packet loss";
            } else network="\r\nNetwork #"+s["network_window"]+"    ·    FEC repaired "+s["fec_repaired"]+" / "+s["data_shards"]+"    ·    Missing "+s["fec_residual"]+
                "\r\nFrame gaps "+s["frame_gaps"]+"    ·    IDR requests "+s["idr_requests"]+"    ·    Jitter "+
                (Convert.ToInt64(s["jitter_samples"])>0 ? (Convert.ToDouble(s["frame_jitter_us"])/1000).ToString("0.0")+" ms" : "unavailable");
        }
        if(!s.ContainsKey("feedback_window") || Convert.ToInt64(s["feedback_window"])==0) return network;
        if(!s.ContainsKey("telemetry_lost") || Convert.ToInt64(s["telemetry_lost"])!=0)
            return (compact?"  ·  Incomplete Wii U data":"\r\nWii U measurement incomplete. Some samples were lost.")+network;
        if(!s.ContainsKey("client_fps")) return network;
        string fps="Wii U   "+s["client_fps"]+" FPS";
        if(compact) return "  ·  "+fps+network;
        fps+="    ·    Playback #"+s["feedback_window"]+network;
        string[] fields={"decoded","decode_p95_us","queue_us","audio_peak_ms","assembly_us","draw_us","sample_ms","client_drops","decoder_errors"};
        if(!fields.All(s.ContainsKey)) return "\r\n"+fps+"   ·   Detailed measurements unavailable";
        string decode=Convert.ToInt64(s["decoded"])==0?"unavailable":(Convert.ToDouble(s["decode_p95_us"])/1000).ToString("0.0")+" ms";
        return "\r\n\r\n"+fps+"   ·   "+s["sample_ms"]+" ms sample"+
            "\r\nDecode p95   "+decode+"    ·    Queue   "+(Convert.ToDouble(s["queue_us"])/1000).ToString("0.0")+" ms"+
            "\r\nAssembly   "+(Convert.ToDouble(s["assembly_us"])/1000).ToString("0.0")+" ms    ·    Draw   "+(Convert.ToDouble(s["draw_us"])/1000).ToString("0.0")+" ms"+
            "\r\nAudio queue peak   "+s["audio_peak_ms"]+" ms    ·    Drops   "+s["client_drops"]+"    ·    Decode failures / resyncs   "+s["decoder_errors"];
    }
    void ShowActivity(Map state) {
        var streams=Items(state,"streams").Cast<Map>().ToArray();
        streaming=streams.Length>0;
        object allowed,requested;
        displayStatusAt=state.TryGetValue("_local_request_ms",out requested) && requested is long ? (long)requested : -1;
        ManualDisplayAllowed=state.TryGetValue("display_manual_allowed",out allowed) && Object.Equals(allowed,true);
        var candidate=ManualDisplayAllowed && streams.Length==1 ? streams[0]["id"]+"/"+streams[0]["width"]+"/"+streams[0]["height"]+"/"+streams[0]["fps"] : null;
        displayVideo.Observe(candidate,candidate==null?0:Convert.ToInt64(streams[0]["frames"]),DisplayClock);
        var active=streams.OrderByDescending(x=>Convert.ToInt64(x["frames"])).FirstOrDefault();
        if(active!=null) {
            if(!streamVisible && started && page==Page.Doctor && !repairing && ok!=null) ShowPair();
            streamVisible=true;
            var progress=active["id"]+"/"+active["frames"];
            if(progress!=lastVideo) { lastVideo=progress; lastFrame=DateTime.UtcNow; }
            bool video=Convert.ToInt64(active["frames"])>0;
            if(video && firstVideo<0) firstVideo=startupClock.ElapsedMilliseconds+installerSeconds*1000L;
            var phase=!video?"Starting video":(DateTime.UtcNow-lastFrame).TotalSeconds>6?"No new video frames":"Streaming";
            streamDetails=phase+(streams.Length>1?"   ·   "+streams.Length+" clients":"")+"    "+Describe(active)+"\r\n"+
                "Host frames   "+active["frames"]+(Convert.ToInt32(active["codec"])==0?"    •    H.264 probe   "+backend:"")+
                (firstVideo<0?"":"    •    First video seen after "+(firstVideo/1000)+" s")+Playback(active,false);
            live.Text=phase+Playback(active,true)+(streams.Length>1?"   /   "+streams.Length+" clients":"")+"\r\n"+Describe(active);
            if(trayReady) tray.Text="WarpU Home · "+phase;
        } else {
            streamVisible=false; lastVideo=streamDetails="";
            live.Text=ids.Length>0?"Pairing request   •   Verify the address before entering the PIN.":
                pairedIds.Length>0?"Ready to play   •   Select this PC in your client and open Desktop.":"Waiting for your device   •   Open WarpU or Moonlight.";
            if(trayReady) tray.Text=ids.Length>0?"WarpU Home · Pairing request":"WarpU Home · Ready";
        }
    }

    Recovery.Network network=new Recovery.Network();
    Form findPC;
    Action refreshFindPC;
    void CloseFindPC() {
        if(findPC!=null) findPC.Close();
    }
    void ShowFindPC() {
        if(findPC!=null) { findPC.Activate(); return; }
        var dialog=new Form { Text="Find this PC", Font=Font, ClientSize=new Size(504,364),
            StartPosition=FormStartPosition.CenterParent, FormBorderStyle=FormBorderStyle.FixedDialog,
            MaximizeBox=false, MinimizeBox=false, ShowInTaskbar=false };
        var client=new TextBox { MaxLength=15, AccessibleName="Gaming device IPv4 address, optional" };
        var guidance=new TextBox { Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
            BackColor=SystemColors.Window,AccessibleName="PC connection instructions" };
        var done=ActionButton("Close");
        Add(dialog,new Label {Text="Optional: enter the IPv4 address shown on your gaming device."},18,14,470,40);
        Add(dialog,client,18,55,225,32);
        Add(dialog,guidance,18,96,468,204);
        Add(dialog,done,362,312,124,36);
        done.Click+=delegate { dialog.Close(); };
        dialog.CancelButton=done;
        findPC=dialog;
        refreshFindPC=delegate {
            string text=network.Explain(addresses,client.Text);
            if(guidance.Text!=text) guidance.Text=text;
        };
        client.TextChanged+=delegate { if(refreshFindPC!=null) refreshFindPC(); };
        dialog.FormClosed+=delegate { refreshFindPC=null; findPC=null; };
        refreshFindPC();
        // Keep polling. A pairing request takes the user straight back to the PIN field.
        dialog.Show(this);
    }

    // Only associate addresses with the interface Windows classifies as private.
    static Recovery.Network PrivateAddresses() {
        var result=new Recovery.Network();
        var indices=new HashSet<int>();
        try {
            using(var query=new System.Management.ManagementObjectSearcher(@"root\StandardCimv2",
                "SELECT InterfaceIndex FROM MSFT_NetConnectionProfile WHERE NetworkCategory = 1")) {
                query.Options.Timeout=TimeSpan.FromSeconds(4);
                using(var found=query.Get()) foreach(System.Management.ManagementObject row in found)
                    using(row) indices.Add(Convert.ToInt32(row["InterfaceIndex"]));
            }
            foreach(var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()) {
                if(nic.OperationalStatus!=System.Net.NetworkInformation.OperationalStatus.Up ||
                   !nic.Supports(System.Net.NetworkInformation.NetworkInterfaceComponent.IPv4)) continue;
                try {
                    var props=nic.GetIPProperties();
                    var ipv4=props.GetIPv4Properties();
                    if(ipv4==null) continue;
                    int index=ipv4.Index;
                    bool tunnel=Recovery.Network.PossibleTunnel(nic.NetworkInterfaceType,nic.Description??"");
                    result.Tunnel|=tunnel;
                    if(!indices.Contains(index)) continue;
                    string label=(nic.NetworkInterfaceType==System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211?"Wi-Fi ":"LAN ")+index;
                    foreach(var uni in props.UnicastAddresses) {
                        if(uni.Address.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork) continue;
                        System.Net.IPAddress mask=null;
                        try { mask=uni.IPv4Mask; } catch(Exception) {}
                        result.Links.Add(new Recovery.Link(uni.Address.ToString(),label,mask,tunnel));
                    }
                } catch(System.Net.NetworkInformation.NetworkInformationException) {}
            }
        } catch(Exception) { /* Leave unverified adapters out of the recommended list. */ }
        return result;
    }
    static bool CapturePixel() {
        try {
            using(var image=new Bitmap(1,1))
            using(var g=Graphics.FromImage(image)) g.CopyFromScreen(0,0,0,0,image.Size);
            return true;
        } catch(Exception) { return false; }
    }
    static async Task<Recovery.Result> Listeners(string[] ips,Recovery.Network snapshot,int port) {
        for(int i=0;i<12;i++) {
            try {
                var listeners=System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                var probe=Recovery.Evaluate(ips,snapshot,port,listeners);
                if(probe.ListenersReady || i==11) return probe;
            } catch(Exception) { break; }
            await Task.Delay(150);
        }
        return new Recovery.Result();
    }
    static bool PairingFileValid(string path) {
        try {
            var data=(Map)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path));
            if(!data.ContainsKey("root")) return false;
            var node=(Map)data["root"];
            if(!node.ContainsKey("uniqueid") || String.IsNullOrWhiteSpace(node["uniqueid"] as string)) return false;
            if(!node.ContainsKey("named_devices")) return true;
            var list=node["named_devices"];
            if(list is string) return (string)list=="";
            return ((object[])list).Cast<Map>().All(x=>x.ContainsKey("name") && x.ContainsKey("uuid") && x.ContainsKey("cert"));
        } catch(Exception) { return false; }
    }
    static bool CanRecover(string path) {
        return File.Exists(path) && !PairingFileValid(path) && File.Exists(path+".recovery") && PairingFileValid(path+".recovery");
    }
    static void RecoverFile(string path) {
        if(!CanRecover(path)) throw new IOException("Recovery is no longer available.");
        string staging=path+"."+Guid.NewGuid().ToString("N");
        try {
            File.Copy(path+".recovery",staging);
            File.Replace(staging,path,path+".damaged."+Guid.NewGuid().ToString("N"));
        } finally { if(File.Exists(staging)) File.Delete(staging); }
    }
    async Task RestorePairings() {
        if(busy || stopping || asking || repairing || host!=null) return;
        asking=true;
        try {
            if(MessageBox.Show(this,"Restore the last saved device permissions? Devices listed in the copy can control this PC. The damaged file will be kept locally.",
                "Restore pairings",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            RecoverFile(Path.Combine(ConfigRoot,"sunshine_state.json"));
            restoreState.Visible=false;
        } catch(Exception e) { result.Text=e.Message; return; }
        finally { asking=false; }
        await Restart();
    }
    bool RetryAllowed(DateTime now) {
        while(crashes.Count!=0 && now-crashes.Peek()>TimeSpan.FromMinutes(2)) crashes.Dequeue();
        if(crashes.Count>=2) return false;
        crashes.Enqueue(now);
        return true;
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
        trayMenu.Items.Add("Stop streaming and exit",null,delegate { RestoreHome(); ExitHome(); });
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
        CloseFindPC();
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
            if(MessageBox.Show(forget.FindForm()??this,"Disconnect "+paired.Text+" and remove its access? It will need a new PIN to return.",
                "Remove this device",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            busy=true; pair.Enabled=false;
            var reply=await Exchange(new { forget=id });
            result.Text=(bool)reply["removed"]?"Access removed. Other pairings were kept.":"Could not confirm removal. Check the host log before restarting.";
            string acknowledgement=result.Text;
            UpdateState(await Exchange("status"));
            MessageBox.Show(forget.FindForm()??this,acknowledgement,"Paired devices");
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
        page=Page.Doctor;
        phase.Text="01    /    PC CHECK";
        stats.Visible=testPlay.Visible=welcome.Visible=progress.Visible=hide.Visible=manual.Visible=hint.Visible=live.Visible=pair.Visible=false;
        doctor.Visible=true;
        check.Visible=true; AcceptButton=null;
        if(ok==null) return;
        bool canContinue=ok[0] && !String.IsNullOrEmpty(rows[1].Tag as string);
        skip.Visible=canContinue;
        skip.Text=!ok[4] || !ok[5]?"Try anyway · PC may be unreachable":!ok[3]?"Continue without a gamepad":!ok[2]?"Continue without sound":!ok[1]?"Use software encoding":"Continue";
        heading.Text=ok.All(x=>x)?"PC checks complete":!ok[0]?"Connect a display":!ok[3]?"Set up your controller":"Check this PC";
        detail.Text=!ok[0]?"Windows needs an active screen. Connect or wake the monitor and check again.":!ok[3]?"Install or retry gamepad support. While idle, we check again after a successful install.":"Use the action beside a warning. Checking again restarts the host and stops ongoing streams.";
        result.Text=canContinue?"Checking again restarts the host.":"An active display and a working H.264 encoder are required.";
    }
    void ShowPair() {
        page=Page.Waiting;
        result.Text="";
        RenderPage();
        if(ids.Length==1) pin.Focus();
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
        if(repairing || stopping || busy || asking) return;
        bool recheck=false;
        try {
            if(index==3 && hasDriver) { await Restart(); return; }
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
            bool needsReboot=false;
            using(var p=Process.Start(new ProcessStartInfo(index==3?Driver:Application.ExecutablePath,index==3?"":"--firewall") { UseShellExecute=true,Verb="runas" })) {
                await Task.Run(()=>p.WaitForExit());
                needsReboot=p.ExitCode==3010;
                if(p.ExitCode!=0 && p.ExitCode!=3010) throw new Exception("Repair was cancelled or failed. Check again if needed.");
            }
            if(!stopping) {
                result.Text="Repair finished. Check again to restart the host and verify.";
                if(index==5) {
                    ReadNetwork(); ok[5]=firewall; DrawRows();
                    if(ok.All(x=>x)) ShowPair(); else ShowChecks();
                } else if(needsReboot) result.Text="Windows needs a restart to finish installing the driver.";
                else recheck=!streaming;
            }
        } catch(Exception e) { result.Text=e.Message; }
        finally { repairing=false; doctor.Enabled=true; if(!stopping && started) timer.Start(); }
        if(recheck) await Restart();
    }
    void ReadNetwork() {
        privateNetwork=firewall=false;
        try {
            dynamic policy=Policy();
            privateNetwork=addresses.Count>0 && ((int)policy.CurrentProfileTypes & 2)!=0;
            firewall=RulesPresent(policy);
        } catch { /* Missing rules and unreadable policy must never be shown as passing. */ }
    }
    void DrawRows() {
        string backend=(string)rows[1].Tag;
        fixes[3].Text=hasDriver?"Retry controller":"Install gamepad driver";
        check.BackColor=ok[3]?Color.FromArgb(9,100,93):BackColor;
        check.ForeColor=ok[3]?Color.White:(dark?Mint:Teal);
        string[] labels={"Screen capture", "Video   /   " + (backend==""?"Unavailable":backend),
            sampleSeen?"Game audio captured":"Sound not confirmed",
            "Gamepad support","Home network","Windows Firewall"};
        for(int i=0;i<rows.Length;i++) {
            if(i==2 && !sampleSeen && ok[i]) {
                rows[i].Text="Idle     Test sound in game";
                rows[i].ForeColor=dark?Color.LightGray:Color.DimGray;
                fixes[i].Visible=false;
                continue;
            }
            rows[i].Text=(ok[i]?"OK     ":"Check    ")+labels[i];
            rows[i].ForeColor=ok[i]?(dark?Mint:Color.DarkGreen):(dark?Color.Gold:Color.SaddleBrown);
            fixes[i].Visible=!ok[i];
        }
    }
    void UpdateState(Map state) {
        if(started && ok!=null && state.ContainsKey("port")) {
            var refreshed=watcher.Tick(Items(state,"ips").Select(Safe),Convert.ToInt32(state["port"]),
                Items(state,"streams").Length>0,stopping || repairing || asking);
            if(refreshed!=null) {
                network=refreshed.Snapshot;
                addresses.Clear();
                addresses.UnionWith(refreshed.Addresses);
                bool priorNetwork=ok[4], priorCapture=ok[0], priorFirewall=ok[5];
                if(refreshed.Pending) {
                    listenersReady=ok[4]=false;
                    DrawRows();
                } else {
                    listenersReady=refreshed.ListenersReady;
                    ReadNetwork();
                    ok[4]=addresses.Count>0 && privateNetwork && listenersReady;
                    ok[5]=firewall;
                    if(refreshed.CaptureOk.HasValue) ok[0]=captureOk=refreshed.CaptureOk.Value;
                    DrawRows();
                    if(page==Page.Doctor && ids.Length==0 && !repairing &&
                       (priorNetwork!=ok[4] || priorCapture!=ok[0] || priorFirewall!=ok[5])) {
                        if(ok.All(x=>x) && !manualDoctor) ShowPair();
                        else ShowChecks();
                    }
                }
            }
        }
        addresses.IntersectWith(Items(state,"ips").Select(Safe));
        if(!started) {
            var probe=(Map)state["doctor"];
            ReadNetwork();
            ok=Checks(probe,addresses.Count>0 && privateNetwork && listenersReady,firewall);
            ok[0]=ok[0] && captureOk;
            sampleSeen=(bool)probe["samples"];
            hasDriver=(bool)probe["driver"];
            backend=(string)probe["encoder"];
            rows[1].Tag=probe["encoder"];
            DrawRows();
            if(ok.All(x=>x)) ShowPair(); else ShowChecks();
            started=true;
            if(trayReady && !Visible && !ok.All(x=>x)) tray.ShowBalloonTip(4000,"WarpU Home","Doctor found issues. Open WarpU Home for details.",ToolTipIcon.Warning);
        }
        pcName=Safe(state["pc"]);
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
        if(page==Page.Doctor && ids.Length>0 && ok!=null && ok[0] && (string)rows[1].Tag!="")
            result.Text="Your device is waiting. Choose Continue or Try anyway to enter its PIN.";
        if(ids.Length!=0 || Items(state,"streams").Length!=0) CloseFindPC();
        else if(refreshFindPC!=null) refreshFindPC();
        ShowActivity(state);
        RenderPage();
    }

    async Task<Map> Exchange(object request) {
        var current=host;
        if(current==null || current.HasExited) throw new IOException("Host stopped. Check for another Sunshine instance.");
        string wire=String.Concat(json.Serialize(request).Select(c=>c<128?c.ToString():"\\u"+((int)c).ToString("x4")));
        long requested=DisplayClock;
        current.StandardInput.WriteLine(wire);
        var read=current.StandardOutput.ReadLineAsync();
        if(await Task.WhenAny(read,Task.Delay(60000))!=read) throw new IOException("Host did not respond. Check the graphics driver.");
        var response=await read;
        if(response==null) throw new EndOfStreamException("Host stopped. Check for another Sunshine instance and inspect sunshine.log.");
        var state=(Map)json.DeserializeObject(response);
        // Measure from request start. A slow reply cannot renew an expired display lease.
        if(Object.Equals(request,"status")) state["_local_request_ms"]=current==host && !stopping ? requested : -1;
        return state;
    }
    void Failure(Exception e) {
        CloseFindPC();
        bool uncertain=host!=null && !host.HasExited;
        bool crashed=host!=null && (host.HasExited || e is EndOfStreamException) && !stopping;
        pin.Clear(); ids=new string[0]; pending.Items.Clear(); lastVideo=""; streaming=false; ClearDisplay();
        live.Visible=hint.Visible=false;
        if(crashed && RetryAllowed(DateTime.UtcNow)) {
            waitingRetry=true;
            recovery.Interval=crashes.Count==1?1500:5000;
            recovery.Start();
        }
        if(trayReady) {
            tray.Text=uncertain?"WarpU Home · Status unavailable":"WarpU Home · Host stopped";
            if(!Visible) tray.ShowBalloonTip(4000,"WarpU Home",uncertain?"Host may still be running. Open WarpU Home.":"Host stopped. Open WarpU Home to check this PC.",ToolTipIcon.Error);
        }
        timer.Stop(); started=false; ok=null; page=Page.Doctor; phase.Text="HOST STATUS";
        stats.Visible=testPlay.Visible=hide.Visible=welcome.Visible=progress.Visible=manual.Visible=pair.Visible=false;
        doctor.Visible=true; check.Visible=true; skip.Visible=false;
        foreach(var c in rows) c.Text="";
        foreach(var c in fixes) c.Visible=false;
        heading.Text=waitingRetry?"Reconnecting…":uncertain?"Status unavailable":"Host unavailable";
        detail.Text=waitingRetry?"Host stopped. Retrying automatically. Reopen the game on your client if needed.":uncertain?"The host may still be running. Check again to restart it.":e.Message;
        result.Text=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WarpU Home","config","sunshine.log");
    }
    bool OfferRecovery(string file) {
        bool recoverable=CanRecover(file);
        restoreState.Visible=recoverable;
        return recoverable;
    }
    async Task StartHost() {
        CloseFindPC();
        watcher.Reset(); manualDoctor=false;
        try {
            if(Process.GetProcessesByName("sunshine").Length>0 || Process.GetProcessesByName("WarpUHost").Length>0)
                throw new IOException("Another streaming host is running. Close it and click Check again.");
            string stateFile=Path.Combine(ConfigRoot,"sunshine_state.json");
            if(OfferRecovery(stateFile)) throw new IOException("Pairing data is damaged. Review the recovery option below.");
            networkTask=Task.Run(()=>PrivateAddresses());
            captureOk=CapturePixel();
            host=Process.Start(new ProcessStartInfo(Host) { WorkingDirectory=Root,UseShellExecute=false,
                CreateNoWindow=true, RedirectStandardInput=true,RedirectStandardOutput=true });
            await Poll();
            if(started && !stopping) timer.Start();
        } catch(Exception e) { Failure(e); }
    }
    Task<Recovery.Network> networkTask;
    async Task Poll() {
        if(busy || stopping || repairing || asking) return;
        busy=true;
        try {
            var state=await Exchange("status");
            if(!started && !stopping) {
                addresses.Clear();
                network=new Recovery.Network();
                if(await Task.WhenAny(networkTask,Task.Delay(5000))==networkTask)
                    network=await networkTask;
                var verified=await Listeners(Items(state,"ips").Select(Safe).ToArray(),network,Convert.ToInt32(state["port"]));
                addresses.UnionWith(verified.Addresses);
                listenersReady=verified.ListenersReady;
            }
            if(!stopping) UpdateState(state);
        } catch(Exception e) { if(!stopping) Failure(e); }
        finally { busy=false; ValidatePin(); }
    }
    async Task Approve() {
        if(busy || asking || stopping || !send.Enabled || pending.SelectedIndex<0 || pending.SelectedIndex>=ids.Length) return;
        busy=true; send.Enabled=false; pending.Enabled=false; device.Enabled=nameBox.Enabled=false;
        var request=new { id=ids[pending.SelectedIndex], pin=pin.Text, name=nameBox.Text.Trim() };
        pin.Clear(); result.Text="Waiting for your device to finish pairing…";
        try {
            var response=await Exchange(request);
            if(!stopping && (bool)response["approved"]) {
                RememberDevice();
                var previous=pairedIds;
                result.Text="Paired. Select Desktop or Steam Big Picture on your device. Check the gamepad and sound.";
                UpdateState(await Exchange("status"));
                var added=pairedIds.Except(previous).ToArray();
                if(added.Length==1) paired.SelectedIndex=Array.IndexOf(pairedIds,added[0]);
                RenderPage();
            } else if(!stopping) result.Text="Pairing failed. Request a fresh PIN. If it repeats, check free space and access to your Windows profile.";
        } catch(Exception e) { if(!stopping) Failure(e); }
        finally { busy=false; device.Enabled=nameBox.Enabled=true; pending.Enabled=ids.Length>0; ValidatePin(); }
    }
    async Task StopHost() {
        ClearDisplay(); timer.Stop();
        var old=host;
        if(old==null) return;
        try {
            if(!old.HasExited) {
                try { old.StandardInput.Close(); } catch(IOException) {}
                await Task.Run(()=>old.WaitForExit(12000));
                if(!old.HasExited) throw new IOException("Host is still closing. Wait a moment and try again.");
            }
        } finally { if(old.HasExited) { old.Dispose(); host=null; } }
    }
    async Task Restart() {
        if(stopping || busy || repairing || asking) return;
        if(streaming && MessageBox.Show(this,"Rechecking stops active streams. Restart the host now?",Text,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
        recovery.Stop(); waitingRetry=false;
        pin.Clear(); pending.Items.Clear(); ids=new string[0]; lastVideo="";
        page=Page.Checking; phase.Text="01    /    CHECKING YOUR PC";
        stats.Visible=testPlay.Visible=pair.Visible=live.Visible=hint.Visible=manual.Visible=hide.Visible=false;
        welcome.Visible=progress.Visible=true;
        doctor.Visible=false;
        foreach(var row in rows) row.Text="";
        foreach(var fix in fixes) fix.Visible=false;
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
        if(!exitRequested && trayReady && e.CloseReason==CloseReason.UserClosing) { ToTray(); return; }
        if(stopping || repairing || asking) return;
        if(started && MessageBox.Show("Closing WarpU Home stops streaming. Minimize to keep playing. Exit?",Text,MessageBoxButtons.YesNo)!=DialogResult.Yes) return;
        recovery.Stop(); stopping=true;
        try { await StopHost(); }
        catch(Exception ex) { stopping=false; Failure(ex); return; }
        FormClosing-=ClosingHome;
        BeginInvoke(new Action(Close));
    }

    static int CheckLogic() {
        var sample=new Map{{"feedback_window",0},{"client_fps",59},{"telemetry_lost",0}};
        if(Playback(sample,true)!="") return 71;
        sample["feedback_window"]=1;
        if(!Playback(sample,true).Contains("59 FPS")) return 72;
        if(!Playback(sample,false).Contains("unavailable")) return 74;
        foreach(string key in new[]{"network_window","data_shards","fec_repaired","fec_residual","frame_gaps","idr_requests","frame_jitter_us","jitter_samples"}) sample[key]=1;
        if(!Playback(sample,true).Contains("Packet loss") || !Playback(sample,false).Contains("FEC repaired")) return 75;
        sample["network_window"]=2;
        if(!Playback(sample,false).Contains("Network #2") || !Playback(sample,false).Contains("Playback #1")) return 76;
        sample["feedback_window"]=0;
        if(!Playback(sample,true).Contains("Packet loss") || Playback(sample,false).Contains("FPS")) return 81;
        sample["feedback_window"]=1;
        sample["telemetry_lost"]=1;
        if(Playback(sample,true).Contains("FPS")) return 73;
        Profiles.SelfTest();
        SessionHealth.SelfTest();
        Headless.SelfTest();
        Recovery.SelfTest();
        GameLists.SelfTest();
        PlayTest.SelfTest();
        Maintenance.SelfTest();
        string temporary=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        try {
            string file=Path.Combine(temporary,"state");
            File.WriteAllText(file,"{");
            if(CanRecover(file)) return 24;
            File.WriteAllText(file+".recovery","{\"root\":{\"named_devices\":[]}}");
            if(CanRecover(file)) return 27;
            File.WriteAllText(file+".recovery","{\"root\":{\"uniqueid\":\"test\",\"named_devices\":[]}}");
            if(!CanRecover(file)) return 25;
            using(var hidden=new Home(true)) if(!hidden.OfferRecovery(file)) return 28;
            RecoverFile(file);
            if(!PairingFileValid(file) || CanRecover(file)) return 26;
        } finally { Directory.Delete(temporary,true); }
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
            info["streams"]=new object[0];
            form.started=true;
            form.UpdateState(info); form.ValidatePin();
            if(form.send.Enabled) return 13;
            form.ShowFindPC();
            if(form.findPC==null || !form.findPC.Visible) return 29;
            info["requests"]=new object[]{new Map{{"id","first"},{"address","192.168.1.1"},{"name","Remote"}}};
            form.UpdateState(info); form.pin.Text="0123";
            if(!form.send.Enabled || form.findPC!=null || form.refreshFindPC!=null) return 14;
            info["requests"]=new object[0]; form.UpdateState(info);
            if(form.pin.Text!="") return 15;
            form.UpdateClients(new[]{new Map{{"name","TV"},{"id","a"}},new Map{{"name","TV"},{"id","b"}}});
            form.paired.SelectedIndex=1;
            form.UpdateClients(new[]{new Map{{"name","TV"},{"id","b"}}});
            if(form.paired.SelectedIndex!=0 || form.pairedIds[0]!="b") return 16;
            form.UpdateClients(new Map[0]);
            if(form.forget.Enabled) return 17;
            form.device.SelectedIndex=1;
            if(!form.hint.Text.Contains("1280") || !form.hint.Text.Contains("DS4") || form.nameBox.Text!="MacBook 12") return 18;
            var now=DateTime.UtcNow;
            if(!form.RetryAllowed(now) || !form.RetryAllowed(now) || form.RetryAllowed(now) || !form.RetryAllowed(now.AddMinutes(3))) return 21;
            info["streams"]=new object[]{new Map{{"id",1},{"name","MacBook"},{"frames",14},{"codec",0},{"fps",60},{"width",1280},{"height",720},{"kbps",7000}}};
            form.UpdateState(info);
            if(!form.streaming || !form.live.Text.Contains("1280") || form.firstVideo<0) return 22;
            if(form.DisplayStream!=null || form.StatusAfter(-1)) return 75;
            foreach(object denied in new object[]{ false, "true", 1, null }) {
                info["display_manual_allowed"]=denied;
                form.ShowActivity(info);
                if(form.DisplayStream!=null) return 76;
            }
            info["display_manual_allowed"]=true;
            form.ShowActivity(info);
            if(form.DisplayStream!=null) return 80;
            ((Map)((object[])info["streams"])[0])["frames"]=15;
            form.ShowActivity(info);
            if(form.DisplayStream!="1/1280/720/60") return 77;
            var stream=((object[])info["streams"])[0];
            info["streams"]=new object[]{stream,stream};
            form.ShowActivity(info);
            if(form.DisplayStream!=null) return 78;
            info["_local_request_ms"]=form.DisplayClock;
            form.ShowActivity(info);
            if(form.StatusAfter(form.displayStatusAt) || !form.StatusAfter(-1)) return 79;
            form.stopping=true;
            if(form.StatusAfter(-1)) return 80;
            form.stopping=false;
            form.displayStatusAt=form.DisplayClock-10000;
            if(form.StatusAfter(form.displayStatusAt-1)) return 81;
            form.ClearDisplay();
            if(form.StatusAfter(-1) || form.ManualDisplayAllowed) return 82;
            info["streams"]=new object[0];
            form.UpdateState(info);
            if(form.streaming || form.live.Text.Contains("1280") || form.DisplayStream!=null) return 23;
        }
        return 0;
    }

    [STAThread]
    static int Main(string[] args) {
        if(args.Length==1 && args[0]=="--display-watchdog") return Headless.Watch();
        try {
            if(args.Length==1 && args[0]=="--firewall") return ConfigureFirewall(false);
            if(args.Length==1 && args[0]=="--remove-firewall") return ConfigureFirewall(true);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length==1 && args[0]=="--test") {
                try { return CheckLogic(); }
                catch(Exception failure) { Console.Error.WriteLine(failure.ToString()); return 1; }
            }
            bool background=args.Length==1 && args[0]=="--background";
            int seconds=0;
            if(!background && args.Length!=0) {
                uint tick;
                if(args.Length!=1 || !args[0].StartsWith("--setup=") || !UInt32.TryParse(args[0].Substring(8),out tick)) return 4;
                seconds=(int)(unchecked((uint)Environment.TickCount-tick)/1000);
                if(seconds>86400) seconds=0;
            }
            bool first;
            using(var signal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,@"Local\WarpUHomeShow",out first)) {
                if(!first) { if(!background) signal.Set(); return 0; }
                using(var form=new Home(background,seconds)) {
                    var restore=new Timer { Interval=600 };
                    restore.Tick+=delegate { if(signal.WaitOne(0)) form.RestoreHome(); };
                    restore.Start();
                    Application.Run(form);
                    restore.Dispose();
                }
            }
            return 0;
        } catch(Exception e) {
            if(args.Length==0 || args[0].StartsWith("--setup=")) MessageBox.Show(e.Message,"WarpU Home");
            return 1;
        }
    }
}
