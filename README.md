# RA Tracker Layout Manager

RetroAchievements overlay tracker for streamers, built on WPF (.NET 8).

If the tracker helps your streams, you can support its development on [Ko-fi](https://ko-fi.com/lamarrhodes).

## Install

1. Download **`RATracker-Setup-<version>.exe`** from the [latest release](https://github.com/Colossus-Gaming/RA-Tracker/releases/latest).
2. Double-click it and follow the wizard — it will ask where you want the app installed.

That's the whole install. There is nothing else to set up — the .NET runtime is bundled inside the
installer, so you do not need the .NET SDK, Visual Studio, or any command line. Setup adds a Desktop
icon and a Start Menu entry.

Windows may show a **"Windows protected your PC"** prompt, because the build is not code-signed yet.
Choose **More info → Run anyway**.

### Where it installs

The wizard defaults to `%LOCALAPPDATA%\ColossusGaming.RATracker`, and you can browse to anywhere your
Windows account can write to — another drive works fine.

Locations that need administrator rights, such as `C:\Program Files`, are rejected on purpose. The
app updates itself silently without elevation, so installing somewhere it cannot write would appear
to work and then quietly break every future update.

To script an unattended install, the wizard accepts the usual Inno Setup switches:

```powershell
.\RATracker-Setup-1.9.1.exe /VERYSILENT /DIR="D:\Apps\RATracker"
```

### Updates

The app updates itself. It checks the latest release on startup, downloads anything new in the
background, and installs it the next time you close the app — so an update can never restart you
mid-stream. When one is waiting you will see a note in the header.

## Using it

See the [User Guide](docs/USER_GUIDE.md) for setup, positioning overlays in OBS, testing alerts, and
using your own alert videos.

## Credentials

Enter your username, Web API key, and password in the app, or supply them via environment variables (handy for repeated v2 testing). When set, env vars override the saved settings and are never written to disk:

```powershell
$env:RA_USERNAME = "your-username"
$env:RA_API_KEY  = "your-web-api-key"   # RetroAchievements control panel -> Keys
$env:RA_PASSWORD = "your-password"      # used for the behind-the-scenes session login (v2 / Cloudflare)
```

## Subset Tracking

Multi-set games (Core / Bonus / Specialty / Exclusive) are tracked per set: achievements are tagged with their set membership on the v2 path and grouped into per-set lists. The public v1 API has no subset model, so on V1 fallback a game shows a single Core set. See [docs/guides/v2-status.md](docs/guides/v2-status.md) for the current API reality.

## Development

Only needed if you are working on the app itself — users should install from the release above.

Prerequisites: Windows and the .NET 8 SDK.

```powershell
dotnet restore
dotnet build
dotnet test "Retro Achievement Tracker.Tests/Retro Achievement Tracker.Tests.csproj"
dotnet run --project "Retro Achievement Tracker.WPF/Retro Achievement Tracker.WPF.csproj"
```

Avalonia (the cross-platform app below) sends anonymous telemetry from its build tasks on every build unless
the `AVALONIA_TELEMETRY_OPTOUT` environment variable is `1`. CI sets it; set it yourself to opt out of it on
your machine. Opting out does not need an Avalonia license: this unlicensed build may opt out too.

### Tests

- `Retro Achievement Tracker.Tests`: the WPF view models and converters (Windows only).
- `RATracker.CrossPlatform.Tests`: everything else, run by CI on Windows, macOS and Linux:
  - the core, the API clients, the credential protectors (DPAPI, macOS Keychain, Linux Secret Service,
    key file) and the stream-label files;
  - the OBS Browser Source app end to end against a fake RetroAchievements (WireMock.Net,
    `Support/FakeRa.cs`): polling, unlocks, refocus, mastery, game switches, subsets, a refused key;
  - every overlay page and the control page in headless Chromium (Playwright). Install the browser once
    after a build with `pwsh RATracker.CrossPlatform.Tests/bin/Debug/net8.0/playwright.ps1 install chromium`.
    Without it those tests are skipped locally; CI sets `RATRACKER_EXPECT_BROWSER=1`, which fails them instead.
    Screenshots land in `bin/Debug/net8.0/playwright/` (CI uploads them as `page-screenshots-<OS>`).
- `RATracker.App.Tests`: the desktop app (below), also on all three OSes. Its view model, and its real window
  rendered headless (Avalonia.Headless, no display needed) and driven with the mouse and keyboard against the
  fake RetroAchievements and an in-process overlay host. Pictures come from a loopback server. Renders of the
  window land in `bin/Debug/net8.0/screenshots/`.
- An OBS check runs only on demand: point `RAT_OBS_URL` (and `RAT_OBS_PASSWORD`) at an obs-websocket 5
  server that may get a scene added, then `dotnet test RATracker.CrossPlatform.Tests --filter Category=Obs`.
  It loads each page as a Browser source over a green backdrop and checks it is drawn and see-through. It
  skips an OBS that is streaming or recording, but use a separate OBS rather than the one you stream with.
- The tests never touch your settings or RetroAchievements: they set `RATRACKER_DATA_DIR` (a temporary data
  folder), `RATRACKER_RA_SERVER` (the fake) and `RATRACKER_POLL_SECONDS` (a 1-second poll).

Releases are produced by [`.github/workflows/release.yml`](.github/workflows/release.yml) when a
`v*` tag is pushed on `main`: it publishes a self-contained build, packages it with Velopack, and
uploads the installer, then adds the desktop app's preview builds for Windows, macOS and Linux. Developer tooling (the `--probe-*` commands, file logging, the debug game
pin) compiles only in Debug builds, so a Release build never carries it.

## Mac and Linux (preview): OBS Browser Sources

`RATracker.Overlays` runs the same tracking on macOS, Linux or Windows and serves each overlay as a web
page for an OBS **Browser** source, so no overlay windows or window capture are involved. The pages are
transparent, and OBS shows them the same on every platform.

1. Start it: `dotnet run --project RATracker.Overlays` from a clone, or run `RATracker.Overlays` from a
   build (CI publishes Apple Silicon and Intel builds as the `RATracker.Overlays-macos` artifact, and a
   64-bit Linux build as `RATracker.Overlays-linux`).
2. Open <http://localhost:4747>, enter your username and Web API key, and copy the overlay URLs into
   Browser sources. The page also has Test unlock and Test mastery buttons.

It listens on this computer only (`--urls http://localhost:5000` picks another port). The WPF app's seven
overlays are there, plus Game Info: Alerts, Game Progress, Focus (pick the achievement on the page), Achievement
List, Recent Unlocks, User Info, Related Media and Game Info; the page lists each one's OBS size and URL
options. It sends the overlay settings saved by the desktop app below to the pages; an option in a page's URL
wins over the saved one.

The API key is saved encrypted, with the key kept in the macOS Keychain or
the Linux keyring (GNOME Keyring or KWallet). On a Linux desktop without a keyring it falls back to a
key file only you can read; the `RA_USERNAME` and `RA_API_KEY` environment variables avoid saving the
key at all.

Settings, crash logs and stream-label text files live in `%APPDATA%\RATracker` on Windows and
`~/.config/RATracker` on macOS and Linux.

## Desktop app (preview): Windows, macOS and Linux

`RATracker.App` is the start of the Avalonia app that will replace the WPF one on every platform. It runs the
OBS Browser Source host above inside its own process, so the dashboard and the overlays share one tracker:
what you do on the dashboard (Set Focus, picking a set, the test alerts) shows in OBS.

Each [release](https://github.com/Colossus-Gaming/RA-Tracker/releases/latest) carries a build of it for Windows
(`win-x64.zip`), Macs with Apple silicon (`osx-arm64.tar.gz`) or Intel (`osx-x64.tar.gz`) and Linux
(`linux-x64.tar.gz`): unpack it and run `RATracker.App`. The builds aren't signed and don't update themselves;
the release notes say how to get past the first-start warning on each system. From a clone:

```sh
dotnet run --project RATracker.App
dotnet run --project RATracker.App -- --urls http://localhost:5000   # another port for the overlay pages
```

Enter your username and Web API key and press Start; Stop stops polling. The dashboard shows your profile,
the game with its sets (a picker for games with subsets), the chosen set's achievements (click a locked one
to focus it), the focus with Prev/Next to browse and Set Focus to send it, and each overlay page's URL with a
Copy button for an OBS Browser source. The overlay pages are served on <http://localhost:4747> while it
runs; if that port is taken the status line says so. Credentials, settings and stream labels are the same as
for `RATracker.Overlays`; Stop empties the stream-label files, as the WPF app did.

The **Overlay Settings** tab has a page for each overlay: sizes as sliders, parts to show or hide,
Recent Unlocks' time zone, and Reset to go back to the defaults. Every change is saved and reaches the open
overlay pages in OBS straight away. An option in a page's URL wins over the setting. Each page also shows its
URL with Copy, the suggested OBS Browser source size, and **Open preview**, which opens the page in your
browser with sample data (the live page in OBS never shows samples). The Achievement List follows the set
picked on the dashboard, unless its URL has `set=`.

The **Alerts** page switches unlock and mastery alerts on or off and shapes the alert panel (size, padding,
corners, where the badge sits, spacing, its place in the OBS source); Reset gives back the panel's shape. Each
kind of alert can play your own video (WebM, or MP4) behind the panel, which comes in and leaves at the times
you set, as in the WPF app; without one, or if it can't play, the panel slides in and out on its own. A video
plays muted unless you raise its **Volume**; tick **Control audio via OBS** on the Browser source to mix that
sound in OBS. The page
also sends test alerts, including a subset unlock and a subset mastery in the set's colours. **Edit layout**
opens the alerts page in your browser with a sample alert pinned and your video looping: drag the panel and
the video into place, scroll on the video to scale it, and the readout gives the OBS source size the layout
needs. Every move is saved and reaches OBS at once.

No key at hand? Press **Sign in**: the RetroAchievements sign-in page opens in a window of the app's own, you
sign in there (your password manager works as on the site), and the app reads your username and Web API key
from your settings page, fills both boxes, saves them (the key encrypted, as when you type it) and closes the
window; then press Start. The app never sees your password, and the window keeps no cookies. Closing it
cancels. This needs the system's web view (WebView2 on Windows, WKWebView on macOS,
WebKitGTK or WPE WebKit on Linux). Without one, as on a Linux without WebKitGTK, there is no Sign in button:
paste the key, which **Find your key** opens on the site. **View Guide** shows the game's page on the site in a window of its own (also
with a web view only); **Open in browser** opens it in your browser.

The **General Settings** tab has the language (the dashboard switches at once; English, Deutsch, Português,
Español, Français, Italiano, Nederlands, Polski, or the system's), **Start tracking when the app opens** (with
a saved username and key, or `RA_USERNAME` and `RA_API_KEY`), where the focus goes when it is unlocked (the
next, first, previous or last locked achievement), API request logging into `diag-*.log` with a button to open
the folder, **Test V2 connection**, and the update choices, which are saved for the installer.

Not there yet: updates and installers (see STORY-014 in [TASKS.md](TASKS.md)).

## Repository Layout

- `Retro Achievement Tracker.WPF/`: WPF app source
- `RATracker.Overlays/`: cross-platform host serving the overlays as OBS Browser Source pages
- `RATracker.App/`: cross-platform desktop app (Avalonia) with the overlay host inside
- `Retro Achievement Tracker.Tests/`: NUnit tests that need WPF (view models, converters, UI automation)
- `RATracker.CrossPlatform.Tests/`: NUnit tests for the core and the overlay host, run on Windows, macOS and Linux
- `RATracker.App.Tests/`: NUnit tests for the desktop app, its window rendered headless, on all three OSes
- `installer/`: Inno Setup wizard that wraps the Velopack installer
- `.github/workflows/`: CI and release automation
- `docs/`: guides, plans, and historical notes

## Documentation

- API docs and guides: [docs/README.md](docs/README.md)
- Active implementation plan: [docs/plans/subset-notifications-plan.md](docs/plans/subset-notifications-plan.md)
