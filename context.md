# CrossSurface — Session Context

> Living handoff summary for future engineering sessions. Keep strictly accurate.

## Project Goal
Build **CrossSurface**, a seamless mouse and keyboard sharing system between a **Windows laptop** (`.NET 8` WPF + Win32) and an **Android smartphone** (Kotlin + Jetpack Compose + Shizuku `/dev/uhid` / `IInputManager`).
Two modes only: **Physical Overlay Mode** and **Side-by-Side Mode**. **No** screen mirroring or virtual display extension.

## Current State (2026-12-14)
- **Milestone 0 & 1:** Completed and pushed to `origin/main` (`43db57d`).
- **Milestone 2:** Completed and verified on real hardware (`TECNO_LI9` / Android 15 + Windows laptop).
- **Milestone 3 (In Progress):** Physical Overlay Mode — spatial entry/exit boundary triggers, virtual cursor continuity, interactive visual layout editor, persistent overlay config, and accurate overlay coordinate mapping.

## Local Toolchain State
- `.NET SDK`: `8.0.428` (`C:\Program Files\dotnet\sdk`)
- `adb` v36.0.2 (`C:\Users\milan\AppData\Local\Android\Sdk\platform-tools\adb.exe`)
- `scrcpy` v5.0.1 installed via `winget`
- Android SDK (`android-36.1`, `build-tools 36.1.0`)
- Java: OpenJDK `21.0.13.1` LTS
- Target test device: `TECNO_LI9` (`1080x2436`, `440 dpi`, Android 15, `/dev/uhid` accessible by `uid 2000`).

## Key Implemented Files
- Windows Core: `windows/src/CrossSurface.Core/` (`ProtocolCodec`, `OwnershipStateMachine`, `CoordinateMapper`, `HidKeyMapper`)
- Windows Win32: `windows/src/CrossSurface.Win32/` (`WindowsInputCaptureEngine`, `DpiMonitorEnumerator`, `NativeMethods`)
- Windows Transport: `windows/src/CrossSurface.Transport/` (`ITransportClient`, `AdbUsbTransportClient`)
- Windows WPF App: `windows/src/CrossSurface.App/` (`MainWindow`, `CrossSurfaceCoordinator`, `app.manifest` PerMonitorV2)
- Tests: `windows/tests/CrossSurface.Core.Tests/`
- Android Agent: `android-agent/src/com/crosssurface/agent/Main.java`, `scripts/build-agent.ps1`
