// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using Map = System.Collections.Generic.Dictionary<string, object>;

/// <summary>Import selected games into this user's native WarpU Home application list.</summary>
internal sealed class GameLibrary : Form {
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static readonly string Config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                                 "WarpU Home", "config", "apps.json");
    readonly CheckedListBox games = new CheckedListBox { Dock=DockStyle.Fill, CheckOnClick=true, HorizontalScrollbar=true,
                                                         AccessibleName="Games to add", IntegralHeight=false };
    readonly Label status = new Label { Dock=DockStyle.Fill, AutoEllipsis=true, TextAlign=ContentAlignment.MiddleLeft };
    readonly Button add = new Button { Text="Add selected games", AutoSize=true, Enabled=false };
    readonly Button browse = new Button { Text="Choose a game EXE…", AutoSize=true };
    readonly Button scan = new Button { Text="Refresh Steam", AutoSize=true };

    sealed class Game {
        public readonly string Name, Target;
        public readonly bool Steam;
        public Game(string name,string target,bool steam) {
            Name=name.Trim();
            Target=target;
            Steam=steam;
            if(Name.Length==0 || Name.Length>180 || Name.Contains("$(") || Name.Contains("$$") ||
               Name.Any(c=>Char.IsControl(c) || Char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format))
                throw new InvalidDataException("This game name is unsupported.");
        }
        public string Command { get { return Steam ? "steam://rungameid/"+Target : "\""+Target+"\""; } }
        public override string ToString() { return Name+"    ·    "+(Steam?"Steam #"+Target:Target); }
        public Map Entry() {
            if(Steam) {
                uint id;
                if(!UInt32.TryParse(Target,out id) || id==0 || id.ToString()!=Target)
                    throw new InvalidDataException("Invalid Steam app ID.");
            } else {
                if(!LocalPath(Target) || !String.Equals(Path.GetExtension(Target),".exe",StringComparison.OrdinalIgnoreCase) ||
                   !File.Exists(Target) || !String.Equals(Target,Path.GetFullPath(Target),StringComparison.Ordinal) ||
                   Target.IndexOfAny("\"%$!^&|<>".ToCharArray())>=0)
                    throw new InvalidDataException("Choose a local game EXE without arguments or command characters.");
            }
            var item = new Map { {"name",Name},{"cmd",Command},{"elevated",false},{"auto-detach",true},{"wait-all",true} };
            if(Steam) item["image-path"]="steam.png";
            else item["working-dir"]=Path.GetDirectoryName(Target);
            return item;
        }
    }

    static bool LocalPath(string path) {
        return Regex.IsMatch(path,@"^[A-Za-z]:[\\/]") && path.IndexOf(':',2)<0 &&
               !path.Any(Char.IsControl) && new DriveInfo(path.Substring(0,1)).DriveType==DriveType.Fixed;
    }
    static string ReadSmall(string file) {
        if(new FileInfo(file).Length>2097152) throw new InvalidDataException("File too large to import safely.");
        return File.ReadAllText(file,Utf8);
    }
    static IEnumerable<string> Fields(string data,string key) {
        var pattern="(?im)^\\s*\""+Regex.Escape(key)+"\"\\s*\"([^\"\\r\\n]*)\"";
        foreach(Match match in Regex.Matches(data,pattern))
            yield return match.Groups[1].Value.Replace(@"\\",@"\");
    }
    static bool BadManifest(Exception e) {
        return e is IOException || e is InvalidDataException || e is UnauthorizedAccessException ||
               e is ArgumentException || e is NotSupportedException;
    }
    static Game ReadManifest(string file) {
        string data=ReadSmall(file);
        string id=Fields(data,"appid").FirstOrDefault();
        string title=Fields(data,"name").FirstOrDefault();
        string folder=Fields(data,"installdir").FirstOrDefault();
        uint flags, parsed;
        if(!UInt32.TryParse(id,out parsed) || parsed==0 || parsed.ToString()!=id ||
            !String.Equals("appmanifest_"+id+".acf",Path.GetFileName(file),StringComparison.OrdinalIgnoreCase) ||
            !UInt32.TryParse(Fields(data,"StateFlags").FirstOrDefault(),out flags) || (flags & 4)==0 ||
            String.IsNullOrWhiteSpace(folder) || String.IsNullOrWhiteSpace(title) ||
            folder.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || folder=="." || folder==".." ||
            !Directory.Exists(Path.Combine(Path.GetDirectoryName(file),"common",folder))) return null;
        return new Game(title,id,true);
    }
    static List<Game> Discover(string steam) {
        var result=new List<Game>();
        if(String.IsNullOrWhiteSpace(steam) || !LocalPath(steam)) return result;
        var roots=new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steam };
        string index=Path.Combine(steam,"steamapps","libraryfolders.vdf");
        try {
            if(File.Exists(index)) foreach(string path in Fields(ReadSmall(index),"path"))
                if(LocalPath(path)) roots.Add(path);
        } catch(Exception e) { if(!BadManifest(e)) throw; }
        var seen=new HashSet<string>();
        foreach(string root in roots) {
            try {
                foreach(string file in Directory.EnumerateFiles(Path.Combine(root,"steamapps"),"appmanifest_*.acf")) {
                    try {
                        var game=ReadManifest(file);
                        if(game!=null && seen.Add(game.Target)) result.Add(game);
                    } catch(Exception e) { if(!BadManifest(e)) throw; }
                }
            } catch(Exception e) { if(!BadManifest(e)) throw; }
        }
        return result.OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // Only append entries, keeping unrelated configuration, quotes and number formatting intact.
    static int ArrayEnd(string source) {
        int depth=0, end=-1;
        bool inside=false;
        for(int i=0;i<source.Length;i++) {
            char c=source[i];
            if(c=='"') {
                int begin=i;
                while(++i<source.Length && source[i]!='"') if(source[i]=='\\') i++;
                if(i>=source.Length) break;
                if(depth==1 && Json.Deserialize<string>(source.Substring(begin,i-begin+1))=="apps") {
                    int next=i+1;
                    while(next<source.Length && Char.IsWhiteSpace(source[next])) next++;
                    if(next>=source.Length || source[next++]!=':') continue;
                    while(next<source.Length && Char.IsWhiteSpace(source[next])) next++;
                    if(end!=-1 || next>=source.Length || source[next]!='[') return -1;
                    inside=true;
                }
            } else if(c=='{' || c=='[') depth++;
            else if(c=='}' || c==']') {
                depth--;
                if(depth==1 && inside && c==']') { end=i; inside=false; }
            }
        }
        return depth==0 ? end : -1;
    }
    static Map[] Parse(string source) {
        var root=Json.DeserializeObject(source) as Map;
        if(root==null || !root.ContainsKey("env") || !(root["env"] is Map) ||
           !root.ContainsKey("apps") || !(root["apps"] is object[]))
            throw new InvalidDataException("Expected a WarpU Home apps.json with env and apps.");
        var apps=((object[])root["apps"]).Cast<Map>().ToArray();
        if(apps.Any(x=>x==null || !x.ContainsKey("name") || !(x["name"] is string)))
            throw new InvalidDataException("Every existing game must have a name.");
        return apps;
    }
    static string Append(string source,Game[] selected) {
        var apps=Parse(source);
        var names=new HashSet<string>(apps.Select(x=>(string)x["name"]),StringComparer.OrdinalIgnoreCase);
        var commands=new HashSet<string>(apps.Where(x=>x.ContainsKey("cmd")).Select(x=>x["cmd"] as string),StringComparer.OrdinalIgnoreCase);
        var additions=new List<string>();
        foreach(Game game in selected) {
            if(!names.Add(game.Name) || !commands.Add(game.Command))
                throw new InvalidDataException(game.Name+" is already in your selection or on this PC's game list. Uncheck it and try again.");
            additions.Add(Json.Serialize(game.Entry()));
        }
        int end=ArrayEnd(source);
        if(end<0 || additions.Count==0) throw new InvalidDataException("Check your selection and the existing apps.json.");
        string updated=source.Insert(end,(apps.Length==0?"":",")+"\r\n    "+String.Join(",\r\n    ",additions)+"\r\n  ");
        if(Parse(updated).Length!=apps.Length+selected.Length)
            throw new InvalidDataException("Could not verify the updated game list.");
        return updated;
    }
    static string Save(string file,string expected,Game[] selected) {
        string suffix=Guid.NewGuid().ToString("N");
        string temp=file+"."+suffix+".tmp", backup=file+"."+suffix+".bak";
        string updated=Append(expected,selected);
        try {
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                byte[] bytes=Utf8.GetBytes(updated);
                output.Write(bytes,0,bytes.Length);
                output.Flush(true);
            }
            if(ReadSmall(temp)!=updated || ReadSmall(file)!=expected)
                throw new IOException("The list changed. Refresh and try again.");
            File.Replace(temp,file,backup);
            return backup;
        } finally { if(File.Exists(temp)) File.Delete(temp); }
    }

    GameLibrary() {
        Text="WarpU Home   /   Games";
        Font=new Font("Segoe UI",11);
        BackColor=Color.White;
        AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(650,470);
        MinimumSize=new Size(470,340);
        StartPosition=FormStartPosition.CenterScreen;
        var layout=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=5, Padding=new Padding(18) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);
        layout.Controls.Add(new Label { Text="Add games to your devices", Font=new Font("Segoe UI",17), AutoSize=true },0,0);
        layout.Controls.Add(new Label { Text="Finish any active game first. All paired devices can launch games you add.", AutoSize=true, Dock=DockStyle.Fill, Padding=new Padding(0,6,0,8) },0,1);
        layout.Controls.Add(games,0,2);
        status.AutoSize=true;
        status.Padding=new Padding(0,6,0,6);
        layout.Controls.Add(status,0,3);
        var actions=new FlowLayoutPanel { Dock=DockStyle.Fill, AutoSize=true, WrapContents=true };
        actions.Controls.AddRange(new Control[]{add,browse,scan});
        layout.Controls.Add(actions,0,4);
        add.BackColor=Color.FromArgb(9,100,93);
        add.ForeColor=Color.White;
        add.FlatStyle=FlatStyle.Flat;
        games.ItemCheck+=delegate(object sender,ItemCheckEventArgs e) {
            int delta=(e.NewValue==CheckState.Checked?1:0)-(e.CurrentValue==CheckState.Checked?1:0);
            add.Enabled=games.CheckedItems.Count+delta>0;
        };
        Shown+=delegate { Scan(); };
        scan.Click+=delegate { Scan(); };
        browse.Click+=delegate { Choose(); };
        add.Click+=delegate { Import(); };
    }
    async void Scan() {
        scan.Enabled=browse.Enabled=add.Enabled=games.Enabled=false;
        status.Text="Looking for installed Steam games…";
        try {
            var found=await Task.Run(delegate {
                string path=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string;
                return Discover(path);
            });
            if(IsDisposed) return;
            var existing=Parse(ReadSmall(Config));
            var available=found.Where(g=>!existing.Any(a=>String.Equals((string)a["name"],g.Name,StringComparison.OrdinalIgnoreCase) ||
                (a.ContainsKey("cmd") && String.Equals(a["cmd"] as string,g.Command,StringComparison.OrdinalIgnoreCase)))).ToArray();
            for(int i=games.Items.Count-1;i>=0;i--)
                if(((Game)games.Items[i]).Steam && !games.GetItemChecked(i)) games.Items.RemoveAt(i);
            foreach(var game in available)
                if(!games.Items.Cast<Game>().Any(x=>x.Command==game.Command)) games.Items.Add(game);
            status.Text=available.Length==0?"No new Steam games found. You can choose a local EXE.":"Tick a game, then select Add selected games.";
        } catch(Exception e) { if(!IsDisposed) status.Text="Could not read your game list. "+e.Message; }
        finally {
            if(!IsDisposed) {
                scan.Enabled=browse.Enabled=games.Enabled=true;
                add.Enabled=games.CheckedItems.Count>0;
            }
        }
    }
    void Choose() {
        using(var dialog=new OpenFileDialog { Filter="Windows games (*.exe)|*.exe", CheckFileExists=true, RestoreDirectory=true }) {
            if(dialog.ShowDialog(this)!=DialogResult.OK) return;
            try {
                var game=new Game(Path.GetFileNameWithoutExtension(dialog.FileName),dialog.FileName,false);
                game.Entry();
                games.Items.Add(game,true);
            } catch(Exception e) { status.Text=e.Message; }
        }
    }
    bool Confirm(Game[] selection) {
        using(var dialog=new Form { Text="Review games", StartPosition=FormStartPosition.CenterParent,
                                    Font=Font, ClientSize=new Size(550,340), MinimumSize=new Size(420,285) }) {
            var review=new TextBox { ReadOnly=true, Multiline=true, ScrollBars=ScrollBars.Vertical,
                                    Dock=DockStyle.Fill, Text=String.Join("\r\n\r\n",selection.Select(g=>g.ToString())) };
            var title=new Label { Dock=DockStyle.Top, AutoSize=true,
                Text="Allow all paired devices to launch these games as you?\r\nOnly add software you trust. A backup will be kept.", Padding=new Padding(8) };
            var actions=new FlowLayoutPanel { Dock=DockStyle.Bottom, FlowDirection=FlowDirection.RightToLeft, AutoSize=true };
            var cancel=new Button { Text="Cancel", AutoSize=true, DialogResult=DialogResult.Cancel };
            var confirm=new Button { Text="Add games ("+selection.Length+")", AutoSize=true, DialogResult=DialogResult.OK };
            actions.Controls.AddRange(new Control[]{cancel,confirm});
            dialog.Controls.AddRange(new Control[]{review,title,actions});
            dialog.CancelButton=cancel;
            dialog.AcceptButton=cancel;
            dialog.ActiveControl=cancel;
            return dialog.ShowDialog(this)==DialogResult.OK;
        }
    }
    void Import() {
        try {
            var selected=games.CheckedItems.Cast<Game>().ToArray();
            if(selected.Length==0) return;
            if(!File.Exists(Config)) { status.Text="Open WarpU Home first to create your game list."; return; }
            string config=Path.Combine(Path.GetDirectoryName(Config),"sunshine.conf");
            if(File.Exists(config) && Regex.IsMatch(ReadSmall(config),@"(?im)^\s*file_apps\s*="))
                throw new InvalidDataException("Custom game list configured. Edit that list separately.");
            string current=ReadSmall(Config);
            Append(current,selected);
            if(!Confirm(selected)) return;
            Save(Config,current,selected);
            foreach(var g in selected) games.Items.Remove(g);
            add.Enabled=false;
            status.Text="Added "+selected.Length+". Reopen your PC on your device to refresh its game list.";
        } catch(Exception e) { status.Text="Could not add games. "+e.Message; }
    }
    static bool Rejected(Action operation) {
        try { operation(); return false; }
        catch(InvalidDataException) { return true; }
        catch(IOException) { return true; }
        catch(ArgumentException) { return true; }
    }
    static int Check() {
        string root=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        int step=1;
        try {
            string primary=Path.Combine(root,"steamapps");
            string extra=Path.Combine(root,"second library");
            string library=Path.Combine(extra,"steamapps");
            string folder=Path.Combine(library,"common","Family Game");
            Directory.CreateDirectory(primary);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(primary,"libraryfolders.vdf"),"\"path\" \""+extra.Replace(@"\",@"\\")+"\"");
            string manifest="\"AppState\"\n{\n\"appid\" \"42\"\n\"name\" \"Дом\"\n\"StateFlags\" \"4\"\n\"installdir\" \"Family Game\"\n}";
            File.WriteAllText(Path.Combine(library,"appmanifest_42.acf"),manifest,Utf8);
            File.WriteAllText(Path.Combine(library,"appmanifest_24.acf"),manifest,Utf8);
            File.WriteAllText(Path.Combine(library,"appmanifest_47.acf"),manifest.Replace("42","47").Replace("\"4\"","\"2\""));
            var found=Discover(root);
            if(found.Count!=1 || found[0].Name!="Дом" || found[0].Command!="steam://rungameid/42") return step;
            step=2;
            string exe=Path.Combine(folder,"Local Game.exe");
            File.WriteAllText(exe,"");
            var manual=new Game("Local",exe,false);
            var pair=new[]{manual,found[0]};
            var empty="{\"env\":{},\"apps\":[]}";
            if(Parse(Append(empty,pair)).Length!=2) return step;
            step=3;
            var config=Path.Combine(root,"apps.json");
            var original="{ \"apps\":[{\"name\":\"Desktop\",\"prep-cmd\":[{\"do\":\"example ] } \\\"\"}]}], \"env\":{\"next\":\"[x]\"} }";
            File.WriteAllText(config,original,Utf8);
            string backup=Save(config,original,pair);
            string after=ReadSmall(config);
            var apps=Parse(after);
            if(ReadSmall(backup)!=original || apps.Length!=3 || (string)apps[1]["cmd"]!="\""+exe+"\"" ||
               (string)apps[1]["working-dir"]!=folder || (bool)apps[1]["elevated"] || (string)apps[2]["cmd"]!=found[0].Command ||
               !after.Contains("\"prep-cmd\":[{\"do\":\"example ] } \\\"\"}]")) return step;
            step=4;
            if(!Rejected(()=>Save(config,original,pair)) || !Rejected(()=>Save(config,after,pair)) ||
               !Rejected(()=>Append("{\"env\":{},\"apps\":[],\"apps\":[]}",pair)) ||
               !Rejected(()=>Append("{\"apps\":[]}",pair)) || ReadSmall(config)!=after ||
               Directory.GetFiles(root,"*.tmp").Length!=0) return step;
            step=5;
            if(!Rejected(()=>new Game("Game","42 & bad",true).Entry()) ||
               !Rejected(()=>new Game("$(bad)",exe,false).Entry()) ||
               !Rejected(()=>new Game("Game",exe+" --flag",false).Entry()) ||
               !Rejected(()=>new Game("Game",@"\\server\game.exe",false).Entry())) return step;
            foreach(string name in new[]{"%test%.exe","$(test).exe","A&B.exe"}) {
                string unsafePath=Path.Combine(folder,name);
                File.WriteAllText(unsafePath,"");
                if(!Rejected(()=>new Game("Game",unsafePath,false).Entry())) return step;
            }
            step=6;
            using(var form=new GameLibrary()) {
                form.games.Items.Add(manual,true);
                if(!form.add.Enabled) return step;
                form.games.SetItemChecked(0,false);
                if(form.add.Enabled) return step;
            }
            return 0;
        } catch { return step; }
        finally { if(Directory.Exists(root)) Directory.Delete(root,true); }
    }
    [STAThread]
    static int Main(string[] args) {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if(args.Length==1 && args[0]=="--test") return Check();
        if(args.Length!=0) return 1;
        using(var mutex=new System.Threading.Mutex(false,@"Local\WarpUHome.Library")) {
            try {
                if(!mutex.WaitOne(0)) { MessageBox.Show("The game list is already open."); return 1; }
            } catch(System.Threading.AbandonedMutexException) { /* The previous window closed unexpectedly. */ }
            try { Application.Run(new GameLibrary()); }
            finally { mutex.ReleaseMutex(); }
        }
        return 0;
    }
}
