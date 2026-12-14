# CrossSurface Implementation Roadmap

## Milestone 0 — Repository and Feasibility Analysis (Current)
- Inspect local SDKs, ADB, .NET, Java, and workspace state.
- Research scrcpy, Shizuku, Input Leap/Leaf, and Win32 input/DPI APIs.
- Deliver architecture, technical decisions, folder structure, dependencies, and setup plan.

## Milestone 1 — Basic Android Control (USB)
- Verify physical Android phone over USB ADB (`adb devices`).
- Validate control-only input (`--no-video --no-audio`) using `scrcpy` (`uhid` mouse & keyboard) on real hardware to confirm native cursor, click, scroll, drag, and typing behavior.
- Build a minimal Windows-to-Android USB prototype (and confirm prerequisites for M2).
- **Success Condition:** Operate the real Android phone from the Windows laptop's mouse and keyboard over USB without mirroring.

## Milestone 2 — Windows Input Capture
- Install/verify .NET 8 SDK and scaffold `CrossSurface.sln` (`Core`, `Win32`, `Transport`, `App`, `Core.Tests`).
- Implement `WH_MOUSE_LL`, `WH_KEYBOARD_LL`, `WM_INPUT` Raw Input (`RIDEV_INPUTSINK`), Per-Monitor V2 DPI awareness, `1x1` cursor-parking window, non-blocking `Channel` pipeline, and Emergency Release hotkey.
- **Success Condition:** Windows captures and routes events reliably without breaking normal Windows input or trapping the cursor.

## Milestone 3 — Physical Overlay Mode
- Implement `CoordinateMapper` (with unit tests) and `LayoutManager`.
- Build WPF visual Layout Editor (drag/resize/numeric calibration for phone rectangle on miniature laptop display).
- Implement seamless entry, virtual cursor tracking while active, and continuous exit at the exact boundary coordinate.
- **Success Condition:** Place phone physically over monitor, enter region to control Android, exit to return to Windows smoothly.

## Milestone 4 — Side-by-Side Mode
- Implement edge boundary detector (`Left`, `Right`, `Top`, `Bottom`), relative alignment span, and anti-bounce hysteresis.
- Connect to unified `OwnershipStateMachine` and relative mouse delta streaming.
- **Success Condition:** Place phone beside laptop and move pointer smoothly across the shared edge in both directions.

## Milestone 5 — Keyboard and Clipboard Sharing
- Complete Windows VK / ScanCode -> USB HID / Android KeyCode mapping (modifiers, function keys, shortcuts).
- Implement held-key tracking and release synthesis across transitions.
- Implement bidirectional loop-guarded text clipboard synchronization (`AddClipboardFormatListener` <-> Android `ClipboardManager`).
- **Success Condition:** Reliable typing, shortcuts, held-key transitions, and copy/paste both ways.

## Milestone 6 — Wireless Connectivity
- Implement `WifiTlsTransport` (TLS pairing/PIN, mDNS auto-discovery, heartbeat, exponential backoff reconnect).
- Keep `AdbTunnelTransport` (USB) using the exact same `CrossSurfaceProtocol` v1 framing.
- Add latency display and disconnect-safe recovery.
- **Success Condition:** Seamless control over local Wi-Fi and automatic safe recovery on disconnect.

## Milestone 7 — Final Product Polish
- Polish minimal WPF desktop UI and Android Jetpack Compose UI.
- Persistent JSON settings, startup behavior, structured diagnostics export, build/publish scripts.
- Execute full 16-point acceptance test suite on real hardware and finalize documentation.
