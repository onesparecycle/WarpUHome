## WarpU Home for Windows 11 x64

**Start with WarpU-Home-Setup-x64.exe.** Close other Sunshine instances, install, and leave Start WarpU Home selected. Doctor checks the PC. Select the host in WarpU or Moonlight, verify the request, enter the four-digit PIN shown on the client and open Desktop. If discovery fails, use the PC address displayed by WarpU Home.

- Native pairing without a browser or separate web password. Revoke a single device or hide to the tray. Login startup is optional and per Windows user.
- Private subnet firewall rules. Native UPnP disabled. No Windows service or automatic driver installation. The optional archived ViGEmBus installer is bundled.
- LAN pacing is experimental and off by default. Choose one private client IPv4 address. Reset and restart returns to standard timing. Changing timing interrupts active streams.
- Start with H.264 at 60 FPS. Try 854×480 at 3.5 Mbps for Wii U GamePad or 1280×720 at 7 Mbps for MacBook 12.

**Preview limits** — unsigned Windows binaries. No hardware latency, three-minute onboarding or compatibility guarantee. A paired device can view and control your active desktop. Session 0 experiments are lab-only.

**Portable** is the separate browser-based build for advanced setup. Extract it fully and run Start-WarpU-Home.cmd. Do not run both editions together. **Auto Lab** is an optional test toolkit.

## Быстрый старт

Скачайте **WarpU-Home-Setup-x64.exe**. Закройте Sunshine, установите WarpU Home и дождитесь проверки Doctor. Выберите ПК на клиенте, проверьте адрес запроса, введите в окне на ПК четыре цифры с экрана клиента и откройте Desktop. Если ПК не найден, добавьте его по адресу из окна WarpU Home.

Это неподписанная тестовая сборка. Сопряжённое устройство получает доступ к текущему рабочему столу. Автозапуск после входа и экспериментальный pacing включаются отдельно. Смена профиля прерывает стриминг. Установщик и portable используют отдельные настройки.

## Source and verification

Compare Get-FileHash .\\WarpU-Home-Setup-x64.exe -Algorithm SHA256 with SHA256SUMS. The project source archive includes the Windows build workflow, dependency pins, patches and common build module. The dependency archive includes the codec build recipes and selected source trees. See SOURCE-REVISIONS.txt, the packaged MSYS2 inventory and notices. Based on Sunshine, GPLv3. Independent LAN module under MIT.
