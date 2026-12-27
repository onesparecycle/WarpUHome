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
    // Keep adapter metadata in memory only. Do not copy interface names, SSIDs
    // or user-entered client addresses into reports or configuration.
    internal sealed class Link {
        internal readonly string Address;
        internal readonly string Label;
        internal readonly int Prefix;
        internal readonly bool Tunnel;

        internal Link(string address,string label,IPAddress mask,bool tunnel) {
            Address=address;
            Label=label;
            Tunnel=tunnel;
            Prefix=PrefixLength(mask);
        }
        static int PrefixLength(IPAddress mask) {
            if(mask==null || mask.AddressFamily!=AddressFamily.InterNetwork) return -1;
            int bits=0;
            bool zero=false;
            foreach(byte b in mask.GetAddressBytes()) {
                for(int bit=128;bit!=0;bit>>=1) {
                    if((b&bit)==0) zero=true;
                    else if(zero) return -1;
                    else ++bits;
                }
            }
            return bits==0?-1:bits;
        }
        internal bool Matches(IPAddress client) {
            if(Prefix<1) return false;
            byte[] local=IPAddress.Parse(Address).GetAddressBytes(),remote=client.GetAddressBytes();
            bool allZero=true, allOne=true;
            for(int i=0;i<32;++i) {
                int bit=128>>(i%8);
                if(i<Prefix) {
                    if(((local[i/8]^remote[i/8])&bit)!=0) return false;
                } else if((remote[i/8]&bit)!=0) allZero=false;
                else allOne=false;
            }
            // /31 point-to-point links have no reserved broadcast address.
            return Prefix==31 || (Prefix<31 && !allZero && !allOne);
        }
        internal string Describe() {
            return Address+"   ("+Label+(Prefix<0?"":", /"+Prefix)+(Tunnel?", possible VPN":"")+")";
        }
    }

    internal sealed class Network {
        internal readonly List<Link> Links=new List<Link>();
        internal bool Tunnel;
        internal static bool PossibleTunnel(NetworkInterfaceType type,string description) {
            if(type==NetworkInterfaceType.Tunnel || type==NetworkInterfaceType.Ppp) return true;
            return new[]{"VPN","WireGuard","Wintun","Tailscale","TAP-Windows","ZeroTier"}.
                Any(term=>description.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0);
        }
        internal string Explain(IEnumerable<string> verified,string typed) {
            var links=Links.Where(x=>verified.Contains(x.Address)).OrderBy(x=>x.Tunnel).ThenBy(x=>x.Label).ToArray();
            string warning=Tunnel?"\r\n\r\nPossible VPN or tunnel. Check whether it allows local network traffic.":"";
            if(links.Length==0) return "No verified local address yet. Check your home Wi-Fi or Ethernet and the Windows network profile. Wait for the next check."+warning;
            string value=typed.Trim();
            if(value.Length>0) {
                if(!IsLan(value)) return "Enter the device's private IPv4 address, for example 192.168.1.25. Leave blank to list PC addresses.";
                if(Links.Any(x=>x.Address==value)) return "That address belongs to this PC. Enter the address shown on your gaming device.";
                var client=IPAddress.Parse(value);
                var matched=links.Where(x=>x.Matches(client)).ToArray();
                if(matched.Length==0) {
                    if(links.All(x=>x.Prefix>0))
                        return "No usable match on this PC's local subnets. Check the device address and connect both devices to the same home network. Avoid guest Wi-Fi. Routed networks may still work."+warning;
                    return "Windows did not provide every subnet mask. Clear the device address to see the PC addresses."+warning;
                }
                links=matched;
            }
            string text=links.Length>1?"Multiple PC addresses. Choose the connection to your home router.":
                links[0].Tunnel?"This address may belong to a VPN. Verify it before pairing.":
                value.Length==0?"In WarpU or Moonlight, add this PC by address.":"Local subnet match. Add this PC by address.";
            return text+"\r\n\r\n"+String.Join("\r\n",links.Select(x=>x.Describe()))+
                "\r\n\r\nStill missing? Check guest Wi-Fi and device isolation on your router."+warning;
        }
    }

    internal sealed class Result {
        internal Network Snapshot=new Network();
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

    internal Recovery(Func<Network> privateAddresses, Func<bool> capturePixel) {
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

    internal static Result Evaluate(string[] host,Network network,int port,IPEndPoint[] listeners) {
        var result=Evaluate(host,network.Links.Select(x=>x.Address).ToArray(),port,listeners);
        result.Snapshot=network;
        return result;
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

    static Result Probe(string[] ips,int port,bool streaming,Func<Network> privateAddresses,Func<bool> capturePixel) {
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
        var network=new Network();
        network.Links.Add(new Link("192.168.0.7","LAN 1",IPAddress.Parse("255.255.254.0"),false));
        network.Links.Add(new Link("10.0.0.132","Wi-Fi 2",IPAddress.Parse("255.255.255.128"),false));
        network.Links.Add(new Link("172.16.0.3","LAN 3",IPAddress.Parse("255.255.255.0"),false));
        string[] visible={"192.168.0.7","10.0.0.132"};
        if(!network.Explain(visible,"").Contains("Multiple") ||
           network.Explain(visible,"").Contains("172.16.0.3") ||
           !network.Explain(visible,"192.168.1.255").Contains("No usable") ||
           !network.Explain(visible,"192.168.1.0").Contains("LAN 1") ||
           network.Explain(visible,"192.168.1.0").Contains("Wi-Fi 2") ||
           !network.Explain(visible,"10.0.0.127").Contains("No usable") ||
           !network.Explain(visible,"10.0.0.129").Contains("Wi-Fi 2") ||
           !network.Explain(visible,"10.0.0.128").Contains("No usable") ||
           !network.Explain(visible,"10.0.0.132").Contains("belongs") ||
           !network.Explain(visible,"10.1").Contains("private IPv4") ||
           !network.Explain(new string[0],"10.0.0.129").Contains("No verified") ||
           !Network.PossibleTunnel(NetworkInterfaceType.Ppp,"") ||
           !Network.PossibleTunnel(NetworkInterfaceType.Ethernet,"WireGuard Tunnel") ||
           Network.PossibleTunnel(NetworkInterfaceType.Ethernet,"Realtek LAN"))
            throw new Exception("Manual pairing subnet or adapter selection failed.");
        network.Tunnel=true;
        network.Links.Add(new Link("10.0.0.132","LAN 4",IPAddress.Parse("255.0.255.0"),true));
        if(!network.Explain(visible,"10.0.0.127").Contains("subnet mask") ||
           !network.Explain(visible,"").Contains("Possible VPN"))
            throw new Exception("Manual pairing did not explain uncertain adapter data.");
        const int port=47989;
        var oldIps=new[]{"192.168.1.1"};
        var newIps=new[]{"192.168.1.2"};
        var candidates=new[]{"127.0.0.1","169.254.1.2","203.0.113.1","192.168.1.2","192.168.1.3","::1"};
        var sockets=new[]{new IPEndPoint(IPAddress.Any,port),new IPEndPoint(IPAddress.Parse(newIps[0]),port-5)};
        var split=new[]{new IPEndPoint(IPAddress.Parse(visible[0]),port),new IPEndPoint(IPAddress.Parse(visible[1]),port-5)};
        if(Evaluate(visible,network,port,split).ListenersReady ||
           !Evaluate(candidates,candidates,port,sockets).Addresses.SequenceEqual(newIps) ||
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
