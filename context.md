# CrossSurface — Session Context

> Living handoff summary for future engineering sessions. Keep strictly accurate.

## Project Goal
Build **CrossSurface**, a seamless mouse and keyboard sharing system between a **Windows laptop** (`.NET 8` WPF + Win32) and an **Android smartphone** (Kotlin + Jetpack Compose + Shizuku `/dev/uhid` / `IInputManager`).
Two modes only: **Physical Overlay Mode** and **Side-by-Side Mode**. **No** screen mirroring or virtual display extension.

## Current State (2026-12-14)
- **Milestone 0 & 1:** Completed and pushed (`43db57d`).
- **Milestone 2:** Completed, verified on `TECNO_LI9` + laptop, and pushed (`65683e7`).
- **Milestone 3 (Physical Overlay Mode):** Implemented, built (`0 Warnings, 0 Errors`), and unit-tested (`10/10` passing). Ready for real-device Physical Overlay verification.
- **Next Milestone:** Milestone 4 — Side-by-Side Mode (`Left`/`Right`/`Top`/`Bottom` edge boundary detector + relative alignment + unified state machine).

## Local Toolchain State
- `.NET SDK`: `8.0.428` (`C:\Program Files\dotnet\sdk`)
- `adb` v36.0.2 (`C:\Users\milan\AppData\Local\Android\Sdk\platform-tools\adb.exe`)
- `scrcpy` v5.0.1 installed via `winget`
- Android SDK (`android-36.1`, `build-tools 36.1.0`)
- Java: OpenJDK `21.0.13.1` LTS
- Target test device: `TECNO_LI9` (`1080x2436`, `440 dpi`, Android 15, `/dev/uhid` accessible by `uid 2000`).

## Key Implemented Files (M2–M3)
- Windows Core: `windows/src/CrossSurface.Core/` (`ProtocolCodec`, `OwnershipStateMachine`, `CoordinateMapper`, `OverlayBoundaryTracker`, `CrossSurfaceConfig`, `HidKeyMapper`)
- Windows Win32: `windows/src/CrossSurface.Win32/` (`WindowsInputCaptureEngine`, `DpiMonitorEnumerator`, `NativeMethods`)
- Windows Transport: `windows/src/CrossSurface.Transport/` (`ITransportClient`, `AdbUsbTransportClient`)
- Windows WPF App: `windows/src/CrossSurface.App/` (`MainWindow`, `LayoutEditorWindow`, `OverlayGuideWindow`, `SettingsStore`, `CrossSurfaceCoordinator`, `app.manifest`)
- Tests: `windows/tests/CrossSurface.Core.Tests/` (`10` unit tests)
- Android Agent: `android-agent/src/com/crosssurface/agent/Main.java`, `scripts/build-agent.ps1`
