# Rova project status: Android and Windows

Code state as of 10 November 2026.

**Marks:** "Verified" means it was seen working on a real device or covered by an automated test.
"Built" means it compiles, but nobody has confirmed it in use.

| Platform | Stage | Run on real hardware? |
|---|---|---|
| Android | Beta, partly verified | Yes (Samsung SM-A166P, Android 16) |
| Windows | Early alpha | **No.** Compiled on a Mac, never run on Windows |
| RovaLink protocol (v3) | Stable | Automated tests across Swift, Kotlin and C# |

## Features

| Feature | Android | Windows |
| --- | --- | --- |
| Local chat on the device | Verified (SmolLM test model) | Built; chat code tested on a Mac |
| Download and delete models | Verified | Built; manager tested on a Mac |
| Memory-fit badges | Verified | Built |
| Custom Ollama server address | No | Built |
| Apple on-device model | Not applicable | Not applicable |
| Dictation and spoken replies | Built | Spoken replies only |
| Photo questions or photo text | Built (text) | No |
| "Hey Rova" | Built | No |
| Pet | Verified | No |
| Floating pet over other apps | Verified | No |
| Chat history with retention | Built | No |
| Alarms and timers | Timer verified, alarm built | No |
| Reminders and calendar | Built | No |
| Live Activity / ongoing notification | Built | Not applicable |
| Computer agent (automation) | Controls computer: built | **Not built** |
| Web search for the phone | Built | **Not built** |

## Computer connection (RovaLink)

| Item | State |
|---|---|
| QR pairing, TLS 1.3 with pinned certificate | Verified (iPhone and Android with Mac) |
| Address hints in the QR, capability list | Automated tests only. The iPhone app ignores both |
| Mac chat from the phone | Connection confirmed; individual screens only partly checked |
| Live view of the screen (about 1 frame per second) | Built |
| Tasks: stop, delete, clear | Automated tests |
| Phone controls the computer (off by default, owner switches it on) | Gate tested; real agent runs not tested |
| iPhone with Windows | Protocol tested with the iPhone's code; no real devices |
| Android with Windows | Protocol tested; no real devices |

## Pending work

### Android
- Test the recommended Qwen2.5 0.5B model, alarms, reminders, calendar, "Hey Rova", dictation and photo text.
- Re-test the computer screens after the redesign.
- Signed release build (only a debug APK exists).

### Windows
- First run and testing on a real Windows PC (window, discovery, firewall prompt, screen sharing).
- The computer agent (UI Automation, mouse and keyboard, screenshots).
- Web search, dictation, "Hey Rova", pet, chat history, local memory.
- Installer and code signing.

### Both
- "Allow this phone?" approval and a list of paired devices.
- Pairing that survives a restart (today a session lasts one hour).
- Release builds, signing, installers and automatic builds (CI).
- A licence file. The repository is public and has none yet.
- Tamil support on phones.
