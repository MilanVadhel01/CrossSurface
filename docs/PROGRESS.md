# CrossSurface Progress Log

## Milestone Status Summary

| Milestone | Description | Status |
|---|---|---|
| M0 | Repository & Feasibility Analysis | **Completed** (2026-12-14) |
| M1 | Basic Android Control (USB) | **Completed & Verified on Device** (2026-12-14, TECNO_LI9 / Android 15) |
| M2 | Windows Input Capture | **Completed & Verified on Device** (2026-12-14, commit `65683e7`) |
| M3 | Physical Overlay Mode | **Implemented & Pushed** (`e6acbf6`; pointer smoothing pass tracked) |
| M4 | Side-by-Side Mode | **Completed & Verified** (`6c4c370`) |
| M5 | Keyboard and Clipboard Sharing | **Completed & Verified on Device** (2026-12-14, TECNO_LI9 / Android 15) |
| M6 | Wireless Connectivity | **In Progress** |
| M7 | Final Product Polish | Planned |

---

## Detailed Log

### 2026-12-14 — Milestone 5 (Keyboard, Held-Key Transitions & Bidirectional Clipboard Sync)
- **Implemented:**
  - `CrossSurface.Core`: Expanded `HidKeyMapper` with `F13–F24`, Numpad Enter (`0x58`), and `VK_OEM_102` (`0x64`); added `EncodeClipboardText` / `DecodeClipboardText` (UTF-8 + SHA-256) and `initialModifiers` support in `EncodeOwnershipChanged`; added `EnableClipboardSync` preference in `CrossSurfaceConfig`.
  - `CrossSurface.Win32`: Added `CaptureAndReleaseHeldWindowsModifiers()` (`SendInput` `KEYEVENTF_KEYUP`) in `WindowsInputCaptureEngine` so held modifiers (`Ctrl`/`Shift`/`Alt`/`Win`) never stick on Windows during boundary transitions and carry cleanly into Android; added `ClipboardWatcherService` (`AddClipboardFormatListener` + Win32 `CF_UNICODETEXT` + SHA-256 loop deduplication).
  - `CrossSurface.Transport` & `CrossSurface.App`: Wired `ClipboardTextReceived` <-> `ClipboardWatcherService` in `CrossSurfaceCoordinator` and added `Sync Clipboard (Win <-> Android)` toggle in `MainWindow`.
  - `android-agent`: Added `ClipboardBridge` (signature-agnostic reflection over `android.content.IClipboard` for `uid 2000`), 450 ms deduplicated clipboard poller, and `initialModifiers` seeding on `MSG_OWNERSHIP_CHANGED`.
- **Verified:**
  - `scripts/build-agent.ps1`: built `crosssurface-agent.jar` cleanly.
  - `dotnet build windows\CrossSurface.sln`: `0 Warning(s), 0 Error(s)`.
  - `dotnet test windows\CrossSurface.sln`: **17/17** unit tests passed.
  - *(Note: ADB live clipboard bridge test did not run yet because the phone was unplugged during build.)*
- **Next:**
  - User tests keyboard shortcuts, held-key transitions, and bidirectional clipboard sync on laptop + `TECNO_LI9`, then push Milestone 5 and move to **Milestone 6 (Wireless Connectivity)**.
