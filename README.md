<p align="center"><img src="docs/images/icon.png" width="128" alt="NOVA icon"></p>

<h1 align="center">NOVA for Android and Windows</h1>

<p align="center">An assistant that runs models on your own phone and computer,<br>with a pet that follows you around.</p>

<p align="center"><img src="docs/images/pets.png" width="640" alt="Ember the sunset cat and Pip the cloud dragon, resting, jumping and typing"></p>

<p align="center">
  <b>Android:</b> beta &nbsp;·&nbsp; <b>Windows:</b> early alpha, not yet run on a PC &nbsp;·&nbsp;
  <a href="docs/STATUS.md">Full status</a> &nbsp;·&nbsp;
  <a href="https://github.com/Gokulakrishnan610/MyPet-Apple">Mac and iPhone</a>
</p>

## Contents

- [Overview](#overview)
- [Screenshots](#screenshots)
- [Features](#features)
- [On-device models](#on-device-models)
- [Works with every NOVA app](#works-with-every-nova-app)
- [Getting started](#getting-started)
- [Privacy and safety](#privacy-and-safety)
- [Testing](#testing)
- [Project structure](#project-structure)
- [Status and roadmap](#status-and-roadmap)
- [Built with](#built-with)

## Overview

The **Android app** chats with a model downloaded to the phone, sets real alarms and timers, adds calendar events,
listens for “Hey Nova”, floats the pet over other apps, and controls a computer running NOVA.

The **Windows app** is the computer side: it runs models through Ollama and accepts work from a paired phone.

## Screenshots

Taken on a Samsung SM-A166P with Android 16.

<table>
  <tr>
    <td align="center" width="33%"><img src="docs/images/android-timer.png" alt="A timer set from chat"><br><sub><b>Actions:</b> a timer set from chat, with a tick showing it happened</sub></td>
    <td align="center" width="33%"><img src="docs/images/android-floating-pet.png" alt="The pet floating over the Clock app"><br><sub><b>Floating pet</b> over the Clock app, where NOVA's timer is running</sub></td>
    <td align="center" width="33%"><img src="docs/images/android-chat.png" alt="On-device chat"><br><sub><b>On-device chat</b> with SmolLM 135M, a tiny test model whose facts are unreliable</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/images/android-models.png" alt="Model list"><br><sub><b>Models:</b> storage and memory-fit badges</sub></td>
    <td align="center"><img src="docs/images/android-download.png" alt="A downloaded model"><br><sub><b>Downloaded</b> and checked, ready to use or delete</sub></td>
    <td align="center"><img src="docs/images/android-settings.png" alt="Settings"><br><sub><b>Settings:</b> history, alarms and computer connection</sub></td>
  </tr>
</table>

<sub>There are no Windows screenshots because the app has not been run on Windows yet.</sub>

## Features

### Android

| Area | What it does |
|---|---|
| **Chat on the phone** | Downloadable open models, streaming replies, creativity and local memory |
| **Actions without a model** | “Set an alarm for 6:30 am”, “timer for 10 minutes”, “remind me to call Amma at 5 pm”, calendar events and schedule |
| **Clock app** | Alarms and timers are real system ones, so you can see and edit them |
| **Input and output** | Dictation, text from photos, spoken replies with a choice of voice |
| **“Hey Nova”** | Background listening with a notification and a Stop button |
| **Pet** | Ember or Pip, inside the app or floating over other apps |
| **History** | Kept on the phone for as long as you choose |
| **Computer remote** | QR pairing, chat, search, agent, live screen, tasks and the computer's models |
| **Android extras** | App shortcuts, share text to NOVA, edge-to-edge light and dark themes |

### Windows

| Area | State |
|---|---|
| QR pairing, task queue, live screen sharing | Built |
| Streaming chat with Ollama models, spoken replies | Built |
| Model download, delete, add by name, memory-fit badges, custom server | Built |
| Agent, web search, dictation, “Hey Nova”, pet | **Not built** |

“Built” means it compiles. The shared core is tested, but the window itself has never run on Windows.

## On-device models

Android downloads these from Hugging Face, resumes interrupted downloads and verifies a SHA-256 checksum.

| Model | Download | Licence | Notes |
|---|---:|---|---|
| Qwen2.5 0.5B | 547 MB | Apache 2.0 | Recommended first choice |
| Qwen2.5 1.5B | 1.60 GB | Apache 2.0 | Better answers, needs more memory |
| TinyLlama 1.1B | 1.15 GB | Apache 2.0 | Small general chat |
| SmolLM 135M | 167 MB | Apache 2.0 | Tiny test model |

Only SmolLM has been run on a device so far.

## Works with every NOVA app

```mermaid
flowchart LR
  A[Android] <--> M[Mac]
  A <--> W[Windows]
  I[iPhone] <--> M
  I <--> W
```

All four speak **NovaLink v3**: one request and one reply per TLS 1.3 connection, a certificate pinned by the
pairing code, and local-network discovery. The QR code also carries private network addresses for Wi-Fi that
blocks discovery. Full specification: [Protocol/NOVALINK.md](Protocol/NOVALINK.md).

## Getting started

```bash
git clone https://github.com/Gokulakrishnan610/MyPet-Cross.git
cd MyPet-Cross
```

### Android

Needs Android SDK 36, JDK 17 and a phone with Android 10 or later (arm64).

```bash
cd Android
./gradlew :app:assembleDebug
adb install -r app/build/outputs/apk/debug/app-debug.apk
```

Then open **Settings → On-device models**, download a model, and try “timer for 1 minute”.

### Windows

Needs the .NET 9 SDK. It builds on a Mac as well as on Windows. Running it needs Windows 10 or later and
[Ollama](https://ollama.com).

```bash
cd Windows
dotnet publish src/Nova.Windows -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o dist/win-x64
```

### Pairing

1. Put the phone and computer on the same Wi-Fi.
2. On the computer open NOVA → Computer Connection → **Start Sharing**.
3. On the phone open **Computer Connection → Scan QR code**.

## Privacy and safety

- On-device chat, history and memory never leave the phone.
- The link accepts only the certificate in the pairing code and needs a 256-bit secret. Sessions last one hour.
- Only private network addresses are used from a scanned code.
- Remote control of a computer is off until its owner switches it on.
- The floating pet and background listening are opt-in, and Android shows when the microphone is in use.

## Testing

| Check | Command | Covers |
|---|---|---|
| Android | `cd Android && ./gradlew :core:test :app:testDebugUnitTest` | Protocol golden files, request parser |
| Windows core | `cd Windows && dotnet test tests/Nova.Core.Tests` | Protocol, TLS loopback, server addresses, model manager |
| All platforms | `./tools/run-all-tests.sh` (on a Mac, with `MyPet-Apple` cloned alongside) | C#, Kotlin and Swift against each other |

Cross-platform results:

| Phone code | Computer code | Result |
|---|---|---|
| Android | Mac | Passes |
| Android | Windows | Passes |
| Windows client | Mac | Passes |
| iPhone | Windows | Passes |

These are automated tests on one Mac. On real hardware, Android has connected to the Mac; no Windows PC has been used.

## Project structure

```
Android/    Kotlin app: core/ (protocol, no Android code) and app/ (Jetpack Compose)
Windows/    C#: Nova.Core (protocol, TLS, host, Ollama), Nova.Windows (WPF), tests
Protocol/   NovaLink specification and golden files
tools/      Test runner, reference hosts, pet and icon renderers
Assets/     Pet animation frames
docs/       Status and images
```

## Status and roadmap

See **[docs/STATUS.md](docs/STATUS.md)**. Next: run and test the Windows app on a PC, build the Windows agent,
finish device testing on Android, add an “Allow this phone?” approval, and publish signed releases.

## Built with

Android: Kotlin, Jetpack Compose, CameraX, ML Kit, MediaPipe LLM Inference, kotlinx.
Windows: .NET 9, WPF, BouncyCastle (TLS 1.3), QRCoder, Makaretu mDNS, Ollama.

**Licence:** this repository does not have a licence file yet.

Made by Gokulakrishnan.
