# TreesizeKeeper

[![Windows Build](https://github.com/soft-keeper/treesize-keeper/actions/workflows/windows-build.yml/badge.svg)](https://github.com/soft-keeper/treesize-keeper/actions/workflows/windows-build.yml)

[简体中文](README.md) | **English**

A disk-space analyzer for Windows built with native WPF (C# 9 / .NET Framework 4.8). It recreates the core experience of TreeSize Free: **scan a drive or folder quickly, inspect space usage, percentages and file/folder counts in a tree table, and clean up disk space directly from the app.**

| Item | Details |
| --- | --- |
| Current version | **1.2.0** |
| Executable | `dist\TreesizeKeeper.exe` (ship together with `TreesizeKeeper.exe.config` in the same folder) |
| Installer | `dist\TreesizeKeeper-Setup-1.2.0.exe` (Inno Setup installer, signed with the test certificate by default) |
| Requirements | Windows 10 / 11 (.NET Framework 4.8 ships with Windows — no extra runtime to install) |
| Build environment | .NET SDK (built with .NET SDK 5.0.400, targeting `net48`); zero NuGet dependencies |
| Data & privacy | Fully offline; nothing is uploaded; scanning is read-only and never modifies scanned files |
| Repository | <https://github.com/soft-keeper/treesize-keeper> |
| Issues | <https://github.com/soft-keeper/treesize-keeper/issues> |

> Note: TreesizeKeeper is an independent re-implementation. It is not affiliated with JAM Software and contains none of its code, icons or other assets. TreeSize is a trademark of JAM Software.

---

## Table of Contents

- [Screenshots](#screenshots)
- [Quick Start](#quick-start)
- [Features](#features)
- [Delete Refresh Mechanism](#delete-refresh-mechanism)
- [Shortcuts & Context Menu](#shortcuts--context-menu)
- [Build](#build)
- [Tests](#tests)
- [Repository Layout](#repository-layout)
- [Implementation Notes](#implementation-notes)
- [Known Limitations](#known-limitations)
- [Contact Us](#contact-us)
- [Disclaimer](#disclaimer)

---

## Screenshots

### Home

![TreesizeKeeper Home](docs/screenshots/home.png)

### Scan Results

![TreesizeKeeper Scan Results](docs/screenshots/scan.png)

### About

![TreesizeKeeper About](docs/screenshots/about.png)

---

## Quick Start

1. Double-click `dist\TreesizeKeeper.exe` (or run `dist\TreesizeKeeper-Setup-1.2.0.exe` and launch from the Start menu). The Home page lists every available drive with a capacity/usage bar.
2. Click a drive card to scan it. Click "Select folder…" to browse a directory tree and **tick multiple folders to scan at once**.
3. You can also drag folders into the window, or pass them on the command line:

   ```bat
   TreesizeKeeper.exe "D:\some\folder"
   TreesizeKeeper.exe "D:\folderA" "E:\folderB"
   ```

4. After the scan finishes:
   - Click column headers to sort (default: Allocated descending);
   - Click the chevron at the start of a row, or double-click a folder, to expand/collapse it;
   - Use the filter box at the top right to filter by name as you type (supports `*` and `?`);
   - Right-click a row to open it, reveal it in Explorer, copy its path, view properties, or move it to the Recycle Bin;
   - Export CSV / JSON from "Home / More", or adjust columns, units and scan scope under "View / Scan / Options".

> Files placed directly inside a folder are aggregated into a synthetic `[N files]` group node (expanding it reveals the individual files), matching the behaviour of TreeSize.

---

## Features

### Scanning & Statistics

- Enumerates directory entries directly through Win32 `FindFirstFileExW` (`FindExInfoBasic` + `FIND_FIRST_EX_LARGE_FETCH`) with a worker pool (up to 8 threads); a scan can be stopped at any time and keeps partial results
- Collects, for every node:
  - **Size**: logical size (exact byte sum)
  - **Allocated**: rounded up to the volume cluster size; compressed / sparse / reparse files use the actual value from `GetCompressedFileSizeW`
  - **Files / Folders**: recursive counts (a folder does not count itself)
  - **% of Parent**: node size relative to its parent
  - **Modified**: local timestamp
- Real volume information: free space, total capacity, cluster size, file system (NTFS / exFAT / ReFS, …)
- Local disks, removable drives, network drives and UNC paths; long-path support (`\\?\` prefix + `longPathAware` manifest)
- Multiple paths are de-duplicated when nested; multiple roots are aggregated under a virtual root node
- Inaccessible folders are skipped and counted; skipped counts appear at the bottom-right of the status bar. Running as administrator lets the scanner read more protected folders

### Tree Table

- TreeSize-style layout: the Name column embeds a **yellow gradient usage bar** (length = % of parent) and the Percent column embeds a **blue-grey heat bar**
- Other columns: Allocated, Files, Folders, % of Parent, Modified. The Name column renders a formatted "size prefix + name"
- Sort by any column (Name / Size / Allocated / Files / Folders / Percent / Modified); sorting is lazy and cached per folder
- Expand / collapse: Expand All (capped at 50,000 rows to protect memory), Expand One Level, Collapse All, Collapse to Root
- Filtering: case-insensitive substring match by name with `*` / `?` wildcards; every matching branch is expanded with its ancestors shown; capped at 100,000 nodes / 30,000 rows with an on-screen truncation notice
- Virtualized row list (`VirtualizingStackPanel` + pixel scrolling + container recycling) keeps large directories responsive
- Full keyboard support: arrows, Enter, Space, Delete, Ctrl+C, Ctrl+E, Ctrl+F, Ctrl+O, F5, Esc, Alt+←/→
- Ribbon icon buttons share an 82px height, 36px icon slot and top alignment; two-line captions use `LineStackingStrategy="BlockLineHeight"` with a fixed 16px line height, so labels such as "Allocated / Space", "File / Count", "Percent / age" and "Auto / Unit" are never clipped

### Disk Cleanup

- Open file / folder, reveal in Explorer, scan only this folder, copy path / full details, show Windows properties
- **Delete**: asks for confirmation first (configurable), then moves the item to the Recycle Bin through the Shell (restorable from the Recycle Bin). Scan roots and drive roots are protected and cannot be deleted from the app
- Refreshing after a delete is **local and tree-preserving**: a successful delete never rescans the disk or rebuilds other branches (see [Delete Refresh Mechanism](#delete-refresh-mechanism))

### Scan Scope & Exclusions

- Include / exclude hidden files and system files
- Optional "Follow reparse points (junctions / symbolic links)": resolves the real target of a reparse folder and tracks visited targets to avoid loops and double counting (off by default)
- Exclusion rules (one per line, or separated by semicolons):
  - Name / wildcard: `node_modules`, `*.tmp`, `Thumbs.db`
  - Relative path fragment: `Windows\WinSxS`, `AppData\Local\Temp`
  - Absolute path prefix: `D:\Temp\build`, `C:\Windows\Logs`
- Changing exclusion rules automatically rescans the current folder with the new rules

### Export & More

- Export the current view as **CSV** (UTF-8 with BOM, opens directly in Excel) or **JSON** (the visible rows of the current table)
- Copy a text summary (total size, allocated, file / folder counts, volume free space, elapsed time, excluded / skipped counts)
- Units: Auto / fixed GB / MB / KB (1 KB = 1024 bytes)
- Recent scans, window size & position, visible columns, scan options, exclusions, sort, unit and the delete-confirmation toggle are saved to
  `%APPDATA%\TreesizeKeeper\settings.json` (unhandled-exception diagnostics go to `error.log` in the same folder)
- Home page shows drive capacity cards (usage >90% red, >75% orange) and recent scans
- "Help → About" shows the version, a short feature list, **project home and issue links** (clickable) and the disclaimer
- The UI itself is in Simplified Chinese and follows the TreeSize Free layout (File / Home / Scan / View / Options / Help / More)

---

## Delete Refresh Mechanism

Refreshing after a delete follows one unified pipeline — **maintain before delete → delete → confirm after delete → sync model and view at minimal cost** — which is lighter and safer than rescanning the whole root:

| Stage | Behaviour |
| --- | --- |
| Pre-delete maintenance | Verifies the target still exists on disk, that the model context (parent folder / file group) is intact, and records the owning real root |
| Delete | Moves the item to the Recycle Bin via `Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory / DeleteFile`; a user cancellation is not treated as an error |
| Post-delete confirmation | Trusts the **actual state on disk** (not just whether the API threw): the target is gone / still exists / was already absent |
| Sync model | Target is gone: **detach the node in memory only**, walk up the parent chain subtracting logical size, allocated size, file count and folder count, refresh the parent folder's modified time, and recompute "% of parent" for every directory on the ancestor chain, its file group and the group's direct files. An emptied file group is removed; a non-empty one is renamed and recomputed. The whole step is **O(tree height)** with no disk I/O and no root rescan |
| Local fallback | Target still exists (locked / partially deleted / leftovers after cancel): rescan just that one directory in place and splice it back into the model (or re-read one file's metadata and adjust the ancestor deltas). Other branches are untouched |
| Last-resort fallback | If the model and disk disagree (e.g. the target was moved away externally beforehand), rescan only the real root that contains the target, then restore expansion and selection as described below |
| View update | Only visible rows are rebuilt; every expanded directory and `[N files]` group is restored by full path; an active filter is re-applied with the same pattern and selection lands on the nearest surviving row (parent or containing file group). **No tree rebuild, no lost expansion state** |

Other refresh entry points preserve the tree as well:

- `F5` / "Refresh" rescans the same roots and then restores every previously expanded branch (including file groups) and the selected row by path; if the old selection no longer exists it falls back to the first row
- Automatic rescans triggered by changing scan options or exclusion rules follow the same rule

> Note: moving an item to the Recycle Bin is a same-volume rename. The scanned root's totals decrease by exactly the removed item's size (identical to a disk rescan), but the volume's free space does not increase. To see the Recycle Bin's footprint change, rescan the volume root (e.g. `C:\`).

---

## Shortcuts & Context Menu

| Shortcut | Action |
| --- | --- |
| `Ctrl + O` | Choose folders to scan |
| `F5` | Rescan the current folder (keeps expansion state and selection) |
| `Esc` | Stop scanning; when idle, clear the filter |
| `Ctrl + F` | Focus the filter box |
| `Ctrl + C` | Copy the path of the selected item |
| `Ctrl + E` | Export the current view as CSV |
| `Enter` / `Space` | Expand / collapse a folder; open a file with its default app |
| `→` / `←` | Expand or enter the first child / collapse or jump to the parent |
| `Delete` | Move the selected item to the Recycle Bin |
| `Alt + ←` / `Alt + →` | Go back / forward between scan locations |

Row context menu: Open, Reveal in Explorer, Scan Only This Folder, Expand / Collapse, Copy Path, Copy Full Details, Properties, Delete.

---

## Build

Requirements: Windows + .NET SDK (built here with .NET SDK 5.0.400 targeting `net48`; Visual Studio 2022 can also open `src\TreesizeKeeper\TreesizeKeeper.csproj`).

```bat
build.bat
```

Or manually:

```bat
dotnet build src\TreesizeKeeper\TreesizeKeeper.csproj -c Release
```

Outputs:

```text
src\TreesizeKeeper\bin\Release\net48\TreesizeKeeper.exe
src\TreesizeKeeper\bin\Release\net48\TreesizeKeeper.exe.config
```

`TreesizeKeeper.exe.config` enables the .NET Framework 4.8 long-path switches; always distribute it next to the exe (`build.bat` copies both into `dist\`).

### Building the Inno Setup Installer

Requirements: Windows + [Inno Setup 6](https://jrsoftware.org/isdl.php) + Windows SDK (`signtool.exe` for code signing).

```bat
build-installer.bat
```

The script first calls `build.bat` to refresh `dist\TreesizeKeeper.exe`, then compiles `installer\TreesizeKeeper.iss` into:

```text
dist\TreesizeKeeper-Setup-1.2.0.exe
```

By default the application (`dist\TreesizeKeeper.exe`), installer and uninstaller are signed with `installer\certs\treesizekeeper-test.pfx`. This is a self-signed test certificate bundled with the repository (password `TreesizeKeeper-Test-2026`, see `installer\certs\README.md`); it is intended for small-scale install testing only and must not be used for public releases. On test machines, run `installer\certs\trust-test-cert.bat` as administrator to add the certificate to the local Trusted Root and Trusted Publishers stores. To build an unsigned installer locally, run `build-installer.bat --unsigned`.

The script locates `ISCC.exe` automatically in `PATH`, the per-user `Programs\Inno Setup 6` folder, and `Program Files (x86)` / `Program Files`, and finds the newest `signtool.exe` under the Windows SDK (Windows Kits) directory. Set `TREESIZEKEEPER_CERT_PASSWORD` to override the certificate password.

### GitHub Actions Build (Windows)

The repository uses `.github/workflows/windows-build.yml` to build the Windows version automatically on GitHub-hosted `windows-latest` runners:

- Triggers: pushes to `main`, pull requests, pushes of `v*` tags, or manual `workflow_dispatch`
- Pipeline: checkout → install .NET SDK → run `build.bat` to produce `dist\TreesizeKeeper.exe` → generate test data and run the 51 smoke-test assertions → install Inno Setup 6 and run `build-installer.bat` to produce the signed installer
- Artifacts: download `TreesizeKeeper-windows` from the workflow run's Artifacts section (`TreesizeKeeper.exe`, `TreesizeKeeper.exe.config`, `TreesizeKeeper-Setup-1.2.0.exe`)
- Releases: pushing a `v*` tag creates a GitHub Release automatically with the Windows artifacts attached

---

## Tests

`tests\ScannerSmokeTests` is a console smoke-test suite for the scanner, exclusion rules, sorting, formatting, JSON and export (51 assertions):

```bat
python tests\create_testdata.py D:\code\temp2\ts_testdata
dotnet run --project tests\ScannerSmokeTests -c Release -- "D:\code\temp2\ts_testdata"
```

Coverage:

- Full scan compared field-by-field against a filesystem walk (logical bytes, file count, folder count)
- Bottom-up roll-up consistency (children sum equals the folder's own totals, percentage ranges, file groups)
- Exclusion rules (name / relative path / absolute path / wildcard) and the hidden-files switch
- Multi-root virtual root, nested-root de-duplication, cancellation token, formatting, JSON parsing, sort state
- CSV / JSON export and the text summary

`tests\create_testdata.py` generates a deterministic tree (144 files, ~129 MB) containing hidden attributes, `node_modules`, `*.tmp`, `[60 files]` / `[72 files]` groups and `emptydir`.

---

## Repository Layout

```text
treesize-keeper/
├─ .editorconfig                 # Shared code style (indent / line endings / charset)
├─ .gitattributes                # Text / binary attributes and EOL rules
├─ .github/workflows/windows-build.yml  # GitHub Actions: Windows build / tests / installer / release
├─ .gitignore                    # Ignores bin/obj, IDE files and temp files (dist/ is tracked)
├─ build.bat                     # One-step build + copy artifacts into dist/
├─ build-installer.bat           # Build and sign the Inno Setup installer
├─ README.md                     # Simplified Chinese README (default)
├─ README_EN.md                  # English README (this file)
├─ dist/                         # Ready-to-run deliverables and installer
│  ├─ TreesizeKeeper.exe
│  ├─ TreesizeKeeper.exe.config
│  └─ TreesizeKeeper-Setup-1.2.0.exe
├─ docs/screenshots/             # Screenshots used in the READMEs (home.png / scan.png / about.png)
├─ installer/
│  ├─ TreesizeKeeper.iss         # Inno Setup 6 script
│  └─ certs/                     # Default test signing certificate, trust script and notes
└─ src/TreesizeKeeper/
│  ├─ App.xaml / App.xaml.cs     # Entry point and global exception logging
│  ├─ MainWindow.xaml / .xaml.cs # Title bar, Ribbon, Home, table, status bar and all interaction logic
│  ├─ Assets/                    # App icon (app.ico / app.png)
│  ├─ Models/
│  │  ├─ ScanNode.cs             # Scan node (folder / file / file group / virtual root)
│  │  ├─ TreeSortState.cs        # Sort field and comparer
│  │  ├─ RowVM.cs                # Row view-model for the virtualized table
│  │  ├─ ColumnLayout.cs         # Shared column width / visibility state
│  │  └─ ScanOptions.cs / ScanResult.cs / AppSettings.cs / RangeObservableCollection.cs
│  ├─ Services/
│  │  ├─ NativeMethods.cs        # Win32 P/Invoke (FindFirstFileEx, clusters, volumes, Shell icons, …)
│  │  ├─ FileScanner.cs          # Scan engine (worker pool, roll-up, file groups, cancellation)
│  │  ├─ ExclusionMatcher.cs     # Exclusion rule matching
│  │  ├─ PathUtil.cs / VolumeInfo.cs / FormatUtil.cs
│  │  ├─ ShellIcons.cs           # Windows Shell icon loading and caching
│  │  ├─ Exporter.cs             # CSV / JSON / summary export
│  │  └─ SettingsService.cs / JsonUtil.cs / PercentToBrushConverter.cs
│  ├─ Dialogs/
│  │  ├─ DirectoryPickerWindow   # Directory picker (drive list + lazy tree + multi-select)
│  │  ├─ ExclusionsWindow        # Exclusion rules and scan scope
│  │  └─ HelpWindow / AboutWindow (About includes project home and issue links)
│  ├─ Themes/
│  │  ├─ Icons.xaml              # Vector icon geometries
│  │  └─ Styles.xaml             # Ribbon, table, buttons, scrollbars, menus, …
│  ├─ App.config / app.manifest  # Runtime, long-path and high-DPI manifest
│  └─ TreesizeKeeper.csproj
└─ tests/
   ├─ ScannerSmokeTests/         # Scanner / export / formatting smoke tests
   └─ create_testdata.py         # Deterministic test-data generator
```

---

## Implementation Notes

- **Scan engine**: a single `FindFirstFileExW` call yields attributes, size and last-write time. Worker threads scan directories in parallel and push subdirectories back onto a shared job queue. Because parents are always enqueued before their children, iterating the enqueue order in reverse after the scan rolls up every folder's totals in O(N) without recursion.
- **File groups**: direct files of a folder are rolled into a `[N files]` node during finalization, taking part in sorting and percentage calculation while keeping per-file size and allocation.
- **Allocated space**: regular files use `ceil(size / cluster) * cluster`; compressed / sparse / reparse files use `GetCompressedFileSizeW` and are then rounded up to a cluster.
- **Reparse-point safety**: recursion only happens when the user explicitly enables "Follow reparse points". Target folders are resolved through `GetFinalPathNameByHandleW` and tracked in a visited set, preventing loops and double counting through junctions such as `Application Data`.
- **Long paths**: Win32 enumeration and size queries use `\\?\` extended paths; `App.config` enables the .NET 4.8 long-path switches; the manifest declares `longPathAware`.
- **Post-delete model sync**: after detaching a node or splicing an in-place rescan, `ScanNode.InvalidateSortCache()` invalidates cached sorted children immediately and percentages are recomputed up the ancestor chain. A node produced by an in-place rescan has its `ExplicitPath` marker cleared when spliced back as a subtree, so it is not mistaken for a protected scan root.
- **Performance trade-offs**: sorting and filtering are computed on demand; the table uses pixel-level virtualization; filter and Expand All have node / row caps with on-screen notices so huge disks cannot exhaust memory.
- **No third-party libraries**: apart from .NET Framework assemblies (WPF and `Microsoft.VisualBasic` for Recycle Bin deletion) there are no NuGet dependencies, which keeps offline builds and distribution simple.
- **Ribbon layout**: large icon buttons are 82px tall with top-aligned content and a 36px icon slot; two-line captions use a fixed 16px line height so the second line is never clipped under font fallback or DPI changes.

---

## Known Limitations

- Hard-linked files are counted under every path; this is common for directory-level scanners (no MFT / File-ID based de-duplication).
- NTFS MFT / USN journals are not read directly; full-scan speed on huge volumes depends on folder count and random I/O (this machine's D:\ has ~6.15M files and ~780K folders; ~40 s cold).
- Reparse points show 0 bytes and are not expanded by default; when following is enabled, a target that has already been visited is likewise not expanded to avoid double counting.
- Filter caps: 100,000 nodes / 30,000 rows; Expand All cap: 50,000 rows; exports contain only the currently visible rows (affected by filter, collapse state and sort).
- Deletion always goes to the Recycle Bin (never permanent). Protected system folders or files held open by other programs may fail to delete; the system error is shown. When a folder is in use, Explorer may show its "Folder In Use (Retry / Cancel)" prompt: choosing Cancel keeps the current view and triggers one in-place verification of that branch, so any partial removal is reflected immediately.
- Directories that cannot be read without administrator rights are skipped and counted in the status bar.
- Single-window, single-result view; use Back / Forward and recent scans to switch locations. No multi-tab or dark theme.
- 1 KB = 1024 bytes, matching Windows Explorer and TreeSize binary units.
- Settings are stored in `%APPDATA%\TreesizeKeeper\settings.json` (unhandled-exception diagnostics go to `error.log` in the same folder); uninstalling the app does not remove this folder.
- The application UI is in Simplified Chinese; the README is available in Simplified Chinese and English.

---

## Contact Us

- **Project home**: <https://github.com/soft-keeper/treesize-keeper>
- **Issues**: feel free to open an Issue at <https://github.com/soft-keeper/treesize-keeper/issues>

---

## Disclaimer

This software is an independent re-implementation. It is not affiliated with JAM Software in any way and contains none of its code, icons or other assets. TreeSize is a trademark of JAM Software.
