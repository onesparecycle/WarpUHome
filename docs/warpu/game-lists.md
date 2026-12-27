# Choosing games for a paired device

Use the installed Windows host. Add games first in **Settings → Add games**, then open **Settings → Game lists by device**. Choose the paired device by name and identifier. Check **Show only selected games and hide Desktop**, tick games and save. Confirm the device name. Reopen this PC on the client to refresh its shortcuts. Configure each device separately.

- **All games** is the default, including Desktop. Restore it by unchecking the filter, saving and confirming.
- **Selected games** filters the list, checks direct launches and checks the actual running game on resume. It excludes the special ID 0 and shortcuts with no command, including Desktop. With no games selected the client sees no shortcuts. An existing session continues until it ends.
- The setting follows the authenticated device across IP address changes. Another pairing on the same console has its own choices. New pairings start unrestricted. Review the list again after changing names, artwork or commands, since Sunshine can recalculate IDs or reuse an existing ID.
- This is a shared Windows desktop. A launcher, game menu or keyboard shortcut can reach other programs or files. Use this convenience only with people you trust. It does not create separate accounts, parental controls or a sandbox.

The native host supplies its application IDs and titles over its private local pipe. The UI stores positive decimal Sunshine IDs, one per line, in the local config folder in warpu-games-UUID.txt. Unknown, duplicate or unlaunchable catalog entries are skipped for curated devices. An invalid list hides shortcuts. To repair an unreadable list, exit the host and move the damaged file to a private folder. Before reconnecting that client, reopen the host and reapply its list. Removing a list restores full access. No change applies to the portable host.

For hardware acceptance, pair a Wii U and a MacBook, choose a single game for Wii U and leave the Mac unrestricted. Check both lists. Try resuming Desktop from Wii U while it is active on the Mac, then retry with the chosen game. Verify starting Desktop remains available on the Mac, check game exit and reconnection, and restore the Wii U defaults.
