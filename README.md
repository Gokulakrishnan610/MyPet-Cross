<div align="center">
  <img src="docs/images/icon.png" alt="Rova icon" width="140" />

  # ✨ Rova for Android and Windows

  ### The same local-first agent as Mac Rova, on your phone and your PC
  *One planner, three platforms, every phone pairs with every computer.*

[![Android](https://img.shields.io/badge/Android-10%2B%20arm64-3DDC84.svg)](#-setup--development-guide)
[![Windows](https://img.shields.io/badge/Windows-10%2B%20x64-0078D4.svg)](#-setup--development-guide)
[![Kotlin](https://img.shields.io/badge/Kotlin-2.1-purple.svg)](https://kotlinlang.org)
[![.NET](https://img.shields.io/badge/.NET-9%20%2B%20WPF-512BD4.svg)](https://dotnet.microsoft.com)
[![Protocol](https://img.shields.io/badge/RovaLink-v3%20%C2%B7%20TLS%201.3-red.svg)](Protocol/ROVALINK.md)
[![Version](https://img.shields.io/badge/Version-Android%200.3%20%C2%B7%20Windows%200.2-yellow.svg)](#)

<img src="docs/images/pets.png" width="560" alt="Ember the sunset cat and Pip the cloud dragon">

**Android:** beta · **Windows:** built and tested on a Mac, not yet run on a PC · [Full status](docs/STATUS.md) · [Mac and iPhone](https://github.com/Gokulakrishnan610/MyPet-Apple)


</div>

> **🏷️ Formerly NOVA.** This project was called **NOVA** until December 2026. Several other apps and AI assistants already use that name, so it was renamed **Rova**, from *rover*: the explorer that goes out and does the work for you. Commits before the rename still say NOVA, NovaLink and `dev.nova`. They are the same project.
>
> **Coming from a NOVA build?** On Windows, the first launch moves `%APPDATA%\NOVA` and the downloaded models in `%LOCALAPPDATA%\NOVA` to the new `Rova` folders. On Android, Rova installs as a new app (`dev.rova.android`) beside the old one, so pair it with your computer again. The wake word is now **“Hey Rova”**, and the protocol is now RovaLink (`_rovalink._tcp`), so update the phone and the computer together.

---

## 📖 Table of Contents

1. [🌟 Executive Summary](#-executive-summary)
2. [🎯 Feature Parity with Mac Rova](#-feature-parity-with-mac-rova)
3. [🏗 System Architecture](#-system-architecture)
4. [🧠 The Shared Agent Core](#-the-shared-agent-core)
5. [🪟 Windows Agent](#-windows-agent)
6. [🤖 Android Agent](#-android-agent)
7. [☀️ Everyday Helpers](#️-everyday-helpers)
8. [📦 On-device Models (Android)](#-on-device-models-android)
9. [🔗 Works with Every Rova App](#-works-with-every-rova-app)
10. [🔐 Security, Privacy & Approval Model](#-security-privacy--approval-model)
11. [📸 Screenshots](#-screenshots)
12. [🧪 Testing](#-testing)
13. [🛠 Setup & Development Guide](#-setup--development-guide)
14. [🧩 File-by-File Reference](#-file-by-file-reference)
15. [⚠️ Known Limitations](#️-known-limitations)
16. [🗺 Roadmap](#-roadmap)
17. [📚 Built With](#-built-with)

---

## 🌟 Executive Summary

**Rova** is a personal assistant that plans a request into steps and carries them out with your approval, using models that run on your own device. This repository holds the **Android** and **Windows** apps. They share Rova's planner with the Mac app, so the same sentence (*"remind me to call amma at 6:30 pm"*, *"tell me when AirPods Pro drop below 20k"*, *"youtube la believer song podu"*) is understood the same way everywhere.

- **Windows** gets the full desktop agent: built-in skills, a step-by-step agent that operates apps through UI Automation, files and PowerShell with Allow/Deny, memory, your own skills, MCP servers, schedules, price and page alerts, screen help through Windows OCR, and a secure box for passwords. A paired phone can drive it.
- **Android** gets the same planner with phone tools: real alarms, timers and calendar events, opening apps, YouTube, web and news answers, prices, weather, volume, flashlight and battery, a morning briefing notification, clipboard actions, PDF and Word questions, memory and skills. Reminders and watches keep running in the background.

Everything is local by default. The C# core is tested on a Mac against the same local models as Mac Rova.

---

## 🎯 Feature Parity with Mac Rova

| Feature | Mac | Windows | Android |
|---|:---:|:---:|:---:|
| Quick rule planning, Tamil-English phrasing | ✅ | ✅ | ✅ |
| Extended model planning (up to 10 steps) | ✅ | ✅ | — (rules only; phone models are small) |
| Parallel sub-agents sized to memory, reviewer with lessons | ✅ | ✅ | — |
| Step-by-step computer agent | ✅ Accessibility | ✅ UI Automation | — |
| Built-in skills: YouTube, prices, web and news answers, apps, sites | ✅ | ✅ | ✅ |
| Files and Terminal with approval and undo | ✅ zsh | ✅ PowerShell | — |
| Long-term memory and daily logs | ✅ | ✅ | ✅ |
| User skills (`SKILL.md`) and save-as-skill | ✅ | ✅ | ✅ |
| MCP servers and one-click presets | ✅ | ✅ | — |
| Reminders, repeating requests, price and page watches | ✅ | ✅ | ✅ background |
| Morning briefing and weekly summary | ✅ | ✅ | ✅ |
| Calendar | ✅ read and add | ✅ add via `.ics`, opens calendar | ✅ read and add |
| Clipboard actions (translate, fix, summarise, reply) | ✅ | ✅ | ✅ |
| Screen help | ✅ ⌥⇧Space | ✅ Ctrl+Alt+Shift+Space | — |
| PDF, Word and text questions | ✅ | ✅ | ✅ |
| Coding project mode | ✅ | ✅ | — |
| Downloads clean-up with undo | ✅ | ✅ | — |
| Resume an unfinished task | ✅ | ✅ | — |
| Retry a declined reply with another model | ✅ | ✅ | — |
| Device controls | ✅ | ✅ volume, dark mode, battery, Wi-Fi, lock, disk | ✅ volume, flashlight, battery, Wi-Fi panel |
| Secure credential box | ✅ | ✅ | — (phone tools never type) |
| Phone can drive the computer's agent | ✅ | ✅ | — |

---

## 🏗 System Architecture

```mermaid
graph TD
    subgraph Windows [Windows app · .NET 9 + WPF]
        WUI[Window: Chat · Agent · Everyday · Models · Connect]
        Core[Rova.Core.Agent: planner, runner, agent loop, tools]
        WP[WindowsPlatform: UI Automation, SendInput, OCR, audio, PowerShell, dialogs]
        Host[LinkHost: RovaLink server]
        Ollama[(Ollama · 127.0.0.1:11435)]
        WUI --> Core --> WP
        Core --> Ollama
        Host --> Core
    end

    subgraph Android [Android app · Kotlin + Compose]
        AUI[Chat · Settings · Models]
        KCore[core: dev.rova.agent planner, time parser, watches, memory]
        Agent[PhoneAgent: intents, web, device, documents]
        LLM[MediaPipe on-device model]
        Work[WorkManager: reminders and watches]
        AUI --> Agent --> KCore
        Agent --> LLM
        Agent --> Work
    end

    Phone[Any Rova phone] <-->|RovaLink v3 · TLS 1.3 · pinned| Host
```

| Layer | Windows | Android |
|---|---|---|
| UI | WPF window with five tabs, toast cards, prompts | Jetpack Compose chat, settings, models |
| Planner | `Rova.Core.Agent.TaskPlanner` (rules + model plans) | `dev.rova.agent.TaskPlanner` (rules) |
| Execution | `TaskRunner`, `LocalAgent` | `PhoneAgent` |
| Tools | `CoreTools` + `WindowsPlatform` | Intents, `Web`, `Documents`, device managers |
| Models | Ollama (same server design as Mac Rova) | MediaPipe LLM Inference with downloaded models |
| Background | 15-second scheduler while open | WorkManager every 15 minutes, notifications |

---

## 🧠 The Shared Agent Core

Both apps reuse Mac Rova's design, ported line by line so behaviour matches:

| Piece | What it does |
|---|---|
| **Planner** | Splits on "and then", "after that", ";" and new action verbs. Rules classify YouTube, prices, web, apps, timers, reminders, schedules, device controls, briefing, calendar, watches, clipboard, screen, documents, skills and resume. |
| **Time parser** | "in 10 minutes", "at 6:30 pm", "tomorrow at 9am", "on friday at 3pm", "every 2 hours", "every day at 8:00", "daily 7am". |
| **Watches** | "tell me when X drops below 20k on flipkart" → product, store, target and a 6-hour check; "tell me when example.com changes" → hourly page check. |
| **Secrets** | Passwords, codes and card numbers are replaced with •••• before any model, log or history. Memory and schedules refuse them. |
| **Memory** | `MEMORY.md` facts, a daily log per day, lessons, and repeated-request counts. |
| **Skills** | Folders with `SKILL.md` (`name`, `description`, steps), matched to requests by shared words. |
| **Declined replies** | Detects "I'm sorry, but I can't…" and "I understand… however, I must…" and retries with an installed open model (Windows). |

---

## 🪟 Windows Agent

**Skills and planning** — Quick plans run instantly; complex requests are planned by the local model (structured JSON output, up to 10 steps). Independent web and price lookups run in parallel on 16 GB+ PCs, and a reviewer checks multi-step results, fills one gap and saves a lesson.

**Step-by-step agent** — One JSON decision per turn with a schema-limited tool list, a repeat guard, an action budget sized to the model (16 / 24 / 30), and long results saved to files.

| Tool group | Tools | Approval |
|---|---|---|
| Screen and input | `ui`, `press`, `click`, `type`, `key`, `scroll`, `screenshot`, `ocr`, `apps`, `frontmost`, `wait` | Press, click, type and key ask first |
| Apps and web | `open_app` (Start-menu search), `open_url`, `search`, `web_search`, `web_read`, clipboard, `notify` | — |
| Files and PowerShell | `read_file` (PDF, Word, text), `list_dir`, `find_files`, `write_file`, `edit_file`, `undo_edit`, `shell` | Writes, edits, undo and commands ask |
| Memory, skills, time | `remember`, `recall`, `forget`, `skill`, `schedule`, `remind`, `schedules`, `unschedule`, `now`, `weather` | — |
| Documents and project | `doc_search`, `project_info` | — |
| Computer | `system` (volume via Core Audio, mute, dark/light, battery, Wi-Fi, lock, disk), `say`, `ask`, `confirm` | Lock asks |
| MCP | `mcp_tools`, `mcp "server.tool" {json}` | Each call asks unless pre-approved |

**Passwords** — When the focused field is a password box (UI Automation `IsPassword`) or the text looks like a secret, Rova shows a password prompt and types the value directly; the model only learns "credential filled".

**Screen help** — Ctrl+Alt+Shift+Space (or "what's on my screen?") renders the window behind Rova with `PrintWindow`, reads it with Windows' built-in OCR or UI Automation, and explains it.

**Phone control** — "Allow my phone to control this computer" lets a paired phone send agent requests; every click, command and file change still asks on the PC.

---

## 🤖 Android Agent

Exact actions run first through the existing parser (real Clock alarms and timers, calendar events and schedule). Everything else is planned by the shared Kotlin rules:

| Request | Phone tool |
|---|---|
| "play believer on youtube", "youtube la believer song podu" | Finds the first video and opens it in YouTube |
| "open whatsapp", "open github.com" | Launches the app by its label, or the browser |
| "price of airpods pro on amazon", "compare iphone 16" | Reads store results; opens them in the browser if the store limits checks |
| "latest news about the Chennai metro", "look up …" | Dated Google News headlines or web sources, summarised by the on-device model |
| "set volume to 40", "turn on the flashlight", "what's my battery?", "wifi" | AudioManager, CameraManager torch, BatteryManager, Wi-Fi panel |
| "remember that …", "save that as a skill" | Memory and skills in the app's private folder |
| "remind me to … in 20 minutes", "every day at 8am, …" | Background job with a notification; a scheduled request opens Rova ready to run |
| "tell me when … drops below 20k" | Background price or page check with an alert |
| "morning briefing" (or a daily notification in Settings) | Weather, today's calendar, reminders and headlines |
| Copy text, then "translate this to tamil", "summarise this" | Clipboard, with results copied back |
| 📎 Attach a PDF, Word or text file, then ask | Text extraction and passage ranking, answered by the on-device model |
| "weekly summary" | Requests by day from the daily logs |
| "Hey Rova" (Settings → Listen for "Hey Rova") | Background listening with a notification. A short tone means it heard you; for 10 seconds after that, and after each spoken reply, a follow-up needs no wake word. Every recognition guess is checked, and "He Rova", "Hey Rover" or "Herova" also count |

---

## ☀️ Everyday Helpers

Settings on both apps hold the options: weather city, news topics, a daily briefing time, copying results back to the clipboard, and (Windows) the coding project folder, clean-up age and the faster model for short questions.

---

## 📦 On-device Models (Android)

Android downloads these from Hugging Face, resumes interrupted downloads and verifies a SHA-256 checksum.

| Model | Download | Licence | Notes |
|---|---:|---|---|
| Qwen2.5 0.5B | 547 MB | Apache 2.0 | Recommended first choice |
| Qwen2.5 1.5B | 1.60 GB | Apache 2.0 | Better answers, needs more memory |
| TinyLlama 1.1B | 1.15 GB | Apache 2.0 | Small general chat |
| SmolLM 135M | 167 MB | Apache 2.0 | Tiny test model |

Windows uses Ollama with the same suggestions and automatic choice as Mac Rova (for example `qwen3:4b-instruct` for planning, `qwen2.5-coder` for code, a Dolphin model for declined replies).

---

## 🔗 Works with Every Rova App

```mermaid
flowchart LR
  A[Android] <--> M[Mac]
  A <--> W[Windows]
  I[iPhone] <--> M
  I <--> W
```

All four speak **RovaLink v3**: one request and one reply per TLS 1.3 connection, a certificate pinned by the pairing code, and local-network discovery. The QR code also carries private network addresses for Wi-Fi that blocks discovery. Full specification: [Protocol/ROVALINK.md](Protocol/ROVALINK.md).

---

## 🔐 Security, Privacy & Approval Model

| Concern | Protection |
|---|---|
| Outward actions on Windows | Clicks, typing, key presses, commands, file writes, edits, undo, lock and MCP calls show Allow/Deny with the exact content |
| Passwords | Hidden from every model; Windows types them from a password prompt; phone tools never type into other apps |
| Sensitive files | Key, credential and cookie stores are blocked for file tools |
| Prompt injection | Page text, files and tool results are labelled untrusted data |
| Local data | Memory, logs, skills and schedules stay in `%APPDATA%\Rova` or the Android app's private storage |
| Network | Weather sends only the city, news only the search words, store checks only the product name |
| Phone link | TLS 1.3, pinned certificate, 256-bit secret, one-hour sessions, control off until the computer's owner enables it |

---

## 📸 Screenshots

Taken on a Samsung SM-A166P with Android 16, before this version's agent features.

<table>
  <tr>
    <td align="center" width="33%"><img src="docs/images/android-timer.png" alt="A timer set from chat"><br><sub><b>Actions:</b> a timer set from chat</sub></td>
    <td align="center" width="33%"><img src="docs/images/android-floating-pet.png" alt="The pet floating over the Clock app"><br><sub><b>Floating pet</b> over the Clock app</sub></td>
    <td align="center" width="33%"><img src="docs/images/android-chat.png" alt="On-device chat"><br><sub><b>On-device chat</b> with a tiny test model</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/images/android-models.png" alt="Model list"><br><sub><b>Models:</b> storage and memory-fit badges</sub></td>
    <td align="center"><img src="docs/images/android-download.png" alt="A downloaded model"><br><sub><b>Downloaded</b> and checked</sub></td>
    <td align="center"><img src="docs/images/android-settings.png" alt="Settings"><br><sub><b>Settings:</b> history, alarms and computer connection</sub></td>
  </tr>
</table>

<sub>No Windows screenshots yet: the app has been built and tested on a Mac but not run on a Windows PC.</sub>

---

## 🧪 Testing

| Check | Command | Covers |
|---|---|---|
| Windows core | `cd Windows && dotnet test tests/Rova.Core.Tests` | 59 tests: protocol, TLS loopback, Ollama, planner rules, time parsing, schedules, watches, memory, skills, clean-up and undo, file undo, declined replies, model choice, documents, and **live runs** against a local Ollama when one is reachable |
| Android core | `cd Android && ./gradlew :core:test` | Protocol golden files and interop, plus 15 agent tests: planner, time parsing, watches, schedules, memory, skills, weekly summary, passages, secrets, declined replies |
| All platforms | `./tools/run-all-tests.sh` (on a Mac, with `MyPet-Apple` cloned alongside) | C#, Kotlin and Swift against each other |

Live Windows-core runs (6 December 2026, `qwen3:4b-instruct` on a Mac): memory saved and recalled, a reminder scheduled, battery read, Spanish clipboard text translated and copied back, a screen error explained, and a two-step task resumed from step 2.

| Phone code | Computer code | Result |
|---|---|---|
| Android | Mac | Passes |
| Android | Windows | Passes |
| Windows client | Mac | Passes |
| iPhone | Windows | Passes |

---

## 🛠 Setup & Development Guide

```bash
git clone https://github.com/Gokulakrishnan610/MyPet-Cross.git
cd MyPet-Cross
```

**Android** — Android SDK 36, JDK 17, a phone with Android 10+ (arm64).

```bash
cd Android
./gradlew :app:assembleDebug
adb install -r app/build/outputs/apk/debug/app-debug.apk
```

Open **Settings → On-device models**, download a model, and try "timer for 1 minute" or "morning briefing".

**Windows** — .NET 9 SDK (builds on a Mac too). Running needs Windows 10+ and [Ollama](https://ollama.com).

```bash
cd Windows
dotnet publish src/Rova.Windows -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o dist/win-x64
```

On first launch Rova recommends a model for the PC's memory and offers to download it. Shortcuts: **Ctrl+Alt+Space** opens Rova, **Ctrl+Alt+Shift+Space** explains the front window.

**Pairing** — Same Wi-Fi → on the computer, Connect → **Start Sharing** → on the phone, **Computer Connection → Scan QR code**.

---

## 🧩 File-by-File Reference

### Windows (`Windows/src`)

| File | Responsibility |
|---|---|
| `Rova.Core/Agent/TaskPlanner.cs` | Splitting, rules, model plans |
| `Rova.Core/Agent/TaskRunner.cs` | Step execution, parallel batches, reviewer, resume, declined-reply retry, model choice |
| `Rova.Core/Agent/LocalAgent.cs` | JSON-decision agent loop with guards and result offloading |
| `Rova.Core/Agent/CoreTools.cs` | Files, PowerShell, memory, skills, schedules, documents, web, MCP |
| `Rova.Core/Agent/Web.cs` | Search, page reading, store prices, headlines, weather, watches |
| `Rova.Core/Agent/Everyday.cs` | Weekly summary, clean-up, project mode, documents, briefing |
| `Rova.Core/Agent/Memory.cs` · `Schedules.cs` · `Mcp.cs` · `Credentials.cs` · `LocalModels.cs` | Memory, skills, resume state, undo; schedules and time parsing; MCP client and presets; secrets; Ollama calls |
| `Rova.Windows/WindowsPlatform.cs` | UI Automation, SendInput, OCR, Core Audio, dialogs, toasts, PowerShell |
| `Rova.Windows/MainWindow.xaml(.cs)` | Chat with live steps, Agent and Everyday tabs, scheduler, hotkeys, first run, phone link |
| `Rova.Core/LinkHost.cs` · `RovaTls.cs` · `Ollama/*` | RovaLink server, TLS 1.3, model runtime and manager |

### Android (`Android`)

| File | Responsibility |
|---|---|
| `core/src/main/kotlin/dev/rova/agent/Planner.kt` | Secrets, step types, rules, declined-reply detection |
| `core/src/main/kotlin/dev/rova/agent/Everyday.kt` | Time parser, watches, schedule store, memory, skills, weekly summary, passages |
| `app/.../agent/PhoneAgent.kt` | Phone tools, web, documents, background jobs, notifications |
| `app/.../PhoneAssistant.kt` | Exact actions first, then the agent; streaming chat; documents |
| `app/.../tools/PhoneTools.kt` | Alarms, timers, reminders, calendar events and schedule |
| `app/.../ui/*` | Chat with attach button, Settings with Everyday section, models, connection |

---

## ⚠️ Known Limitations

- **Windows has not run on a real PC yet.** It builds, publishes as a single `Rova.exe`, and its core passes 59 tests on a Mac, but the window, UI Automation, OCR, audio and hotkeys need a first run on Windows.
- **The new Android agent features have not been tried on a phone yet.** They build and their core logic passes unit tests.
- Android plans with rules only, and the phone models are small, so long multi-part requests are better sent to a paired computer.
- Stores can limit automated price checks; Rova then opens the results in the browser.
- Android cannot read other apps' screens without an accessibility service, which this version does not include.

---

## 🗺 Roadmap

- First run of the Windows app on a PC, then screenshots and an installer.
- Device testing of the Android agent, and a signed release build.
- Android: accessibility-based screen help, extended planning through a paired computer, MCP over HTTP.
- Both: paired-device approval, pairing that survives a restart, Tamil on phones.

---

## 📚 Built With

| Platform | Technology |
|---|---|
| Android | Kotlin, Jetpack Compose, MediaPipe LLM Inference, WorkManager, PdfBox-Android, CameraX, ML Kit, kotlinx |
| Windows | .NET 9, WPF, UI Automation, Windows.Media.Ocr, Core Audio, System.Speech, PdfPig, BouncyCastle (TLS 1.3), QRCoder, Makaretu mDNS, Ollama |
| Services | Open-Meteo weather, Google News RSS, DuckDuckGo HTML search, Model Context Protocol servers |

**Licence:** this repository does not have a licence file yet.

<div align="center">

Made by **Gokulakrishnan**

</div>
