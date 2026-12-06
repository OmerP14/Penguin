<p align="center"><b>English</b> · <a href="README.tr.md">Türkçe</a></p>

<p align="center">
  <img src="docs/images/penguin.gif" width="160" alt="Penguin breathing">
</p>

<h1 align="center">Penguin</h1>

<p align="center">
  A tiny pixel-art penguin that lives on your Windows or Mac desktop.<br>
  Click it to find files, clean up junk, uninstall programs, check device batteries and install updates.
</p>

<p align="center">
  <a href="https://github.com/OmerP14/Penguin/releases/latest"><b>⬇️ Download Penguin.exe</b></a>
  &nbsp;·&nbsp; Windows 10 / 11 &nbsp;·&nbsp; ~620 KB<br>
  <a href="https://github.com/OmerP14/Penguin/releases/download/mac-v1.0.0/Penguin-mac.zip"><b>⬇️ Download Penguin for Mac</b></a>
  &nbsp;·&nbsp; macOS 13+ (Apple Silicon &amp; Intel) &nbsp;·&nbsp; ~1.2 MB
</p>

---

- **Almost zero resources:** ~1-3 MB of memory while asleep, 0% CPU when idle, a single ~620 KB exe
- **Fully local:** goes online only when you press "Check for updates", plus one quick check a day for a new Penguin
- **Safe:** never deletes anything without your approval; never touches system folders or your projects
- **English / Türkçe**

## Download & install

1. Download **[Penguin.exe](https://github.com/OmerP14/Penguin/releases/latest)** from the latest release.
2. Double-click it. It installs itself: copies itself to `%LOCALAPPDATA%\Programs\Penguin`, adds a Start menu shortcut and appears in Windows' **Installed apps** (no admin needed).
3. **Updates itself:** at most once a day on startup it checks GitHub for a new version and asks before installing (can be turned off in Settings › Installation). A newer exe opened by hand also installs over the old one.

**Requires:** Windows 10 / 11 and the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
**Uninstall:** Settings › Installation › Uninstall, or Windows Settings › Apps › Penguin › Uninstall.

## Mac

1. Download **[Penguin-mac.zip](https://github.com/OmerP14/Penguin/releases/download/mac-v1.0.0/Penguin-mac.zip)**, open it and drag **Penguin.app** into **Applications**.
2. **First launch:** macOS says it can't verify the developer (Penguin isn't notarized by Apple). Open **System Settings › Privacy & Security**, scroll down and click **Open Anyway** next to Penguin. Only needed once.
3. The penguin appears on your desktop and a small icon in the menu bar. On first launch it explains the permissions it can use:
   - **Full Disk Access** — so Cleanup can see caches in protected folders (optional).
   - **Accessibility** — only for "Copy selected text automatically" (optional, off by default).
   - **Automation (Finder)** — asked only when you uninstall an App Store app, so Finder can move it to the Trash.
4. **Updates itself:** at most once a day on startup it checks GitHub for a new Mac version and asks before installing (Settings › Installation). The download is verified: it must be Penguin, the expected version, and signed by the same developer.

On the Mac the features are the same, done the Mac way: Spotlight search, Cleanup of `~/Library` caches and app leftovers (to the Trash), uninstall (to the Trash, leftovers included), Razer / Bluetooth / HID device batteries, macOS updates (`softwareupdate`) and Homebrew packages. ~13 MB of memory, 0% CPU while asleep.
**Uninstall:** Settings › Installation › Uninstall Penguin, or drag Penguin.app to the Trash.

## What it does

| | |
|---|---|
| 🔍 **Find files** | Windows search index + Desktop / Documents / Downloads. Searches when you stop typing. |
| 🧹 **Cleanup** | Leftovers of uninstalled programs, temporary files, crash reports, old game caches. Explains every folder; selects only what it is sure about. Program leftovers go to the Recycle Bin. |
| 🗑️ **Uninstall programs** | Installed programs with size and last-used date. Runs the program's own uninstaller, then shows what it left behind. |
| 🔋 **Device batteries** | Razer (wireless receiver) and Bluetooth devices, with "full in / lasts about" estimates. |
| 🔄 **Updates** | Windows Update (drivers included) + programs (winget). Your computer's hardware and driver info. Never restarts on its own. |
| 📋 **Quick copy** | Puts selected text and new screenshots on the clipboard (optional). |

<p>
  <img src="docs/images/en/cleaner.png" width="49%" alt="Cleanup">
  <img src="docs/images/en/uninstall.png" width="49%" alt="Uninstall programs">
</p>
<p>
  <img src="docs/images/en/updates.png" width="49%" alt="Updates">
  <img src="docs/images/en/search.png" width="49%" alt="Find files">
</p>
<p>
  <img src="docs/images/en/devices.png" width="49%" alt="Device batteries">
  <img src="docs/images/en/settings.png" width="49%" alt="Settings">
</p>

## The penguin

- Click it: it hops and opens the menu. Drag it anywhere; it remembers its place.
- Left alone for a minute it entertains itself in place; after 2 minutes it falls asleep.
- While asleep nothing runs (0% CPU, ~1-3 MB of memory).
- Disappears during games and full-screen video, comes back afterwards.
- Tells you when a job is done with a small bubble ("Cleaned 1.2 GB!").
- Hide/show it from the tray icon next to the clock, or bring it back with "Bring Penguin back".

### What does it do when bored?

<p align="center"><img src="docs/images/animations.gif" alt="Idle animations"></p>

| | | |
|---|---|---|
| 🎧 Listens to music | 📖 Reads a book | 💻 Writes code (`</>`) |
| 💋 Blows a kiss | 💜 A purple friend visits | 🐾 Waddles left and right |
| 🕺 Dances | 🤧 Sneezes | 🐟 Eats a fish |
| 🫧 Blows a gum bubble… pop | ⛄ Juggles snowballs | 😴 Falls asleep after 2 minutes |

All of them happen in place and stop the moment you click.

## Security

Cleanup and uninstall follow the rules in [PLAN.md](PLAN.md) section 5, and the whole app was audited for security; see [SECURITY.md](SECURITY.md).

- Nothing is deleted without your approval; every item is re-validated right before deletion.
- Windows, Microsoft and driver folders, your personal folders (Desktop, Documents…) and folders containing projects (`.git`, `.sln`, `package.json`, Unity projects…) are never candidates.
- Program leftovers go to the Recycle Bin (undoable); every action is logged to `%APPDATA%\Penguin\log.txt`.
- Admin-only items are unchecked by default; Penguin never runs as admin all the time.
- No telemetry, no background network connections. The self-update check is a single HTTPS request to GitHub, asks before installing, and verifies the download (it must be Penguin, with the right version and size).
- No BIOS updates (if it goes wrong the motherboard may not boot; use the vendor's tool).

## Build from source

```
dotnet publish src/Penguin -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

Run `publish\Penguin.exe` and it installs itself. During development:

```
dotnet run --project src/Penguin
```

**Mac** (Xcode command line tools, Swift 5.9+):

```
./mac/build.sh        # → mac/build/Penguin.app
./mac/package.sh      # → mac/build/Penguin-mac.zip (release asset)
```

Swift + AppKit, no packages; universal binary (arm64 + x86_64). Mac releases are tagged `mac-vX.Y.Z` so they never mix with the Windows ones.

Windows: C# / .NET 10, WinForms (no WPF/Electron/WebView), no NuGet packages. The penguin and bubbles are drawn with layered windows (`UpdateLayeredWindow`); all UI is custom drawn. Full plan and rules: [PLAN.md](PLAN.md).
