# Ex Libris for Windows

C#, WinUI 3, .NET 10. Solution: `ExLibris.Windows.sln`.

## Build and test

```
dotnet build ExLibris.App
dotnet test ExLibris.Tests
```

## Release

1. Raise `<Version>` in `ExLibris.App/ExLibris.App.csproj`.
2. `powershell -ExecutionPolicy Bypass -File build-release.ps1 -Notes "What's new"`
   (needs Inno Setup 6: `winget install JRSoftware.InnoSetup`).
3. Upload `dist/upload/windows/ExLibris-Setup-<version>-x64.exe`, then `setup-x64.json`, to
   `https://lyfa.in/updates/exlibris/windows/`.

- Signing key: `%USERPROFILE%\.exlibris-release` (never in the repository). Public key:
  `ExLibris.App/Services/UpdateConfig.cs`. Tool: `Tools/ReleaseSigner`.
- `Installer/ExLibris.iss` and the `.ps1` files must stay plain ASCII. Never change the AppId.
- After changing trimming settings or adding a library, try every page, playback, the reader and
  Check for Updates in a published build.
- Test feed: set `EXLIBRIS_UPDATE_FEED` to another `setup-x64.json`.
- Test switches (`--page=`, `--admin=`, `--open-first`, `--play`, `--mute`, `--no-progress`, `--snapshot=` and
  others in `Helpers/TestHooks.cs` callers) work in Debug builds, and in Release builds only with
  `EXLIBRIS_TEST_HOOKS=1`.

## Data

`%LOCALAPPDATA%\ExLibris`: settings, cached server answers, downloads, bookmarks, logs.
Sign-in: Windows Credential Locker.
