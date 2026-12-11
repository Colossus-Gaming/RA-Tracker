# Retro Achievement Tracker — User Guide

A guide for setting the tracker up and getting it into OBS. No command line needed.

There are two apps:

- **The Windows app**, from the installer (`RATracker-Setup-<version>.exe`). It updates itself, and its
  overlays are windows that OBS captures. Sections 1–8.
- **The new app (preview)** for Windows, macOS and Linux, which will replace the Windows app. Its overlays
  are web pages for OBS Browser sources. It doesn't update itself yet. [Section 9](#9-the-new-app-preview-windows-macos-and-linux).

Both apps use the same settings, including your username and key. Close one before you open the other.

---

## 1. Install

1. Download **`RATracker-Setup-<version>.exe`** from the
   [latest release](https://github.com/Colossus-Gaming/RA-Tracker/releases/latest).
2. Double-click it and follow the wizard. It asks where to install.

Windows will probably show **"Windows protected your PC"**. This is because the app is not
code-signed yet, not because anything is wrong with it. Click **More info → Run anyway**.

Your antivirus may also object for the same reason. If the install fails, a file called
**`RATracker-Install-Report.txt`** appears on your Desktop and opens automatically — send that file
to the developer and it will say exactly what went wrong.

Nothing else needs installing. The app is self-contained.

---

## 2. First run — sign in

The tracker needs two things from your RetroAchievements account.

1. **Username** — your RA username.
2. **Web API key** — from [retroachievements.org/settings?tab=applications](https://retroachievements.org/settings?tab=applications),
   under **Web API Key**. It is a long string of letters and numbers. This is *not* your password.

Type both into the boxes at the top of the window, then press **▶ Start**.

Optionally tick **Remember** so you do not have to type them again.

---

## 3. Changing the language

Press the **⚙ gear** icon to open **General Settings**, then pick your language from
the **Language** dropdown. The change takes effect straight away — no restart.

Available: English, Deutsch, Português, Español, Français, Italiano, Nederlands, Polski.
**System default** follows whatever language Windows is set to.

One thing this does *not* translate: achievement and game names. Those come from
RetroAchievements itself and only exist in English.

---

## 4. "It doesn't show the game I'm playing"

The tracker does not watch your emulator. It asks RetroAchievements which game **your account** most
recently played. So:

- **Press ▶ Start.** Nothing is fetched until polling is running. The button turns into **■ Stop**
  when it is working.
- **Launch a game in an emulator that is logged in to RetroAchievements.** The site only registers a
  game once the emulator reports it. If you have not played anything since setting up RA, there is
  nothing for the tracker to find.
- **Give it a few seconds.** The tracker re-checks on a timer, it is not instant.

If the dashboard shows a game you played previously rather than the one open right now, RA has not
registered the new session yet. Play for a few seconds and it will catch up.

> A game whose achievement set has been demoted shows as **0 / 0 achievements**. That is correct —
> the tracker deliberately shows the game you are actually playing rather than silently skipping to a
> different one.

---

## 5. The overlay windows look "wrong"

They are supposed to. The overlay windows have **no title bar and no border**, and their background
is fully transparent. That is what makes them usable as a stream overlay — OBS captures only the
content, with nothing framing it.

Open them from the **Overlay Windows** panel on the dashboard. Each has a **⚙ button** next to it
that opens its settings page.

### Moving and sizing an overlay

Because there is no title bar, dragging works differently:

- Turn on **Position Mode** for that overlay (checkbox in its settings page). A dashed orange outline
  appears so you can see where the window actually is.
- Drag it anywhere, and resize from the bottom-right corner.
- Press **P**, or untick Position Mode, to hide the outline again.

Always turn Position Mode **off** before streaming — the outline is visible to OBS.

### Adding one to OBS

1. In OBS: **Sources → + → Window Capture**.
2. Pick the overlay window (for example *Alerts Overlay*).
3. Set **Capture Method** to *Windows 10 (1903 and up)*.
4. Tick **Client Area**.

Repeat per overlay you want on stream.

---

## 6. Alerts

### Testing them

Dashboard → the **⚙** next to **Alerts** → **Alerts Settings**. There are four test buttons:

| Button | What it previews |
|---|---|
| Test Achievement | A normal achievement unlock |
| Test Mastery | Mastering a game |
| Test Subset Achievement | An unlock from a Bonus/Specialty set |
| Test Subset Mastery | Completing a subset |

The Alerts overlay opens automatically when you press one. If it is off-screen, turn on Position Mode
to find it.

### Changing the alert's shape

Same page, **Alert Container** section: width, height, padding, corner radius, badge position
(left / right / top / bottom / hidden), badge size and spacing. **Height 0** means "size to fit the
text", which is the default banner look. Moving the badge to the top turns the banner into a card.

### Using your own alert video

Same page, **Custom Video Alerts** section.

1. Tick **Use a custom video for achievement alerts**.
2. **Browse…** to your `.webm` file. Transparent (alpha) WebM works — that is the point.
3. Set the position and timing:

| Setting | Meaning |
|---|---|
| X / Y | Where the video sits. Negative values move it up/left, off the edge |
| Scale | Multiplier on the video's own size. `2.00` is double size |
| **In (ms)** | **Point in the video** where the achievement panel appears |
| **Out (ms)** | **Point in the video** where it leaves |
| In / Out speed (ms) | How long those animations take. `0` snaps instantly |
| In / Out-Animation | Direction it moves. `Static` means no movement |

> **In and Out are positions on the video's timeline, not durations.** `In = 4000` means the panel
> appears 4 seconds into the video. This lets the text land on a specific frame of your animation.

Mastery alerts have their own identical set of settings.

### Positioning it visually

Press **Edit Layout** on that page. The alert is pinned on screen with your video looping behind it:

- **Drag the panel** to move it
- **Drag anywhere else** to move the video
- **Scroll** to scale the video
- A readout in the corner shows the exact numbers as you drag

Press **Done Editing** when finished. Everything saves as you go.

> If your video is scaled larger than the overlay window, you will only see part of it. Make the
> Alerts overlay window bigger (Position Mode → drag the corner) — the window size is remembered.

---

## 7. Updates

The app updates itself. It checks on startup, downloads in the background, and installs when you next
close it — so an update can never interrupt a stream. When one is waiting you will see a note in the
top bar.

---

## 8. Something went wrong

Crash details are written to:

```
%APPDATA%\RATracker\logs\
```

Paste that path into the Explorer address bar. Send the newest file in there.

For a failed **install**, the report is on your Desktop instead — see section 1.

---

## 9. The new app (preview): Windows, macOS and Linux

The new app will replace the Windows app on every platform. It shows the overlays as web pages in OBS
**Browser** sources, so there are no overlay windows to capture or place, and the same setup works on all
three systems.

It's a preview. It isn't signed, so your system warns you the first time you open it. It doesn't update
itself yet, so download it again from the next release.

### Install

Download the file for your computer from the
[latest release](https://github.com/Colossus-Gaming/RA-Tracker/releases/latest):

| Your computer | The file ending in |
|---|---|
| Windows | `win-x64.zip` |
| Mac with Apple silicon (M1 or later) | `osx-arm64.tar.gz` |
| Mac with an Intel processor | `osx-x64.tar.gz` |
| Linux, 64-bit PC | `linux-x64.tar.gz` |

- **Windows:** unzip it and run `RATracker.App.exe`. If Windows says it protected your PC, click **More
  info → Run anyway**.
- **macOS:** double-click the download to unpack it.
  1. In Terminal, type `xattr -dr com.apple.quarantine ` with the space at the end.
  2. Drag the unpacked folder onto the Terminal window and press Return. This lets macOS open an app that
     isn't signed.
  3. Drag `RATracker.App` from the folder onto the Terminal window and press Return. Keep Terminal open
     while you use the app.
- **Linux:** unpack it and run `./RATracker.App` on a desktop. It needs the X11 libraries `libice6` and
  `libsm6`, which desktops have.

### Sign in and start

Type your username and Web API key (see section 2) and press **Start**. **Stop** stops polling.

No key at hand? Press **Sign in**, and the RetroAchievements sign-in page opens in the app's own window.
Sign in there; your password manager works as it does on the site. The app reads your username and Web API
key from your settings page, fills both boxes, saves them, and closes the window. Then press **Start**.

- The app never sees your password, and the window keeps no cookies.
- Closing the window cancels the sign-in.
- **Sign in** needs the system's web view: WebView2 on Windows, WKWebView on macOS, and WebKitGTK or WPE
  WebKit on Linux. Without one there is no **Sign in** button. Paste your key instead: **Find your key**
  opens the page on the site that shows it.

Your key is saved encrypted:

- on Windows, with Windows' own data protection;
- on macOS, with a key kept in the Keychain;
- on Linux, with a key kept in the keyring (GNOME Keyring or KWallet).

On a Linux desktop without a keyring, the app keeps that key in a file that only you can read instead.

If the app shows the wrong game, or none, see section 4. It applies to this app too.

### The dashboard

The dashboard shows:

- your profile;
- the game, with a set picker for games that have subsets;
- the chosen set's achievements;
- the focus: the achievement the Focus overlay shows.

To pick the focus, click a locked achievement, or browse with **Prev** and **Next** and press **Set Focus**.
When the focused achievement is unlocked, the focus moves on by itself; General Settings say where to.

**View Guide** shows the game's page on the site in a window of its own (only where Sign in works).
**Open in browser** opens it in your browser.

### Adding the overlays to OBS

The dashboard lists each overlay's URL with a **Copy** button. For each overlay you want on stream:

1. In OBS: **Sources → + → Browser**.
2. Paste the URL, and set the width and height from the table below.
3. Leave the custom CSS as it is. The pages are already transparent.

The app serves the pages only while it runs, at <http://localhost:4747>, and only to this computer. If
another program already uses that port, the status line says so.

### Overlay Settings

The **Overlay Settings** tab has a page for each overlay:

- sizes as sliders;
- the parts to show or hide;
- the time zone for Recent Unlocks;
- **Reset**, to go back to the defaults.

Every change is saved and reaches the pages open in OBS straight away. Each page also shows:

- the overlay's URL, with **Copy**;
- the suggested Browser source size;
- **Open preview**, which opens the page in your browser with sample data. The live page in OBS never shows
  samples.

The Achievement List shows the set you picked on the dashboard.

#### Options in the URL

Each URL also takes options after a `?`, joined with `&`. For example,
`http://localhost:4747/focus.html?hide=description&titleSize=30` hides the description and sets the title size.
Colours are hex without the `#`. An option in the URL wins over the setting, so one overlay can look
different in two scenes. Defaults are in brackets.

| Overlay | URL | OBS size | Options |
|---|---|---|---|
| Alerts | `/alerts.html` | 800 × 200 | `seconds` on screen (7); `unlocks=0` or `masteries=0` shows none of them; `left` (20), `top` (20), `width` (500), `height` (0 = fit), `padding` (15), `radius` (10), `spacing` (15), `badgeSize` (96), `badgeRadius` (5); `badge`: left, right, top, bottom or hidden (left). Custom videos are set in the app. |
| Game Progress | `/progress.html` | 600 × 280 | `achievements=0`, `points=0`, `truePoints=0`, `ratio=0` or `completed=0` hides a row; `labelSize` (18), `valueSize` (24) |
| Focus | `/focus.html` | 1400 × 350 | `hide`: any of `badge,title,line,points,description`. These sizes are in px of a 700 × 175 banner: `titleSize` (26), `pointsSize` (36), `descriptionSize` (16), `badgeSize` (140), `badgeRadius` (5), `radius` (8), `margin` (5), `spacing` (15), `lineHeight` (4), `lineMargin` (8). |
| Achievement List | `/achievements.html` | 640 × 488 | `size`: badge px (64); `spacing` (4); `order=display` keeps the site's order; `set`: a set's name or type (core); `scroll`: seconds per page (0 = still) |
| Recent Unlocks | `/recent.html` | 450 × 500 | `count` (5), `scale` (1), `color` (ffffff), `accent` (ffd700), `bg` (323232c8), `border=0`; `badgeSize` (64), `spacing` (10), `titleSize` (16), `dateSize` (12), `pointsSize` (18); `timeZone` for dates, such as `Europe/Berlin` (the browser's) |
| User Info | `/user.html` | 400 × 200 | `rank=0`, `points=0`, `truePoints=0` or `ratio=0` hides a row; `labelSize` (18), `valueSize` (24) |
| Related Media | `/media.html` | 640 × 480 | `image`: boxArt, title, ingame or icon (boxArt); `radius` (8), `imageRadius` (5) |
| Game Info | `/gameinfo.html` | 500 × 320 | `badge=0`, `title=0`, `console=0`, `developer=0`, `publisher=0`, `genre=0` or `released=0` hides a part; `badgeSize` (96), `labelSize` (16), `valueSize` (18), `titleSize` (22) |

### Alerts

The **Alerts** page in Overlay Settings switches unlock and mastery alerts on or off. It also shapes the
alert panel: its size, padding, corners, where the badge sits, the spacing, and its place in the OBS source.
**Reset** puts the panel's shape back to the defaults.

Its test buttons send an unlock, a mastery, a subset unlock and a subset mastery. Subset alerts show in the
set's colours.

**Your own video.** Each kind of alert can play your own video behind the panel: a WebM (transparent ones
work) or an MP4.

- The panel comes in and goes out at the **In** and **Out** times you set: points on the video's timeline,
  as in the Windows app (section 6).
- Without a video, or if the video can't play, the panel slides in and out on its own.
- A video plays muted unless you raise its **Volume**. To mix its sound in OBS, tick **Control audio via
  OBS** on the Browser source.

**Edit layout** opens the alerts page in your browser, with a sample alert pinned and your video looping:

- drag the panel or the video to move it;
- scroll on the video to scale it;
- a readout gives the OBS source size the layout needs.

Every move is saved and reaches OBS at once.

### General Settings

- **Language:** English, Deutsch, Português, Español, Français, Italiano, Nederlands, Polski, or the
  system's. The dashboard switches at once.
- **Start tracking when the app opens**, if a username and key are saved.
- Where the focus goes when the focused achievement is unlocked: the next, first, previous or last locked
  achievement.
- **API request logging** into `diag-*.log` files, with a button that opens their folder.
- **Test V2 connection.**
- The update choices. They are saved for when the app updates itself.

### Stream labels

Switch on stream labels on the dashboard, and the app writes what the overlays show into text files for OBS
**Text** sources ("Read from file"):

- the focus;
- the last alert;
- the game;
- your profile;
- your last five unlocks.

They are in the `stream-labels` folder inside the settings folder (below), and the dashboard shows where.
**Stop** empties them.

### Where its files are

Settings, crash logs and stream-label files are in `%APPDATA%\RATracker` on Windows, and in
`~/.config/RATracker` on macOS and Linux. If something went wrong, send the newest file in the `logs`
folder there, or [open an issue](https://github.com/Colossus-Gaming/RA-Tracker/issues).
