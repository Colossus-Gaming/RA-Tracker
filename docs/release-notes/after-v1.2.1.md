## Upgrading from 1.2.x

**Stream labels have moved.** The text files for OBS Text sources are now written to
`%APPDATA%\RATracker\stream-labels`, beside your settings, instead of a `stream-labels` folder in the folder the
app ran from. The **Open folder** button opens the new place, and the files stay there across updates. Once, in
OBS: open each Text (GDI+) source that reads from a file and pick the file of the same name in the new folder.

**Signing in reads your Web API key again.** RetroAchievements changed how its pages carry their data, which
stopped the app finding your key after you signed in. It finds it again.

## Try the new app (preview): Windows, macOS and Linux

This release also carries a preview of the app that will replace this one on every platform. It shows the
overlays as pages for OBS **Browser** sources rather than windows, so the same setup works on all three.
Pick the file for your computer from the downloads below:

| Your computer | The file ending in |
|---|---|
| Windows | `win-x64.zip` |
| Mac with Apple silicon (M1 or later) | `osx-arm64.tar.gz` |
| Mac with an Intel processor | `osx-x64.tar.gz` |
| Linux, 64-bit PC | `linux-x64.tar.gz` |

It isn't signed yet, so your system warns the first time, and it doesn't update itself: download it again
from the next release.

- **Windows:** unzip it and run `RATracker.App.exe`. If Windows says it protected your PC, click **More
  info**, then **Run anyway**.
- **macOS:** double-click the download to unpack it. In Terminal, type `xattr -dr com.apple.quarantine `
  (with the space), drag the unpacked folder onto the Terminal window and press Return: that lets macOS open
  an app that isn't signed. Then drag `RATracker.App` from the folder onto the Terminal window and press
  Return. Keep Terminal open while you use it.
- **Linux:** unpack it and run `./RATracker.App` on a desktop (it needs the X11 libraries `libice6` and
  `libsm6`, which desktops have). **Sign in** needs WebKitGTK; without it, paste your key.

It reads this app's settings, your username and key included. Close one before opening the other: both
write the same settings and stream-label files. Found a problem? Open an issue at
<https://github.com/Colossus-Gaming/RA-Tracker/issues>.
