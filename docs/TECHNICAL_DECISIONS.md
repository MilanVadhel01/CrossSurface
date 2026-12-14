# CrossSurface Technical Decisions & Research Report

> **Milestone 0 Deliverable** — Evaluation of Android input backends, Windows input APIs, licensing, and engineering risks.

---

## 1. Android Input Backend Evaluation

Regular Android apps cannot inject global mouse/keyboard events because `android.permission.INJECT_EVENTS` is a `signature`-level permission. `AccessibilityService` (`dispatchGesture`) does not require ADB/Shizuku, **but** it cannot render a native OS mouse cursor, cannot reliably inject hardware modifier combinations (`Ctrl+C`, `Alt+Tab`, key-down/key-up), and incurs dispatch latency.

### Comparison Matrix

| Technology | Purpose | Advantages | Limitations |
|---|---|---|---|
| **scrcpy** (`Genymobile/scrcpy`, Apache-2.0) | Android mirroring & control; supports `--no-video --no-audio --mouse=uhid --keyboard=uhid` via `scrcpy-server.jar` (`app_process`) | Mature `/dev/uhid` mouse & keyboard + `sdk` `InputManager` fallback; USB & TCP ADB; native OS mouse cursor in UHID mode; Apache-2.0 license | Requires ADB (`uid 2000`); binary control protocol is internal/unversioned; `scrcpy.exe` desktop SDL window captures the cursor locally (incompatible with desktop-wide Overlay/Side-by-Side modes); UHID mouse is relative-only |
| **Shizuku** (`RikkaApps/Shizuku`, Apache-2.0) | Runs a persistent `UserService` under `uid 2000` (`shell`) via Wireless/USB ADB or `uid 0` (root) | Allows our own Kotlin app to access `/dev/uhid` and `IInputManager.injectInputEvent` over **Wi-Fi without PC ADB**; clean permission model; Apache-2.0 | Stops on phone reboot (must re-enable via Wireless Debugging or USB ADB); subject to `uid 2000` limits (some OEM ROMs block `/dev/uhid` via SELinux or require disabling Permission Monitoring; `FLAG_SECURE` windows drop framework-injected `InputManager` events) |
| **Input Leaf** (`anasvhora284/input-leaf`) | Open-source Kotlin Android client for Input Leap/Deskflow using Shizuku + mDNS | Validates Kotlin + Shizuku + mDNS mouse/keyboard sharing over Wi-Fi without root | Implements Input Leap's desktop-edge protocol only (no Physical Overlay mode, no USB `adb forward` transport, no absolute coordinate sync) |
| **Input Leap** (`input-leap/input-leap`, GPL-2.0) | Open-source desktop software KVM (Barrier/Synergy fork) | Proven Windows hook/Raw Input, edge-switching, TLS TOFU, and clipboard patterns | **GPL-2.0 copyleft** (restricts reusing code in non-GPL projects); no official Android client; no Physical Overlay mode |
| **Win32 APIs** (`WH_MOUSE_LL`, `WH_KEYBOARD_LL`, `WM_INPUT`, `SetCursorPos`, Per-Monitor V2 DPI) | Global Windows input capture, suppression, cursor management, multi-DPI coordinate math | No kernel driver; no Admin privileges required for standard desktop apps; `WM_INPUT` gives unaccelerated deltas; hooks can suppress events cleanly | ~200 ms OS hook timeout (never block on I/O); cannot intercept elevated/UAC windows unless elevated; `ShowCursor(FALSE)` is thread-local (does not hide cursor globally); `WH_MOUSE_LL` uses physical pixels while WPF defaults to logical DIPs |

---

## 2. Key Architectural Decisions

### ADR-001: Milestone 1 Uses `scrcpy` Baseline, Milestones 2–7 Use Custom Kotlin + Shizuku Hybrid Backend
- **Decision:** Validate USB control on the user's real hardware in Milestone 1 using `scrcpy` (`--no-video --no-audio --mouse=uhid --keyboard=uhid`) or `scrcpy-server`, then build CrossSurface's own Kotlin + Shizuku `UserService` (`/dev/uhid` primary, `IInputManager` fallback) for Milestones 2–7.
- **Rationale:** `scrcpy.exe` cannot integrate with Windows desktop-wide Physical Overlay or Side-by-Side boundaries, and its internal protocol is unversioned. Shizuku gives our Android app the same `uid 2000` capability over both USB and standalone Wi-Fi.

### ADR-002: Hybrid Positioning Strategy (Relative UHID vs. Absolute Overlay)
- **Context:** Standard `/dev/uhid` mouse descriptors emit relative deltas (`EV_REL`). Android applies pointer acceleration, causing cursor drift in Physical Overlay Mode. Conversely, `InputManager.injectInputEvent(SOURCE_MOUSE)` supports exact absolute coordinates, while a UHID Digitizer descriptor (`Usage Page 0x0D`) can emit `EV_ABS` events.
- **Decision:**
  - **Side-by-Side Mode:** Use **UHID Relative Mouse** (`MOUSE_MOVE_REL`), matching physical desktop mouse behavior natively.
  - **Physical Overlay Mode:** Test both UHID Absolute Digitizer/Pointer and `IInputManager(SOURCE_MOUSE)` paired with an active UHID pointer device on the real target phone during M1/M3, choosing the mechanism that yields both **exact physical alignment** and a **visible native Android cursor**.

### ADR-003: Windows Cursor Hiding Without `SetSystemCursor` or Persistent `ClipCursor`
- **Decision:** Do **not** mutate global system cursors (`SetSystemCursor`) and do **not** rely on an unguarded `ClipCursor` trap. Instead, when `ANDROID_ACTIVE`:
  1. Suppress `WM_MOUSEMOVE` and clicks inside `WH_MOUSE_LL`.
  2. Read raw hardware movement from `WM_INPUT` (`RIDEV_INPUTSINK`).
  3. Park the cursor over a `1x1` topmost `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW` invisible window whose class cursor is `NULL` (blank).
- **Rationale:** If CrossSurface crashes or disconnects, Windows immediately regains the cursor and normal system cursors remain intact.

### ADR-004: .NET 8 WPF + C# for Windows Host
- **Decision:** Use `.NET 8` (`net8.0-windows`) with WPF and Per-Monitor V2 DPI awareness (`app.manifest`), separating pure logic into `CrossSurface.Core` (`net8.0`) so coordinate mapping, protocol framing, and the state machine are fully unit-tested.
- **Note:** Currently only .NET 6 runtimes are installed locally; **.NET 8 SDK** must be installed before M2 Windows development.

### ADR-005: Permissive Licensing Only
- **Decision:** Do not copy GPL-2.0 code from Input Leap. Use MIT/Apache-2.0 dependencies only (`dev.rikka.shizuku` Apache-2.0, `xUnit` Apache-2.0).

---

## 3. Risk Register

| Risk | Severity | Mitigation |
|---|---|---|
| OEM ROM blocks `/dev/uhid` for `uid 2000` | High | Detect `/dev/uhid` open failure cleanly; fall back to `IInputManager.injectInputEvent` via Shizuku; document OEM Developer Option toggles |
| `FLAG_SECURE` windows ignore `InputManager` events | Medium | Primary UHID path bypasses `FLAG_SECURE` restrictions because Linux kernel treats UHID as physical hardware |
| Cursor desync in Physical Overlay Mode | High | Virtual cursor bounds tracking on Windows + empirical testing on real phone in M3 |
| Windows hook timeout / stuck keys | High | Lock-free `Channel<T>` offload; explicit held-key tracking + `RELEASE_ALL` on every exit/disconnect/hotkey |
| Mixed-DPI multi-monitor coordinate mismatch | Medium | Strict `PerMonitorV2` manifest; all Win32 hook & layout math strictly in physical virtual-screen pixels |
| Elevated (UAC/Admin) Windows app blocks standard hooks | Low | Document limitation clearly; do not require Admin by default; show diagnostic banner when foreground window is elevated |
