<p align="center">
  <img src="docs/icon.png" width="96" alt="Safe Restorer icon">
</p>

<h1 align="center">Safe Restorer</h1>

<p align="center">
  Back up the folders you care about to a USB drive before reinstalling Windows,<br>
  then put every folder back where it belongs, even if your user name or Desktop location changed.
</p>

<p align="center">
  <a href="https://github.com/xlemii/safe-restorer/releases">Download</a> ·
  <a href="#how-it-works">How it works</a>
</p>

---

## Why

Before a clean Windows install you usually copy a few folders by hand: Desktop projects, photos, game
saves, portable apps. After the install you have to remember where each one was. Safe Restorer remembers
that for you.

## Screenshots

<p align="center">
  <img src="docs/screenshots/backup.png" width="49%" alt="Backup page with a folder tree, thumbnails and unticked files">
  <img src="docs/screenshots/restore.png" width="49%" alt="Restore page showing where every folder goes">
</p>
<p align="center">
  <img src="docs/screenshots/backup-light.png" width="49%" alt="Backup page in the light theme">
  <img src="docs/screenshots/backup-done.png" width="49%" alt="Finished backup">
</p>

## Features

**Backup and restore**

- **Two phases in one app.** *Back up* before you reinstall, *Restore* afterwards. A single portable
  `SafeRestorer.exe`, no installation and no .NET needed.
- **Smart path mapping.** Folders inside Windows known folders (Desktop, Documents, Pictures, Downloads,
  Music, Videos, AppData, your user folder, Program Files) are restored to the **new** location of that
  folder, even with a different user name or a Desktop moved to OneDrive.
- **Same path, similar path or your choice.** `D:\Games` goes back to `D:\Games` if drive D: exists. If it
  doesn't, Safe Restorer suggests a similar place (e.g. `E:\Games`) and asks you to confirm. If nothing fits,
  you pick the folder.
- **Multiple folders, multiple backups.** Back up as many folders as you like. Every backup gets its own
  dated folder on the drive, and you choose which one to restore.
- **Update instead of starting over.** A backup of the same computer on the drive can be updated in place:
  only new and changed files are copied. Nothing is ever deleted from the backup.
- **Drag and drop.** Drag folders from Explorer onto the window to add them.
- **Same as last time.** One click re-selects the folders (and unticked files) of your last backup. Right
  after a clean install it reads them from the backup on the drive and maps them to the new paths.

**See what you copy**

- **Folder tree preview.** Expand any folder to see its subfolders and files with formats and sizes, and a
  summary like `JPG 120 · PNG 30`. Untick a file or a whole subfolder to leave it out; works on the restore
  page too. Double-click a file to open it.
- **Image thumbnails.** Pictures show a small thumbnail, and a bigger preview with their size on hover.
- **Largest files.** Switch the tree to a list of the 200 biggest files to see what takes up space.
- **Skip junk.** `node_modules`, `__pycache__`, `Thumbs.db`, `desktop.ini`, Office lock files, `.tmp` files
  and unfinished downloads are left out by default (`.git` and build folders are kept).

**Programs**

- **List of all installed programs for Notepad.** Saves `installed-programs.txt` with every program from
  Windows "Installed apps" (name, version, publisher, website), split into "download manually" and "can be
  reinstalled with winget". You can preview it before the backup. It only reads the list; nothing is
  uninstalled or removed.
- **Browser bookmarks.** Optionally saves the bookmarks of Chrome, Edge, Brave, Vivaldi, Opera and Firefox
  (every profile) as standard HTML files that any browser can import. Only bookmarks are read: no passwords,
  history or cookies.
- **winget list.** Optionally saves `winget export` of your installed programs and lets you reinstall the
  ones you pick after the clean install (you see and accept every license yourself).

**Safety**

- **Safe by default.** Nothing is overwritten silently. Identical files are skipped, different ones are
  saved next to the existing file with a `(restored)` suffix, unless you choose otherwise.
- **Optional SHA-256 verification.** Every copied file can be read back and compared with the original.
- **Checks before copying.** Free space, FAT32's 4 GB file limit, overlapping folders, the system drive as
  a target, long paths, unreadable files and links/junctions (skipped and listed in the report).
- **Restore anywhere.** "All into one folder" puts every folder into one place you choose, e.g. to check a
  backup safely or restore on another computer. Free space on the target drives is checked first.
- **Unplugged drive?** The copy stops right away with a clear message instead of failing file by file, and
  the computer is kept awake while copying.
- **Logs on the drive.** `backup-log.txt` and `restore-log-<date>.txt` list skipped files, errors and counts.
- **Plain files.** Backups are ordinary folders on the USB drive, readable without the app. A
  `manifest.json` next to them stores where each folder came from.
- Progress bar with speed, time left and a cancel button, also shown on the taskbar button.
- Light, dark and system theme; keyboard and screen reader friendly; remembers the window size.
- **Check for updates** button (asks GitHub only when you click it).

## How it works

```
Before reinstalling                         After reinstalling
───────────────────                         ──────────────────
C:\Users\Jan\Desktop\Projects  ──┐      ┌──▶ C:\Users\John\OneDrive\Desktop\Projects   (Found)
D:\Games\Portable              ──┼─USB──┼──▶ D:\Games\Portable                         (Same path)
                                 │      └──▶ E:\Games\Portable   if D: is gone          (Similar, confirm)
                                 │
                                 └─ E:\SafeRestorer\backups\2026-11-28_2330_My PC\
                                        manifest.json        ← where every folder came from
                                        backup-log.txt       ← what was copied or skipped
                                        winget-apps.json     ← programs for winget (optional)
                                        installed-programs.txt ← all programs, for Notepad
                                        data\001_Projects\…  ← plain copies of your files
                                        data\002_Portable\…
```

1. **Back up:** pick folders (or click Desktop, Documents…), pick the USB drive, click *Start backup*.
   Safe Restorer can also copy itself to the drive.
2. Reinstall Windows.
3. **Restore:** run `SafeRestorer.exe` from the drive. It finds the backup, shows where every folder will
   go (green = found, yellow = similar, red = choose), and copies everything back after you confirm.

> **About programs:** copying `Program Files` rarely makes an installed program work again, because
> registry entries and services are missing. Use the installed programs list (winget) for those, and back up
> only portable apps or data folders.

## Download

Get `SafeRestorer.exe` from [Releases](https://github.com/xlemii/safe-restorer/releases). It runs on
Windows 10 and 11 (x64) and needs no installation.

Windows SmartScreen may warn about an unknown publisher because the exe is not code-signed. You can check
the source and build it yourself (see below).

## Build from source

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows.

```powershell
dotnet test                                   # unit tests
dotnet run --project src/SafeRestorer.App     # run the app
dotnet publish src/SafeRestorer.App -p:PublishProfile=win-x64   # single exe in ./publish
```

## Project layout

| Path | What's inside |
|---|---|
| `src/SafeRestorer.Core` | Backup/restore engine: manifest, known folder mapping, path resolver, copying, winget |
| `src/SafeRestorer.App` | WPF user interface (MVVM, no external packages) |
| `tests/SafeRestorer.Tests` | xUnit tests for the engine |
| `tools/make_icon.py` | Generates the app icon (standard library only) |

## Privacy

Safe Restorer works offline. It never sends anything anywhere. The only data it writes is your backup on
the drive you choose, plus a small settings file (language and theme) in
`%LocalAppData%\SafeRestorer`.

## Contributing

Issues and pull requests are welcome. Please run `dotnet test` before opening a PR.

## License

[MIT](LICENSE)
