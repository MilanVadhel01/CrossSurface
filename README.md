# CrossSurface

**CrossSurface** makes a Windows laptop and an Android smartphone act as one continuous mouse and keyboard workspace — **without** screen mirroring or virtual display extension. Your phone continues running natively on its own screen with its native Android hardware cursor.

## Operating Modes

1. **Mode 1 — Physical Overlay Mode:** Place your smartphone physically over a configured rectangular area of your laptop monitor. Moving the pointer into that rectangle transfers mouse and keyboard control to Android; exiting any edge returns control seamlessly to Windows. Includes a click-through **Live Alignment Guide** calibrated to physical pixels across Windows DPI scaling.
2. **Mode 2 — Side-by-Side Mode:** Place your smartphone on the **Left**, **Right**, **Above (Top)**, or **Below (Bottom)** side of your chosen monitor. Crossing the shared edge moves the cursor continuously onto Android and back.

## Implemented Capabilities

- **Windows Host (`.NET 8` WPF + Win32, Per-Monitor V2 DPI Aware):**
  - Non-blocking `WH_MOUSE_LL`, `WH_KEYBOARD_LL`, and `WM_INPUT` (`RIDEV_INPUTSINK`) capture with a `1x1` invisible cursor-parking window (no `SetSystemCursor` or persistent `ClipCursor` traps).
  - Unified 6-state `OwnershipStateMachine` across both modes with held-key/modifier cleanup and configurable **Emergency Release Hotkey** (`Ctrl+Alt+Shift+Esc` default).
  - Bidirectional text clipboard synchronization (`AddClipboardFormatListener` + SHA-256 loop deduplication).
  - Visual 2-mode **Layout Editor**, **Settings** dialog (Windows startup, tray minimize, auto-connect, timeouts, sensitivity, log level), and system tray icon.
- **Android UHID Agent & Companion APK (`android-agent/`, `android-companion/`):**
  - Privileged (`uid 2000`) `/dev/uhid` virtual Mouse + Keyboard (`app_process`) with zero-allocation input buffering, dynamic rotation/dimension change tracking, and `IClipboard` bridge.
  - Simultaneous **USB (`adb forward`)** and **Encrypted Wi-Fi (HMAC-SHA256 Pairing + AES-256-GCM)** transports with UDP LAN discovery (`27191`), live RTT latency readout, and exponential-backoff auto-reconnect.
  - Installable **CrossSurface Companion APK** showing phone Wi-Fi IP, Pairing PIN (with 1-tap PIN rotation), and active connection state.

## Quick Start

### Prerequisites
- Windows 10/11 with **.NET 8 Desktop Runtime / SDK** (`winget install Microsoft.DotNet.SDK.8`)
- Android SDK `platform-tools` (`adb`) + `build-tools` (for building agent/APK)
- Android phone with **Developer Options -> USB Debugging** enabled

### Build Everything
```powershell
.\scripts\build-dist.ps1
```
This builds `android-agent\bin\crosssurface-agent.jar`, builds & signs `android-companion\bin\CrossSurfaceCompanion.apk`, runs unit tests, and produces two standalone shareable files in `dist\`:
- `dist\CrossSurface.exe` — Single self-contained Windows executable (includes `.NET 8`, `crosssurface-agent.jar`, and `adb.exe`; zero SDK/runtime install required on another PC).
- `dist\CrossSurfaceCompanion.apk` — Signed Android Companion APK.

*(Use `.\scripts\build-all.ps1` for a lightweight framework-dependent publish in `artifacts\CrossSurface-win-x64\`.)*

### Run & Connect
1. *(Optional)* Install the Companion APK on your phone via USB:
   ```powershell
   .\scripts\install-companion.ps1
   ```
2. Run the Windows app (either from source or `artifacts\CrossSurface-win-x64\CrossSurface.App.exe`):
   ```powershell
   dotnet run --project windows\src\CrossSurface.App\CrossSurface.App.csproj
   ```
3. **USB Mode:** Plug in your phone and click **Connect USB**.
4. **Wi-Fi Mode:** With USB plugged in once, click **Start Wi-Fi Agent (via USB)**, unplug USB, and click **Connect Wi-Fi** (or auto-discover on the same LAN).

## Documentation

- [Architecture](docs/ARCHITECTURE.md)
- [Implementation Roadmap](docs/ROADMAP.md)
- [Technical Decisions & Research](docs/TECHNICAL_DECISIONS.md)
- [Testing & Acceptance Plan](docs/TESTING.md)
- [Progress Log](docs/PROGRESS.md)
- [AI Session Context](context.md)
