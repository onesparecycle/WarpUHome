// SPDX-License-Identifier: GPL-3.0-only
// Only linked into the isolated Windows preview build, never the installer.
using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Map = System.Collections.Generic.Dictionary<string, object>;

internal sealed partial class Home {
    void SavePreview(string name) {
        Application.DoEvents();
        using(var image=new Bitmap(Width,Height)) {
            DrawToBitmap(image,new Rectangle(0,0,Width,Height));
            // WinForms DrawToBitmap paints overlapping children in reverse z-order.
            // Composite visible controls from back to front in their actual bounds.
            using(var g=Graphics.FromImage(image)) {
                Point origin=PointToScreen(Point.Empty);
                foreach(var c in Controls.Cast<Control>().Reverse().Where(x=>x.Visible)) {
                    using(var layer=new Bitmap(c.Width,c.Height)) {
                        c.DrawToBitmap(layer,new Rectangle(Point.Empty,c.Size));
                        g.DrawImageUnscaled(layer,origin.X-Left+c.Left,origin.Y-Top+c.Top);
                    }
                }
            }
            if(pair.Visible && (live.Visible || hint.Visible || !pin.Visible || !send.Visible))
                throw new Exception("Mixed pairing and stream controls");
            image.Save("preview/"+name+".png",System.Drawing.Imaging.ImageFormat.Png);
        }
        foreach(var c in Controls.Cast<Control>().Concat(pair.Controls.Cast<Control>()).Concat(doctor.Controls.Cast<Control>())) {
            if(c.Visible && (c.Left<0 || c.Top<0 || c.Right>c.Parent.ClientSize.Width || c.Bottom>c.Parent.ClientSize.Height))
                throw new Exception("Off-screen control "+c.Text);
        }
    }

    [STAThread]
    static void Main() {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Directory.CreateDirectory("preview");
        using(var form=new Home()) {
            form.Show();
            form.SavePreview("01-start");
            form.device.SelectedIndex=2;
            form.SavePreview("01-tv");
            form.device.SelectedIndex=1;
            form.SavePreview("02-mac");
            form.ok=new[]{true,true,true,false,true,true};
            form.rows[1].Tag="quicksync";
            form.Hide(); form.DrawRows(); form.ShowChecks(); form.Show();
            if(form.welcome.Visible || !form.doctor.Visible) throw new Exception("Hidden startup obscured diagnostics");
            form.SavePreview("03-driver");
            form.started=true;
            form.backend="quicksync";
            form.addresses.Add("192.168.1.20");
            var state=new Map {
                {"pc","Living Room"},{"ips",new object[]{"192.168.1.20"}},
                {"requests",new object[]{new Map{{"id","fixture"},{"address","192.168.1.42"},{"name","Moonlight"}}}},
                {"streams",new object[0]},{"paired",new object[0]}
            };
            var request=state["requests"];
            state["requests"]=new object[0];
            form.UpdateState(state);
            form.ShowPair();
            form.SavePreview("04-wait");
            state["requests"]=request;
            form.UpdateState(state);
            form.SavePreview("05-pair");
            if(!form.pin.Focused) throw new Exception("PIN did not receive focus");
            form.pin.Text="0123";
            if(!form.send.Enabled) throw new Exception("Valid PIN rejected");
            state["requests"]=new object[0];
            state["paired"]=new object[]{new Map{{"id","demo-87654321"},{"name","MacBook 12"}}};
            form.UpdateState(state);
            form.SavePreview("06-ready");
            form.Hide();
            state["streams"]=new object[]{new Map{{"name","MacBook 12"},{"id",1},{"frames",500},{"codec",0},{"fps",60},{"width",1280},{"height",720},{"kbps",7000}}};
            form.UpdateState(state);
            if(form.pin.Text.Length!=0 || !form.forget.Enabled) throw new Exception("Stale PIN or inaccessible controls");
            form.Show();
            if(form.page!=Page.Playing || form.pin.Visible || !form.live.Visible) throw new Exception("Tray transition failed");
            form.SavePreview("07-playing");
            form.Theme(true);
            form.SavePreview("08-dark");
            form.device.SelectedIndex=0;
            state["streams"]=new object[]{new Map{{"name","GamePad"},{"id",2},{"frames",180},{"codec",0},{"fps",60},{"width",854},{"height",480},{"kbps",3500},
                {"feedback_window",3},{"client_fps",58},{"telemetry_lost",0},{"decoded",59},{"decode_p95_us",9000},{"queue_us",1000},{"sample_ms",1000},
                {"assembly_us",2800},{"draw_us",2200},{"audio_peak_ms",35},{"client_drops",1},{"decoder_errors",0}}};
            form.UpdateState(state);
            if(!form.live.Text.Contains("58 FPS") || !form.streamDetails.Contains("Decode p95")) throw new Exception("Missing playback feedback");
            form.SavePreview("09-feedback");
            form.Theme(false);
            state["streams"]=new object[0];
            form.UpdateState(state);
            if(form.page!=Page.Ready) throw new Exception("Stream did not return to Ready");
            state["requests"]=request;
            form.UpdateState(state);
            form.result.Text="Pairing failed. Request a fresh PIN.";
            state["requests"]=new object[0];
            form.UpdateState(state);
            if(!form.result.Text.StartsWith("Pairing failed") || form.heading.Text!="Try a new PIN")
                throw new Exception("Second client failure hidden");
        }
    }
}
