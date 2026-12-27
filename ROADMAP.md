# Roadmap

## Done in 1.0

- Transactional tweak engine, journal, rollback, crash recovery, elevated helper
- Hardware detection, live telemetry, rule-based scanner
- Vendor-neutral GPU support, AMD chiplet and hybrid CPU handling, tests on nine simulated PCs
- NVIDIA tuning, fan control, watchdog, stability test, offset wizard, driver profiles
- Network diagnostics, game sessions, process rules, memory and storage tools
- Benchmarks with statistical verdicts, frame capture, history
- All 15 pages, six themes, portable build, installer

## Before calling it release-ready

Checked with administrator rights on the RTX 3060 PC (`Apex.exe --admin-test`): helper start and pipe, a machine-wide registry setting with undo, a +15 MHz core offset with automatic revert, drive health, and per-app traffic.

These paths are written, but have not been run with administrator rights:

1. Service, task, TCP and adapter changes with rollback
2. GPU confirm, power, temperature, memory and clock-cap changes, fan control and the offset wizard
3. PresentMon capture in a real game
4. TRIM, QoS limits, standby clearing, restore points, optional features
5. Install, upgrade and uninstall with the setup program
6. Windows 10, laptops, real AMD and Intel graphics cards, AMD CPUs, and PCs with several GPUs or monitors with different scaling

Also needed: code signing.

## Later

- AMD tuning through ADLX, if a test machine is available
- Automated interface tests that press the controls, not only open the pages
- Per-game driver profiles applied from a game's own settings
- Translations

## Not planned

Voltage control through undocumented calls, vulnerable or bundled kernel drivers, firmware flashing, disabling security features, and anything that touches game memory or anti-cheat.
