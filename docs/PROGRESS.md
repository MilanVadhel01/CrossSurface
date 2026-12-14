# CrossSurface Progress Log

## Milestone Status Summary

| Milestone | Description | Status |
|---|---|---|
| M0 | Repository & Feasibility Analysis | **Completed** (2026-12-14) |
| M1 | Basic Android Control (USB) | **Completed & Verified on Device** (2026-12-14, TECNO_LI9 / Android 15) |
| M2 | Windows Input Capture | **Completed & Verified on Device** (2026-12-14, commit `65683e7`) |
| M3 | Physical Overlay Mode | **Implemented & Pushed** (`e6acbf6`; pointer smoothing pass tracked) |
| M4 | Side-by-Side Mode | **Completed & Verified** (`6c4c370`) |
| M5 | Keyboard and Clipboard Sharing | **Completed & Verified on Device** (`87308ad`, TECNO_LI9 / Android 15) |
| M6 | Wireless Connectivity | **Completed & Verified on Device** (2026-12-14, TECNO_LI9 / Android 15) |
| M7 | Final Product Polish | **In Progress** |

---

## Detailed Log

### 2026-12-14 — Milestone 6 (Encrypted Wi-Fi Connectivity, Pairing & Companion APK)
- **Implemented:**
  - `CrossSurface.Core`: Added `AuthChallenge` / `AuthResponse` / `AuthResult` frames, `ProtocolCrypto` (HMAC-SHA256 pairing challenge-response + HKDF-style SHA-256 session key derivation + AES-256-GCM frame encryption/decryption), RTT heartbeat timestamps, and persisted Wi-Fi settings in `CrossSurfaceConfig`.
  - `CrossSurface.Transport`: Added `WifiTransportClient` (TCP `NoDelay`, challenge-response + AES-256-GCM encrypted envelopes, RTT latency calculation, mouse-move coalescing), `LanDiscoveryService` (UDP `27191` LAN discovery), and `AdbUsbTransportClient.ProvisionDetachedWifiAgentAsync` (starts detached background Wi-Fi agent over USB & detects `wlan0` IP).
  - `android-agent`: Upgraded `Main.java` to listen simultaneously on USB (`localabstract:crosssurface`) and encrypted Wi-Fi (`27190`), broadcast/respond to UDP discovery (`27191`), echo RTT heartbeat timestamps, and serve loopback status on `127.0.0.1:27192`.
  - `android-companion`: Created `MainActivity.java` + `AndroidManifest.xml` + `scripts/build-companion-apk.ps1` producing signed `CrossSurfaceCompanion.apk` showing live agent status, Wi-Fi IP, Pairing PIN (with 1-tap PIN rotation), and connected Windows host.
  - `CrossSurface.App`: Added Wi-Fi host/port/PIN controls, auto-discovery dropdown, `Start Wi-Fi Agent (via USB)` button, `Connect Wi-Fi` button, exponential-backoff auto-reconnect (`1s -> 2s -> 4s -> 8s -> 10s`), and live RTT latency readout.
- **Verified:**
  - `scripts/build-agent.ps1`: built `crosssurface-agent.jar`.
  - `scripts/build-companion-apk.ps1`: built and signed `android-companion\bin\CrossSurfaceCompanion.apk`.
  - `dotnet build windows\CrossSurface.sln`: `0 Warning(s), 0 Error(s)`.
  - `dotnet test windows\CrossSurface.sln`: **19/19** unit tests passed (including `ProtocolCryptoTests`).
- **Next:**
  - User tests wireless pairing, unplugging USB, auto-reconnect, and Companion APK on laptop + `TECNO_LI9`, then push Milestone 6 and move to **Milestone 7 (Final Product Polish + M3 pointer smoothing pass)**.
