# CrossSurface — Session Context

> Living handoff summary for future engineering sessions. Keep strictly accurate.

## Project Goal
Build **CrossSurface**, a seamless mouse and keyboard sharing system between a **Windows laptop** (`.NET 8` WPF + Win32) and an **Android smartphone** (Kotlin/Java + `/dev/uhid` + `IClipboard`).
Two modes only: **Physical Overlay Mode** and **Side-by-Side Mode**. **No** screen mirroring or virtual display extension.

## Current State (2026-12-14)
- **Milestones 0–6:** Completed and pushed to `origin/main` (`43db57d` -> `672c23d`).
- **Milestone 7 (Final Product Polish):** Implemented, built in Release (`0 Warnings, 0 Errors`), **19/19** unit tests passing, and published to `artifacts/CrossSurface-win-x64/`.
- **Known Tunable Item:** M3 Physical Overlay boundary switching works; pointer acceleration/smoothing inside Physical Overlay can be fine-tuned via `OverlayPointerGain` + global sensitivity or future HID tuning.

## Local Toolchain State
- `.NET SDK`: `8.0.428` (`C:\Program Files\dotnet\sdk`)
- `adb` v36.0.2 (`C:\Users\milan\AppData\Local\Android\Sdk\platform-tools\adb.exe`)
- `scrcpy` v5.0.1 installed via `winget`
- Android SDK (`android-36.1`, `build-tools 36.1.0` with `aapt2`, `d8`, `zipalign`, `apksigner`)
- Java: OpenJDK `21.0.13.1` LTS
- Target test device: `TECNO_LI9` (`1080x2436`, `440 dpi`, Android 15, `/dev/uhid` accessible by `uid 2000`).

## Key Implemented Files (Complete Project)
- Windows Core: `windows/src/CrossSurface.Core/` (`ProtocolCodec`, `ProtocolCrypto`, `OwnershipStateMachine`, `CoordinateMapper`, `OverlayBoundaryTracker`, `SideBySideBoundaryTracker`, `CrossSurfaceConfig`, `HidKeyMapper`)
- Windows Win32: `windows/src/CrossSurface.Win32/` (`WindowsInputCaptureEngine`, `ClipboardWatcherService`, `DpiMonitorEnumerator`, `NativeMethods`)
- Windows Transport: `windows/src/CrossSurface.Transport/` (`ITransportClient`, `AdbUsbTransportClient`, `WifiTransportClient`, `LanDiscoveryService`)
- Windows WPF App: `windows/src/CrossSurface.App/` (`MainWindow`, `LayoutEditorWindow`, `OverlayGuideWindow`, `SettingsWindow`, `SettingsStore`, `StartupManager`, `FileLogger`, `CrossSurfaceCoordinator`, `app.manifest`)
- Tests: `windows/tests/CrossSurface.Core.Tests/` (`19` unit tests)
- Android Agent & Companion APK: `android-agent/`, `android-companion/`
- Scripts: `scripts/build-dist.ps1` (standalone `dist/CrossSurface.exe` + `dist/CrossSurfaceCompanion.apk`), `scripts/build-all.ps1`, `scripts/build-agent.ps1`, `scripts/build-companion-apk.ps1`, `scripts/install-companion.ps1`, `scripts/check-env.ps1`, `scripts/m1-usb-control.ps1`
