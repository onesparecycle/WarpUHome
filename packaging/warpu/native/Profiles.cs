// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Map = System.Collections.Generic.Dictionary<string, object>;

/// <summary>Device-specific LAN timing. Keep certificates out of saved profiles and UI.</summary>
internal static class Profiles {
    const string FileName="warpu-profiles-v1.txt";
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);

    static string Canonical(string id) {
        Guid guid;
        if(!Guid.TryParseExact(id,"D",out guid) || guid.ToString("D")!=id)
            throw new InvalidDataException("A device ID is invalid.");
        return id;
    }
    internal static SortedDictionary<string,string> Devices(string state) {
        var root=(Map)((Map)new JavaScriptSerializer().DeserializeObject(state))["root"];
        var devices=new SortedDictionary<string,string>(StringComparer.Ordinal);
        object rows;
        if(!root.TryGetValue("named_devices",out rows) || (rows is string && (string)rows=="")) return devices;
        foreach(Map row in (object[])rows) {
            object enabled;
            if(row.TryGetValue("enabled",out enabled) && !String.Equals(Convert.ToString(enabled),"true",StringComparison.OrdinalIgnoreCase)) continue;
            string id=Canonical(((string)row["uuid"]).ToLowerInvariant());
            var name=new string(((string)row["name"]).Where(c=>!Char.IsControl(c) &&
                Char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format).Take(32).ToArray());
            devices.Add(id,name+"   /   "+id.Substring(28));
        }
        return devices;
    }
    static SortedDictionary<string,int> Parse(string content) {
        var entries=new SortedDictionary<string,int>(StringComparer.Ordinal);
        if(content==null) return entries;
        if(content.Length>65536 || content.Replace("\r\n","").Contains("\r")) throw new InvalidDataException();
        using(var reader=new StringReader(content)) {
            string row;
            while((row=reader.ReadLine())!=null) {
                if(row.Length!=38 || row[36]!='=' || (row[37]!='1' && row[37]!='2')) throw new InvalidDataException();
                entries.Add(Canonical(row.Substring(0,36)),row[37]-'0');
            }
        }
        return entries;
    }
    static void CheckOrdinary(string path) {
        const FileAttributes special=FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Device;
        if((File.GetAttributes(path)&special)!=0 || (File.GetAttributes(Path.GetDirectoryName(path))&FileAttributes.ReparsePoint)!=0)
            throw new IOException("An ordinary profile file is required.");
    }
    static string Read(string path) {
        try {
            CheckOrdinary(path);
            if(new FileInfo(path).Length>65536) throw new InvalidDataException("Check the profile file.");
            return Utf8.GetString(File.ReadAllBytes(path));
        } catch(FileNotFoundException) { return null; }
    }
    static bool TryRead(string path,out string original,out SortedDictionary<string,int> entries) {
        original=null;
        entries=null;
        try {
            original=Read(path);
            entries=Parse(original);
            return true;
        } catch(InvalidDataException) { return false; }
        catch(ArgumentException) { return false; }
    }
    static string Quarantine(string path,FileInfo observed) {
        string ignored;
        SortedDictionary<string,int> entries;
        CheckOrdinary(path);
        if(TryRead(path,out ignored,out entries)) throw new IOException("Profile is valid now.");
        var current=new FileInfo(path);
        if(observed.Length!=current.Length || observed.LastWriteTimeUtc!=current.LastWriteTimeUtc)
            throw new IOException("Profile changed during review.");
        string quarantine=path+".damaged."+Guid.NewGuid().ToString("N");
        File.Move(path,quarantine);
        return quarantine;
    }
    static void Save(string path,string original,SortedDictionary<string,int> entries) {
        var text=String.Concat(entries.Select(kv=>kv.Key+"="+kv.Value+"\n"));
        Parse(text);
        string temporary=path+"."+Guid.NewGuid().ToString("N");
        try {
            File.WriteAllText(temporary,text,Utf8);
            if(Read(path)!=original) throw new IOException("Profiles have changed. Reopen this window.");
            if(original==null) File.Move(temporary,path);
            else File.Replace(temporary,path,null);
        } finally { if(File.Exists(temporary)) File.Delete(temporary); }
    }

    internal static void Show(Form owner,string configRoot) {
        try {
            string path=Path.Combine(configRoot,FileName);
            string state=Path.Combine(configRoot,"sunshine_state.json");
            var devices=File.Exists(state)?Devices(File.ReadAllText(state,Utf8)):new SortedDictionary<string,string>();
            string original;
            SortedDictionary<string,int> entries;
            if(!TryRead(path,out original,out entries)) {
                var observed=new FileInfo(path);
                observed.Refresh();
                if(MessageBox.Show(owner,"Device timing settings are damaged. Keep the damaged file separately and reset all device timing choices? Existing manual IP timing will apply on the next connection. Your paired devices will stay connected.",
                    "Reset damaged profiles",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                Quarantine(path,observed);
                MessageBox.Show(owner,"The damaged file was kept in the configuration folder. Reopen Device profiles to set up timing again.","Device profiles");
                return;
            }
            var keys=devices.Keys.ToArray();
            using(var f=new Form { Text="Device profiles", Font=owner.Font, StartPosition=FormStartPosition.CenterParent,
                                   ClientSize=new Size(520,360), FormBorderStyle=FormBorderStyle.FixedDialog, MaximizeBox=false, MinimizeBox=false }) {
                var info=new Label { Text="Choose experimental packet timing for a paired device. It follows the device when its address changes.", AutoSize=false };
                info.SetBounds(18,16,480,55);
                var device=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList, AccessibleName="Paired device" };
                device.SetBounds(18,78,480,32);
                var mode=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList, AccessibleName="Packet timing" };
                mode.SetBounds(18,121,480,32);
                mode.Items.AddRange(new object[]{"Standard timing","Wii U GamePad or TV","MacBook 12"});
                var note=new Label { Text="Saving overrides manual IP timing for all devices. Unlisted devices use standard timing. Applies next connection on your home network. Resolution and bitrate stay on the client." };
                note.SetBounds(18,168,480,100);
                var save=new Button { Text="Save profile", Enabled=keys.Length>0 };
                save.SetBounds(18,289,184,42);
                var reset=new Button { Text="Return to manual IP settings", Enabled=original!=null };
                reset.SetBounds(212,289,286,42);
                f.Controls.AddRange(new Control[]{info,device,mode,note,save,reset});
                device.SelectedIndexChanged+=delegate {
                    int value;
                    mode.SelectedIndex=keys.Length>0 && device.SelectedIndex>=0 && entries.TryGetValue(keys[device.SelectedIndex],out value)?value:0;
                };
                if(keys.Length==0) {
                    device.Items.Add("Pair a device first.");
                    device.Enabled=mode.Enabled=false;
                } else foreach(var name in devices.Values) device.Items.Add(name);
                device.SelectedIndex=0;
                save.DialogResult=DialogResult.OK;
                reset.DialogResult=DialogResult.Retry;
                var result=f.ShowDialog(owner);
                if(result==DialogResult.Retry) {
                    if(MessageBox.Show(owner,"Remove all device timing choices and resume any manual IP settings on the next connection?",
                        "Reset profiles",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                    if(Read(path)!=original) throw new IOException();
                    File.Delete(path);
                } else if(result==DialogResult.OK && keys.Length!=0) {
                    var current=Devices(File.ReadAllText(state,Utf8));
                    string key=keys[device.SelectedIndex];
                    if(!current.ContainsKey(key)) throw new IOException();
                    foreach(var stale in entries.Keys.Except(current.Keys).ToArray()) entries.Remove(stale);
                    if(mode.SelectedIndex>0) entries[key]=mode.SelectedIndex;
                    else entries.Remove(key);
                    Save(path,original,entries);
                } else return;
            }
            MessageBox.Show(owner,"Packet timing saved. Reconnect your device to apply it.","Device profiles");
        } catch(Exception) {
            MessageBox.Show(owner,"Could not read or update device profiles. Check the local pairing and profile files, then reopen this window.","Device profiles");
        }
    }

    internal static void SelfTest() {
        const string id="12345678-9abc-4def-8123-456789abcdef";
        var devices=Devices("{\"root\":{\"named_devices\":[{\"uuid\":\""+id.ToUpperInvariant()+"\",\"name\":\"TV\",\"enabled\":\"true\"},{\"enabled\":false}]}}");
        if(devices.Count!=1 || !devices[id].StartsWith("TV")) throw new Exception("Profile device filtering");
        string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"))).FullName;
        try {
            string path=Path.Combine(dir,FileName);
            var policies=Parse(Read(path));
            policies[id]=2;
            Save(path,null,policies);
            var saved=Read(path);
            if(saved!=id+"=2\n" || Parse(saved)[id]!=2) throw new Exception("Profile serialization");
            try { Save(path,null,policies); throw new Exception("Profile conflict"); } catch(IOException) {}
            policies.Clear();
            Save(path,saved,policies);
            if(Read(path)!="") throw new Exception("Profile reset");
            string ignored;
            SortedDictionary<string,int> values;
            foreach(string malformed in new[]{"not-an-id=1",id+"=3",id+"=1\n"+id+"=2"}) {
                try { Parse(malformed); throw new Exception("Invalid profile accepted"); }
                catch(InvalidDataException) {}
                catch(ArgumentException) {}
                File.WriteAllText(path,malformed,Utf8);
                if(TryRead(path,out ignored,out values)) throw new Exception("Damaged list accepted");
                var observed=new FileInfo(path);
                observed.Refresh();
                string quarantine=Quarantine(path,observed);
                if(File.Exists(path) || File.ReadAllText(quarantine,Utf8)!=malformed) throw new Exception("Quarantine failed");
            }
            File.WriteAllText(path,saved,Utf8);
            try { Quarantine(path,new FileInfo(path)); throw new Exception("Valid list quarantined"); } catch(IOException) {}
            try { CheckOrdinary(dir); throw new Exception("Directory accepted"); } catch(IOException) {}
        } finally { Directory.Delete(dir,true); }
    }
}
