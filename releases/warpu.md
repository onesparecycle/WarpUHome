## WarpU Home RC2 · Windows 11 x64

**[Download the Windows installer](https://github.com/onesparecycle/WarpUHome/releases/download/warpu-v2026.1228.1-rc.2/WarpU-Home-Setup-x64.exe)**

Close any running WarpU Home or Sunshine first. Keep your local profile when upgrading RC1. Launch WarpU Home at the end of setup. This build is unsigned. Verify the download against SHA256SUMS.

1. Choose Wii U or MacBook 12 while Doctor checks the PC. Open WarpU on Wii U or connect your gamepad (for example DualShock 4) to the Mac and open Moonlight.
2. Select your PC. If needed, enter the suggested private LAN address. Check the incoming request and type the four-digit client PIN on the PC. Only pair your own device. It can view and control this desktop.
3. Start Desktop or Steam Big Picture on your client. Test sound and controller input. Try H.264 at 60 FPS, 854×480 at 3.5 Mbps for GamePad or 1280×720 at 7 Mbps for MacBook.

### Changes since RC1

- Gaming presets for Wii U and MacBook 12, remembered after successful pairing. Suggestions leave client settings and controller mapping under your control.
- Doctor checks screen access, H.264 probing, audio loopback, temporary virtual gamepad creation, private adapters, local listeners and firewall settings. Windows may briefly show a controller. Optional archived ViGEmBus setup requires confirmation.
- Live client status and host video frame counter. The target FPS and bitrate are negotiated parameters. The timer measures the first observed host video submission, including the installer interval when started from setup. It cannot measure display time on a client.
- Pairing changes require a successful state write. Recovery of a damaged native pairing file needs confirmation. Up to two automatic host restarts in two minutes. Reconnect on the client after an interruption.
- No web account for the installed edition. The portable ZIP uses the web UI and a separate configuration. Experimental LAN pacing stays off by default.

## Быстрый старт

**Скачайте только [WarpU-Home-Setup-x64.exe](https://github.com/onesparecycle/WarpUHome/releases/download/warpu-v2026.1228.1-rc.2/WarpU-Home-Setup-x64.exe)**. Закройте предыдущий хост. При обновлении с RC1 сохраните профиль Windows. Сборка не подписана.

Пока Doctor проверяет ПК, откройте WarpU на Wii U. Для MacBook 12 выберите его в окне на ПК, подключите геймпад, например DS4, к Mac и откройте Moonlight. Выберите ПК на клиенте, сверьте запрос и введите четыре цифры на ПК. Запустите Desktop или Steam Big Picture, проверьте звук и управление.

Оба варианта рассчитаны на игру с контроллером. Виртуальный контроллер на ПК проверяется отдельно от физического устройства. Цель в три минуты до кадра на клиенте требует проверки на реальном железе. Окно показывает время до обнаружения отправки видео на ПК.

### Source and verification

Compare `Get-FileHash .\WarpU-Home-Setup-x64.exe -Algorithm SHA256` with SHA256SUMS. Source and dependency archives include the host, common submodule, build scripts, pins and selected dependency trees. See SOURCE-REVISIONS.txt, COMPONENTS.csv and packaged notices. Based on Sunshine, GPLv3. Independent LAN module under MIT.
