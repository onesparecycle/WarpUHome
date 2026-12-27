# Session and display checks on Windows 11

Open Session and displays from WarpU Home settings. The window samples Windows
every 1.5 seconds and on Refresh. It observes the current process session, the
active console session, the remote-session flag, the visible monitor count
and the primary display's current mode. It displays no user or session IDs.

A **local Windows session** means the interactive application is in the active
console session. This cannot prove that the desktop is unlocked or that capture,
audio and controller input work. An RDP session, a disconnected console, a
background process or another active user requires returning to the appropriate
local console before testing. No user is logged in, logged out or switched.

## Test procedure

1. Open this window on the gaming PC. Note the initial monitor count and mode.
   With one monitor and a local console, check 720p60 or 1080p60. The display
   driver receives a validation request (`CDS_TEST`). The window compares the
   current mode and session before and after the call. A changed result is stale.
2. Keep the window open. On the host, sleep and resume, then wait for Windows
   to reconnect the display. Record the observed resume events, monitor count
   and current mode. Windows can miss or coalesce notifications. The counter
   measures events seen by this window, not the number of successful recoveries.
3. For a headless test, arrange physical access before removing the monitor.
   Disconnect and reconnect it. Some adapters retain a logical display after
   unplugging. No display or an unreadable mode means reconnect or wake the
   display, return to the console and refresh. Recheck the driver mode after
   changes.
4. Reconnect from the client. Verify moving video, audio and actual controller
   input. Record the reconnection time and any request to pair again. These
   client observations are separate evidence.

## Boundaries

The mode check never applies or saves a resolution. The previous mode stays
active. No restoration write is safe if a monitor, session or driver changed
during a check. Live mode switching and rollback remain unimplemented.
Acceptance of a mode says nothing about Wii U decoder throughput, HDMI output
or stream latency. The checks do not install a virtual display or a service,
change login settings, restart the host, or allow simultaneous independent
Windows desktops. The window does not assert automatic suspend recovery.

The desktop self-test exercises the eligibility rules, mode request structure
and stale-result detection with fixtures. Actual suspend, unplug, RDP and
driver behavior require a physical host test.
