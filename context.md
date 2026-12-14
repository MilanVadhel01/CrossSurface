# CrossSurface — Session Context

> Living handoff summary for future engineering sessions. Keep strictly accurate.

## Project Goal
Build **CrossSurface**, a seamless mouse and keyboard sharing system between a **Windows laptop** (`.NET 8` WPF + Win32) and an **Android smartphone** (Kotlin + Jetpack Compose + Shizuku `/dev/uhid` / `IInputManager`).
Two modes only: **Physical Overlay Mode** and **Side-by-Side Mode**. **No** screen mirroring or virtual display extension.

## Current State (2026-12-14)
- **Milestone 0:** Completed (`README.md`, `docs/*`, `context.md`).
- **Milestone 1:** Completed and verified on real USB hardware (`TECNO_LI9`) via [scripts/m1-usb-control.ps1](scripts/m1-usb-control.ps1) (`scrcpy` v5.0.1 UHID control-only mode, no mirroring).
- **Milestone 2:** In Progress — scaffolding `.NET 8` Windows solution (`CrossSurface.Core`, `CrossSurface.Win32`, `CrossSurface.Transport`, `CrossSurface.App`, `CrossSurface.Core.Tests`).
- **Local Toolchain State:**
  - `.NET SDK`: `8.0.428` (`C:\Program Files\dotnet\sdk`)
  - `adb` v36.0.2 at `C:\Users\milan\AppData\Local\Android\Sdk\platform-tools\adb.exe`
  - `scrcpy` v5.0.1 installed via `winget`
  - Android SDK at `C:\Users\milan\AppData\Local\Android\Sdk` (`android-36.1`, `build-tools 36.1.0`; `ANDROID_HOME` unset)
  - Java: OpenJDK `21.0.13.1` LTS
  - Target test device: `TECNO_LI9` (`LI9-IN`) attached via USB ADB.

## Key Architectural Decisions
1. **Milestone 1:** Validate real-device USB mouse/keyboard control without mirroring using `scrcpy --no-video --no-audio --mouse=uhid --keyboard=uhid` (or `--otg`).
2. **Milestones 2–7 Backend:** Custom Kotlin + **Shizuku (`uid 2000`)** `UserService` using `/dev/uhid` (native Android OS cursor + full keyboard) with `IInputManager.injectInputEvent` fallback, sharing one binary protocol over both USB (`adb forward`) and Wi-Fi (TLS + mDNS).
3. **Windows Input Engine:** `WH_MOUSE_LL` + `WH_KEYBOARD_LL` + `WM_INPUT` (`RIDEV_INPUTSINK`) + `PerMonitorV2` physical coordinates + `1x1` blank-cursor parking window (no `SetSystemCursor`, no unguarded `ClipCursor`) + non-blocking `Channel<T>` pipeline.
4. **Licensing:** Permissive only (Apache-2.0 / MIT). Do not import GPL-2.0 code from Input Leap.

## Key Files
- [README.md](README.md)
- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
- [docs/TECHNICAL_DECISIONS.md](docs/TECHNICAL_DECISIONS.md)
- [docs/ROADMAP.md](docs/ROADMAP.md)
- [docs/TESTING.md](docs/TESTING.md)
- [docs/PROGRESS.md](docs/PROGRESS.md)
- [scripts/check-env.ps1](scripts/check-env.ps1)
- [scripts/m1-usb-control.ps1](scripts/m1-usb-control.ps1)
