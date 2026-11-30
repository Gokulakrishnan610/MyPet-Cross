# NOVA for Android and Windows

The Android and Windows versions of NOVA. All NOVA apps speak the same protocol (NovaLink v3), so any phone
can pair with any computer.

**Where things stand and what is pending: [docs/STATUS.md](docs/STATUS.md)**

The Mac and iPhone apps are in [MyPet-Apple](https://github.com/Gokulakrishnan610/MyPet-Apple).

## Folders

| Folder | Contents |
|---|---|
| `Android/` | Android app (Kotlin): `core/` protocol library and `app/` |
| `Windows/` | Windows app (C#): `Nova.Core`, `Nova.Windows` (WPF), tests |
| `Protocol/` | NovaLink v3 specification and golden test files |
| `tools/` | Test runner, reference hosts, pet and icon renderers |
| `Assets/` | Pet animation frames |

## Build

| Platform | Needs | Command (from the repository root) |
|---|---|---|
| Android | Android SDK 36, JDK 17, Android 10 or later | `cd Android && ./gradlew :app:assembleDebug` |
| Windows | .NET 9 SDK (builds on a Mac too), Windows 10 or later to run | `cd Windows && dotnet publish src/Nova.Windows -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o dist/win-x64` |

## Test

- Android: `cd Android && ./gradlew :core:test :app:testDebugUnitTest`
- Windows core: `cd Windows && dotnet test tests/Nova.Core.Tests`
- Against the Mac and iPhone code (on a Mac): clone `MyPet-Apple` next to this repository, then run `./tools/run-all-tests.sh`

The pet renderers in `tools/` also read `Shared/Pet.swift` from `MyPet-Apple`.
