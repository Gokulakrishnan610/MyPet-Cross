# Unfinished work (Android and Windows)

Kept up to date so nothing is forgotten between tasks. The full feature status is in [STATUS.md](STATUS.md).
Mac and iPhone items are in [MyPet-Apple/docs/TODO.md](https://github.com/Gokulakrishnan610/MyPet-Apple/blob/main/docs/TODO.md).

Last updated: 6 December 2026.

## Where the code lives

| What | Where |
|---|---|
| Android, Windows, protocol (work here) | `~/Downloads/NOVA-Cross` |
| Mac and iPhone source (work here) | `~/Downloads/MyPet` |
| Published repos | [MyPet-Cross](https://github.com/Gokulakrishnan610/MyPet-Cross), [MyPet-Apple](https://github.com/Gokulakrishnan610/MyPet-Apple) |
| Publish command | `python3 ~/Downloads/publish-nova.py --push "message"` |

## Done recently (6 December 2026)

### Windows agent (Nova.Core.Agent + WindowsPlatform)
- [x] Planner ported from Mac NOVA: quick rules, Tamil-English, extended model plans
- [x] Runner: parallel lookups sized to memory, reviewer with lessons, resume, declined-reply retry, fast model, save-as-skill
- [x] Step-by-step agent with UI Automation, SendInput, Windows OCR, Core Audio, PowerShell; approvals; password prompt
- [x] Files with undo, memory, skills, schedules, price and page watches, briefing, weekly summary, clean-up, documents (PDF, Word), project mode, MCP presets
- [x] Window: chat with live steps, Agent and Everyday tabs, scheduler, Ctrl+Alt+Space and Ctrl+Alt+Shift+Space, first-run model suggestion, phone can drive the agent
- [x] 59 C# tests pass on a Mac, including live runs against local Ollama; `NOVA.exe` publishes

### Android agent (core dev.nova.agent + PhoneAgent)
- [x] Same planner rules, time parser, watches, memory, skills, weekly summary, passages in pure Kotlin (15 tests pass)
- [x] Phone tools: apps, YouTube, web and news answers, prices, weather, volume, flashlight, battery, Wi-Fi panel
- [x] Briefing notification, reminders and watches in the background (WorkManager), clipboard actions, PDF/Word/text questions
- [x] Settings → Everyday; attach button in chat; debug APK builds

## Not finished

### Android
- Test on the phone: Qwen2.5 0.5B, alarms, reminders, calendar, "Hey Nova", dictation, photo text
- Re-test the computer screens after the redesign
- SmolLM 135M was left installed on the test phone after testing
- Try the new agent features on a phone: briefing, watches, clipboard, documents, device controls
- Signed release build (only a debug APK exists)

### Windows
- First run on a real Windows PC: window, discovery, firewall prompt, screen sharing
- First real run of the new agent: UI Automation, OCR, audio, hotkeys, password prompt
- Dictation, "Hey Nova", pet, chat history
- Installer and code signing
- README screenshots once it runs

### Both
See "Pending work" in [STATUS.md](STATUS.md): paired-device approval, pairing that survives a restart,
release builds, licence file, Tamil on phones.
