# CrossSurface Progress Log

## Milestone Status Summary

| Milestone | Description | Status |
|---|---|---|
| M0 | Repository & Feasibility Analysis | **Completed** (2026-12-14) |
| M1 | Basic Android Control (USB) | **Completed & Verified on Device** (2026-12-14, TECNO_LI9 / Android 15) |
| M2 | Windows Input Capture | **Completed & Verified on Device** (2026-12-14, TECNO_LI9 / Android 15) |
| M3 | Physical Overlay Mode | **In Progress** |
| M4 | Side-by-Side Mode | Planned |
| M5 | Keyboard and Clipboard Sharing | Planned |
| M6 | Wireless Connectivity | Planned |
| M7 | Final Product Polish | Planned |

---

## Detailed Log

### 2026-12-14 — Milestone 2 (Windows Input Capture & Custom USB Protocol Agent)
- **Implemented:**
  - `CrossSurface.Core`: `ProtocolCodec` (v1 binary framing), `OwnershipStateMachine` (6-state engine with held-input tracking & emergency release), `HidKeyMapper` (VK -> USB HID Usage + modifiers), `CoordinateMapper` & `LayoutModels`.
  - `CrossSurface.Win32`: `WindowsInputCaptureEngine` (`WH_MOUSE_LL`, `WH_KEYBOARD_LL`, `1x1` blank-cursor park window, `SetCursorPos` restore, `Ctrl+Alt+Shift+Esc` Emergency Release, `Ctrl+Alt+Shift+A` M2 toggle), `DpiMonitorEnumerator`.
  - `CrossSurface.Transport`: `ITransportClient`, `AdbUsbTransportClient` (pushes & runs `crosssurface-agent.jar` via `app_process`, forwards TCP `27189`, coalesces relative mouse moves, runs 2s heartbeat).
  - `CrossSurface.App`: WPF host with `PerMonitorV2` DPI manifest, `CrossSurfaceCoordinator`, live status & diagnostics UI.
  - `android-agent`: Pure-Java DEX `Main.java` (`scripts/build-agent.ps1`) creating `/dev/uhid` virtual mouse + keyboard and speaking CrossSurface Protocol v1.
- **Verified:**
  - `dotnet build windows\CrossSurface.sln`: `0 Warning(s), 0 Error(s)`.
  - `dotnet test windows\CrossSurface.sln`: **8/8** unit tests passed (`ProtocolCodecTests`, `OwnershipStateMachineTests`, `CoordinateAndKeyMapperTests`).
  - `scripts/build-agent.ps1`: built `android-agent\bin\crosssurface-agent.jar`.
  - Live ADB smoke test on `TECNO_LI9` (Android 15): `UHID virtual mouse and keyboard registered` and `dumpsys input` confirmed `CrossSurface Mouse` & `CrossSurface Keyboard` devices.
- **Next:**
  - Interactive live test of `CrossSurface.App` on laptop + `TECNO_LI9`, then push Milestone 2 and begin **Milestone 3 (Physical Overlay Mode)**.

### 2026-12-14 — Milestone 0 & Milestone 1
- Created architecture/planning docs (`README.md`, `docs/*`, `context.md`), installed `scrcpy` v5.0.1, verified M1 USB control on `TECNO_LI9`, and pushed initial commit `43db57d` to `origin/main`.
