# RA Tracker Layout Manager

If the tracker helps your streams, you can support its development on [Ko-fi](https://ko-fi.com/lamarrhodes).

A RetroAchievements tracker for streamers. It follows the game you're playing and shows your progress,
unlocks and masteries on stream through OBS overlays.

## Install

### Windows

1. Download **`RATracker-Setup-<version>.exe`** from the [latest release](https://github.com/Colossus-Gaming/RA-Tracker/releases/latest).
2. Double-click it and follow the wizard. It asks where you want the app installed.

That's the whole install. The .NET runtime is bundled inside the installer, so you don't need the .NET SDK,
Visual Studio or a command line. Setup adds a Desktop icon and a Start Menu entry.

Windows may show a **"Windows protected your PC"** prompt, because the build isn't code-signed yet. Choose
**More info → Run anyway**.

**Where it installs.** The wizard suggests `%LOCALAPPDATA%\ColossusGaming.RATracker`. You can choose
anywhere your Windows account can write to, another drive included. The wizard refuses folders that need
administrator rights, such as `C:\Program Files`. The app updates itself without asking for administrator
rights, so in such a folder the install would work but every later update would quietly fail.

**Unattended install.** The installer accepts the usual Inno Setup switches:

```powershell
.\RATracker-Setup-<version>.exe /VERYSILENT /DIR="D:\Apps\RATracker"
```

**Updates.** The app updates itself. It checks the latest release on startup, downloads any update in the
background, and installs it the next time you close the app, so an update never restarts the app
mid-stream. When an update is waiting, a note shows in the header.

### The new app (preview): Windows, macOS and Linux

Each release also carries a preview of the app that will replace the Windows app on every platform. It
shows the overlays as pages for OBS **Browser** sources, so the same setup works on all three systems.
Download the file for your computer from the
[latest release](https://github.com/Colossus-Gaming/RA-Tracker/releases/latest):

| Your computer | The file ending in |
|---|---|
| Windows | `win-x64.zip` |
| Mac with Apple silicon (M1 or later) | `osx-arm64.tar.gz` |
| Mac with an Intel processor | `osx-x64.tar.gz` |
| Linux, 64-bit PC | `linux-x64.tar.gz` |

Unpack it and run `RATracker.App`. It isn't signed, so your system warns the first time; the
[User Guide](docs/USER_GUIDE.md#install) explains how to open it on each system. It doesn't update itself
yet: download it again from the next release.

It uses the Windows app's settings, including your username and key, so close one app before opening the
other.

### Release candidates

Every commit to `main` publishes a release candidate: a pre-release on the
[Releases page](https://github.com/Colossus-Gaming/RA-Tracker/releases), named like `v1.3.2-rc.4`, with the
same downloads as a release. Candidates are for trying what's coming before it's released. Only the newest is
kept. The Windows app updates to candidates only when **Include pre-releases (test builds)** is ticked in
the new app's General Settings; the two apps share that setting.

## Usage

1. Find your **Web API key** on the site's
   [settings page](https://retroachievements.org/settings?tab=applications). It isn't your password. In
   the new app, **Sign in** can fetch your username and key for you instead.
2. Enter your username and key, and press **Start**.
3. Play a game in an emulator signed in to RetroAchievements. The tracker follows the game your account
   played most recently, so it can take a few seconds to catch up.
4. Add the overlays to OBS:
   - **Windows app:** open them from **Overlay Windows** on the dashboard, and add each one in OBS as a
     **Window Capture**.
   - **New app:** copy each overlay's URL from the dashboard into an OBS **Browser** source.
5. Send a test alert from the alert settings to check it shows on stream.

The [User Guide](docs/USER_GUIDE.md) covers the rest for both apps:

- placing the overlays and changing how they look;
- alert videos and the layout editor;
- the language and other settings;
- stream labels;
- what to do when something goes wrong.

## Development

This section is only for working on the app itself. To use the app, install it from a release (see
Install above).

**Prerequisites:** the .NET 8 SDK. The WPF app and its tests need Windows. Everything else builds and runs
on macOS and Linux too: there, build the projects rather than the solution.

```powershell
dotnet restore
dotnet build
dotnet run --project "Retro Achievement Tracker.WPF/Retro Achievement Tracker.WPF.csproj"   # the Windows app
dotnet run --project RATracker.App                                                          # the new app
dotnet run --project RATracker.App -- --urls http://localhost:5000                          # ... with the overlay pages on another port
dotnet test RATracker.CrossPlatform.Tests
dotnet test RATracker.App.Tests
dotnet test "Retro Achievement Tracker.Tests/Retro Achievement Tracker.Tests.csproj" --filter "TestCategory!=Integration"
```

The WPF tests in the `Integration` category start the Windows app with your own settings
(`%APPDATA%\RATracker`), and it polls RetroAchievements with your saved key. The filter above leaves them
out.

Avalonia, which the new app uses, sends anonymous telemetry from its build tasks on every build unless the
`AVALONIA_TELEMETRY_OPTOUT` environment variable is `1`. CI sets it; set it yourself to opt out on your
machine. You don't need an Avalonia license to opt out.

### Credentials from the environment

Both apps can take the username and key from environment variables, which is handy for repeated testing.
When set, they override the saved settings and are never written to disk:

```powershell
$env:RA_USERNAME = "your-username"
$env:RA_API_KEY  = "your-web-api-key"   # RetroAchievements settings -> Applications
$env:RA_PASSWORD = "your-password"      # the Windows app only: its behind-the-scenes sign-in (v2 / Cloudflare)
```

### Tests

- `Retro Achievement Tracker.Tests`: the WPF view models and converters, and the Windows app driven
  through UI Automation (Windows only).
- `RATracker.CrossPlatform.Tests`: everything else, run by CI on Windows, macOS and Linux:
  - the core, the API clients, the credential protectors (DPAPI, macOS Keychain, Linux Secret Service, key
    file) and the stream-label files;
  - the overlay host end to end against a fake RetroAchievements (WireMock.Net, `Support/FakeRa.cs`):
    polling, unlocks, refocus, mastery, game switches, subsets, a refused key;
  - every overlay page in headless Chromium (Playwright). After a build, install the browser once with
    `pwsh RATracker.CrossPlatform.Tests/bin/Debug/net8.0/playwright.ps1 install chromium`. Without it these
    tests are skipped locally. CI sets `RATRACKER_EXPECT_BROWSER=1`, which makes them fail instead.
    Screenshots land in `bin/Debug/net8.0/playwright/`, and CI uploads them as `page-screenshots-<OS>`.
- `RATracker.App.Tests`: the new app, also on all three systems. These test its view model and its real
  window, rendered headless (Avalonia.Headless, no display needed). The window is driven with the mouse and
  keyboard against the fake RetroAchievements and an in-process overlay host, with pictures from a loopback
  server. Renders of the window land in `bin/Debug/net8.0/screenshots/`.
- An OBS check runs only on demand. Point `RAT_OBS_URL` (and `RAT_OBS_PASSWORD`) at an obs-websocket 5
  server that may get a scene added, then run `dotnet test RATracker.CrossPlatform.Tests --filter
  Category=Obs`. It loads each page as a Browser source over a green backdrop and checks that it is drawn
  and see-through. It skips an OBS that is streaming or recording. Even so, use a separate OBS, not the one
  you stream with.
- The cross-platform and app tests never touch your settings or RetroAchievements. They set
  `RATRACKER_DATA_DIR` (a temporary data folder), `RATRACKER_RA_SERVER` (the fake) and
  `RATRACKER_POLL_SECONDS` (a 1-second poll).

### Releases

[`.github/workflows/release.yml`](.github/workflows/release.yml) produces a release when a `v*` tag is
pushed on `main`, and a release candidate for every commit to `main`:

- It publishes a self-contained build of the Windows app, packages it with Velopack, and uploads the
  installer.
- It adds the new app's preview builds for Windows, macOS and Linux.
- Upgrade notes come from `docs/release-notes/after-<previous tag>.md` and go above GitHub's generated
  notes.
- A candidate is a pre-release, never marked Latest. It is numbered after the latest release: the next
  patch, plus the number of commits since that release (`v1.3.1` and 4 commits make `v1.3.2-rc.4`). Each
  new candidate deletes the older ones and their tags. A commit that is itself a release gets no candidate.

Developer tooling (the `--probe-*` commands, file logging, the debug game pin) compiles only in Debug
builds, so a Release build never carries it.

### RetroAchievements API and subsets

The apps use RetroAchievements' v2 API where they can, and the public v1 API for the rest and as a
fallback. Multi-set games (Core, Bonus, Specialty, Exclusive) are tracked per set:

- On the v2 path, each achievement is tagged with its set, and each set gets its own list.
- v1 has no subsets, so on the v1 fallback a game shows a single Core set.

See [docs/guides/v2-status.md](docs/guides/v2-status.md) for the current state of the API.

### Repository layout

- `Retro Achievement Tracker.WPF/`: the Windows app (WPF).
- `RATracker.App/`: the new cross-platform app (Avalonia). It runs the overlay host inside its own process.
- `RATracker.Overlays/`: the overlay pages, and the host that serves them to OBS Browser sources (a library
  the new app runs).
- `RATracker.Core/`: tracking, the RetroAchievements API clients, settings and stream labels, shared by
  both apps.
- `Retro Achievement Tracker.Tests/`: NUnit tests that need WPF (view models, converters, UI automation).
- `RATracker.CrossPlatform.Tests/`: NUnit tests for the core and the overlay host, run on Windows, macOS
  and Linux.
- `RATracker.App.Tests/`: NUnit tests for the new app, its window rendered headless, on all three systems.
- `installer/`: the Inno Setup wizard that wraps the Velopack installer.
- `.github/workflows/`: CI and release automation.
- `docs/`: guides, plans, and historical notes.

### Documentation

- User Guide: [docs/USER_GUIDE.md](docs/USER_GUIDE.md)
- API docs and developer guides: [docs/README.md](docs/README.md)
- Active implementation plan: [docs/plans/subset-notifications-plan.md](docs/plans/subset-notifications-plan.md)
- Task list: [TASKS.md](TASKS.md)
