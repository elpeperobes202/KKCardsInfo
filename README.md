## What it is / purpose

KKCardsInfo is a Windows desktop app that inspects Koikatsu and Koikatsu Sunshine character and scene `.png` cards, extracts their Sideloader/zipmod GUID references, and compares them with a scanned mods folder to show used, missing, disabled, and unused mods.

## Features

- Add individual `.png` cards or recursively add cards from a folder; cards accumulate across loads and duplicate paths are skipped. Remove selected cards or clear the list.
- Load multiple mods folders cumulatively: when mods are already loaded, choose **Keep & Add**, **Replace**, or **Cancel**. Same GUID and same version mods are skipped, reported in a scrollable summary, and listed in Diagnostics.
- Read **Koikatsu** and **Koikatsu Sunshine** character cards (including the `【KoiKatuCharaSP】` and `【KoiKatuCharaS】` Koikatsu-compatible headers) and Studio scene cards, including embedded scene characters and legacy trailing `KKEx` character data. Oversized plugin data is streamed and skipped without loading it into memory; truncated character/scene files recover complete entries and report clear file-integrity warnings.
- Show a preview thumbnail (toggle **Show thumbnails** off for metadata-only mode), card name, file name, game, card type, file size, path, embedded character count, and format warnings.
- Extract structured Sideloader references from:
  - Character UAR data: `info` entries (`ModID`/`GUID`, stored name/author/website, property, slot, local slot, category).
  - Scene UAR data: `itemInfo`, nested `patternInfo` GUIDs, and `mapInfoGUID`, `filterInfoGUID`, `rampInfoGUID`, `bgmInfoGUID` with their stored metadata.
  - Embedded scene character UAR data and legacy UAR plugin IDs.
- List other embedded plugin IDs separately without checking them as missing.
- Scan a mods folder recursively for `.zipmod` and `.zip` files plus common disabled variants (`.zi_mod`, `.zi_`, `.zipmod.disabled`, `.zip.disabled`), reading archive manifests in parallel with configurable workers.
- Read root `manifest.xml` metadata: GUID, name, version, author, website, description, game tags, and migrations (`Migrate`, `MigrateAll`, `StripAll`).
- Mirror Sideloader duplicate resolution: higher manifest version wins; equal versions prefer the longer relative filename; versionless copies fall back to newest write time.
- Classify each structured reference as **Used**, **Used via migration**, **Missing**, **Disabled**, **Game mismatch**, or **Not checked**.
- Aggregate **Total missing mods** across all loaded cards/scenes (with a global summary banner and totals), list active **Unused mods**, show all **Loaded mods** with active/disabled/shadowed status, and collect **Diagnostics** with a scrollable full-message detail pane.
- Select unused mods with File Explorer-style multi-selection (click, Ctrl+click, Shift+click, Ctrl+A); the selection summary shows count and total size. **Select all unused** asks for strong warning confirmation; **Select unused except Possible refs** uses a lighter confirmation, excludes mods listed under Possible references, and reports whether any were excluded. All moved mods go into one `unusedMods` folder next to the first loaded mods root (extra roots use subfolders); cross-volume moves fall back to copy+delete. Move selected mods there or send them to the Windows Recycle Bin; cleanup requires loaded cards and a completed analysis.
- Recycle Bin cleanup uses a recycle-only Windows Shell operation and never silently falls back to permanent deletion. After a warning pre-confirmation, recyclable files are sent to the bin; all files Windows cannot recycle are left untouched, listed together in a scrollable batch dialog, and handled by user choice (move all to `unusedMods`, permanently delete with a second strong confirmation, or leave all in place). A scrollable post-action summary dialog always follows.
- After a successful move to `unusedMods`, the folder opens in File Explorer once per Move action. Double-click a card/scene, unused mod, or loaded mod row to reveal it in File Explorer; the card detail pane also has an **Open in Explorer** button.
- A wait cursor is shown while any operation is busy (loading, scanning, analysis, cleanup) and is suppressed while modal dialogs are open; it is always restored afterward or on exit.
- Run a separate heuristic raw-GUID scan for **Possible references**; matches are shown in their own tab and never mark a mod as used or missing. GUIDs shorter than 6 characters are skipped, matches must be token-delimited, and large non-UAR binary plugin blobs (for example embedded textures) are skipped. See [`docs/plugin-compatibility.md`](docs/plugin-compatibility.md) for the plugin review.
- Search cards/scenes by name, file, type, game, path, load error, or reference details (with a clear search hint/placeholder). Failed-to-load cards appear in the left list with error status; clicking a Diagnostics row selects the matching card. Long text areas support horizontal scrolling, with a **Wrap text** toggle in the long-text dialog.
- Run card reading, mod scanning, and analysis in the background with smoothed ETA, progress, and **Cancel**. Card reading uses bounded parallelism, scene markers are found in one SIMD-accelerated pass, mod manifests are scanned in parallel, and raw-GUID heuristic scanning uses chunked dense Aho-Corasick scanning with bounded per-card/in-file parallelism, binary-range skipping, and byte-level scan progress.
- Provide a **Settings** dialog with **Default** and **High Performance** modes. High Performance exposes real card/analysis/mod-scan worker counts, scan buffer size, and a raw-GUID heuristic scan toggle, with dynamic warnings (CPU starvation, memory use, HDD thrashing, empty Possible references) and confirmation for aggressive settings.
- Persist settings in `settings.json` beside the executable; if that folder is read-only, both settings and logs fall back to `%LOCALAPPDATA%\KKCardsInfo`. Optional exception logging is disabled by default and writes `KKCardsInfo.log` beside the executable when enabled. The app keeps running after unexpected UI/task exceptions when possible.
- An **Info** button shows the app version and opens the repository in the browser: `https://github.com/elpeperobes202/KKCardsInfo`.

## Limitations / out of scope

- Coordinate/outfit cards are not supported.
- The app does not launch the game, modify cards, extract archives, inspect archive contents for references, or recognize unpacked mod folders. It mirrors what Sideloader would load from archive files in the selected folder. Optional unused-mod cleanup only moves selected archive files into the single `unusedMods` folder or sends them to the Windows Recycle Bin.
- Matching is GUID-only. Plugin IDs are shown separately and are not checked for presence.
- **Non-UAR plugin metadata:** `migrationhelper`, `madevil.kk.wtf`, and similar plugins can contain copied mod GUIDs or version info; these are documented in [`docs/plugin-compatibility.md`](docs/plugin-compatibility.md) and are not treated as authoritative dependencies. `Possible references` remains heuristic and never counts as used or missing. Large binary plugin values (64 KB or more in non-UAR plugin data, such as embedded textures) are skipped during the heuristic scan.
- V1 deliberately omits detailed character profile fields, embedded character names/scene object breakdowns, per-reference slot/property details, and technical block/version listings.
- The UI is English-only in v1.

## Requirements and compatibility

- Windows 10 or 11 (x64). The .NET 10 SDK (including Windows Desktop/WPF workload) is required to build; the published single-file EXE is self-contained and runs without installing .NET.
- Cards: `.png` character cards and Studio scene cards for Koikatsu / Koikatsu Sunshine.
- Mods: `.zipmod` and `.zip` archives using a root `manifest.xml` (exact lowercase name). `schema-ver="1"` is expected; other values keep the mod but add a warning.
- Building from WSL/Linux is supported through `EnableWindowsTargeting` in the WPF project; run the Windows SDK with Windows paths.

## How to build and run

Run these commands from the repository root on Windows:

```powershell
dotnet build KKCardsInfo.slnx
dotnet test tests\KKCardsInfo.Core.Tests\KKCardsInfo.Core.Tests.csproj
dotnet run --project src\KKCardsInfo.Wpf\KKCardsInfo.Wpf.csproj -c Release
```

Self-contained single-file Windows x64 publish (outputs only `KKCardsInfo.exe`):

```powershell
dotnet publish src\KKCardsInfo.Wpf\KKCardsInfo.Wpf.csproj -c Release
```

The default output is `src\KKCardsInfo.Wpf\bin\Release\net10.0-windows\win-x64\publish\KKCardsInfo.exe`.

The built test project currently runs 125 synthetic-fixture tests.

## Project structure

```text
KKCardsInfo/
  KKCardsInfo.slnx
  Directory.Build.props
  docs/
    plugin-compatibility.md
  src/
    KKCardsInfo.Core/
      Cards/      CardReader, CardModels, Lz4Block, BytePatternScanner
      Common/     EtaEstimator, FileByteRange
      Configuration/ PerformanceSettings, PerformanceAdvisor
      ExtData/    MessagePackReader, MessagePackStreamReader, KkExParser
      Studio/     StudioRefExtractor (UniversalAutoResolverData)
      Mods/       ModScanner, ModModels, ManifestVersionComparer, ModCleanupService
      Analysis/   AnalysisReportBuilder, AnalysisModels, GuidPatternScanner
    KKCardsInfo.Wpf/
      App.xaml
      Resources/Styles.xaml
      Views/      MainWindow, SettingsWindow, InfoWindow, LongTextDialog, UnrecyclableModsDialog
      ViewModels/ MainViewModel, CardItemViewModel, RowModels
      Services/   DialogService, ThumbnailService, SafeRecycleBinService, ExplorerService, BusyCursor, AppLog, SettingsManager
      Converters/ InverseBoolToVisibilityConverter, StringEmptyToVisibilityConverter
  tests/
    KKCardsInfo.Core.Tests/
      Fixtures/   Synthetic card/mod/MessagePack builders
      MessagePackReaderTests.cs
      Lz4BlockTests.cs
      BytePatternScannerTests.cs
      CharacterCardTests.cs
      SceneCardTests.cs
      ModScannerTests.cs
      ModCleanupServiceTests.cs
      AnalysisReportBuilderTests.cs
      GuidPatternScannerTests.cs
      ManifestVersionComparerTests.cs
      EtaEstimatorTests.cs
      PerformanceSettingsTests.cs
```

## Known issues

- Automated tests use synthetic fixtures; parsing and analysis were also validated against a real sample of 20 cards (including a 637 MB scene with a ~570 MB Material Editor blob inside an embedded character, a truncated character card, a truncated scene, and `KoiKatuCharaSP` cards) and 389 zipmods. Real KKS cards, disabled/duplicate mods in the real library, migrations, and game-mismatch cases still need broader real-world coverage.
- Unusual or malformed cards may be rejected or produce warnings when they exceed internal safety caps (block index 64 MB, Parameter block 16 MB, preview prefix 64 MB) or contain data the custom MessagePack/LZ4 readers do not understand. KKEx blocks are parsed in streaming mode and can exceed 512 MB; huge non-UAR plugin values are skipped without allocation. Truncated scene extended data is recovered when possible with an explicit warning.
- The raw-GUID scanner uses a dense Aho-Corasick transition table for speed; very large mod libraries can use tens of megabytes for the automaton, with a sparse fallback above 32,768 states.
- Performance settings and the logging toggle persist in `settings.json` (beside the EXE, or `%LOCALAPPDATA%\KKCardsInfo` when the EXE folder is read-only). Loaded card/mod lists and the thumbnail toggle are not persisted between launches.
- The GUI is built and published from this environment, but desktop interaction has not been run inside WSL; run it on Windows for interactive use.

## Roadmap

- Expand real-world validation with more Koikatsu/Koikatsu Sunshine collections, including KKS cards, disabled and duplicate mods, migrations, and game-mismatch cases.
- Add optional further performance work: cached/incremental analysis, fused card-read plus raw-GUID scanning, and intra-file scanning for very large single cards.
- Add optional detailed views for character profile fields, scene objects/embedded characters, per-reference slots/properties, and technical block/version information.
- Add report export (CSV/JSON), bulk clipboard copy, and optional last-session restore.
- Add localization and optional packaged/self-contained distribution.
