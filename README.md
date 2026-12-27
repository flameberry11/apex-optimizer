<img src="assets/logo.png" width="180" alt="APEX logo">

# APEX Optimizer

A Windows 10/11 (x64, build 19041 or later) tuning and measurement app. It reads what the PC reports, changes only what you choose, saves the original value first, and can measure whether a change helped.

No ads, account, telemetry or background service. Nothing runs after you close APEX unless you turn on background running, and settings you applied stay applied.

## Run it

Download either file from [Releases](../../releases).

- **Portable:** unzip `APEX-Optimizer-portable.zip` and start `Apex.exe`. The .NET runtime is included.
- **Installer:** `APEX-Optimizer-Setup-1.0.0.exe`. It installs to Program Files, which is the safer choice: other programs cannot replace the elevated helper there.

Both are made by `build.ps1`, which puts them in `dist`. Neither file is code-signed, so Windows SmartScreen may warn about them.

APEX runs without administrator rights. The first change that needs them starts `Apex.Broker.exe` and shows one UAC prompt per session.

| Option | Effect |
| --- | --- |
| `Apex.exe --safe`, or hold Shift while starting | No automation, rules or game sessions |
| `Apex.exe --background` | Starts with only the icon beside the clock. Used by "Start with Windows" |
| `Apex.exe --emergency-reset` | Asks, then restores the GPU and every recorded setting |
| Ctrl+Alt+Shift+F12 | The same reset without a question, while APEX is open |
| `Apex.exe --export-docs <file>` | Writes the tweak database as Markdown |
| `Apex.exe --admin-test <folder>` | Changes and undoes one update policy and a +15 MHz GPU offset, then writes a report |
| `Apex.exe --ui-smoke <folder> [pc]` | Opens every page with separate test data and saves pictures. `pc` names a simulated PC from `SimulatedPc.cs`, or a theme as `theme:reactor` |

## What each page does

| Page | Contents |
| --- | --- |
| Dashboard | Live load, clocks, memory, temperature, power, disk, ping and current limits |
| Quick Optimization | Scan with evidence for each finding; you tick what to change |
| CPU Tuning | Per-core load, power plans, boost, parking, energy preference |
| GPU Tuning | Offsets, power and temperature limits, clock cap, fans, stability test, offset wizard, driver profiles |
| Memory, Storage | Pressure, standby rule, leak hints, drive health, TRIM, cleanup, large files |
| Network & Ping | Path analysis, bufferbloat, route, regions, DNS, MTU, Wi-Fi, per-app TCP traffic, upload limits |
| Gaming | Scans for installed games and sets them up; per-game settings are applied at launch and undone at exit |
| Process Manager | Priority, CPU Sets, efficiency mode, saved rules, automatic balancing |
| Benchmarks | Repeated trials with a statistical verdict, frame capture, history |
| Windows Tweaks, Debloater | Reversible settings, services, tasks, features and startup entries; removal of Copilot and other unneeded apps |
| Profiles, Backup, Settings | Presets, import and export, undo, backups, restore points, themes, menu position, background running |

Every setting is documented in [docs/TWEAKS.md](docs/TWEAKS.md).

## Languages

English and Arabic, with a right-to-left layout in Arabic. APEX follows the language of Windows; choose another one in Advanced Settings. The log, `docs/` and saved profiles stay in English.

Texts are translated where they are shown. `src/Apex.Core/Language/ar.txt` holds one line per text: English, a tab, Arabic. When you change an English text in the code, change its line too. The tests report settings, profiles and themes without a translation, and `Apex.exe --ui-smoke <folder> theme:apex+ar` writes every untranslated text it meets to `untranslated.txt`.

## Themes

![Four of the ten themes](docs/new-look.png)

Choose one in Advanced Settings. A theme changes the menu, instruments, graphs, card shapes, background and font. "Menu position" combines any menu with any theme.

| Theme | Menu | Dashboard |
|---|---|---|
| Apex | Left | History lines, two large tiles |
| Cockpit | Left | Race car dials with needles |
| Reactor | Slim, icons with names | Glowing rings |
| Terminal | Tabs on top | Block bars, fixed-width text |
| Studio Rack | Right | LED meters on brushed metal |
| Daylight | Left | Donut charts, bright |
| Titanium | Tabs on top | Thick level bars, range charts |
| Aurora | Floating dock at the bottom | Liquid gauges |
| Console | Large tiles on top | Half-circle gauges |
| Blueprint | Slim, icons with names | Rulers and step graphs |

To add one, add a `Look` in `src/Apex.Core/Appearance/Look.cs`. The tests check that its text is readable.

## Limits

These are not available, and the app says so where it matters:

- **NVIDIA voltage/frequency curve and direct voltage.** NVIDIA publishes no API for them. APEX offers a clock cap plus a positive offset, which has a similar effect.
- **AMD and Intel GPU tuning.** APEX reads load, memory and driver sensors, runs the stability test and names the options worth trying in the maker's own software. It does not change clocks, power or fans on these cards.
- **CPU undervolting.** There is no documented public interface.
- **CPU temperature.** Needs the separate PawnIO driver, which APEX never installs.
- **Memory temperature, timings and XMP state.** Shown only when the hardware or Windows reports them.
- **Per-app traffic** covers TCP only. Most games use UDP.
- **Per-app limits** shape uploads only.
- **Removed apps** are reinstalled from the Store; their local data is gone. This is the one action APEX cannot undo.
- **The stability test** checks compute results. A pass does not prove that every game is stable.
- Tweaks cannot shorten the distance to a server or fix an ISP's routing, and DNS does not change in-game ping.

## Supported hardware

| Part | What APEX does |
| --- | --- |
| Intel and AMD CPUs | All CPU and power settings. Core choices match the chip: P-cores and E-cores, or the large-cache chiplet |
| Two-chiplet Ryzen gaming CPUs | Core parking and the Balanced plan stay on, because AMD's driver needs them |
| NVIDIA | Monitoring, tuning, fans and driver profiles |
| AMD, Intel Arc, integrated | Monitoring, stability test, Resizable BAR check |
| Two graphics chips | Picks the discrete card, and can assign a game to it |

APEX has run on one real PC (Intel i5-14400F, RTX 3060). Other combinations are tested with simulated hardware only.

## Safety design

1. **Transactions.** Capture, write to the journal, apply, read back, then commit or restore. An interrupted change is offered for restore at the next start.
2. **Fixed choices.** A tweak has a list of options, never a free value. Imported profiles and saved states are checked against the catalog.
3. **Separated privileges.** The helper accepts a fixed list of operations over a private pipe. Both sides check the other's process. It exits with the app.
4. **GPU watchdog.** New clocks revert unless confirmed. The helper holds the timer, so this works even if the UI freezes. It also forces a reset at 92 °C, and returns fans to automatic when APEX closes.
5. **Never touched:** Defender, Firewall, UAC, Secure Boot, mitigations, Windows Update, firmware, game memory, anti-cheat. Real-time priority is refused.
6. **Measured values stay yours.** DNS and MTU are never suggested without a test.

In the portable version, any program running as you can replace files in the APEX folder. Use the installer if that matters to you.

## Code layout

```
src/Apex.Core      hardware, tweak engine and catalog, networking, benchmarks, privileged operations
src/Apex.App       WPF interface
src/Apex.Broker    elevated helper
tests/Apex.Tests   unit, live and internet tests
installer          Inno Setup script
assets             logo and icons, generated by tools/make-logo.ps1 from logo-source.webp
```

Data is in `%LOCALAPPDATA%\APEX Optimizer`: `apex.log`, the SQLite database and backups.

To add a tweak, add a `TweakDefinition` in `src/Apex.Core/Tweaks/Catalog.cs` with a vendor documentation link. The tests check that it is complete, readable and does not target a security component.

## Build and test

Needs the .NET 10 SDK, and Inno Setup 6 for the installer.

```powershell
.\tests\run-tests.ps1
.\build.ps1
```

The tests run in groups at the same time. The live tests read real hardware and write only to a registry key, a power plan and temporary files that they create and delete. The internet tests need a connection, and the bufferbloat test saturates it for a few seconds.

Third-party licences are in [THIRD-PARTY.md](THIRD-PARTY.md), and planned work is in [ROADMAP.md](ROADMAP.md).
