# CrossSurface System Architecture

> **Status:** Architectural Blueprint (Milestone 0). Code modules described below are planned across Milestones 1–7.

## 1. Design Principles

1. **No Screen Mirroring / No Virtual Display:** Android renders its own UI and its own native OS cursor on its physical screen.
2. **Single Input Engine:** Physical Overlay Mode and Side-by-Side Mode share the same `OwnershipStateMachine`, input capture, transport, and Android injector. Only boundary detection and coordinate transformation strategies differ.
3. **Transport Independence:** USB (`adb forward`) and Wi-Fi (TLS TCP socket) carry the exact same versioned binary protocol.
4. **Safety Over Everything:** Low-level Windows hooks never block on network I/O; cursor locking avoids irreversible global OS state; any disconnect or emergency hotkey immediately releases all held keys/buttons and restores Windows control.

---

## 2. High-Level Component Diagram

```text
+-------------------------------------------------------------------+
|                     WINDOWS HOST (.NET 8 / WPF)                   |
|                                                                   |
|  [Win32 Input Capture]                                            |
|   - WH_MOUSE_LL (position + suppression)                          |
|   - WH_KEYBOARD_LL (keys + emergency hotkey)                      |
|   - WM_INPUT Raw Input (unaccelerated dx/dy)                      |
|           |                                                       |
|           v                                                       |
|  [OwnershipStateMachine] <---> [ScreenLayoutManager]              |
|           |                     (Overlay Rect / Side-by-Side Edge)|
|           v                                                       |
|  [MouseTransitionController]   [CoordinateMapper]                 |
|   (Cursor Park / Restore)       (Per-Monitor V2 Physical Pixels)  |
|           |                             |                         |
|           +-------------+---------------+                         |
|                         v                                         |
|  [ClipboardWatcher] --> [ProtocolSerializer + Coalescer]          |
|                                 |                                 |
|                         [ITransport]                              |
|                     /                  \                          |
|         [AdbTunnelTransport]    [WifiTlsTransport]                |
+-----------------|-----------------------|-------------------------+
                  | USB (adb forward)     | LAN Wi-Fi (TLS + mDNS)
                  v                       v
+-------------------------------------------------------------------+
|                  ANDROID CLIENT (Kotlin / Compose)                |
|                                                                   |
|  [ConnectionManager ForegroundService]                            |
|           |                                                       |
|           v                                                       |
|  [ProtocolReceiver] ---> [ClipboardSyncService]                   |
|           |                                                       |
|           +---> [MouseInputHandler]                               |
|           +---> [KeyboardInputHandler]                            |
|           +---> [DeviceMetricsProvider] (size, density, rotation) |
|                         |                                         |
|                         v                                         |
|         [Privileged Input Backend (Shizuku uid 2000)]             |
|          - Primary: /dev/uhid Virtual Mouse + Keyboard (JNI)      |
|          - Fallback: IInputManager.injectInputEvent               |
+-------------------------------------------------------------------+
```

---

## 3. Windows Host Modules (`windows/src/`)

| Project | Component | Responsibility |
|---|---|---|
| `CrossSurface.Core` | `OwnershipStateMachine` | Thread-safe state machine (`DISCONNECTED`, `WINDOWS_ACTIVE`, `TRANSITIONING_TO_ANDROID`, `ANDROID_ACTIVE`, `TRANSITIONING_TO_WINDOWS`, `ERROR_RECOVERY`). Tracks held keys/buttons. |
| `CrossSurface.Core` | `CoordinateMapper` | Pure math mapping physical Windows pixels <-> normalized `[0..1]` / `[0..65535]` <-> relative deltas, accounting for Android orientation (`0/90/180/270`) and aspect ratios. |
| `CrossSurface.Core` | `LayoutManager` | Stores active mode (`PhysicalOverlay` or `SideBySide`), monitor bounds (physical pixels), overlay rectangle, and side-by-side edge alignment. |
| `CrossSurface.Core` | `CrossSurfaceProtocol` | Versioned binary packet framing, sequence IDs, coalescing of consecutive `MOUSE_MOVE` packets. |
| `CrossSurface.Win32` | `MouseCaptureHook` | `WH_MOUSE_LL` global hook (O(1), pushes to `Channel<T>`), suppresses local movement/clicks while `ANDROID_ACTIVE`. |
| `CrossSurface.Win32` | `RawInputReader` | Registers `WM_INPUT` (`RIDEV_INPUTSINK`) on a message-only window to read unaccelerated mouse deltas (`dx, dy`) when cursor is parked. |
| `CrossSurface.Win32` | `KeyboardCaptureHook` | `WH_KEYBOARD_LL` hook; evaluates Emergency Release Hotkey *first*, intercepts and forwards keys when `ANDROID_ACTIVE`. |
| `CrossSurface.Win32` | `CursorController` | Parks Windows cursor over a `1x1` topmost `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW` invisible cursor-blank window while `ANDROID_ACTIVE`; calls `SetCursorPos` on exit. |
| `CrossSurface.Win32` | `DpiMonitorEnumerator` | Enumerates physical monitor rects (`EnumDisplayMonitors`, Per-Monitor V2 DPI aware). |
| `CrossSurface.Win32` | `ClipboardWatcher` | `AddClipboardFormatListener` + SHA-256 hash guard to prevent clipboard ping-pong loops. |
| `CrossSurface.Transport` | `AdbTunnelTransport` | Invokes `adb forward` to bridge a local TCP socket to Android's socket over USB. |
| `CrossSurface.Transport` | `WifiTlsTransport` | TLS-encrypted TCP transport over LAN with mDNS discovery and PIN/TOFU pairing. |
| `CrossSurface.App` | `MainWindow` / `LayoutEditor` | Minimal WPF UI, system tray icon, visual drag/resize overlay editor, side-by-side configurator, settings, diagnostics viewer. |

---

## 4. Android Client Modules (`android/app/`)

1. **Android Application UI (Jetpack Compose):** Connection status, USB/Wi-Fi pairing, Shizuku status & permission button, device metrics, clipboard toggle.
2. **Connection Manager:** Foreground service managing TCP/LocalServerSocket listeners, mDNS (`NsdManager`) advertisement, handshake, and heartbeat watchdog.
3. **Input Event Receiver:** Reads framed packets, handles sequence tracking, triggers `RELEASE_ALL` on disconnect.
4. **Mouse Input Handler:** Translates relative/absolute events to UHID mouse reports or `IInputManager` `MotionEvent`s.
5. **Keyboard Input Handler:** Maps Windows virtual keys/scan codes to USB HID usages / Android `KeyEvent` keycodes and tracks active modifier state.
6. **Cursor Handler:** Ensures native Android mouse pointer device registration and reports rotation changes to Windows.
7. **Clipboard Service:** Reads/writes Android `ClipboardManager` (using Shizuku / foreground service awareness to handle Android 10+ background clipboard restrictions) with hash deduplication.
8. **Privileged Input Backend:** Shizuku `UserService` (`uid 2000`) opening `/dev/uhid` (via small JNI helper) with `IInputManager.injectInputEvent` fallback.
9. **Device Status Service:** Reads real-time display dimensions, density, and `Display.getRotation()`.

---

## 5. Input Ownership State Machine

```text
DISCONNECTED
  └─(Handshake OK)──────────────────────────────────> WINDOWS_ACTIVE

WINDOWS_ACTIVE
  └─(Pointer crosses Overlay rect or Side edge)─────> TRANSITIONING_TO_ANDROID
       • Synthesize UP for any held Win modifiers/buttons (if safe)
       • Park & hide Windows cursor
       • Send OWNERSHIP_CHANGED(ANDROID, entryCoords) -> ANDROID_ACTIVE

ANDROID_ACTIVE
  ├─(Pointer exits Overlay rect or crosses return edge)─> TRANSITIONING_TO_WINDOWS
  │    • Send RELEASE_ALL to Android (clear held Android keys/buttons)
  │    • Move Windows cursor via SetCursorPos to exit coordinate
  │    • Unpark & release WH_MOUSE_LL suppression     -> WINDOWS_ACTIVE
  ├─(Emergency Release Hotkey)──────────────────────> TRANSITIONING_TO_WINDOWS
  └─(Disconnect / Heartbeat Timeout / Hook Error)───> ERROR_RECOVERY
       • Immediately unpark cursor & stop suppression
       • Synthesize UP for all tracked local keys
       • Transition to DISCONNECTED (or WINDOWS_ACTIVE if transport recovers)
```

---

## 6. Coordinate Mapping Summary

- **Physical Overlay Mode:**
  - Windows overlay rectangle $(X_0, Y_0, W, H)$ in **physical screen pixels**.
  - When Windows pointer is inside $[X_0, X_0+W) \times [Y_0, Y_0+H)$, normalized coordinates are:
    $$u = \frac{x - X_0}{W} \in [0, 1], \quad v = \frac{y - Y_0}{H} \in [0, 1]$$
  - Mapped to active Android display dimensions $(W_a, H_a)$ in its **current orientation**: $(x_a, y_a) = (u \cdot W_a, v \cdot H_a)$.
  - While `ANDROID_ACTIVE`, CrossSurface maintains a **virtual cursor position** $(x_v, y_v)$ inside the overlay rectangle updated by raw `WM_INPUT` deltas $(dx, dy)$. When $(x_v, y_v)$ exits the rectangle bounds, `TRANSITIONING_TO_WINDOWS` fires and places the real Windows cursor at $(x_v, y_v)$! This guarantees smooth visual entry/exit continuity.
- **Side-by-Side Mode:**
  - Phone sits on edge $E \in \{\text{Left}, \text{Right}, \text{Top}, \text{Bottom}\}$ with configurable span alignment $[a_0, a_1]$ along the shared laptop monitor edge and sensitivity/DPI ratio.
  - Crossing the shared edge transfers relative `WM_INPUT` deltas $(dx, dy)$ directly to Android (ideal for `/dev/uhid` relative mouse). CrossSurface tracks Android's clamped boundary state or listens for a boundary-exit signal from Android when the Android pointer crosses back across the opposite edge at the mapped vertical/horizontal alignment.

---

## 7. Shared Protocol Specification (v1 Draft)

Length-prefixed binary frames over TCP (both `adb forward` and Wi-Fi TLS):

| Offset | Size | Field | Description |
|---|---|---|---|
| 0 | 2 | `Magic` | `0x43 0x53` (`"CS"`) |
| 2 | 1 | `Version` | `0x01` |
| 3 | 1 | `Type` | Message type ID |
| 4 | 4 | `Sequence` | Monotonic `uint32` |
| 8 | 4 | `Length` | Payload byte length (`uint32` LE) |
| 12 | N | `Payload` | Binary payload (compact fixed-size structs for input; UTF-8 JSON for control/handshake/errors) |

Message Types:
- `0x01 HELLO` / `0x02 HELLO_ACK` (device ID, capabilities, screen size, rotation, auth token)
- `0x03 HEARTBEAT` / `0x04 HEARTBEAT_ACK`
- `0x05 OWNERSHIP_CHANGED` (Windows <-> Android, entry coords)
- `0x06 RELEASE_ALL`
- `0x10 MOUSE_MOVE_REL` (`int16 dx`, `int16 dy`, `uint32 tsMs`)
- `0x11 MOUSE_MOVE_ABS` (`uint16 normX`, `uint16 normY`, `uint32 tsMs`)
- `0x12 MOUSE_BUTTON` (`uint8 button`, `uint8 action`)
- `0x13 MOUSE_SCROLL` (`int16 vScroll`, `int16 hScroll`)
- `0x20 KEY_EVENT` (`uint16 hidUsage`, `uint16 winVk`, `uint8 action`, `uint8 modifiers`)
- `0x30 CLIPBOARD_TEXT` (`byte[32] sha256`, `utf8 text`)
- `0x40 DEVICE_METRICS` (`uint16 width`, `uint16 height`, `uint8 rotation`, `uint16 dpi`)
- `0xFF ERROR_REPORT` (code + UTF-8 message)
