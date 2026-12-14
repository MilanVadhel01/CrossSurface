# CrossSurface — Session Context

> Living handoff summary for future engineering sessions. Keep strictly accurate.

## Project Goal
Build **CrossSurface**, a seamless mouse and keyboard sharing system between a **Windows laptop** (`.NET 8` WPF + Win32) and an **Android smartphone** (Kotlin + Jetpack Compose + Shizuku `/dev/uhid` / `IInputManager`).
Two modes only: **Physical Overlay Mode** and **Side-by-Side Mode**. **No** screen mirroring or virtual display extension.

## Current State (2026-12-14)
- **Milestones 0–6:** Implemented, verified on `TECNO_LI9` (Android 15), and pushed to `origin/main` (USB + AES-256-GCM Wi-Fi, HMAC pairing, auto-reconnect, Companion APK).
- **Milestone 7 (In Progress):** Final Product Polish — Settings window (startup, connection prefs, emergency hotkey preset, sensitivity, timeouts, log level), rolling file logging, tray icon, dynamic Android rotation sync, `build-all.ps1` release script, and final docs.

## Local Toolchain State
- `.NET SDK`: `8.0.428` (`C:\Program Files\dotnet\sdk`)
- `adb` v36.0.2 (`C:\Users\milan\AppData\Local\Android\Sdk\platform-tools\adb.exe`)
- `scrcpy` v5.0.1 installed via `winget`
- Android SDK (`android-36.1`, `build-tools 36.1.0` with `aapt2`, `d8`, `zipalign`, `apksigner`)
- Java: OpenJDK `21.0.13.1` LTS
- Target test device: `TECNO_LI9` (`1080x2436`, `440 dpi`, Android 15, `/dev/uhid` accessible by `uid 2000`).

## Key Implemented Files (M2–M6)
- Windows Core: `windows/src/CrossSurface.Core/` (`ProtocolCodec`, `ProtocolCrypto`, `OwnershipStateMachine`, `CoordinateMapper`, `OverlayBoundaryTracker`, `SideBySideBoundaryTracker`, `CrossSurfaceConfig`, `HidKeyMapper`)
- Windows Win32: `windows/src/CrossSurface.Win32/` (`WindowsInputCaptureEngine`, `ClipboardWatcherService`, `DpiMonitorEnumerator`, `NativeMethods`)
- Windows Transport: `windows/src/CrossSurface.Transport/` (`ITransportClient`, `AdbUsbTransportClient`, `WifiTransportClient`, `LanDiscoveryService`)
- Windows WPF App: `windows/src/CrossSurface.App/` (`MainWindow`, `LayoutEditorWindow`, `OverlayGuideWindow`, `SettingsStore`, `CrossSurfaceCoordinator`, `app.manifest`)
- Tests: `windows/tests/CrossSurface.Core.Tests/` (`19` unit tests)
- Android Agent & Companion APK: `android-agent/`, `android-companion/`, `scripts/build-agent.ps1`, `scripts/build-companion-apk.ps1`
