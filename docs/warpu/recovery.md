# Runtime refresh on Windows

The installed desktop now rechecks local conditions while the child host
responds to status requests. This is separate from the bounded restart policy
for a child that actually exits. An address or display change never triggers an
automatic restart, a firewall edit, a change of video mode or an approval.

## What changes during play

* The desktop observes Windows address and availability changes, resume,
  session switches and display events. It also compares the addresses and
  HTTP port in successive host reports. A new network generation invalidates
  the old manual connection suggestion on the next status poll.
* After a short quiet period, a background probe intersects reported RFC 1918
  IPv4 addresses with active Windows private adapters and local TCP listening
  endpoints for the two GameStream ports. The check accepts wildcard bindings.
  It cannot establish process ownership, dual-stack reachability or whether
  the client's Wi-Fi allows peer traffic. The desktop re-reads firewall rule
  status separately. The user's manual IP pacing policy is never rewritten.
* If the last host report showed no active streams, the probe also checks for
  a monitor and tries to read one desktop pixel without retaining its contents.
  A result arriving during play cannot change display status. Leaving the last
  stream schedules another check. This tests desktop access only. The encoder,
  audio, virtual controller and actual video still need separate confirmation.
* The scheduler coalesces changes for 2.5 seconds and ignores stale work after
  a new event or a host restart. The UI polls periodically, so actual updates
  take longer, especially in the tray. Healthy idle probes recur after 60
  seconds, active ones after 120 seconds. Unsuccessful checks back off over
  5, 15 and 45 seconds. One background worker runs at a time. A probe stuck
  past 12 seconds cannot publish late results. New work waits for it to return.
  While the network keeps changing an unverified address remains hidden.

## Reproduce

1. On a private LAN open the manual connection instructions and note the PC
   address. Change its DHCP lease. Wait for the new lease to settle, then
   reopen the instructions. The previous address must disappear. Repeat while
   moving between a private and public network. Public adapters must be absent.
2. With no active client, put the machine to sleep and wake it. Inspect the
   session window and re-open the connection instructions. Then reconnect
   the same paired client. Verify moving video, sound and controller input.
3. During play, connect a second display or change a spare network adapter.
   Check the host process ID and ensure that WarpU Home has not restarted it.
   Unplugging the actual transport can disconnect the client. A manual client
   reconnect may be needed. No automatic stream resumption is implied.

Desktop self-tests use synthetic events, endpoints and delayed completions.
They cannot establish hardware sleep behavior or successful streaming.

## Find this PC

Choose **Can't find this PC?** while waiting for a connection or adding another
device. Enter a listed PC address in WarpU or Moonlight. When Windows has
several active interfaces, enter the **gaming device's IPv4 address** in the
optional box on the PC. This filters the list using the subnet mask reported
by each Windows adapter. It works offline and stores nothing. The PC never
connects to the address you type. An incoming pairing request closes the help
window so the PIN field stays accessible.

* Startup and background checks both require a private Windows adapter, a
  host-reported private IPv4 address and compatible local listener bindings
  for both ports. One adapter's listeners cannot qualify an unrelated address.
* A possible tunnel is flagged by Windows interface type or common adapter
  description markers. A VPN can be missed, and a tunnel can be unrelated.
  Verify LAN access in the VPN's settings. No routes, profiles, firewall rules
  or VPN settings are changed by this check.
* A subnet match cannot prove connectivity. A routed LAN can work across
  subnets. Check the IP on your device, guest Wi-Fi and router isolation.
  Leave the box blank to see all available addresses. If Windows supplies
  incomplete subnet information, the dialog reports uncertainty.
* To reproduce, use two private adapters on different prefixes. Confirm that
  a client on one subnet selects the matching PC address, that a third subnet
  gives guidance and that the PC's own address triggers a correction.
  Renew the lease with the dialog open, then initiate pairing. Verify the
  previous address disappears and the dialog gives way to PIN entry.
