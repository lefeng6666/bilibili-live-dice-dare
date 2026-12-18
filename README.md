# Bilibili Live Dice Dare 🎲

A Windows desktop app that turns viewer gifts on a Bilibili live stream into an interactive game. When a viewer sends a gift, an animated die is rolled on screen and the result picks a dare for the streamer, with bigger numbers giving bigger challenges.

Built with AI-assisted development (C#, compiled with Mono).

## Features

- **Live connection by room number:** connects straight to a Bilibili live room's chat over WebSocket, with no developer key or identity code. Handles authentication, heartbeats and zlib/brotli-compressed message packets.
- **Event handling:** parses danmaku (`DANMU_MSG`), gifts (including the newer `SEND_GIFT_V2` format), Super Chats and guard purchases. Each gift triggers exactly one roll, and rolls are queued when many viewers send gifts at once.
- **Two display modes:**
  - a transparent, always-on-top desktop overlay drawn natively in C#, which can be dragged, resized with the scroll wheel and locked with click-through, so streaming software can capture it;
  - an OBS browser source served from a small local web server.
- **Editable content:** dares live in a plain-text file (`dice.txt`) with 6 tiers, one per dice face, and reload without a restart.
- **Diagnostics and privacy:** network modes (auto, direct, system proxy), a copyable diagnostics report, and automatic redaction of login credentials in logs.
- **Self-test:** a built-in automated test suite covering protocol parsing, signing, queueing and the local server (`DiceDare.exe --self-test`).

## Project structure

| File | Purpose |
|---|---|
| `src/Bili.cs` | Bilibili live-chat client: WebSocket connection, packet decoding, gift and message parsing |
| `src/Game.cs` | Game logic: dice rolls, dare tiers, queueing, settings, logging |
| `src/Desktop.cs` | Native transparent desktop overlay |
| `src/UI.cs` | Control panel (Windows Forms) |
| `src/QrCode.cs` | QR code generation for optional scan-to-login |
| `src/SelfTest.cs` | Automated self-test suite |
| `src/overlay.html` | OBS browser-source animation |
| `src/dice.txt` | Dare list, editable |

## Build

Requires Mono (`apt install mono-devel` on Linux):

```sh
cd src
sh build.sh DiceDare.exe
mono DiceDare.exe --self-test
```

The output `DiceDare.exe` runs on Windows 10/11.

## Usage

1. Run `DiceDare.exe`, enter your live room number and click Connect.
2. Choose which gift triggers a roll (default: 人气票) and save.
3. Place the transparent die on the desktop, or add the overlay URL as an OBS browser source (1000 × 700).

A full user guide in Chinese is in [`docs/user-guide-zh.html`](docs/user-guide-zh.html).

## Credits

The UI font is ZCOOL KuaiLe, used under the SIL Open Font License (`src/ZCOOL-KuaiLe-OFL.txt`).
