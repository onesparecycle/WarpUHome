// SPDX-License-Identifier: GPL-3.0-only
// Observe Windows changes from the owner's status poll. No control-pipe writes,
// stream teardown, display changes, firewall edits or unattended host restarts.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

internal sealed class Recovery : IDisposable {
    internal sealed class Result {
        internal string[] Addresses=new string[0];
        internal bool ListenersReady;
        internal bool? CaptureOk;
        internal bool Pending;
    }

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int index);

    const int QuietMs=2500, MaxQuietMs=12000, TimeoutMs=12000;
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly Func<string[],int,bool,Task<Result>> start;
    bool subscribed,addressHook,availabilityHook,displayHook,powerHook,sessionHook,disposed;
    // Windows notifications may arrive on worker threads. They only increment counters.
    int events,networkEvents;
    int seen,seenNetwork,generation,jobGeneration;
    string[] previous;
    int previousPort;
    bool wasStreaming;
    long due,firstChange=-1,jobStarted;
    int failures;
    Task<Result> job;

    internal Recovery(Func<string[]> privateAddresses, Func<bool> capturePixel) {
        start=(ips,port,streaming)=>Task.Run(()=>Probe(ips,port,streaming,privateAddresses,capturePixel));
    }

    // Deterministic scheduler tests never subscribe to OS notifications.
    Recovery(Func<string[],int,bool,Task<Result>> fake) { start=fake; }

    void Changed(object sender,EventArgs args) { Interlocked.Increment(ref events); }
    void NetworkChanged(object sender,EventArgs args) { Interlocked.Increment(ref networkEvents); }
    void AvailabilityChanged(object sender,NetworkAvailabilityEventArgs args) { NetworkChanged(sender,args); }
    void PowerChanged(object sender,PowerModeChangedEventArgs args) {
        if(args.Mode==PowerModes.Resume) NetworkChanged(sender,args);
    }
    void SessionChanged(object sender,SessionSwitchEventArgs args) { NetworkChanged(sender,args); }

    void Subscribe() {
        if(subscribed) return;
        subscribed=true;
        // Individual hooks are optional. Periodic refresh remains active if registration fails.
        try { NetworkChange.NetworkAddressChanged+=NetworkChanged; addressHook=true; } catch(Exception) {}
        try { NetworkChange.NetworkAvailabilityChanged+=AvailabilityChanged; availabilityHook=true; } catch(Exception) {}
        try { SystemEvents.DisplaySettingsChanged+=Changed; displayHook=true; } catch(Exception) {}
        try { SystemEvents.PowerModeChanged+=PowerChanged; powerHook=true; } catch(Exception) {}
        try { SystemEvents.SessionSwitch+=SessionChanged; sessionHook=true; } catch(Exception) {}
    }

    public void Dispose() {
        if(disposed) return;
        disposed=true;
        if(addressHook) try { NetworkChange.NetworkAddressChanged-=NetworkChanged; } catch(Exception) {}
        if(availabilityHook) try { NetworkChange.NetworkAvailabilityChanged-=AvailabilityChanged; } catch(Exception) {}
        if(displayHook) try { SystemEvents.DisplaySettingsChanged-=Changed; } catch(Exception) {}
        if(powerHook) try { SystemEvents.PowerModeChanged-=PowerChanged; } catch(Exception) {}
        if(sessionHook) try { SystemEvents.SessionSwitch-=SessionChanged; } catch(Exception) {}
    }

    // Invalidate any result owned by the previous host without blocking the UI on WMI.
    internal void Reset() {
        ++generation;
        previous=null;
        failures=0;
        firstChange=-1;
        wasStreaming=false;
    }

    static bool IsLan(string value) {
        IPAddress ip;
        if(!IPAddress.TryParse(value,out ip) || ip.AddressFamily!=AddressFamily.InterNetwork || ip.ToString()!=value) return false;
        byte[] b=ip.GetAddressBytes();
        return b[0]==10 || (b[0]==172 && b[1]>=16 && b[1]<=31) || (b[0]==192 && b[1]==168);
    }

    static Result Evaluate(string[] host,string[] verified,int port,IPEndPoint[] listeners) {
        var result=new Result();
        if(port<=5 || port>65535) return result;
        var addresses=new List<string>();
        foreach(string value in host.Intersect(verified,StringComparer.Ordinal).Where(IsLan)) {
            var ip=IPAddress.Parse(value);
            Func<int,bool> bound=p=>listeners.Any(x=>x.Port==p &&
                (x.Address.Equals(ip) || x.Address.Equals(IPAddress.Any) || x.Address.Equals(IPAddress.IPv6Any) ||
                    (x.Address.IsIPv4MappedToIPv6 && x.Address.MapToIPv4().Equals(ip))));
            if(bound(port) && bound(port-5)) addresses.Add(value);
        }
        result.Addresses=addresses.ToArray();
        result.ListenersReady=result.Addresses.Length>0;
        return result;
    }

    static Result Probe(string[] ips,int port,bool streaming,Func<string[]> privateAddresses,Func<bool> capturePixel) {
        bool? capture=null;
        if(!streaming) {
            try { capture=GetSystemMetrics(80)>0 && capturePixel(); }
            catch(Exception) { capture=false; }
        }
        var result=new Result();
        try {
            var verified=privateAddresses();
            result=Evaluate(ips,verified,port,IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners());
        } catch(Exception) { /* Do not keep an address that could not be verified. */ }
        result.CaptureOk=capture;
        return result;
    }

    internal Result Tick(IEnumerable<string> hostIps,int port,bool streaming,bool busy) {
        if(disposed) return null;
        Subscribe();
        return Step(hostIps,port,streaming,busy,clock.ElapsedMilliseconds);
    }

    Result Step(IEnumerable<string> hostIps,int port,bool streaming,bool busy,long now) {
        var ips=hostIps.Where(IsLan).Distinct().OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        int network=Volatile.Read(ref networkEvents), changed=Volatile.Read(ref events);
        bool invalidate=network!=seenNetwork || (previous!=null && (port!=previousPort || !previous.SequenceEqual(ips)));
        if(previous==null || invalidate || changed!=seen || (wasStreaming && !streaming)) {
            ++generation;
            failures=0;
            if(firstChange<0) firstChange=now;
            due=Math.Min(now+QuietMs,firstChange+MaxQuietMs);
        }
        previous=ips;
        previousPort=port;
        wasStreaming=streaming;
        seen=changed;
        seenNetwork=network;
        if(invalidate) return new Result { Pending=true };
        if(busy) return null;

        if(job!=null) {
            if(!job.IsCompleted) {
                if(jobGeneration==generation && now-jobStarted>=TimeoutMs) {
                    // A blocked WMI call cannot be cancelled reliably. Suppress stale data
                    // and never stack more workers behind the blocked call.
                    ++generation;
                    due=now;
                    return new Result();
                }
                return null;
            }
            Result sample;
            try { sample=job.GetAwaiter().GetResult()??new Result(); }
            catch(Exception) { sample=new Result(); }
            job=null;
            if(jobGeneration==generation && network==Volatile.Read(ref networkEvents) && changed==Volatile.Read(ref events)) {
                if(streaming) sample.CaptureOk=null;
                bool healthy=sample.ListenersReady && sample.CaptureOk!=false;
                failures=healthy?0:Math.Min(3,failures+1);
                due=now+(healthy?(streaming?120000:60000):failures==1?5000:failures==2?15000:45000);
                return sample;
            }
        }
        if(now<due) return null;
        firstChange=-1;
        jobGeneration=generation;
        jobStarted=now;
        try { job=start(ips,port,streaming); }
        catch(Exception) { due=now+15000; return new Result(); }
        return null;
    }

    internal static void SelfTest() {
        const int port=47989;
        var oldIps=new[]{"192.168.1.1"};
        var newIps=new[]{"192.168.1.2"};
        var candidates=new[]{"127.0.0.1","169.254.1.2","203.0.113.1","192.168.1.2","192.168.1.3","::1"};
        var sockets=new[]{new IPEndPoint(IPAddress.Any,port),new IPEndPoint(IPAddress.Parse(newIps[0]),port-5)};
        if(!Evaluate(candidates,candidates,port,sockets).Addresses.SequenceEqual(newIps) ||
            Evaluate(candidates,oldIps,port,sockets).ListenersReady ||
            Evaluate(candidates,candidates,port,sockets.Take(1).ToArray()).ListenersReady ||
            Evaluate(candidates,candidates,5,sockets).ListenersReady ||
            !IsLan("172.31.0.5") || IsLan("172.32.0.5") || !IsLan("10.0.0.3") || IsLan("10.1"))
            throw new Exception("Recovery returned an unverified endpoint.");
        int calls=0;
        var slow=new TaskCompletionSource<Result>();
        using(var probe=new Recovery((ips,p,playing)=>{
            ++calls;
            if(calls==1) return slow.Task;
            return Task.FromResult(new Result { Addresses=ips, ListenersReady=true, CaptureOk=true });
        })) {
            probe.Step(oldIps,port,false,false,0);
            probe.Step(oldIps,port,false,false,2499);
            probe.Step(oldIps,port,false,true,2500);
            if(calls!=0) throw new Exception("Probe ran before quiet or during repair.");
            probe.Step(oldIps,port,false,false,2600);
            if(calls!=1 || !probe.Step(newIps,port,false,false,2800).Pending) throw new Exception("Stale DHCP address retained.");
            slow.SetResult(new Result { Addresses=oldIps });
            if(probe.Step(newIps,port,false,false,3100)!=null) throw new Exception("Old result applied after DHCP.");
            probe.NetworkChanged(null,EventArgs.Empty);
            if(!probe.Step(newIps,port,true,false,4000).Pending) throw new Exception("Network invalidation missing.");
            probe.Step(newIps,port,true,false,6400);
            if(calls!=1) throw new Exception("Event burst was not coalesced.");
            probe.Step(newIps,port,true,false,6500);
            var active=probe.Step(newIps,port,true,false,6700);
            if(active==null || active.CaptureOk.HasValue || !active.Addresses.SequenceEqual(newIps)) throw new Exception("Live refresh failed.");
            probe.Step(newIps,port,false,false,7000);
            probe.Step(newIps,port,false,false,9500);
            if(probe.Step(newIps,port,false,false,9700).CaptureOk!=true) throw new Exception("Idle display refresh missing.");
            probe.Step(newIps,port,false,false,69700);
            probe.Reset();
            if(probe.Step(newIps,port,false,false,70000)!=null) throw new Exception("Previous host result applied.");
        }
        var hung=new TaskCompletionSource<Result>();
        calls=0;
        using(var probe=new Recovery((ips,p,playing)=>{ ++calls; return hung.Task; })) {
            probe.Step(oldIps,port,true,false,0);
            probe.Step(oldIps,port,true,false,2500);
            if(probe.Step(oldIps,port,true,false,14500).ListenersReady) throw new Exception("Timed out check passed.");
            probe.Step(oldIps,port,true,false,30000);
            if(calls!=1) throw new Exception("Overlapping network workers.");
            hung.SetResult(new Result());
            probe.Dispose();
            if(probe.Tick(oldIps,port,false,false)!=null) throw new Exception("Disposed recovery restarted.");
        }
    }
}
