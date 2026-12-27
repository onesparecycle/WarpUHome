# WarpU Home Windows distribution checklist

Scope is the Win11 native test installer. The portable and upstream archives have different contents.

| Component | Policy |
|---|---|
| Sunshine and integrated changes | GPLv3. Keep the license, source revision and build instructions. Provide equivalent access to the complete corresponding source with the binary under [§6](https://www.gnu.org/licenses/gpl-3.0.html#section6). Check dependency sources and build scripts individually. |
| Independent WarpU LAN code | MIT. Retain the copyright and permission notice in the combined distribution. |
| ViGEmClient and MIT parts of libvirtualhid | Include applicable MIT texts. Check the [pinned license map](https://github.com/LizardByte/libvirtualhid/blob/499147a1a9ae5bdc5264a088e3dd7fa3f1c0d6c2/LICENSES/license-map.md) whenever the pin changes. |
| ViGEmBus | [BSD-3-Clause](https://github.com/nefarius/ViGEmBus/blob/d986e1d93708ec9b11049542fa6027272cce716c/LICENSE). Retain notices and disclaimer. Use the pinned signed 1.22 installer without updater, optional by explicit user action. Archived project. Review any added installer payload separately. |
| Virtual HID driver, brokers and entitlements under [SAL](https://github.com/LizardByte/libvirtualhid/blob/499147a1a9ae5bdc5264a088e3dd7fa3f1c0d6c2/LICENSES/LicenseRef-LizardByte-SAL-1.0.md) | No redistribution, mirror or repackaging absent a separate grant. Users obtain authorized packages and any required entitlement directly from the vendor. |
| GPU drivers, external virtual displays and launchers | Detect or direct users to their supplier if needed. No blanket redistribution permission assumed. |
| [FFmpeg](https://ffmpeg.org/legal.html) and other linked components | Capture the exact build-deps source revisions, configure flags, patches, licenses and build scripts. Reject nonredistributable builds. Verify notices and source availability before publishing. |
| Retro Lab | Test-only. No core, ROM, BIOS or Session 0 service in installer. |

COMPONENTS.csv covers staged files. It cannot identify statically linked components or nested installer contents. The deny list catches some unexpected drivers and brokers. Check the final archive manually as well. The tree link and CMake pins alone do not establish complete source coverage. Preserve source access for as long as binaries are offered. Check this for test artifacts too. Signing and a public release are separate decisions.
