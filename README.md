# Bubbly

A lightweight, single-executable Windows desktop overlay for instant private messaging and live reactions between two users (**User A** and **User B**) using Firebase Realtime Database.

## Features

- **Draggable Overlay Bubble**: Displays `image.png` directly on your desktop, stays above active windows, and remembers its position across restarts.
- **Hidden from Screen Capture**: Applies Windows `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` across all overlay windows, hiding it from screenshots, screen recordings, and screen shares (Zoom, Google Meet, Microsoft Teams, Discord, OBS).
- **Quick Compose Popover**: Click the bubble to check your buddy's live online/typing status, send text (`Enter`), or trigger color reactions (**👍**, **👎**, **❤️**).
- **Live Floating Reactions**: Rapid reaction taps animate smoothly upward from your buddy's bubble with gentle sway and fade-out, without blocking clicks (`WS_EX_TRANSPARENT`).
- **Backgroundless Incoming Text**: Incoming messages float cleanly above or below the bubble with outlined readable text, zero focus stealing (`WS_EX_NOACTIVATE`), configurable font size (`-` / `+` in Settings), and configurable auto-fade.
- **Real-Time Buddy Presence & Auto-Start**: Live green/grey status indicator (`Online` / `Offline` with last-seen time), offline last-message delivery on reconnect, and optional automatic launch on Windows startup.

## Requirements

- Windows 10 (version 2004+) or Windows 11 (uses built-in .NET Framework 4.8 — no extra runtime installation required).
- A free [Firebase Realtime Database](https://console.firebase.google.com/) project.

## Setup

### 1. Configure Firebase Realtime Database

1. Open the [Firebase Console](https://console.firebase.google.com/) and create a project (free Spark plan).
2. Navigate to **Build → Realtime Database → Create Database** and start in **locked mode**.
3. Copy your database URL (`https://<project>-default-rtdb.<region>.firebasedatabase.app` or `.firebaseio.com`).
4. In the **Rules** tab, paste the contents of [`firebase-rules.json`](firebase-rules.json) and click **Publish**.

### 2. Pair User A and User B

1. Run `dist\Bubbly.exe` on **User A's PC**.
2. Select **User A**, paste your Firebase Realtime Database URL, generate or enter a shared secret **Room Code**, click **Test Connection**, and click **Save & Connect**.
3. Click **Copy for Buddy** and share `Bubbly.exe` along with the URL and Room Code with **User B**.
4. Run `Bubbly.exe` on **User B's PC**, select **User B**, paste the same URL and Room Code, and click **Save & Connect**.

## Controls

- **Drag Bubble**: Move anywhere on screen (supports multi-monitor DPI scaling).
- **Left-Click Bubble**: Open or close the compose & reactions popover.
- **Right-Click Bubble / Tray Icon**: Access Settings, Show/Hide, Reset Position, or Exit.
- **`Ctrl + Alt + B`**: Toggle bubble visibility globally.
- **`Enter` / `Esc`**: Send message / close popover.

## Building from Source

Requires Visual Studio 2022 Build Tools (Roslyn C# compiler) and .NET Framework 4.8 targeting assemblies (included on Windows):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

Output executable: `dist\Bubbly.exe`

## Privacy & Security

- No Firebase URLs or room credentials are hardcoded in the repository; settings are stored locally per user at `%APPDATA%\Bubbly\config.json`.
- [`firebase-rules.json`](firebase-rules.json) disables root database reads/writes and restricts room access to validated payloads under `/rooms/$roomCode`.
