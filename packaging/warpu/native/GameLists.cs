// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Map = System.Collections.Generic.Dictionary<string, object>;

/// <summary>Curate launch shortcuts for one paired device. Does not isolate the Windows account.</summary>
internal static class GameLists {
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
    static string AppId(string id) {
        int value;
        if(!Int32.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out value) || value<=0 ||
            value.ToString(CultureInfo.InvariantCulture)!=id) throw new InvalidDataException("Invalid game ID.");
        return id;
    }
    static string FileFor(string root,string device) {
        Guid uuid;
        if(!Guid.TryParseExact(device,"D",out uuid) || uuid.ToString("D")!=device) throw new InvalidDataException();
        return Path.Combine(root,"warpu-games-"+device+".txt");
    }
    static string Read(string path) {
        try {
            const FileAttributes special=FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Device;
            if((File.GetAttributes(path)&special)!=0 || (File.GetAttributes(Path.GetDirectoryName(path))&FileAttributes.ReparsePoint)!=0)
                throw new IOException("An ordinary list file is required.");
            if(new FileInfo(path).Length>65536) throw new InvalidDataException("List is too large.");
            return Utf8.GetString(File.ReadAllBytes(path));
        } catch(FileNotFoundException) { return null; }
    }
    static HashSet<string> Parse(string text) {
        var ids=new HashSet<string>(StringComparer.Ordinal);
        if(String.IsNullOrEmpty(text)) return ids;
        if(text.EndsWith("\n",StringComparison.Ordinal)) text=text.Substring(0,text.Length-1);
        foreach(var row in text.Split('\n'))
            if(!ids.Add(AppId(row))) throw new InvalidDataException("Duplicate game ID.");
        return ids;
    }
    static void Save(string path,string original,bool curated,IEnumerable<string> selected) {
        string contents=String.Concat(selected.Select(id=>AppId(id)+"\n"));
        Parse(contents);
        if(contents.Length>65536) throw new InvalidDataException();
        string stage=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            if(curated) File.WriteAllText(stage,contents,Utf8);
            if(Read(path)!=original) throw new IOException("The list changed. Reopen this window.");
            if(!curated) {
                if(original!=null) File.Delete(path);
            } else if(original==null) File.Move(stage,path);
            else File.Replace(stage,path,null);
        } finally { if(File.Exists(stage)) File.Delete(stage); }
    }
    static List<Map> Catalog(Map reply) {
        if(!reply.ContainsKey("games")) throw new InvalidDataException("Open WarpU Home and check the game library.");
        var catalog=((object[])reply["games"]).Cast<Map>().ToArray();
        return catalog.Where(g=>!(bool)g["desktop"] && (string)g["id"]!="0")
            .Where(g=>catalog.Count(a=>(string)a["id"]==(string)g["id"])==1)
            .OrderBy(g=>(string)g["name"],StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    internal static void Show(Form owner,string configRoot,Map reply) {
        try {
            string state=Path.Combine(configRoot,"sunshine_state.json");
            var paired=File.Exists(state)?Profiles.Devices(File.ReadAllText(state,Utf8)):new SortedDictionary<string,string>();
            if(paired.Count==0) { MessageBox.Show(owner,"Pair a device first.","Game lists"); return; }
            var keys=paired.Keys.ToArray();
            var games=Catalog(reply);
            var appIds=games.Select(g=>AppId((string)g["id"])).ToArray();
            using(var f=new Form {Text="Games on each device",Font=owner.Font,StartPosition=FormStartPosition.CenterParent,
                                  ClientSize=new Size(568,490),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}) {
                var device=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList, AccessibleName="Paired device" };
                device.SetBounds(18,16,528,32);
                foreach(var name in paired.Values) device.Items.Add(name);
                var curated=new CheckBox { Text="Show only selected games and hide Desktop",AutoSize=false };
                curated.SetBounds(18,58,530,34);
                var list=new CheckedListBox { CheckOnClick=true, HorizontalScrollbar=true, IntegralHeight=false,
                                              AccessibleName="Games visible on this device" };
                list.SetBounds(18,100,528,193);
                for(int i=0;i<games.Count;i++) {
                    var name=new string(((string)games[i]["name"]).Where(c=>!Char.IsControl(c) &&
                        Char.GetUnicodeCategory(c)!=UnicodeCategory.Format).Take(100).ToArray());
                    list.Items.Add(name+"   /   "+appIds[i]);
                }
                var warning=new Label {Text="This filters launch shortcuts only. A game or launcher can still reach other games and your Windows desktop. Use only with people you trust."};
                warning.SetBounds(18,302,528,65);
                var info=new Label();
                info.SetBounds(18,372,528,53);
                var save=new Button {Text="Save this device"};
                save.SetBounds(18,433,215,40);
                var cancel=new Button {Text="Cancel", DialogResult=DialogResult.Cancel};
                cancel.SetBounds(345,433,201,40);
                f.CancelButton=cancel;
                f.Controls.AddRange(new Control[]{device,curated,list,warning,info,save,cancel});
                string path=null, original=null;
                bool loading=false;
                Action update=delegate {
                    list.Enabled=curated.Checked;
                    if(!loading) device.Enabled=false;
                };
                curated.CheckedChanged+=delegate { update(); };
                list.ItemCheck+=delegate { if(!loading) device.Enabled=false; };
                device.SelectedIndexChanged+=delegate {
                    if(device.SelectedIndex<0) return;
                    loading=true;
                    save.Enabled=curated.Enabled=false;
                    try {
                        path=FileFor(configRoot,keys[device.SelectedIndex]);
                        original=Read(path);
                        var allowed=Parse(original);
                        curated.Checked=original!=null;
                        for(int i=0;i<appIds.Length;i++) list.SetItemChecked(i,allowed.Contains(appIds[i]));
                        update();
                        save.Enabled=curated.Enabled=true;
                        info.Text=games.Count==0?"No games yet. Add them in Settings > Add games.":"Save each device separately. Reopen the PC on the client to refresh its list.";
                    } catch(Exception) {
                        list.Enabled=false;
                        info.Text="The device list is unreadable. Check its file in the WarpU Home configuration folder.";
                    } finally { loading=false; }
                };
                device.SelectedIndex=0;
                save.Click+=delegate {
                    try {
                        string key=keys[device.SelectedIndex];
                        if(!Profiles.Devices(File.ReadAllText(state,Utf8)).ContainsKey(key)) throw new IOException();
                        var ids=list.CheckedIndices.Cast<int>().Select(i=>appIds[i]).ToArray();
                        var prompt=!curated.Checked?"Allow all games and Desktop on this device?":
                            ids.Length==0?"Hide every launch shortcut, including Desktop, on this device?":
                            "Show "+ids.Length+" selected games and hide Desktop on this device?";
                        if(MessageBox.Show(f,device.Text+"\r\n\r\n"+prompt+"\r\nAn active session will continue.",
                           "Save game list",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                        Save(path,original,curated.Checked,ids);
                        f.DialogResult=DialogResult.OK;
                    } catch(Exception) { info.Text="Could not save this list. Check the pairing and reopen this window."; }
                };
                if(f.ShowDialog(owner)==DialogResult.OK)
                    MessageBox.Show(owner,"Reopen the PC on this device to refresh its list. An active session is unchanged.","Game list saved");
            }
        } catch(Exception) { MessageBox.Show(owner,"Could not open game lists. Check your paired devices and game library.","Game lists"); }
    }

    internal static void SelfTest() {
        var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"))).FullName;
        try {
            string path=FileFor(root,"12345678-9abc-4def-8123-456789abcdef");
            var response=new Map {{"games",new object[]{
                new Map{{"id","1"},{"name","Desktop"},{"desktop",true}},
                new Map{{"id","0"},{"name","Zero"},{"desktop",false}},
                new Map{{"id","13"},{"name","Game"},{"desktop",false}},
                new Map{{"id","3"},{"name","Collision"},{"desktop",false}},
                new Map{{"id","3"},{"name","Collision B"},{"desktop",false}}
            }}};
            var catalog=Catalog(response);
            if(catalog.Count!=1 || (string)catalog[0]["id"]!="13") throw new Exception("Unexpected game list");
            Save(path,null,true,new[]{"13","42"});
            string original=Read(path);
            if(original!="13\n42\n" || !Parse(original).Contains("42")) throw new Exception("List write failed");
            try { Save(path,null,false,new string[0]); throw new Exception("Concurrent change"); } catch(IOException) {}
            Save(path,original,true,new string[0]);
            if(Read(path)!="") throw new Exception("Empty list must hide all shortcuts");
            Save(path,"",false,new string[0]);
            if(Read(path)!=null) throw new Exception("All games must restore defaults");
            foreach(string malformed in new[]{"0","01","-1","1\n1","2147483648","1\n\n2"})
                try { Parse(malformed); throw new Exception("Invalid game list accepted"); } catch(InvalidDataException) {}
        } finally { Directory.Delete(root,true); }
    }
}
