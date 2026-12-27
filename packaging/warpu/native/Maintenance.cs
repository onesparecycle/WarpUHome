// SPDX-License-Identifier: GPL-3.0-only
// On-demand checks. Never launches an installer, changes a session or uploads a report.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Map = System.Collections.Generic.Dictionary<string, object>;

internal static class Maintenance {
    const string Repo="onesparecycle/WarpUHome";
    const string TagPattern=@"\Awarpu-v(20[0-9]{2}\.[0-9]{4}\.[0-9]{1,8})(-rc\.[1-9][0-9]{0,7})?\z";
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);

    static Version Installed() {
        try {
            string v=File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"WarpU-Home-version.txt")).Trim();
            if(Regex.IsMatch(v,@"\A20[0-9]{2}\.[0-9]{4}\.[0-9]{1,8}\z")) return Version.Parse(v);
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
        return null;
    }

    // Only compare releases of this product with an installer and a checksum file.
    // The browser destination is constructed locally and never taken from the response.
    static string SelectRelease(string body,bool preview,Version installed) {
        var releases=(object[])new JavaScriptSerializer {MaxJsonLength=4194304}.DeserializeObject(body);
        string tag=null;
        Version best=installed;
        foreach(Map r in releases) {
            if((bool)r["draft"] || (!preview && (bool)r["prerelease"])) continue;
            var match=Regex.Match((string)r["tag_name"],TagPattern);
            if(!match.Success || match.Groups[2].Success!=(bool)r["prerelease"]) continue;
            Version candidate=Version.Parse(match.Groups[1].Value);
            if(candidate<=installed || candidate<best || (candidate==best && (bool)r["prerelease"])) continue;
            var assets=((object[])r["assets"]).Cast<Map>().Where(a=>(string)a["state"]=="uploaded").Select(a=>(string)a["name"]);
            if(!assets.Contains("WarpU-Home-Setup-x64.exe") || !assets.Contains("SHA256SUMS")) continue;
            best=candidate;
            tag=match.Value;
        }
        return tag;
    }

    static string CheckRelease(bool preview,Version installed) {
        var request=(HttpWebRequest)WebRequest.Create("https://api.github.com/repos/"+Repo+"/releases?per_page=50");
        // Win11 has .NET Framework 4.8. Use the per-request property even when
        // the in-box compiler references the original 4.0 framework surface.
        var policy=typeof(HttpWebRequest).GetProperty("SslProtocols");
        if(policy!=null) policy.SetValue(request,System.Security.Authentication.SslProtocols.None,null);
        request.UserAgent="WarpU-Home";
        request.Accept="application/vnd.github+json";
        request.Timeout=request.ReadWriteTimeout=12000;
        request.AllowAutoRedirect=false;
        using(var response=(HttpWebResponse)request.GetResponse())
        using(var stream=response.GetResponseStream())
        using(var buffer=new MemoryStream()) {
            if(response.StatusCode!=HttpStatusCode.OK) throw new IOException();
            byte[] data=new byte[16384];
            int n;
            while((n=stream.Read(data,0,data.Length))>0) {
                if(buffer.Length+n>4194304) throw new InvalidDataException();
                buffer.Write(data,0,n);
            }
            return SelectRelease(Utf8.GetString(buffer.ToArray()),preview,installed);
        }
    }

    // A read-only local check. An active interface cannot prove reachability from a client.
    static int PrivateAdapters() {
        var active=new HashSet<int>();
        foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()) {
            if(nic.OperationalStatus!=OperationalStatus.Up || nic.NetworkInterfaceType==NetworkInterfaceType.Loopback ||
               !nic.Supports(NetworkInterfaceComponent.IPv4)) continue;
            var p=nic.GetIPProperties();
            if(p.UnicastAddresses.Any(u=>u.Address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork &&
                !IPAddress.IsLoopback(u.Address))) active.Add(p.GetIPv4Properties().Index);
        }
        var indices=new HashSet<int>();
        using(var query=new ManagementObjectSearcher(@"root\StandardCimv2",
            "SELECT InterfaceIndex FROM MSFT_NetConnectionProfile WHERE NetworkCategory = 1")) {
            query.Options.Timeout=TimeSpan.FromSeconds(4);
            using(var rows=query.Get()) foreach(ManagementObject row in rows)
                using(row) indices.Add(Convert.ToInt32(row["InterfaceIndex"]));
        }
        return active.Count(indices.Contains);
    }

    static Map Probe() {
        var version=Installed();
        var report=new Map {{"schema",1},{"build",version==null?null:version.ToString()},
            {"visibleDisplays",null},{"desktopPixelReadable",false},{"privateIPv4Adapters",null}};
        try {
            report["visibleDisplays"]=Screen.AllScreens.Length;
            using(var pixel=new Bitmap(1,1))
            using(var g=Graphics.FromImage(pixel)) g.CopyFromScreen(0,0,0,0,pixel.Size);
            report["desktopPixelReadable"]=true;
        } catch(Exception) { /* No pixels or local error text are retained. */ }
        try { report["privateIPv4Adapters"]=PrivateAdapters(); }
        catch(Exception) { /* Unknown is distinct from zero. */ }
        return report;
    }

    // A snapshot stores only these scalar tuning values. Never copy a configuration,
    // a command, a peer address or a credential into the snapshot.
    static readonly Dictionary<string,int[]> Limits=new Dictionary<string,int[]> {
        {"max_bitrate",new[]{0,1000000}}, {"fec_percentage",new[]{0,100}},
        {"nvenc_preset",new[]{1,7}}, {"nvenc_vbv_increase",new[]{0,400}},
        {"hevc_mode",new[]{0,3}}, {"av1_mode",new[]{0,3}}
    };

    static void CheckValue(string key,string value) {
        int n;
        if(!Limits.ContainsKey(key) || !Regex.IsMatch(value,@"\A[0-9]{1,7}\z") ||
            !int.TryParse(value,out n) || n<Limits[key][0] || n>Limits[key][1])
            throw new InvalidDataException("Unsupported tuning value.");
    }

    static string Snapshot(string config,out string remaining) {
        var found=new Dictionary<string,string>();
        var rest=new StringBuilder();
        foreach(Match m in Regex.Matches(config,@"[^\r\n]*(?:\r\n|\n|\r|\z)")) {
            string line=m.Value;
            string[] parts=line.Split('#')[0].Split(new[]{'='},2);
            if(parts.Length!=2) { rest.Append(line); continue; }
            string key=parts[0].Trim(), value=parts[1].Trim();
            if(value.StartsWith("[") && value.Count(c=>c=='[')!=value.Count(c=>c==']'))
                throw new InvalidDataException("Multiline configuration requires manual editing.");
            if(!Limits.ContainsKey(key)) { rest.Append(line); continue; }
            CheckValue(key,value);
            if(found.ContainsKey(key)) throw new InvalidDataException("Duplicate tuning option.");
            found.Add(key,value);
            if(line.Contains("#")) rest.Append(line.Substring(line.IndexOf('#')));
        }
        remaining=rest.ToString();
        return String.Join("\n",Limits.Keys.Select(k=>k+"="+(found.ContainsKey(k)?found[k]:"default")));
    }

    static string Restore(string current,string snapshot) {
        string remaining;
        Snapshot(current,out remaining);
        var seen=new HashSet<string>();
        var restored=new StringBuilder(remaining);
        if(remaining.Length>0 && !remaining.EndsWith("\n")) restored.AppendLine();
        foreach(string row in snapshot.Split('\n')) {
            string[] pair=row.Split('=');
            if(pair.Length!=2 || !Limits.ContainsKey(pair[0]) || !seen.Add(pair[0])) throw new InvalidDataException();
            if(pair[1]=="default") continue;
            CheckValue(pair[0],pair[1]);
            restored.AppendLine(pair[0]+" = "+pair[1]);
        }
        if(seen.Count!=Limits.Count) throw new InvalidDataException();
        return restored.ToString();
    }

    static void Write(string path,string content,string expected) {
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllText(temp,content,Utf8);
            if(expected==null) File.Move(temp,path);
            else {
                if(Utf8.GetString(File.ReadAllBytes(path))!=expected) throw new IOException("Settings changed.");
                File.Replace(temp,path,null);
            }
        } finally { if(File.Exists(temp)) File.Delete(temp); }
    }

    static void Manage(string root,bool restore) {
        string config=Path.Combine(root,"sunshine.conf");
        string saved=Path.Combine(root,"warpu-video-v1.snapshot");
        string original=Utf8.GetString(File.ReadAllBytes(config));
        if(original.StartsWith("\uFEFF",StringComparison.Ordinal) || original.IndexOf('\0')!=-1) throw new InvalidDataException();
        string copy=File.Exists(saved)?Utf8.GetString(File.ReadAllBytes(saved)):null;
        if(restore) {
            if(copy==null) throw new FileNotFoundException();
            Write(config,Restore(original,copy),original);
        } else {
            string rest;
            Write(saved,Snapshot(original,out rest),copy);
        }
    }

    static T Place<T>(Form form,T c,int x,int y,int w,int h) where T:Control {
        c.SetBounds(x,y,w,h);
        form.Controls.Add(c);
        return c;
    }

    internal static void Show(Form owner,string configRoot) {
        using(var f=new Form { Text="Maintenance", Font=owner.Font, StartPosition=FormStartPosition.CenterParent,
            AutoScaleMode=AutoScaleMode.Dpi, AutoScaleDimensions=new SizeF(96,96), BackColor=Color.White,
            FormBorderStyle=FormBorderStyle.FixedDialog, MaximizeBox=false, MinimizeBox=false,
            AutoScroll=true, ClientSize=new Size(572,490) }) {
            var installed=Installed();
            Place(f,new Label {Text="WarpU Home   /   "+(installed==null?"Unknown build":installed.ToString())},22,18,530,28);
            var channel=Place(f,new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList},22,52,244,34);
            channel.Items.AddRange(new[]{"Stable","Stable and previews"});
            channel.SelectedIndex=0;
            var updates=Place(f,new Button {Text="Check GitHub for updates",Enabled=installed!=null},277,48,270,37);
            var updateInfo=Place(f,new Label {Text="Manual checks only. No installer is downloaded or run."},22,94,528,45);
            Place(f,new Label {Text="Quick check   /   Your game keeps running"},22,147,530,26);
            var refresh=Place(f,new Button {Text="Check screen and network"},22,176,244,37);
            var export=Place(f,new Button {Text="Save check as JSON", Enabled=false},277,176,270,37);
            var info=Place(f,new Label {Text="Reports contain the build, display count, screen access result and number of private IPv4 adapters. Nothing is uploaded."},22,225,530,59);
            Place(f,new Label {Text="Local snapshot   /   Bitrate cap, FEC, HEVC and AV1 modes, NVIDIA preset and buffer increase. Pairings and addresses stay untouched."},22,298,530,64);
            var save=Place(f,new Button {Text="Save snapshot"},22,363,244,37);
            var restore=Place(f,new Button {Text="Restore snapshot"},277,363,270,37);
            var outcome=Place(f,new Label {Text="Restored settings take effect the next time you start the host."},22,415,530,65);
            updates.Click+=async delegate {
                channel.Enabled=updates.Enabled=false;
                updateInfo.Text="Checking the latest 50 public releases…";
                bool preview=channel.SelectedIndex==1;
                try {
                    string tag=await Task.Run(()=>CheckRelease(preview,installed));
                    if(f.IsDisposed || !f.Visible) return;
                    updateInfo.Text=tag==null?"No newer matching build found in the last 50 releases.":"Available   "+tag;
                    if(tag!=null && MessageBox.Show(f,"View "+tag+" on GitHub in your browser?","New build",
                        MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                        Process.Start(new ProcessStartInfo("https://github.com/"+Repo+"/releases/tag/"+tag){UseShellExecute=true});
                } catch(Exception) {
                    if(!f.IsDisposed) updateInfo.Text="Could not check or open GitHub. Try again later.";
                } finally { if(!f.IsDisposed) channel.Enabled=updates.Enabled=true; }
            };
            Map report=null;
            refresh.Click+=async delegate {
                export.Enabled=refresh.Enabled=false;
                info.Text="Checking Windows…";
                try {
                    report=await Task.Run(()=>Probe());
                    if(f.IsDisposed) return;
                    info.Text="Displays   "+(report["visibleDisplays"]??"unknown")+"     Readable desktop pixel   "+
                        ((bool)report["desktopPixelReadable"]?"yes":"no")+"\r\nPrivate IPv4 adapters   "+
                        (report["privateIPv4Adapters"]??"unknown")+"     Client reachability untested.";
                    export.Enabled=true;
                } catch(Exception) { if(!f.IsDisposed) info.Text="Windows check unavailable."; }
                finally { if(!f.IsDisposed) refresh.Enabled=true; }
            };
            export.Click+=delegate {
                using(var dialog=new SaveFileDialog {Filter="JSON report|*.json",FileName="WarpU-check.json",AddExtension=true,OverwritePrompt=false}) {
                    if(dialog.ShowDialog(f)!=DialogResult.OK) return;
                    try {
                        if(!dialog.FileName.EndsWith(".json",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                        Write(dialog.FileName,new JavaScriptSerializer().Serialize(report),null);
                        info.Text="Report saved locally. Nothing was uploaded.";
                    } catch(Exception) { info.Text="Choose a new .json file name in a writable folder."; }
                }
            };
            EventHandler manage=delegate(object sender,EventArgs args) {
                bool restoring=sender==restore;
                if(MessageBox.Show(f,restoring?"Replace these six settings with saved values and defaults?":"Replace the local tuning snapshot?",
                    "Video settings",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                try {
                    Manage(configRoot,restoring);
                    outcome.Text=restoring?"Settings restored. Restart the host after playing to apply them.":"Snapshot saved in your local WarpU Home profile.";
                } catch(FileNotFoundException) { outcome.Text="Missing settings or snapshot. Start the host and save a snapshot first."; }
                catch(Exception) { outcome.Text="Could not apply changes. Check permissions, snapshot format and tuning values."; }
            };
            save.Click+=manage;
            restore.Click+=manage;
            f.ShowDialog(owner);
        }
    }

    internal static void SelfTest() {
        const string assets="\"assets\":[{\"name\":\"SHA256SUMS\",\"state\":\"uploaded\"},{\"name\":\"WarpU-Home-Setup-x64.exe\",\"state\":\"uploaded\"}]";
        string a="{\"tag_name\":\"warpu-v2026.1228.1\",\"draft\":false,\"prerelease\":false,"+assets+"}";
        string b=a.Replace("1228.1","1228.2-rc.3").Replace("prerelease\":false","prerelease\":true");
        string body="["+b+","+a+","+a.Replace("1228.1","1228.9").Replace("uploaded","new")+","+a.Replace("1228.1","1228.7/extra")+","+a.Replace("1228.1","1228.8").Replace("draft\":false","draft\":true")+"]";
        var old=new Version(2026,1228,0);
        if(SelectRelease(body,false,old)!="warpu-v2026.1228.1" || SelectRelease(body,true,old)!="warpu-v2026.1228.2-rc.3" ||
            SelectRelease(body,true,new Version(2026,1228,2))!=null) throw new Exception("Release channel selection failed.");
        string directory=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try {
            string config=Path.Combine(directory,"sunshine.conf");
            const string other="warpu_peer = 192.168.1.1\r\npassword = never-save\r\n";
            File.WriteAllText(config,other+"fec_percentage = 25 # never-save\r\n",Utf8);
            Manage(directory,false);
            string file=Path.Combine(directory,"warpu-video-v1.snapshot");
            string copy=File.ReadAllText(file);
            if(copy.Contains("never-save") || copy.Contains("192.168")) throw new Exception("Snapshot leaked private data.");
            File.WriteAllText(config,other+"nvenc_preset = 3\r\n",Utf8);
            Manage(directory,true);
            if(File.ReadAllText(config)!=other+"fec_percentage = 25\r\n") throw new Exception("Restore failed.");
            foreach(string extra in new[]{"\nupnp=1","\nfec_percentage=1","\nmax_bitrate=12"}) {
                try { Restore(other,copy+extra); throw new Exception("Unexpected snapshot field."); }
                catch(InvalidDataException) {}
            }
            try { Restore(other,copy.Replace("fec_percentage=25","fec_percentage=101")); throw new Exception("Invalid FEC value."); }
            catch(InvalidDataException) {}
            try { Write(config,"changed",null); throw new Exception("New report overwrote an existing file."); }
            catch(IOException) {}
            try { Write(config,"changed","stale"); throw new Exception("Missed concurrent edit."); }
            catch(IOException) {}
        } finally { Directory.Delete(directory,true); }
    }
}
