# CrossSurface Testing & Acceptance Plan

> **Rule:** Never mark a test case as passing until executed on a real Windows laptop + physical Android smartphone after the relevant implementation is complete.

---

## Automated Unit Tests (`CrossSurface.Core.Tests` — Planned M2+)
- `CoordinateMapperTests`: Overlay normalization, clamping, portrait/landscape rotation (`0/90/180/270`), multi-monitor negative coordinates, mixed DPI physical pixel conversion, Side-by-Side edge alignment.
- `OwnershipStateMachineTests`: All valid transitions, emergency release from any state, disconnect during held mouse buttons/keys, out-of-order event handling.
- `ProtocolCodecTests`: Binary header framing, partial TCP read reassembly, `MOUSE_MOVE` coalescing without dropping clicks/keys.

---

## Real-Device Acceptance Matrix (Milestones 1–7)

| # | Test Scenario | Target Milestone | Expected Result | Status |
|---|---|---|---|---|
| 1 | Normal mouse movement on Windows | M2 | Zero stutter or interference when `WINDOWS_ACTIVE` | Passed M2 |
| 2 | Entering phone region (Overlay) | M3 | Cursor hides on Windows, appears at mapped spot on Android | Planned |
| 3 | Leaving phone region (Overlay) | M3 | Control returns to Windows at exact exit edge coordinate | Planned |
| 4 | Repeated rapid transitions | M3 / M4 | No stuck states, no bounce loops, no lost clicks | Planned |
| 5 | Left / Right / Middle clicks | M1 / M3 | Standard click, back/context, middle behavior works | Passed M1 (TECNO_LI9) / Pending M3 |
| 6 | Mouse wheel & horizontal scroll | M1 / M3 | Smooth vertical & horizontal scrolling in Android apps | Passed M1 (TECNO_LI9) / Pending M3 |
| 7 | Click-and-hold + drag-and-drop | M1 / M3 | Icons/sliders/text selection drag cleanly without premature release | Passed M1 (TECNO_LI9) / Pending M3 |
| 8 | Normal keyboard typing | M1 / M5 | Accurate character input across apps | Passed M1 & M5 (TECNO_LI9) |
| 9 | Modifier combinations (`Ctrl+C/V/A`, `Alt+Tab`, `Shift+Select`) | M5 | Shortcuts work; releasing/holding across boundary leaves zero stuck keys | Passed M5 (TECNO_LI9) |
| 10 | Device disconnection during active input | M2 / M6 | Held buttons/keys released; Windows regains control within timeout | Passed M2 |
| 11 | Wireless reconnection | M6 | Auto-reconnects on Wi-Fi recovery without restarting apps | Passed M6 (TECNO_LI9) |
| 12 | Emergency release hotkey | M2 | Immediately restores Windows control from any state | Passed M2 |
| 13 | Android screen rotation (Portrait <-> Landscape) | M3 / M4 | Android reports new dimensions; mapping adapts automatically | Planned |
| 14 | Different display resolutions | M3 / M4 | No hardcoded 1080p/2400p assumptions | Planned |
| 15 | Windows display scaling (100%, 125%, 150%) | M2 / M3 | Physical coordinates align accurately with layout editor | Planned |
| 16 | Multiple monitors | M2 / M3 / M4 | Works on primary or secondary monitors (including negative X/Y offsets) | Planned |
