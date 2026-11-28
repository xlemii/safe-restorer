<p align="center">
  <img src="docs/icon.png" width="96" alt="Safe Restorer icon">
</p>

<h1 align="center">Safe Restorer</h1>

<p align="center">
  Back up the folders you care about to a USB drive before reinstalling Windows,<br>
  then put every folder back where it belongs, even if your user name or Desktop location changed.
</p>

<p align="center">
  <a href="README.pl.md">🇵🇱 Polski</a> ·
  <a href="https://github.com/xlemii/safe-restorer/releases">Download</a> ·
  <a href="#how-it-works">How it works</a>
</p>

---

## Why

Before a clean Windows install you usually copy a few folders by hand: Desktop projects, photos, game
saves, portable apps. After the install you have to remember where each one was. Safe Restorer remembers
that for you.

## Features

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
- **Previews before you copy.** Expand any folder to see its file names, formats and sizes (with a summary
  like `JPG 120 · PNG 30`), and preview the installed programs list with a search box. The preview is a folder tree: double-click a file to
  open it, or untick a file or a whole subfolder to leave it out of the backup. Images show a small thumbnail, and a
  bigger preview with their size on hover.
- **Same as last time.** One click re-selects the folders of your last backup. Right after a clean install it
  reads them from the backup on the drive and maps them to the new paths.
- **Plain files.** Backups are ordinary folders on the USB drive, readable without the app. A
  `manifest.json` next to them stores where each folder came from.
- **List of all installed programs for Notepad.** Saves `installed-programs.txt` with every program from
  Windows "Installed apps" (name, version, publisher, website), split into "download manually" and "can be
  reinstalled with winget". It only reads the list; nothing is uninstalled or removed.
- **Installed programs list.** Optionally saves `winget export` of your installed programs and lets you
  reinstall the ones you pick after the clean install (you see and accept every license yourself).
- **Safe by default.** Nothing is overwritten silently. Identical files are skipped, different ones are
  saved next to the existing file with a `(restored)` suffix, unless you choose otherwise.
- **Checks before copying.** Free space, FAT32's 4 GB file limit, overlapping folders, the system drive as
  a target, long paths, unreadable files and links/junctions (skipped and listed in the report).
- Progress bar, speed and cancel button. Light, dark and system theme.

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
