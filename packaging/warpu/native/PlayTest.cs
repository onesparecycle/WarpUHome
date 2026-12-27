// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Drawing;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// <summary>Local observation of controller input, moving image and sound. No input is recorded.</summary>
internal static class PlayTest {
    [StructLayout(LayoutKind.Sequential)]
    internal struct State {
        public uint packet;
        public ushort buttons;
        public byte lt,rt;
        public short lx,ly,rx,ry;
    }
    [DllImport("xinput1_4.dll")]
    static extern uint XInputGetState(uint index,out State state);

    static string Readout(State s) {
        string keys="";
        string[] names={"Up","Down","Left","Right","Start","Back","LS","RS","LB","RB","","","A","B","X","Y"};
        for(int i=0;i<names.Length;i++)
            if((s.buttons & (1<<i))!=0 && names[i]!="") keys+=names[i]+"  ";
        return (keys.Length==0?"No buttons held":keys.Trim())+
            "\r\nLeft stick    "+s.lx+", "+s.ly+"      Right stick    "+s.rx+", "+s.ry+
            "\r\nTriggers    "+s.lt+"   /   "+s.rt;
    }
    internal static void SelfTest() {
        var s=new State {buttons=0x9001,lx=-32768,ry=32767,rt=255};
        if(Marshal.SizeOf(typeof(State))!=16 || !Readout(s).StartsWith("Up  A  Y") ||
           !Readout(s).Contains("-32768") || !Readout(s).EndsWith("255") ||
           !Readout(new State()).StartsWith("No buttons")) throw new Exception("Controller decoding error");
    }
    internal static void Show(Form owner) {
        using(var view=new Form {Text="Picture, sound and controller",StartPosition=FormStartPosition.CenterParent,
                  Font=owner.Font,ClientSize=new Size(572,418),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false})
        using(var poll=new Timer {Interval=33}) {
            var help=new Label {Text="Start Desktop on the client. Check the moving square on that screen. Play a tone, then press a button and move both sticks.",Left=22,Top=18,Width=528,Height=60};
            var track=new Panel {BackColor=Color.FromArgb(21,35,60),Left=22,Top=80,Width=528,Height=50};
            var marker=new Panel {BackColor=Color.FromArgb(110,236,198),Width=28,Height=28,Top=11};
            track.Controls.Add(marker);
            var tone=new Button {Text="Play test tone",Left=22,Top=150,Width=170,Height=38};
            var heard=new CheckBox {Text="I heard it on the client",Left=208,Top=150,Width=335,Height=38,Enabled=false};
            tone.Click+=delegate { heard.Checked=false; SystemSounds.Asterisk.Play(); heard.Enabled=true; };
            var selector=new ComboBox {Left=22,Top=206,Width=190,DropDownStyle=ComboBoxStyle.DropDownList};
            for(int i=1;i<=4;i++) selector.Items.Add("XInput player "+i);
            selector.SelectedIndex=0;
            var input=new Label {Left=22,Top=248,Width=526,Height=85,ForeColor=Color.FromArgb(4,106,94)};
            var note=new Label {Left=22,Top=338,Width=530,Height=76,Text="This shows Windows input, including local pads. A native DS4 may not appear in XInput. Windows sound schemes can mute the tone. No data is saved."};
            view.Controls.AddRange(new Control[]{help,track,tone,heard,selector,input,note});
            var clock=System.Diagnostics.Stopwatch.StartNew();
            poll.Tick+=delegate {
                marker.Left=(int)((track.Width-marker.Width)*(1-Math.Cos(clock.Elapsed.TotalSeconds*2.7))/2);
                State s;
                input.Text=XInputGetState((uint)selector.SelectedIndex,out s)==0?Readout(s):"No controller on this slot. Try another player or check the gamepad driver.";
            };
            poll.Start();
            view.ShowDialog(owner);
            poll.Stop();
        }
    }
}
