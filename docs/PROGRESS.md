# CrossSurface Progress Log

## Milestone Status Summary

| Milestone | Description | Status |
|---|---|---|
| M0 | Repository & Feasibility Analysis | **Completed** (2026-12-14) |
| M1 | Basic Android Control (USB) | **Completed & Verified on Device** (2026-12-14, TECNO_LI9 / Android 15) |
| M2 | Windows Input Capture | **In Progress** (.NET 8.0.428 SDK verified) |
| M3 | Physical Overlay Mode | Planned |
| M4 | Side-by-Side Mode | Planned |
| M5 | Keyboard and Clipboard Sharing | Planned |
| M6 | Wireless Connectivity | Planned |
| M7 | Final Product Polish | Planned |

---

## Detailed Log

### 2026-12-14 — Milestone 0 & Milestone 1 Prototype
- **Completed (M0):**
  - Created `README.md`, `docs/ARCHITECTURE.md`, `docs/TECHNICAL_DECISIONS.md`, `docs/ROADMAP.md`, `docs/TESTING.md`, `docs/PROGRESS.md`, and `context.md`.
- **Installed / Verified:**
  - Installed `Genymobile.scrcpy` v5.0.1 portable via `winget` (`scrcpy.exe` + `scrcpy-server`).
  - Verified `adb.exe` (v36.0.2 / Android Debug Bridge 1.0.41) and Java OpenJDK `21.0.13.1` LTS.
- **Implemented (M1):**
  - [scripts/check-env.ps1](../scripts/check-env.ps1): Toolchain & ADB device diagnostic script.
  - [scripts/m1-usb-control.ps1](../scripts/m1-usb-control.ps1): USB control-only launcher (`--no-video --no-audio --mouse=uhid --keyboard=uhid --select-usb`, plus `-Mode otg` fallback).
- **Verified Locally:**
  - Ran `check-env.ps1` and `m1-usb-control.ps1` without a phone attached; both scripts executed cleanly and exited with clear diagnostics when no ADB device was present.
- **Verified on Real Hardware (M1 Sign-Off):**
  - User verified Milestone 1 USB control (mouse movement, clicks, scroll, keyboard without mirroring) on connected `TECNO_LI9` (`LI9-IN`).
- **Next (M2):**
  - Scaffold `windows/CrossSurface.sln` (.NET `8.0.428` SDK verified) and implement Win32 low-level mouse/keyboard capture, Raw Input, cursor parking, and emergency release hotkey.
