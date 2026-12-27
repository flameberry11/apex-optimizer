# Tweak database

Generated from the catalog with `Apex.exe --export-docs docs/TWEAKS.md`. Adapter and power-plan entries reflect the PC it ran on.

## Gaming

### Game Mode

`win.gamemode`: Lets Windows give the foreground game scheduling preference and hold back Windows Update driver installs and restart prompts while you play.

- Expected effect: Small. Mostly steadier frame times when something is busy in the background.
- Options: On, Off
- Windows default: On; recommended: On
- Risk: Low; evidence: SettingsUi; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\GameBar\AutoGameModeEnabled`
- Source: <https://devblogs.microsoft.com/directx/updates-in-graphics-and-gaming/>

### Background game recording

`win.gamedvr.capture`: The Xbox Game Bar 'record what happened' feature encodes video continuously while a game runs.

- Expected effect: Frees video-encoder time, memory bandwidth and disk writes, but only if recording was on.
- Options: Off, On
- Windows default: Off; recommended: Off
- Risk: Low; evidence: SettingsUi; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR\HistoricalCaptureEnabled`
- Source: <https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-applicationmanagement>

### Game capture (all users)

`win.gamedvr.policy`: Policy that turns off Windows game recording and broadcasting for everyone on this PC. Game Bar clips stop working.

- Expected effect: None if you never record; removes the capture path entirely.
- Options: Allowed, Blocked
- Windows default: Allowed; recommended: Allowed (Turning off background recording is normally enough.)
- Risk: Medium; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\GameDVR\AllowGameDVR`
- Source: <https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-applicationmanagement>

### Optimizations for windowed games

`win.windowed`: Upgrades DirectX 10/11 games in a window or borderless window from the legacy blt model to the flip presentation model.

- Expected effect: Can remove about a frame of latency in borderless DX10/11 games. No effect on DX12 or exclusive fullscreen.
- Options: On, Off
- Windows default: Off; recommended: On
- Risk: Low; evidence: SettingsUi; restart: AppRestart; administrator: no
- Requires: Windows build 22000 or later; hardware: Any
- Changes: `SwapEffectUpgradeEnable`
- Source: <https://devblogs.microsoft.com/directx/updates-in-graphics-and-gaming/>

### Multimedia scheduler CPU reserve

`win.mmcss.responsiveness`: Share of CPU time the Multimedia Class Scheduler guarantees to low-priority work. Documented values round up to 10; anything under 10 is treated as 20.

- Expected effect: Only affects threads registered with MMCSS, and only when the CPU is saturated. Often no measurable difference.
- Options: 20% (default), 10%
- Windows default: 20% (default); recommended: 20% (default) (Try 10 and benchmark a CPU-limited game.)
- Risk: Medium; evidence: Situational; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\SystemResponsiveness`
- Source: <https://learn.microsoft.com/en-us/windows/win32/procthread/multimedia-class-scheduler-service>

### Enhance pointer precision (mouse acceleration)

`in.pointer`: Makes the pointer travel further when you move the mouse faster. The same switch as in Mouse Properties, set through SystemParametersInfo.

- Expected effect: Off makes the same hand movement always cover the same distance, which many shooter players prefer. Games that read raw input ignore it. The desktop pointer will feel different.
- Options: On, Off
- Windows default: On; recommended: On (Personal preference; turn off for consistent aim.)
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `threshold1`, `threshold2`, `acceleration`
- Source: <https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfoa>

### Sticky, Filter and Toggle Keys shortcuts

`in.keyshortcuts`: Pressing Shift five times, holding right Shift, or holding Num Lock opens an accessibility prompt. This changes the shortcuts only; the features stay available in Settings.

- Expected effect: Off stops the prompt from pulling you out of a game when you tap or hold Shift. No effect on frame rate.
- Options: On, Off
- Windows default: On; recommended: On (Turn off if the prompt interrupts your games. Keep on if you use these features.)
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `Sticky`, `Filter`, `Toggle`
- Source: <https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-stickykeys>

### Variable refresh rate for older games

`win.vrr`: Lets Windows use variable refresh rate in full-screen DirectX 11 games that do not support it themselves. Needs a G-SYNC, FreeSync or Adaptive-Sync display and a driver that supports it.

- Expected effect: Less tearing and stutter in those games. Nothing changes on a fixed-refresh display or in games with their own support.
- Options: On, Off
- Windows default: Off; recommended: Off (Turn on if your display supports variable refresh rate.)
- Risk: Low; evidence: SettingsUi; restart: AppRestart; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `VRROptimizeEnable`
- Source: <https://devblogs.microsoft.com/directx/navigating-the-redesigned-graphics-settings-page>

### Auto HDR

`win.autohdr`: Converts the picture of DirectX 11 and 12 games without HDR support to HDR. Needs an HDR display with HDR turned on in Windows.

- Expected effect: Better highlights on an HDR display for a small GPU cost. Off saves that cost.
- Options: On, Off
- Windows default: Off; recommended: Off (Turn off if you prefer frame rate, or if colours look wrong.)
- Risk: Low; evidence: SettingsUi; restart: AppRestart; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `AutoHDREnable`
- Source: <https://support.microsoft.com/en-us/windows/hardware/display-graphics/use-auto-hdr-for-better-gaming-in-windows>

### Controller button opens Game Bar

`win.gamebar.button`: Pressing the Xbox button on a controller opens Game Bar over the game.

- Expected effect: Off stops accidental overlays and focus loss in a game. No effect on frame rate.
- Options: On, Off
- Windows default: On; recommended: On (Turn off if Steam or a game uses the same button.)
- Risk: Low; evidence: SettingsUi; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\GameBar\UseNexusForGameBarEnabled`
- Source: <https://support.microsoft.com/en-us/windows/gaming>

## GPU

### Hardware-accelerated GPU scheduling

`win.hags`: Moves most GPU scheduling from the CPU to a processor on the graphics card. Needs WDDM 2.7 drivers. DLSS Frame Generation requires it.

- Expected effect: Usually within measurement noise; can help when the CPU is the limit. Uses a little more VRAM.
- Options: On, Off
- Windows default: On; recommended: On
- Risk: Medium; evidence: Situational; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: GPU and driver that support HAGS
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\HwSchMode`
- Source: <https://devblogs.microsoft.com/directx/hardware-accelerated-gpu-scheduling/>

### Refresh rate (display 1)

`dsp.refresh.1`: How often the display shows a new picture at 1920 x 1080. Only rates the graphics driver lists are offered. The picture may go black for a moment, and the old rate returns after 15 seconds unless you keep the new one.

- Expected effect: One of the largest latency gains available: a new frame waits up to 16.7 ms at 60 Hz, 6.9 ms at 144 Hz and 4.2 ms at 240 Hz. Uses a little more power.
- Options: 60 Hz, 120 Hz, 144 Hz, 165 Hz, 180 Hz, 197 Hz
- Windows default: 60 Hz; recommended: 197 Hz (This is the highest rate available at this resolution.)
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Display 1
- Changes: `\\.\DISPLAY1`
- Source: <https://www.nvidia.com/en-us/geforce/guides/system-latency-optimization-guide>

## Windows

### Processor scheduling

`win.quantum`: The Performance Options choice between favouring the foreground program (short, variable time slices) and background services (long, fixed slices).

- Expected effect: 'Programs' is already the desktop default. Matters only if something changed it.
- Options: Windows default, Programs, Background services
- Windows default: Windows default; recommended: Windows default
- Risk: Medium; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl\Win32PrioritySeparation`
- Source: <https://learn.microsoft.com/en-us/windows/win32/procthread/priority-boosts>

### Window animations

`win.animations`: Animations inside windows and when minimizing or maximizing, set through SystemParametersInfo.

- Expected effect: The desktop feels quicker. No effect on game frame rates.
- Options: On, Off
- Windows default: On; recommended: On (Personal preference; turn off on low-end PCs.)
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `client`, `window`
- Source: <https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfoa>

### Transparency effects

`win.transparency`: Acrylic and Mica blur on the taskbar, Start and app windows.

- Expected effect: Saves a little GPU time on the desktop; useful on integrated graphics.
- Options: On, Off
- Windows default: On; recommended: On (Personal preference; turn off on integrated graphics.)
- Risk: Low; evidence: SettingsUi; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\EnableTransparency`
- Source: <https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfoa>

### Store apps in the background

`win.backgroundapps`: Policy that stops Microsoft Store apps from running when you are not using them. Mail, alarms and chat apps will not notify you.

- Expected effect: Lower background memory and CPU use, depending on which Store apps you have.
- Options: User decides, Blocked
- Windows default: User decides; recommended: User decides (Block on low-memory PCs if you do not rely on Store app notifications.)
- Risk: Medium; evidence: Documented; restart: SignOut; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy\LetAppsRunInBackground`
- Source: <https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-privacy>

### Widgets

`win.widgets`: Policy that removes the Widgets board, which keeps several WebView2 processes in memory.

- Expected effect: Typically frees a few hundred MB if you had Widgets loaded.
- Options: Allowed, Blocked
- Windows default: Allowed; recommended: Allowed (Block if you do not use Widgets.)
- Risk: Low; evidence: Documented; restart: SignOut; administrator: yes
- Requires: Windows build 22000 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Dsh\AllowNewsAndInterests`
- Source: <https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-newsandinterests>

### Keyboard repeat delay

`in.keydelay`: How long you hold a key before it starts repeating, as in Keyboard Properties.

- Expected effect: Shorter feels quicker when typing and moving the text cursor. The first key press is never delayed, and games normally ignore this.
- Options: Shortest (about 250 ms), Short (default), Long, Longest (about 1 s)
- Windows default: Short (default); recommended: Short (default) (Personal preference; choose the shortest delay for a quicker desktop.)
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `keyboard delay`
- Source: <https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfoa>

### Menu opening delay

`ui.menudelay`: How long Windows waits before a submenu opens when you point at it. Affects classic menus.

- Expected effect: Submenus open sooner. No effect in games.
- Options: 400 ms (default), 200 ms, 100 ms, None
- Windows default: 400 ms (default); recommended: 400 ms (default) (Personal preference; 100 ms feels quick without submenus opening by accident.)
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `menu delay`
- Source: <https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfoa>

### Fast startup

`win.faststartup`: Shutting down saves the Windows kernel and drivers to disk and reloads them at the next start, instead of starting clean. Restart always starts clean.

- Expected effect: Off gives a clean start every time, which can cure driver and USB faults that survive a shutdown. Starting takes longer. No effect on speed afterwards.
- Options: On, Off
- Windows default: On; recommended: On (Turn off if problems go away after Restart but not after Shut down, or if you dual-boot.)
- Risk: Low; evidence: SettingsUi; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Hibernation turned on
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power\HiberbootEnabled`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/distinguishing-fast-startup-from-wake-from-hibernation>

### Microsoft Edge running in the background

`win.edge.background`: Policies for startup boost and background apps, which keep Edge processes running while no Edge window is open. Edge will say it is managed by your organization.

- Expected effect: Frees the memory those processes use. Edge opens a little slower.
- Options: Set in Edge, Blocked
- Windows default: Set in Edge; recommended: Set in Edge (Block if Edge is not your main browser.)
- Risk: Low; evidence: Documented; restart: SignOut; administrator: yes
- Requires: Windows build 19041 or later; hardware: Microsoft Edge installed
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Edge\StartupBoostEnabled`, `HKLM\SOFTWARE\Policies\Microsoft\Edge\BackgroundModeEnabled`
- Source: <https://learn.microsoft.com/en-us/deployedge/microsoft-edge-policies/startupboostenabled>

### Drivers from Windows Update

`win.update.drivers`: Policy that keeps drivers out of Windows quality updates. Security and feature updates still install. You must then update every driver yourself, including fixes for driver security problems.

- Expected effect: Stops Windows from replacing a graphics or network driver you chose. No direct speed effect.
- Options: Included, Excluded
- Windows default: Included; recommended: Included (Exclude only if Windows keeps replacing a driver you installed.)
- Risk: Medium; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\ExcludeWUDriversInQualityUpdate`
- Source: <https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-update>

### Hibernation

`win.hibernation`: Saves everything in memory to the drive and powers off. Windows keeps a file of several gigabytes (hiberfil.sys) ready for it.

- Expected effect: Off frees that disk space. Fast startup and hybrid sleep stop working too, and a laptop can no longer save your work when the battery runs out. No effect on speed.
- Options: On, Off
- Windows default: On; recommended: On (Turn off on a desktop that needs the disk space. Keep on for laptops.)
- Risk: Medium; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Firmware that supports hibernation
- Changes: `hibernation`
- Source: <https://learn.microsoft.com/en-us/troubleshoot/windows-client/setup-upgrade-and-drivers/disable-and-re-enable-hibernation>

### App notifications

`win.notifications`: The main notifications switch from Settings. Off hides the pop-ups from every app, including security and calendar reminders.

- Expected effect: No interruptions. No effect on frame rate.
- Options: On, Off
- Windows default: On; recommended: On (Do Not Disturb is gentler: it silences pop-ups but keeps them in the notification center.)
- Risk: Low; evidence: SettingsUi; restart: SignOut; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\PushNotifications\ToastEnabled`
- Source: <https://support.microsoft.com/en-us/windows/experience/notifications-and-do-not-disturb-in-windows>

### Open File Explorer to This PC

`win.explorerstart`: New File Explorer windows show your drives instead of the Home page with recent files. The same choice as in Folder Options.

- Expected effect: Saves a click if you mostly browse drives.
- Options: On, Off (Home)
- Windows default: Off (Home); recommended: Off (Home) (Personal preference.)
- Risk: Low; evidence: SettingsUi; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\LaunchTo`
- Source: <https://support.microsoft.com/en-us/windows/experience/fileexplorer/file-explorer-in-windows>

### Windows error reports

`win.errorreports`: After a crash, Windows collects details and can send them to Microsoft to look for a fix.

- Expected effect: Off avoids a short burst of work after a crash. No effect otherwise, and crashes become harder to diagnose.
- Options: On, Off
- Windows default: On; recommended: On (Keep on if any game or app is crashing.)
- Risk: Low; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Microsoft\Windows\Windows Error Reporting\Disabled`
- Source: <https://learn.microsoft.com/en-us/windows/win32/wer/wer-settings>

### Taskbar animations

`ui.taskbaranim`: Fades and slides on the taskbar, as in Performance Options.

- Expected effect: A slightly snappier taskbar. No effect in games.
- Options: On, Off
- Windows default: On; recommended: On (Personal preference; turn off on low-end PCs.)
- Risk: Low; evidence: SettingsUi; restart: SignOut; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarAnimations`
- Source: <https://support.microsoft.com/en-us/windows/tips-to-improve-pc-performance-in-windows-b3b3ef5b-5953-fb6a-2528-4bbed82fba96>

### Automatic Store app updates

`win.storeupdates`: Policy that stops the Microsoft Store from updating apps by itself. Windows Update is not affected. You must then update Store apps yourself, including security fixes.

- Expected effect: No surprise app downloads while you play online. No effect on frame rate.
- Options: On, Off
- Windows default: On; recommended: On (The background download limit is a safer way to keep games free of lag.)
- Risk: Medium; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\WindowsStore\AutoDownload`
- Source: <https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services>

## Network

### Delivery Optimization sharing

`net.do.mode`: Controls whether this PC uploads Windows updates to other computers. 'Microsoft only' disables peer sharing; updates still install normally.

- Expected effect: Prevents surprise uploads, which cause bufferbloat on slow uplinks.
- Options: Windows default, Microsoft only, Local network peers
- Windows default: Windows default; recommended: Microsoft only
- Risk: Low; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization\DODownloadMode`
- Source: <https://learn.microsoft.com/en-us/windows/deployment/do/waas-delivery-optimization-reference>

### Update download limit (background)

`net.do.background`: Caps how much of your bandwidth background update and Store downloads may use.

- Expected effect: Keeps ping steady while updates download. Updates take longer.
- Options: Automatic, 50%, 25%, 10%
- Windows default: Automatic; recommended: 25%
- Risk: Low; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization\DOPercentageMaxBackgroundBandwidth`
- Source: <https://learn.microsoft.com/en-us/windows/deployment/do/waas-delivery-optimization-reference>

### Local name lookup (LLMNR)

`net.llmnr`: Policy for the older protocol that asks every device on the local network for a name that DNS does not know.

- Expected effect: Off is a security improvement on shared networks. It does not change ping or speed.
- Options: On, Off
- Windows default: On; recommended: On (Turn off if you do not open older PCs or network drives by name.)
- Risk: Medium; evidence: Documented; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows NT\DNSClient\EnableMulticast`
- Source: <https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-dnsclient>

### TCP receive window auto-tuning

`net.tcp.autotuning`: Grows the TCP receive window to match your connection. Disabling it caps downloads on fast links and is a common mistake in tweak guides.

- Expected effect: Normal gives full download speed. 'Highly restricted' can trade throughput for lower latency under load.
- Options: Normal, Restricted, Highly restricted, Disabled
- Windows default: Normal; recommended: Normal
- Risk: Low; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `AutoTuningLevelLocal`
- Source: <https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/overview-of-tcpip-performance>

### TCP congestion control

`net.tcp.congestion`: Algorithm that decides how fast TCP uploads ramp up. BBRv2 paces by measured bandwidth instead of filling queues. Some builds have had problems with BBR2 and local connections.

- Expected effect: Affects this PC's TCP uploads only. BBR2 can lower latency while uploading. Most game traffic is UDP and is not affected.
- Options: CUBIC, BBRv2, New Reno
- Windows default: CUBIC; recommended: CUBIC (Try BBR2 if the bufferbloat test shows high upload latency, then compare.)
- Risk: Medium; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 22000 or later; hardware: Any
- Changes: `provider`
- Source: <https://learn.microsoft.com/en-us/powershell/module/nettcpip/set-nettcpsetting>

### Explicit Congestion Notification

`net.tcp.ecn`: Lets routers signal congestion by marking packets instead of dropping them.

- Expected effect: Helps only when your router runs an ECN-aware queue such as CAKE or FQ-CoDel. A few old devices mishandle it.
- Options: Off, On
- Windows default: Off; recommended: Off (Turn on if your router runs CAKE or FQ-CoDel with ECN.)
- Risk: Medium; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `EcnCapability`
- Source: <https://www.rfc-editor.org/rfc/rfc3168>

### TCP timestamps

`net.tcp.timestamps`: RFC 1323 timestamps improve round-trip estimates and cost 12 bytes per packet.

- Expected effect: Not measurable on home connections.
- Options: Allowed, On, Off
- Windows default: Allowed; recommended: Allowed
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `Timestamps`
- Source: <https://learn.microsoft.com/en-us/powershell/module/nettcpip/set-nettcpsetting>

### Receive Side Scaling (global)

`net.rss`: Spreads network interrupt processing over several cores.

- Expected effect: Should stay on. Off can bottleneck fast links on one core.
- Options: On, Off
- Windows default: On; recommended: On
- Risk: Low; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `ReceiveSideScaling`
- Source: <https://learn.microsoft.com/en-us/windows-server/networking/technologies/network-subsystem/net-sub-performance-tuning-nics>

### Receive Segment Coalescing (global)

`net.rsc`: Merges incoming TCP segments to save CPU time.

- Expected effect: On lowers CPU use for downloads. Off can shave microseconds from TCP receive latency; UDP games are unaffected.
- Options: On, Off
- Windows default: On; recommended: On
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `ReceiveSegmentCoalescing`
- Source: <https://learn.microsoft.com/en-us/windows-server/networking/technologies/network-subsystem/net-sub-performance-tuning-nics>

### Interrupt moderation (Ethernet)

`net.nic.71f34ba2.im`: Groups packets before interrupting the CPU. Adapter: Realtek PCIe GbE Family Controller. The adapter restarts, so the connection drops for a few seconds.

- Expected effect: Off lowers receive latency by tens of microseconds and raises CPU use. Can cost frames when CPU-limited.
- Options: Disabled, Enabled
- Windows default: Enabled; recommended: Enabled
- Risk: Medium; evidence: Situational; restart: AdapterRestart; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `*InterruptModeration`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/drivers/network/interrupt-moderation>

### Energy Efficient Ethernet (Ethernet)

`net.nic.71f34ba2.eee`: Lets the link sleep between packets (802.3az). Adapter: Realtek PCIe GbE Family Controller. The adapter restarts, so the connection drops for a few seconds.

- Expected effect: Off avoids wake-up delay and fixes link drops with some switches.
- Options: Disabled, Enabled
- Windows default: Enabled; recommended: Disabled
- Risk: Low; evidence: Situational; restart: AdapterRestart; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `*EEE`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/drivers/network/standardized-inf-keywords-for-power-management>

### Green Ethernet (Ethernet)

`net.nic.71f34ba2.green`: Vendor power saving that lowers signal strength on short cables. Adapter: Realtek PCIe GbE Family Controller. The adapter restarts, so the connection drops for a few seconds.

- Expected effect: Off can fix unstable links.
- Options: Disabled, Enabled
- Windows default: Enabled; recommended: Disabled
- Risk: Low; evidence: Situational; restart: AdapterRestart; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `EnableGreenEthernet`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/drivers/network/enumeration-keywords>

### Adapter power saving mode (Ethernet)

`net.nic.71f34ba2.psm`: Vendor idle power saving. Adapter: Realtek PCIe GbE Family Controller. The adapter restarts, so the connection drops for a few seconds.

- Expected effect: Off avoids wake-up delay after idle periods.
- Options: Disabled, Enabled
- Windows default: Enabled; recommended: Disabled
- Risk: Low; evidence: Situational; restart: AdapterRestart; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `PowerSavingMode`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/drivers/network/enumeration-keywords>

### Flow control (Ethernet)

`net.nic.71f34ba2.flow`: Ethernet pause frames, which let either end stop the other from sending. Adapter: Realtek PCIe GbE Family Controller. The adapter restarts, so the connection drops for a few seconds.

- Expected effect: Off can prevent one busy device from stalling the link, at the risk of drops.
- Options: Disabled, Rx & Tx Enabled
- Windows default: Rx & Tx Enabled; recommended: Rx & Tx Enabled
- Risk: Medium; evidence: Situational; restart: AdapterRestart; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `*FlowControl`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/drivers/network/enumeration-keywords>

### Large Send Offload (IPv4) (Ethernet)

`net.nic.71f34ba2.lso4`: The adapter splits large TCP sends. Adapter: Realtek PCIe GbE Family Controller. The adapter restarts, so the connection drops for a few seconds.

- Expected effect: Saves CPU on uploads. Turn off only if you measure a problem.
- Options: Disabled, Enabled
- Windows default: Enabled; recommended: Enabled
- Risk: Low; evidence: Situational; restart: AdapterRestart; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `*LsoV2IPv4`
- Source: <https://learn.microsoft.com/en-us/windows-server/networking/technologies/network-subsystem/net-sub-performance-tuning-nics>

### Large Send Offload (IPv6) (Ethernet)

`net.nic.71f34ba2.lso6`: The adapter splits large TCP sends. Adapter: Realtek PCIe GbE Family Controller. The adapter restarts, so the connection drops for a few seconds.

- Expected effect: Saves CPU on uploads. Turn off only if you measure a problem.
- Options: Disabled, Enabled
- Windows default: Enabled; recommended: Enabled
- Risk: Low; evidence: Situational; restart: AdapterRestart; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `*LsoV2IPv6`
- Source: <https://learn.microsoft.com/en-us/windows-server/networking/technologies/network-subsystem/net-sub-performance-tuning-nics>

### Receive Segment Coalescing (IPv4) (Ethernet)

`net.nic.71f34ba2.rsc4`: The adapter merges incoming TCP segments. Adapter: Realtek PCIe GbE Family Controller. The adapter restarts, so the connection drops for a few seconds.

- Expected effect: Saves CPU on downloads; no effect on UDP games.
- Options: Disabled, Enabled
- Windows default: Enabled; recommended: Enabled
- Risk: Low; evidence: Situational; restart: AdapterRestart; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `*RscIPv4`
- Source: <https://learn.microsoft.com/en-us/windows-server/networking/technologies/network-subsystem/net-sub-performance-tuning-nics>

### Receive Segment Coalescing (IPv6) (Ethernet)

`net.nic.71f34ba2.rsc6`: The adapter merges incoming TCP segments. Adapter: Realtek PCIe GbE Family Controller. The adapter restarts, so the connection drops for a few seconds.

- Expected effect: Saves CPU on downloads; no effect on UDP games.
- Options: Disabled, Enabled
- Windows default: Enabled; recommended: Enabled
- Risk: Low; evidence: Situational; restart: AdapterRestart; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `*RscIPv6`
- Source: <https://learn.microsoft.com/en-us/windows-server/networking/technologies/network-subsystem/net-sub-performance-tuning-nics>

### UDP checksum offload (IPv4) (Ethernet)

`net.nic.71f34ba2.udpck`: The adapter computes UDP checksums. Adapter: Realtek PCIe GbE Family Controller. The adapter restarts, so the connection drops for a few seconds.

- Expected effect: Keep on; turning it off moves work to the CPU.
- Options: Disabled, Tx Enabled, Rx Enabled, Rx & Tx Enabled
- Windows default: Rx & Tx Enabled; recommended: Rx & Tx Enabled
- Risk: Low; evidence: Situational; restart: AdapterRestart; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `*UDPChecksumOffloadIPv4`
- Source: <https://learn.microsoft.com/en-us/windows-server/networking/technologies/network-subsystem/net-sub-performance-tuning-nics>

### TCP checksum offload (IPv4) (Ethernet)

`net.nic.71f34ba2.tcpck`: The adapter computes TCP checksums. Adapter: Realtek PCIe GbE Family Controller. The adapter restarts, so the connection drops for a few seconds.

- Expected effect: Keep on; other offloads depend on it.
- Options: Disabled, Tx Enabled, Rx Enabled, Rx & Tx Enabled
- Windows default: Rx & Tx Enabled; recommended: Rx & Tx Enabled
- Risk: Low; evidence: Situational; restart: AdapterRestart; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `*TCPChecksumOffloadIPv4`
- Source: <https://learn.microsoft.com/en-us/windows-server/networking/technologies/network-subsystem/net-sub-performance-tuning-nics>

### Receive buffers (Ethernet)

`net.nic.71f34ba2.rxbuf`: Memory for incoming packets. Adapter: Realtek PCIe GbE Family Controller. The adapter restarts, so the connection drops for a few seconds.

- Expected effect: More buffers prevent drops in bursts. No latency cost in normal use.
- Options: 32, 512
- Windows default: 512; recommended: 512
- Risk: Low; evidence: Situational; restart: AdapterRestart; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `*ReceiveBuffers`
- Source: <https://learn.microsoft.com/en-us/windows-server/networking/technologies/network-subsystem/net-sub-performance-tuning-nics>

### Transmit buffers (Ethernet)

`net.nic.71f34ba2.txbuf`: Memory for outgoing packets. Adapter: Realtek PCIe GbE Family Controller. The adapter restarts, so the connection drops for a few seconds.

- Expected effect: Raise only if uploads are limited by the adapter.
- Options: 32, 128
- Windows default: 128; recommended: 128
- Risk: Low; evidence: Situational; restart: AdapterRestart; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `*TransmitBuffers`
- Source: <https://learn.microsoft.com/en-us/windows-server/networking/technologies/network-subsystem/net-sub-performance-tuning-nics>

### DNS servers (Ethernet)

`net.dns.71f34ba2`: IPv4 DNS servers for this adapter. DNS turns names into addresses before a connection starts. If your network also provides IPv6 DNS, Windows may still use that.

- Expected effect: Faster lookups can speed up opening pages and matchmaking screens. It does not change in-game ping.
- Options: Automatic (router), Cloudflare (1.1.1.1), Google (8.8.8.8), Quad9 (9.9.9.9), OpenDNS (208.67.222.222)
- Windows default: Automatic (router); recommended: Automatic (router) (Run the DNS benchmark to see which responds fastest from here.)
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `servers`
- Source: <https://www.rfc-editor.org/rfc/rfc1034>

### MTU (Ethernet)

`net.mtu.71f34ba2`: Largest packet this adapter sends. Match it to the path MTU found by the MTU test, for example 1492 on PPPoE.

- Expected effect: Fixes stalls and fragmentation when the path is smaller than 1500. Lowering it otherwise only adds overhead.
- Options: 1500, 1492 (PPPoE), 1472, 1452, 1420 (VPN), 1400
- Windows default: 1500; recommended: 1500 (Use the MTU test: if it reports less than 1500, choose the closest lower value.)
- Risk: Medium; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `mtu`
- Source: <https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/overview-of-tcpip-performance>

### TCP delayed acknowledgment (Ethernet)

`net.ack.71f34ba2`: Acknowledge every TCP segment immediately instead of every second one.

- Expected effect: Can help the few games that use TCP for gameplay. No effect on UDP games; adds upstream packets.
- Options: Windows default (2), Every segment
- Windows default: Windows default (2); recommended: Windows default (2)
- Risk: Medium; evidence: Situational; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek PCIe GbE Family Controller
- Changes: `HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{71f34ba2-1cb7-4d97-8662-8c19e8cc13d1}\TcpAckFrequency`
- Source: <https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/registry-entry-control-tcp-acknowledgment-behavior>

### DNS servers (Wi-Fi)

`net.dns.286d9d82`: IPv4 DNS servers for this adapter. DNS turns names into addresses before a connection starts. If your network also provides IPv6 DNS, Windows may still use that.

- Expected effect: Faster lookups can speed up opening pages and matchmaking screens. It does not change in-game ping.
- Options: Automatic (router), Cloudflare (1.1.1.1), Google (8.8.8.8), Quad9 (9.9.9.9), OpenDNS (208.67.222.222)
- Windows default: Automatic (router); recommended: Automatic (router) (Run the DNS benchmark to see which responds fastest from here.)
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek 8811CU Wireless LAN 802.11ac USB NIC
- Changes: `servers`
- Source: <https://www.rfc-editor.org/rfc/rfc1034>

### MTU (Wi-Fi)

`net.mtu.286d9d82`: Largest packet this adapter sends. Match it to the path MTU found by the MTU test, for example 1492 on PPPoE.

- Expected effect: Fixes stalls and fragmentation when the path is smaller than 1500. Lowering it otherwise only adds overhead.
- Options: 1500, 1492 (PPPoE), 1472, 1452, 1420 (VPN), 1400
- Windows default: 1500; recommended: 1500 (Use the MTU test: if it reports less than 1500, choose the closest lower value.)
- Risk: Medium; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek 8811CU Wireless LAN 802.11ac USB NIC
- Changes: `mtu`
- Source: <https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/overview-of-tcpip-performance>

### TCP delayed acknowledgment (Wi-Fi)

`net.ack.286d9d82`: Acknowledge every TCP segment immediately instead of every second one.

- Expected effect: Can help the few games that use TCP for gameplay. No effect on UDP games; adds upstream packets.
- Options: Windows default (2), Every segment
- Windows default: Windows default (2); recommended: Windows default (2)
- Risk: Medium; evidence: Situational; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Realtek 8811CU Wireless LAN 802.11ac USB NIC
- Changes: `HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{286d9d82-0711-4e35-aaf7-49e88baa4860}\TcpAckFrequency`
- Source: <https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/registry-entry-control-tcp-acknowledgment-behavior>

## Storage

### Storage Sense

`sto.sense`: Policy for the built-in cleaner that removes temporary files and old Recycle Bin items.

- Expected effect: Keeps free space available. No direct speed effect unless the drive is nearly full.
- Options: User decides, Always on, Always off
- Windows default: User decides; recommended: User decides
- Risk: Low; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\StorageSense\AllowStorageSenseGlobal`
- Source: <https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-storage>

### SSD TRIM

`sto.trim`: Tells SSDs which blocks are free so the drive can erase them in advance.

- Expected effect: Preserves SSD write speed and lifespan. Should always be on.
- Options: On, Off
- Windows default: On; recommended: On
- Risk: Low; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: SSD
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\FileSystem\DisableDeleteNotification`
- Source: <https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/fsutil-behavior>

### NTFS last-access timestamps

`sto.lastaccess`: Whether reading a file also writes a new 'last accessed' time. 'System managed' turns updates off on larger system drives.

- Expected effect: Fewer small metadata writes, mainly visible on hard disks. Some backup tools rely on it.
- Options: System managed, System managed (currently off), Updates off, Updates on
- Windows default: System managed; recommended: Updates off
- Risk: Low; evidence: Documented; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\FileSystem\NtfsDisableLastAccessUpdate`
- Source: <https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/fsutil-behavior>

### Short 8.3 file names

`sto.shortnames`: Windows can give each new file a second, DOS-style short name. Off stops this on every drive. Existing short names stay.

- Expected effect: Faster creation of files in folders holding many thousands of them. Not noticeable in normal use or games.
- Options: Set per drive, Off
- Windows default: Set per drive; recommended: Set per drive (Some old installers need short names, so keep the default unless you know you do not.)
- Risk: Medium; evidence: Documented; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\FileSystem\NtfsDisable8dot3NameCreation`
- Source: <https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/fsutil-8dot3name>

## CPU & Power

### Power Throttling

`win.powerthrottling`: Windows runs background programs at lower, more efficient clocks. This policy turns that off for every program.

- Expected effect: Can help work that runs behind another window, such as rendering or streaming. The game in front is normally not throttled. Uses more power.
- Options: Windows decides, Off
- Windows default: Windows decides; recommended: Windows decides (Turn off only if background work is slow, and not on battery.)
- Risk: Low; evidence: Situational; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling\PowerThrottlingOff`
- Source: <https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-power>

### Active power plan

`pow.plan`: Selects one of the power plans installed on this PC.

- Expected effect: High performance keeps clocks up and cores awake. On modern CPUs, Balanced is usually within 1-2% in games and cooler at idle.
- Options: My Custom Plan 1, Balanced, High performance, Power saver, My Custom Plan 2
- Windows default: Balanced; recommended: Balanced (Use Gaming Mode to switch to a performance plan only while a game runs.)
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `scheme`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configure-processor-power-management-options>

### Minimum processor state

`pow.min`: Lowest clock the CPU may drop to when idle. Applies to the active power plan while plugged in.

- Expected effect: 100% removes clock ramp-up delay but adds idle heat. Little effect on CPUs that manage their own clocks (Speed Shift, CPPC).
- Options: 5%, 50%, 100%
- Windows default: 5%; recommended: 5%
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configure-processor-power-management-options>

### Maximum processor state

`pow.max`: Highest clock the CPU may use. 99% disables turbo boost, which lowers heat and noise. Applies to the active power plan while plugged in.

- Expected effect: Anything below 100% costs performance. Useful for a silent profile only.
- Options: 100%, 99% (no boost), 80%
- Windows default: 100%; recommended: 100%
- Risk: Low; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configure-processor-power-management-options>

### Processor boost mode

`pow.boost`: How eagerly Windows requests turbo clocks above base frequency. Applies to the active power plan while plugged in.

- Expected effect: Aggressive reaches top clocks sooner. Disabled runs much cooler and slower.
- Options: Disabled, Enabled, Aggressive, Efficient enabled, Efficient aggressive
- Windows default: Aggressive; recommended: Aggressive
- Risk: Medium; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-perfboostmode>

### Energy performance preference

`pow.epp`: Hint to the CPU's own clock control: 0 favours speed, 100 favours efficiency. Applies to the active power plan while plugged in.

- Expected effect: Lower values raise clocks faster under light, bursty load.
- Options: 0 (performance), 25, 33 (Balanced default), 50, 80 (efficiency)
- Windows default: 33 (Balanced default); recommended: 25 (Compare 0 and 25 for latency-sensitive games.)
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-perfenergypreference>

### Energy performance preference (P-cores)

`pow.epp1`: The same hint for the higher-performance core class. Applies to the active power plan while plugged in.

- Expected effect: Lower values raise P-core clocks faster.
- Options: 0 (performance), 25, 33 (Balanced default), 50, 80 (efficiency)
- Windows default: 33 (Balanced default); recommended: 25
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Hybrid CPU
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-perfenergypreference>

### Core parking: minimum unparked cores

`pow.parking`: Percentage of cores Windows keeps awake. 100% disables parking. Applies to the active power plan while plugged in.

- Expected effect: Can smooth frame times in games that spread work across threads. Raises idle power.
- Options: 0%, 10%, 50%, 100% (parking off)
- Windows default: 10%; recommended: 100% (parking off)
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-core-parking-cpmincores>

### Core parking: P-cores

`pow.parking1`: The same setting for the higher-performance core class. Applies to the active power plan while plugged in.

- Expected effect: Keeps P-cores ready for the game's main thread.
- Options: 0%, 10%, 50%, 100% (parking off)
- Windows default: 10%; recommended: 100% (parking off)
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Hybrid CPU
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-core-parking-cpmincores>

### Hybrid thread scheduling policy

`pow.hetero`: Which core class Windows prefers for normal threads. Applies to the active power plan while plugged in.

- Expected effect: 'Automatic' lets Windows and the CPU's own hints decide (Thread Director on Intel). Forcing P-cores can help a few older games and hurt others.
- Options: Automatic, Prefer performance cores, Performance cores only, Prefer efficiency cores
- Windows default: Automatic; recommended: Automatic
- Risk: Medium; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Hybrid CPU
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configuration-for-hetero-power-scheduling-schedulingpolicy>

### PCI Express link power management

`pow.aspm`: Lets idle PCIe links enter low-power states (ASPM). Applies to the active power plan while plugged in.

- Expected effect: Off removes link wake-up time (microseconds). Saves power when on.
- Options: Off, Moderate savings, Maximum savings
- Windows default: Moderate savings; recommended: Off
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/pci-express-settings-link-state-power-management>

### USB selective suspend

`pow.usb`: Lets Windows suspend idle USB devices. Applies to the active power plan while plugged in.

- Expected effect: Off can fix dropouts from USB audio, Wi-Fi adapters or controllers. No effect on frame rate.
- Options: On, Off
- Windows default: On; recommended: Off (This PC is online through a USB Wi-Fi adapter, which suspend can interrupt.)
- Risk: Low; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/usb-selective-suspend>

### Turn off hard disk after

`pow.disk`: Idle time before Windows spins down hard disks. Applies to the active power plan while plugged in.

- Expected effect: Never avoids multi-second stalls when a parked hard disk wakes up.
- Options: Never, 20 minutes, 60 minutes
- Windows default: 20 minutes; recommended: Never
- Risk: Low; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Hard disk
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/disk-settings-disk-idle-timeout>

### Cores woken by input

`pow.inputwake`: Share of cores Windows wakes when it detects input such as a mouse click or key press. Applies to the active power plan while plugged in.

- Expected effect: 100% has every core ready when you act, without keeping cores awake all the time. No effect if core parking is already off.
- Options: 50% (default), 100%
- Windows default: 50% (default); recommended: 50% (default) (Try 100% if you leave core parking on.)
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-core-parking-cplatencyhintunpark>

### Cores woken by input (P-cores)

`pow.inputwake1`: The same setting for the higher-performance core class. Applies to the active power plan while plugged in.

- Expected effect: 100% has every P-core ready when you act.
- Options: 50% (default), 100%
- Windows default: 50% (default); recommended: 50% (default) (Try 100% if you leave core parking on.)
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Hybrid CPU
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-core-parking-cplatencyhintunpark>

### Processor idle states

`pow.idle`: Idle cores enter sleep states and need a moment to wake. Turning this off keeps every core running at all times. Microsoft documents it for real-time devices, not for everyday PCs. Applies to the active power plan while plugged in.

- Expected effect: Off removes the microseconds a core needs to wake. The CPU runs much hotter and uses far more power, Task Manager shows 100%, and boost clocks can drop, which may lower frame rates.
- Options: On, Off (always awake)
- Windows default: On; recommended: On (Leave on. Turn off only for a short test with good cooling, and never on a laptop.)
- Risk: Medium; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Desktop PC
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows/iot/iot-enterprise/soft-real-time/soft-real-time-device>

### NVMe idle latency tolerance

`pow.nvme`: How slow a wake-up Windows accepts when it lets an idle NVMe SSD enter a sleep state. 0 is the documented value for performance plans. Applies to the active power plan while plugged in.

- Expected effect: 0 keeps the drive ready, which can remove tiny pauses after idle moments. No effect on sustained speed. The SSD idles warmer.
- Options: 0 ms (stay ready), 15 ms (Balanced default), 100 ms (save power)
- Windows default: 15 ms (Balanced default); recommended: 15 ms (Balanced default) (Try 0 if the PC hesitates after short pauses, then compare.)
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: NVMe SSD
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/design/component-guidelines/power-management-for-storage-hardware-devices-nvme>

### SATA link power management

`pow.sata`: Lets the link to an idle SATA drive sleep. The host (HIPM) or the drive (DIPM) can start it. Applies to the active power plan while plugged in.

- Expected effect: Active keeps the link awake, which can cure short freezes with some SATA SSDs. Uses slightly more power.
- Options: Active (no sleep), HIPM (Balanced default), HIPM + DIPM
- Windows default: HIPM (Balanced default); recommended: HIPM (Balanced default) (Choose Active if a SATA drive freezes for a moment.)
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: SATA drive
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/design/component-guidelines/power-management-for-storage-hardware-devices-sata>

### USB 3 link power management

`pow.usb3`: Lets idle USB 3 links enter low-power states (U1 and U2). Applies to the active power plan while plugged in.

- Expected effect: Off can fix dropouts from USB 3 capture cards, drives and headsets. No effect on mice and keyboards, which use USB 2.
- Options: Off, Minimum savings, Moderate savings, Maximum savings
- Windows default: Moderate savings; recommended: Moderate savings (Turn off only if a USB 3 device drops out.)
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/usb-3-0-lpm-mechanism->

### Wi-Fi adapter power saving

`pow.wifi`: How much the Wi-Fi adapter may sleep between packets. Applies to the active power plan while plugged in.

- Expected effect: Maximum performance avoids delays while the adapter wakes up. Any other value can add ping spikes.
- Options: Maximum performance, Low savings, Medium savings, Maximum savings
- Windows default: Maximum performance; recommended: Maximum performance
- Risk: Low; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Wi-Fi adapter
- Changes: `scheme`, `ac`
- Source: <https://www.intel.com/content/www/us/en/support/articles/000005879/network-and-i-o/wireless.html>

### System cooling policy

`pow.cooling`: What Windows does first when the PC gets warm. Active speeds up the fans; Passive slows the CPU. Applies to the active power plan while plugged in.

- Expected effect: Active keeps clocks up at the cost of fan noise. Matters mostly on laptops; many desktops control fans in firmware.
- Options: Active (fans first), Passive (slow down first)
- Windows default: Active (fans first); recommended: Active (fans first)
- Risk: Low; evidence: Documented; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `scheme`, `ac`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/passive-and-active-cooling-modes>

## Privacy

### Automatic promotional app installs

`priv.suggestedapps`: Windows can silently install suggested Store apps for your account.

- Expected effect: Stops unwanted apps returning. No direct speed effect.
- Options: Allowed, Blocked
- Windows default: Allowed; recommended: Blocked
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SilentInstalledAppsEnabled`
- Source: <https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services>

### Suggestions in Start

`priv.startsuggestions`: Occasional app suggestions in the Start menu.

- Expected effect: Cosmetic.
- Options: Shown, Hidden
- Windows default: Shown; recommended: Hidden
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SystemPaneSuggestionsEnabled`
- Source: <https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services>

### Advertising ID

`priv.adid`: Lets apps use a per-user identifier for personalised ads.

- Expected effect: Privacy only.
- Options: On, Off
- Windows default: On; recommended: Off
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo\Enabled`
- Source: <https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services>

### Diagnostic data level

`priv.diagnostics`: Policy limiting Windows diagnostic data to the 'Required' level. Security updates are unaffected.

- Expected effect: Slightly less background upload. Mostly a privacy choice.
- Options: User decides, Required only
- Windows default: User decides; recommended: Required only
- Risk: Low; evidence: Documented; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection\AllowTelemetry`
- Source: <https://learn.microsoft.com/en-us/windows/privacy/configure-windows-diagnostic-data-in-your-organization>

### Search highlights

`priv.searchhighlights`: Policy for the daily pictures and trending content that Windows downloads into the search box and search window.

- Expected effect: A calmer search window with less online content. Local search is unaffected.
- Options: Shown, Hidden
- Windows default: Shown; recommended: Hidden
- Risk: Low; evidence: Documented; restart: SignOut; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Search\EnableDynamicContentInWSB`
- Source: <https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-search>

### Web results in Windows Search

`priv.websearch`: Policy that keeps searches from the Start menu on this PC instead of also sending them to Bing.

- Expected effect: Only apps, files and settings appear. Some Windows versions and editions may ignore this policy.
- Options: Shown, Hidden
- Windows default: Shown; recommended: Shown (Turn off if you never search the web from Start.)
- Risk: Low; evidence: Documented; restart: SignOut; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Search\ConnectedSearchUseWeb`, `HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Search\DisableWebSearch`
- Source: <https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services>

### Location services

`priv.location`: Policy that turns location off for every app and user on this PC.

- Expected effect: Privacy only. Weather, maps, automatic time zone and Find my device stop knowing where this PC is.
- Options: User decides, Off
- Windows default: User decides; recommended: User decides (Turn off on a desktop that never needs its location. While off, the switch in Settings is locked.)
- Risk: Medium; evidence: Documented; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors\DisableLocation`
- Source: <https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services>

### Activity history

`priv.activity`: Policy for the record Windows keeps of the apps and files you open.

- Expected effect: Privacy only. No measurable effect on speed.
- Options: User decides, Off
- Windows default: User decides; recommended: User decides (Turn off if you do not want this record.)
- Risk: Low; evidence: Documented; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\System\EnableActivityFeed`, `HKLM\SOFTWARE\Policies\Microsoft\Windows\System\PublishUserActivities`, `HKLM\SOFTWARE\Policies\Microsoft\Windows\System\UploadUserActivities`
- Source: <https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services>

### Windows feedback requests

`priv.feedback`: How often Windows asks for your opinion. Off is the same as 'Never' in Settings.

- Expected effect: Fewer pop-ups. No effect on speed.
- Options: Automatic, Never
- Windows default: Automatic; recommended: Never
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\Siuf\Rules\NumberOfSIUFInPeriod`, `HKCU\Software\Microsoft\Siuf\Rules\PeriodInNanoSeconds`
- Source: <https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services>

### App launch tracking

`priv.tracklaunch`: Windows counts which apps you open to sort Start and search results.

- Expected effect: Privacy only. Start no longer lists your most used apps.
- Options: On, Off
- Windows default: On; recommended: On (Turn off if you do not want this list.)
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\Start_TrackProgs`
- Source: <https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services>

### Recently opened files

`priv.recentdocs`: Shows files you opened in Start, jump lists and File Explorer.

- Expected effect: Privacy only. Turning it off also clears the current lists.
- Options: On, Off
- Windows default: On; recommended: On (Turn off on a shared PC.)
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\Start_TrackDocs`
- Source: <https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services>

### Language list for websites

`priv.language`: Lets websites read your list of languages to choose what to show.

- Expected effect: Privacy only. Some sites may open in another language.
- Options: Allowed, Blocked
- Windows default: Allowed; recommended: Allowed (Personal preference.)
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Control Panel\International\User Profile\HttpAcceptLanguageOptOut`
- Source: <https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services>

### Online speech recognition

`priv.speech`: Sends your voice to Microsoft for dictation and apps that use Windows speech services.

- Expected effect: Privacy only. Off stops voice typing with Windows+H.
- Options: On, Off
- Windows default: Off; recommended: Off (Turn on only if you dictate.)
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy\HasAccepted`
- Source: <https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services>

### Learning from typing and handwriting

`priv.typing`: Windows collects words you type and write to build a personal dictionary.

- Expected effect: Privacy only. Typing suggestions get less personal.
- Options: On, Off
- Windows default: On; recommended: On (Turn off if you do not use typing suggestions.)
- Risk: Low; evidence: Documented; restart: None; administrator: no
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKCU\Software\Microsoft\InputPersonalization\RestrictImplicitTextCollection`, `HKCU\Software\Microsoft\InputPersonalization\RestrictImplicitInkCollection`
- Source: <https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services>

## Copilot & AI

### Recall

`ai.recall`: Recall regularly saves pictures of your screen so you can search them. It exists only on Copilot+ PCs. Blocking it uses two policies and makes Windows delete snapshots it already saved; undoing the change does not bring those back.

- Expected effect: On a Copilot+ PC: no more background snapshots and the disk space they use. On other PCs: nothing changes.
- Options: You decide, Blocked
- Windows default: You decide; recommended: You decide (Block if you never use Recall.)
- Risk: Medium; evidence: Documented; restart: Reboot; administrator: yes
- Requires: Windows build 26100 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI\AllowRecallEnablement`, `HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI\DisableAIDataAnalysis`
- Source: <https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-windowsai>

### Click to Do

`ai.clicktodo`: Analyses what is on the screen and offers AI actions when you hold the Windows key and click.

- Expected effect: Removes the overlay. No effect on frame rate.
- Options: You decide, Blocked
- Windows default: You decide; recommended: You decide (Block if it opens by accident.)
- Risk: Low; evidence: Documented; restart: SignOut; administrator: yes
- Requires: Windows build 26100 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI\DisableClickToDo`
- Source: <https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-windowsai>

### AI tools in Paint

`ai.paint`: Cocreator, Image Creator and generative fill in the Paint app. Normal drawing tools stay.

- Expected effect: A simpler Paint. No effect on speed.
- Options: Available, Blocked
- Windows default: Available; recommended: Available (Personal preference.)
- Risk: Low; evidence: Documented; restart: AppRestart; administrator: yes
- Requires: Windows build 22621 or later; hardware: Any
- Changes: `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint\DisableCocreator`, `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint\DisableImageCreator`, `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint\DisableGenerativeFill`
- Source: <https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-windowsai>

### Copilot and sidebar in Edge

`ai.edge`: Hides the Edge sidebar and the Copilot button in its toolbar. Edge will say it is managed by your organization.

- Expected effect: A cleaner window and a little less memory while Edge is open.
- Options: Set in Edge, Hidden
- Windows default: Set in Edge; recommended: Set in Edge (Block if you do not use them.)
- Risk: Low; evidence: Documented; restart: AppRestart; administrator: yes
- Requires: Windows build 19041 or later; hardware: Microsoft Edge installed
- Changes: `HKLM\SOFTWARE\Policies\Microsoft\Edge\HubsSidebarEnabled`, `HKLM\SOFTWARE\Policies\Microsoft\Edge\Microsoft365CopilotChatIconEnabled`
- Source: <https://learn.microsoft.com/en-us/deployedge/microsoft-edge-browser-policies/hubssidebarenabled>

## Memory

### Page file

`mem.pagefile`: Backing store for committed memory. APEX never offers 'no page file': many games reserve far more memory than they use and crash without one.

- Expected effect: A fixed size avoids growth pauses under heavy commit. Otherwise no speed difference.
- Options: System managed, Fixed 16 GB on C:
- Windows default: System managed; recommended: System managed
- Risk: Medium; evidence: Documented; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PagingFiles`
- Source: <https://learn.microsoft.com/en-us/troubleshoot/windows-client/performance/introduction-to-the-page-file>

### Memory compression

`mem.compression`: Compresses rarely used pages in RAM instead of writing them to disk.

- Expected effect: Keep on with 16 GB or less. With plenty of free RAM it hardly runs, so turning it off changes little.
- Options: On, Off
- Windows default: On; recommended: On
- Risk: Medium; evidence: Situational; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `compression`
- Source: <https://learn.microsoft.com/en-us/powershell/module/mmagent/disable-mmagent>

## Services

### SysMain (Superfetch)

`svc.sysmain`: Preloads apps you use often and manages memory compression.

- Expected effect: Helps hard disks most. On an SSD, disabling it rarely changes anything measurable.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Automatic; recommended: Automatic (This PC has a hard disk, so keep it on.)
- Risk: Medium; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `SysMain`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Windows Search indexing

`svc.wsearch`: Indexes files for fast Start and Explorer searches.

- Expected effect: Disabling saves background disk and CPU time; searches become slow.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Automatic (delayed); recommended: Automatic (delayed)
- Risk: Medium; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `WSearch`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Connected User Experiences and Telemetry

`svc.diagtrack`: Uploads Windows diagnostic data.

- Expected effect: Slightly less background activity.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Automatic; recommended: Automatic (Disable if you prefer; some feedback features stop working.)
- Risk: Medium; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `DiagTrack`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Downloaded Maps Manager

`svc.mapsbroker`: Keeps downloaded offline maps up to date.

- Expected effect: Negligible.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Automatic (delayed); recommended: Manual
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `MapsBroker`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Fax

`svc.fax`: Sends and receives faxes.

- Expected effect: Negligible.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Manual; recommended: Disabled
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `Fax`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Retail Demo

`svc.retaildemo`: Runs store demo mode.

- Expected effect: Negligible.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Manual; recommended: Disabled
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `RetailDemo`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Windows Media Player network sharing

`svc.wmpnetworksvc`: Shares media libraries on the network.

- Expected effect: Negligible.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Manual; recommended: Manual
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `WMPNetworkSvc`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Phone Service

`svc.phonesvc`: Manages telephony state for apps such as Phone Link.

- Expected effect: Negligible.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Manual; recommended: Manual
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `PhoneSvc`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Windows Error Reporting

`svc.wersvc`: Collects crash reports.

- Expected effect: Runs only after a crash. Keep it for troubleshooting.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Manual; recommended: Manual
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `WerSvc`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Remote Registry

`svc.remoteregistry`: Lets other computers edit this registry.

- Expected effect: Security hardening rather than speed.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Disabled; recommended: Disabled
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `RemoteRegistry`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Print Spooler

`svc.spooler`: Handles every print job, including saving to PDF from many apps.

- Expected effect: Frees a few megabytes. With it disabled you cannot print or see your printers.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Automatic; recommended: Automatic (Disable only if you never print.)
- Risk: Medium; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `Spooler`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Bluetooth Support

`svc.bthserv`: Finds and connects Bluetooth devices.

- Expected effect: Negligible. With it disabled, Bluetooth headsets, controllers, mice and keyboards can stop working.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Manual; recommended: Manual (Disable only if you use nothing with Bluetooth.)
- Risk: Medium; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `bthserv`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Program Compatibility Assistant

`svc.pcasvc`: Watches older programs and offers a fix when one fails to run.

- Expected effect: Negligible. With it disabled, those offers stop.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Automatic (delayed); recommended: Automatic (delayed) (Keep it if you play older games.)
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `PcaSvc`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Windows Insider

`svc.wisvc`: Supports Windows preview builds.

- Expected effect: Negligible. It does not run on normal Windows versions.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Manual; recommended: Manual (Never disable it on a preview build: new builds may stop arriving.)
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `wisvc`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Distributed Link Tracking

`svc.trkwks`: Keeps shortcuts working when files move between NTFS drives or PCs on a network.

- Expected effect: Negligible. With it disabled, some shortcuts break when you move their file.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Automatic; recommended: Automatic (Disable if you do not move files between drives or PCs.)
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `TrkWks`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

### Device management push messages

`svc.dmwappushservice`: Receives messages for PCs managed by a company or school.

- Expected effect: Negligible. It is normally stopped.
- Options: Automatic, Automatic (delayed), Manual, Disabled
- Windows default: Manual; recommended: Manual (Keep it on a work or school PC.)
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `dmwappushservice`
- Source: <https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server>

## Scheduled tasks

### Compatibility Appraiser

`task.appraiser`: Scans installed programs for upgrade compatibility. Can use a full core for minutes. Windows uses it to decide feature-update eligibility.

- Expected effect: Avoids occasional background CPU and disk bursts.
- Options: Enabled, Disabled
- Windows default: Enabled; recommended: Enabled
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser`
- Source: <https://learn.microsoft.com/en-us/windows/win32/taskschd/task-scheduler-start-page>

### Customer Experience consolidator

`task.ceip`: Collects and sends usage data if you opted in.

- Expected effect: Avoids occasional background CPU and disk bursts.
- Options: Enabled, Disabled
- Windows default: Enabled; recommended: Disabled
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `\Microsoft\Windows\Customer Experience Improvement Program\Consolidator`
- Source: <https://learn.microsoft.com/en-us/windows/win32/taskschd/task-scheduler-start-page>

### USB usage statistics

`task.usbceip`: Collects USB statistics if you opted in.

- Expected effect: Avoids occasional background CPU and disk bursts.
- Options: Enabled, Disabled
- Windows default: Enabled; recommended: Disabled
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip`
- Source: <https://learn.microsoft.com/en-us/windows/win32/taskschd/task-scheduler-start-page>

### Offline maps updates

`task.maps`: Downloads updates for offline maps.

- Expected effect: Avoids occasional background CPU and disk bursts.
- Options: Enabled, Disabled
- Windows default: Enabled; recommended: Disabled
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `\Microsoft\Windows\Maps\MapsUpdateTask`
- Source: <https://learn.microsoft.com/en-us/windows/win32/taskschd/task-scheduler-start-page>

### Feedback prompts

`task.feedback`: Schedules Windows feedback questions.

- Expected effect: Avoids occasional background CPU and disk bursts.
- Options: Enabled, Disabled
- Windows default: Enabled; recommended: Disabled
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `\Microsoft\Windows\Feedback\Siuf\DmClient`
- Source: <https://learn.microsoft.com/en-us/windows/win32/taskschd/task-scheduler-start-page>

### Disk check statistics

`task.autochk`: Uploads disk check statistics if you opted in to the improvement program. Disk checks still work without it.

- Expected effect: Avoids occasional background CPU and disk bursts.
- Options: Enabled, Disabled
- Windows default: Enabled; recommended: Disabled
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `\Microsoft\Windows\Autochk\Proxy`
- Source: <https://learn.microsoft.com/en-us/windows/win32/taskschd/task-scheduler-start-page>

### Disk information reports

`task.diskdiag`: Sends general disk and system information if you opted in to the improvement program. Warnings about a failing drive come from a different task.

- Expected effect: Avoids occasional background CPU and disk bursts.
- Options: Enabled, Disabled
- Windows default: Enabled; recommended: Disabled
- Risk: Low; evidence: Situational; restart: None; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector`
- Source: <https://learn.microsoft.com/en-us/windows/win32/taskschd/task-scheduler-start-page>

## Windows features

### Work Folders client

`feat.workfolders`: Syncs files with a company Work Folders server.

- Expected effect: Frees a little disk space.
- Options: Installed, Removed
- Windows default: Installed; recommended: Removed
- Risk: Low; evidence: Documented; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `WorkFolders-Client`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/enable-or-disable-windows-features-using-dism>

### Internet Printing client

`feat.internetprinting`: Prints to web (IPP) printers. Some modern network printers use IPP.

- Expected effect: Frees a little disk space.
- Options: Installed, Removed
- Windows default: Installed; recommended: Installed
- Risk: Medium; evidence: Documented; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `Printing-Foundation-InternetPrinting-Client`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/enable-or-disable-windows-features-using-dism>

### SMB 1.0 file sharing

`feat.smb1`: Obsolete, insecure file sharing protocol. Needed only by very old NAS devices.

- Expected effect: Security improvement when removed.
- Options: Installed, Removed
- Windows default: Removed; recommended: Removed
- Risk: Medium; evidence: Documented; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `SMB1Protocol`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/enable-or-disable-windows-features-using-dism>

### Windows Media Player Legacy

`feat.wmp`: The classic media player. Some older games use its components to play videos.

- Expected effect: Frees a little disk space.
- Options: Installed, Removed
- Windows default: Installed; recommended: Installed
- Risk: Medium; evidence: Documented; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `WindowsMediaPlayer`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/enable-or-disable-windows-features-using-dism>

### Virtual Machine Platform

`feat.vmp`: Lets Windows run virtual machines for WSL 2, Docker, Android emulators and similar apps.

- Expected effect: Microsoft lists it as a feature that can lower game performance. The gain varies by PC and is often small.
- Options: Installed, Removed
- Windows default: Removed; recommended: Removed (Remove it only if you use none of those apps. It is separate from Memory Integrity, which APEX never turns off.)
- Risk: Medium; evidence: Documented; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `VirtualMachinePlatform`
- Source: <https://support.microsoft.com/en-us/topic/a255f612-2949-4373-a566-ff6f3f474613>

### Fax and Scan

`feat.fax`: The built-in fax and document scanner app.

- Expected effect: Frees a little disk space.
- Options: Installed, Removed
- Windows default: Removed; recommended: Removed
- Risk: Low; evidence: Documented; restart: Reboot; administrator: yes
- Requires: Windows build 19041 or later; hardware: Any
- Changes: `FaxServicesClientPackage`
- Source: <https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/enable-or-disable-windows-features-using-dism>
