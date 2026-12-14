# CrossSurface Progress Log

## Milestone Status Summary

| Milestone | Description | Status |
|---|---|---|
| M0 | Repository & Feasibility Analysis | **Completed** (2026-12-14) |
| M1 | Basic Android Control (USB) | **Completed & Verified on Device** (2026-12-14, TECNO_LI9 / Android 15) |
| M2 | Windows Input Capture | **Completed & Verified on Device** (2026-12-14, commit `65683e7`) |
| M3 | Physical Overlay Mode | **Implemented & Verified Boundary Switching** (Pointer smoothing queued for tuning) |
| M4 | Side-by-Side Mode | **In Progress** |
| M5 | Keyboard and Clipboard Sharing | Planned |
| M6 | Wireless Connectivity | Planned |
| M7 | Final Product Polish | Planned |

---

## Detailed Log

### 2026-12-14 — Milestone 3 (Physical Overlay Mode)
- **Implemented:**
  - `CrossSurface.Core`: `OverlayBoundaryTracker` (spatial entry/exit detection, virtual overlay cursor continuity, 140 ms anti-bounce hysteresis), `CrossSurfaceConfig` settings model, extended `OWNERSHIP_CHANGED` protocol packet with mode + 16-bit normalized entry coordinates.
  - `CrossSurface.Win32`: Added synchronous `CheckSpatialEntry` hook check, atomic `_suppressUntilParked` transition guard, and `WM_INPUT` Raw Input (`RIDEV_INPUTSINK`) mouse delta capture in `WindowsInputCaptureEngine` to eliminate `SetCursorPos` delta jumps.
  - `android-agent`: Added paced top-left corner homing + smooth low-acceleration entry positioning in `Main.java` for Physical Overlay entry (`modeFlag == 1`).
  - `CrossSurface.App`: `SettingsStore` (`%AppData%\CrossSurface\config.json`), `LayoutEditorWindow` (miniature multi-monitor canvas, draggable & corner-resizable phone rectangle, numeric bounds, Match Android Aspect Ratio, Overlay Pointer Gain slider), `OverlayGuideWindow` (click-through `WS_EX_TRANSPARENT` live cyan alignment frame synced to physical pixels across DPI scaling), and automatic Physical Overlay routing in `CrossSurfaceCoordinator` (auto-scaled to Android display span with sub-pixel remainder accumulation).
- **Verified:**
  - `scripts/build-agent.ps1` built `crosssurface-agent.jar` cleanly.
  - `dotnet build windows\CrossSurface.sln`: `0 Warning(s), 0 Error(s)`.
  - `dotnet test windows\CrossSurface.sln`: **10/10** unit tests passed (including `OverlayBoundaryTrackerTests`).
- **Real-Device Note (M3):**
  - Boundary transition into/out of the Physical Overlay region works on `TECNO_LI9`, but pointer motion/entry homing feels choppy and needs latency/smoothing optimization (tracked for dedicated smoothing pass alongside M4/M5).
- **Next:**
  - Implement **Milestone 4 (Side-by-Side Mode)** (`Left`/`Right`/`Top`/`Bottom` edge detection, relative alignment/scale, visual configurator).
