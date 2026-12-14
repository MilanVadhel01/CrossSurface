# CrossSurface

**CrossSurface** is a Windows-to-Android seamless mouse and keyboard sharing utility. It allows a Windows laptop's physical mouse/trackpad and keyboard to control both Windows and an Android smartphone as one continuous workspace — **without** screen mirroring or virtual display extension.

## Operating Modes

1. **Physical Overlay Mode:** Place your smartphone physically over a configured rectangular area of your laptop display. Moving the pointer into that rectangle hands mouse and keyboard control to Android (showing the native Android cursor on the phone screen); moving out returns control seamlessly to Windows.
2. **Side-by-Side Mode:** Place your smartphone beside your laptop (`Left`, `Right`, `Top`, or `Bottom`). Crossing the configured screen edge transfers control continuously between Windows and Android.

## Key Features (Planned)

- **Shared Input Engine:** Unified state machine and protocol across both modes.
- **Full Mouse & Keyboard:** Continuous movement, left/right/middle clicks, vertical/horizontal scroll, drag-and-drop, modifiers (`Ctrl`, `Shift`, `Alt`, `Win`), shortcuts, and held-key cleanup on transition.
- **Bidirectional Text Clipboard:** Loop-guarded text sync between Windows and Android.
- **USB & Wi-Fi Transport:** Same protocol over USB (`adb forward`) and LAN Wi-Fi (TLS + mDNS pairing).
- **Safety First:** Non-blocking hooks, no persistent `ClipCursor` traps, automatic release on disconnect, and a configurable **Emergency Release Hotkey** (`Ctrl+Alt+Shift+Esc` default).

## Project Status

- **Current Phase:** Milestone 0 complete (documentation & architecture); Milestone 1 starting.
- See [docs/PROGRESS.md](docs/PROGRESS.md) for exact implemented vs. planned status.

## Documentation

- [Architecture](docs/ARCHITECTURE.md)
- [Implementation Roadmap](docs/ROADMAP.md)
- [Technical Decisions & Research](docs/TECHNICAL_DECISIONS.md)
- [Testing & Acceptance Plan](docs/TESTING.md)
- [Progress Log](docs/PROGRESS.md)
- [AI Session Context](context.md)
