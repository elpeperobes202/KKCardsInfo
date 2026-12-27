# KKCardsInfo
> This is an AI-made program, although I reviewed it quite thoroughly during its development (all of it).

A Windows desktop app that shows which Sideloader mods (zipmods) your Koikatsu and Koikatsu Sunshine character and scene cards need. It compares the cards with your mods folder and reports used, missing, disabled and unused mods.

> [!WARNING]
> Always review your unused mods before deleting them! Some important mods may not be detected by the program.
 
> Koikatsu Sunshine support has had limited testing with real cards.
 
![preview](previewImage.png)
 
## Requirements
 
- Windows 10 or 11 (x64)
- Character or Studio scene cards (`.png`)
- Mods as `.zipmod` or `.zip` archives with a `manifest.xml` at their root

## Download

Get `KKCardsInfo-1.1.0-win-x64.exe` from the [latest release](https://github.com/elpeperobes202/KKCardsInfo/releases/latest). No .NET installation is required.
 
## Usage
 
1. Add your cards, one by one or by folder. You can combine character and scene cards.
2. Add one or more mods folders. Subfolders are included.
3. Review the results: missing, disabled and unused mods, plus any diagnostics.
4. Optionally, move unused mods to an `unusedMods` folder or send them to the Recycle Bin.
 
> [!WARNING]
> "Unused" only means that none of the **loaded** cards reference the mod. Load every card you care about (and check *Possible references*) before moving or deleting anything. Coordinate cards are not supported, so mods used only by them may appear as unused.
 
## Features
 
- **Card details:** thumbnail, name, game, card type, size, path, embedded character count and warnings.
- **Mod status:** Used, Used via migration, Missing, Disabled, Game mismatch or Not checked.
- **Global summary:** total missing mods across all loaded cards, unused mods, loaded mods and diagnostics.
- **Sideloader-like duplicate handling:** the higher version wins. Disabled archives are also detected.
- **Plugin-owned dependencies:** Material Editor shader definitions and Uncensor Selector / BetterPenetration body/penis/balls IDs declared in mod manifests are matched against card data and counted as used; built-in/unmatched values are ignored.
- **Possible references:** a separate, heuristic search for mod GUIDs stored elsewhere in a card. It never marks a mod as used or missing.
- **Safe cleanup:** files that cannot be recycled are never deleted permanently without your confirmation.
- **Search, progress and cancel** for large collections.
- **Settings:** Default and High Performance modes, and an optional error log.
 
## Limitations
 
- Coordinate/outfit cards are not supported.
- Matching is by GUID only. Other plugin IDs are listed but not checked.
- Metadata from non-UAR plugins is not treated as a dependency. See [plugin compatibility](docs/plugin-compatibility.md).
- Unpacked mod folders are not recognized.
- The app does not launch the game, modify cards or extract archives.
- The interface is English only.
 
## Building from source
 
Requires the .NET 10 SDK with the Windows Desktop (WPF) workload.
 
```powershell
dotnet build KKCardsInfo.slnx
dotnet test tests\KKCardsInfo.Core.Tests\KKCardsInfo.Core.Tests.csproj
dotnet run --project src\KKCardsInfo.Wpf\KKCardsInfo.Wpf.csproj -c Release
```
 
To publish a self-contained single-file executable:
 
```powershell
dotnet publish src\KKCardsInfo.Wpf\KKCardsInfo.Wpf.csproj -c Release
```
 
Output: `src\KKCardsInfo.Wpf\bin\Release\net10.0-windows\win-x64\publish\KKCardsInfo.exe`
 
See [technical notes](docs/technical-notes.md) for parsing and performance details.
 
