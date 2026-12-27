## What it is / purpose

KKCardsInfo is a Windows desktop app that inspects Koikatsu and Koikatsu Sunshine character and scene `.png` cards, extracts their Sideloader/zipmod GUID references, and compares them with a scanned mods folder to show used, missing, disabled, and unused mods.

## Features

- Add individual `.png` cards or recursively add cards from a folder; cards accumulate across loads and duplicate paths are skipped. Remove selected cards or clear the list.
- Load multiple mods folders cumulatively: when mods are already loaded, choose **Keep & Add**, **Replace**, or **Cancel**. Same GUID and same version mods are skipped, reported in a scrollable summary, and listed in Diagnostics.
- Read **Koikatsu** and **Koikatsu Sunshine** character cards (including the `【KoiKatuCharaSP】` and `【KoiKatuCharaS】` Koikatsu-compatible headers) and Studio scene cards, including embedded scene characters and legacy trailing `KKEx` character data.
- Show a preview thumbnail (toggle **Show thumbnails** off for metadata-only mode), card name, file name, game, card type, file size, path, embedded character count, and format warnings.
- Extract structured Sideloader references from:
  - Character UAR data: `info` entries (`ModID`/`GUID`, stored name/author/website, property, slot, local slot, category).
  - Scene UAR data: `itemInfo`, nested `patternInfo` GUIDs, and `mapInfoGUID`, `filterInfoGUID`, `rampInfoGUID`, `bgmInfoGUID` with their stored metadata.
  - Embedded scene character UAR data and legacy UAR plugin IDs.
- List other embedded plugin IDs separately without checking them as missing.
- Scan a mods folder recursively for `.zipmod` and `.zip` files plus common disabled variants (`.zi_mod`, `.zi_`, `.zipmod.disabled`, `.zip.disabled`).
- Read root `manifest.xml` metadata: GUID, name, version, author, website, description, game tags, and migrations (`Migrate`, `MigrateAll`, `StripAll`).
- Mirror Sideloader duplicate resolution: higher manifest version wins; equal versions prefer the longer relative filename; versionless copies fall back to newest write time.
- Classify each structured reference as **Used**, **Used via migration**, **Missing**, **Disabled**, **Game mismatch**, or **Not checked**.
- Aggregate **Missing mods** across all loaded cards, list active **Unused mods**, show all **Loaded mods** with active/disabled/shadowed status, and collect **Diagnostics** with a scrollable full-message detail pane.
- Select unused mods with File Explorer-style multi-selection (click, Ctrl+click, Shift+click, Ctrl+A) and either move them to a sibling `unusedMods` folder or send them to the Windows Recycle Bin. Cleanup requires loaded cards and a completed analysis.
- Run a separate heuristic raw-GUID scan for **Possible references**; matches are shown in their own tab and never mark a mod as used or missing. GUIDs shorter than 6 characters are skipped because they produce overwhelming random binary matches.
- Search the card list by name, file, game, type, path, or reference details.
- Run card reading, mod scanning, and analysis in the background with smoothed ETA, progress, and **Cancel**. Card reading uses bounded parallelism, scene markers are found in one SIMD-accelerated pass, and raw-GUID heuristic scanning uses a dense Aho-Corasick automaton with bounded parallel per-card scanning.
- Log unexpected UI and task exceptions to `%LOCALAPPDATA%\KKCardsInfo\logs` and keep the app running when possible.

## Limitations / out of scope

- Coordinate/outfit cards are not supported.
- The app does not launch the game, modify cards, extract archives, inspect archive contents for references, or recognize unpacked mod folders. It mirrors what Sideloader would load from archive files in the selected folder. Optional unused-mod cleanup only moves selected archive files to a sibling `unusedMods` folder or sends them to the Windows Recycle Bin.
- Matching is GUID-only. Plugin IDs are shown separately and are not checked for presence.
- Heuristic **Possible references** are byte-pattern matches only; GUIDs shorter than 6 characters are ignored, compressed or encoded GUIDs may be missed, and unrelated longer GUID strings may still produce false positives (for example as substrings of asset names). They are never counted as used or missing.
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

The built test project currently runs 106 synthetic-fixture tests.

## Project structure

```text
KKCardsInfo/
  KKCardsInfo.slnx
  Directory.Build.props
  src/
    KKCardsInfo.Core/
      Cards/      CardReader, CardModels, Lz4Block, BytePatternScanner
      Common/     EtaEstimator
      ExtData/    MessagePackReader, KkExParser
      Studio/     StudioRefExtractor (UniversalAutoResolverData)
      Mods/       ModScanner, ModModels, ManifestVersionComparer, ModCleanupService
      Analysis/   AnalysisReportBuilder, AnalysisModels, GuidPatternScanner
    KKCardsInfo.Wpf/
      App.xaml
      Resources/Styles.xaml
      Views/      MainWindow, LongTextDialog
      ViewModels/ MainViewModel, CardItemViewModel, RowModels
      Services/   DialogService, ThumbnailService, RecycleBinFileRemover, AppLog
      Converters/ InverseBoolToVisibilityConverter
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
```

## Known issues

- Automated tests use synthetic fixtures; in addition, parsing and analysis were validated against a real sample of 17 cards (including Studio scenes with embedded characters and `KoiKatuCharaSP` cards) and 389 zipmods with zero format warnings or scanner diagnostics. Real KKS cards, disabled/duplicate mods, migrations, and game-mismatch cases still need broader real-world coverage.
- Unusual or malformed cards may be rejected or produce warnings when they exceed internal safety caps (block index 64 MB, block 512 MB, preview prefix 64 MB, Parameter block 16 MB) or contain data the custom MessagePack/LZ4 readers do not understand. Large KKEx blocks can be legitimate: Material Editor cards may embed tens or hundreds of megabytes of textures.
- The raw-GUID scanner uses a dense Aho-Corasick transition table for speed; very large mod libraries can use tens of megabytes for the automaton, with a sparse fallback above 32,768 states.
- UI settings such as the mods folder and thumbnail toggle are not persisted between launches.
- The GUI is built and published from this environment, but desktop interaction has not been run inside WSL; run it on Windows for interactive use.

## Roadmap

- Expand real-world validation with more Koikatsu/Koikatsu Sunshine collections, including KKS cards, disabled and duplicate mods, migrations, and game-mismatch cases.
- Add optional high-performance tuning: cached/incremental analysis, fused card-read plus raw-GUID scanning, and configurable parallelism or memory limits.
- Add optional detailed views for character profile fields, scene objects/embedded characters, per-reference slots/properties, and technical block/version information.
- Add report export (CSV/JSON), bulk clipboard copy, and persistent settings.
- Add localization and optional packaged/self-contained distribution.
