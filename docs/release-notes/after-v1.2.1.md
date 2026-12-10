## Upgrading from 1.2.x

**Stream labels have moved.** The text files for OBS Text sources are now written to
`%APPDATA%\RATracker\stream-labels`, beside your settings, instead of a `stream-labels` folder in the folder the
app ran from. The **Open folder** button opens the new place, and the files stay there across updates. Once, in
OBS: open each Text (GDI+) source that reads from a file and pick the file of the same name in the new folder.

**Signing in reads your Web API key again.** RetroAchievements changed how its pages carry their data, which
stopped the app finding your key after you signed in. It finds it again.
