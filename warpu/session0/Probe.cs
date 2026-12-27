// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading.Tasks;

sealed class Probe : ServiceBase {
    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;

    static Process Launch(string player) {
        return Process.Start(new ProcessStartInfo(Path.Combine(Root,"worker.exe"),player) {
            WorkingDirectory=Root, UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true
        });
    }

    static void Ready(Process p) {
        if(p.SessionId!=0 || p.StandardOutput.ReadLine()!="ready")
            throw new Exception("Worker failed before first frame");
    }

    static string[] Finish(Process p) {
        p.StandardInput.WriteLine("g");
        string result=p.StandardOutput.ReadToEnd();
        if(!p.WaitForExit(5000) || p.ExitCode!=0)
            throw new Exception("Worker failed: "+p.StandardError.ReadToEnd());
        var lines=result.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
        if(lines.Length!=121 || lines.Last()!="frames=120 stereo=60000 polls=120")
            throw new Exception("Incomplete run");
        return lines;
    }

    static string RunTest() {
        var user=WindowsIdentity.GetCurrent().User;
        if(!user.IsWellKnown(WellKnownSidType.LocalServiceSid) || Process.GetCurrentProcess().SessionId!=0)
            throw new Exception("Expected LocalService in session 0");
        using(var a=Launch("A"))
        using(var b=Launch("B")) {
            Ready(a); Ready(b);
            var first=Task.Run(()=>Finish(a));
            var second=Finish(b);
            string[] baseline=first.Result;
            int delta=Enumerable.Range(0,120).First(i=>baseline[i]!=second[i]);
            if(delta!=30) throw new Exception("Unexpected first input difference "+delta);
            using(var control=Launch("A")) {
                Ready(control);
                if(!baseline.SequenceEqual(Finish(control))) throw new Exception("A is not repeatable");
            }
            return "PASS sid="+user.Value+" session=0 processes="+a.Id+","+b.Id+" firstDelta="+delta+" each "+baseline.Last()+"\n"+a.StandardError.ReadToEnd()+b.StandardError.ReadToEnd();
        }
    }

    protected override void OnStart(string[] args) {
        Task.Run(delegate {
            string result;
            try { result=RunTest(); }
            catch(Exception e) { result="FAIL "+e; }
            File.WriteAllText(Path.Combine(Root,"results","probe.log"),result);
        });
    }

    static void Main() {
        Run(new Probe { ServiceName="WarpULabSessionZero", AutoLog=false });
    }
}
