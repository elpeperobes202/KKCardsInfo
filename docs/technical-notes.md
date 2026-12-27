# Technical notes
 
## Card parsing
 
- Supports Koikatsu and Koikatsu Sunshine character cards (including the `【KoiKatuCharaSP】` and `【KoiKatuCharaS】` headers) and Studio scene cards, including embedded characters and legacy trailing `KKEx` data.
- References are read from character UAR `info` entries; scene `itemInfo`, `patternInfo`, `mapInfoGUID`, `filterInfoGUID`, `rampInfoGUID` and `bgmInfoGUID`; embedded character data; and legacy UAR plugin IDs.
- KKEx blocks are streamed and can exceed 512 MB. Huge non-UAR plugin values are skipped without allocation.
- Truncated files are partially recovered when possible, with a warning.
- Safety caps: block index 64 MB, Parameter block 16 MB, preview prefix 64 MB.
 
## Mod scanning
 
- Extensions: `.zipmod`, `.zip`, `.zi_mod`, `.zi_`, `.zipmod.disabled`, `.zip.disabled`.
- Manifest fields: GUID, name, version, author, website, description, game tags and migrations (`Migrate`, `MigrateAll`, `StripAll`).
- `schema-ver="1"` is expected. Other values add a warning.
- Duplicates: the higher version wins; equal versions prefer the longer relative filename; versionless copies use the newest write time.
- When adding another mods folder, mods with the same GUID and version are skipped and reported.
 
## Possible references

- GUIDs shorter than 6 characters are ignored and matches must be token-delimited.
- Non-UAR binary values of 64 KB or more are skipped.
- Uses a chunked Aho-Corasick scan (dense table, with a sparse fallback above 32,768 states). Large mod libraries can use tens of megabytes.

## Plugin-owned dependencies

- Material Editor shader names are read from `<MaterialEditor><Shader Name="...">` in mod manifests and matched against `MaterialShaderList` (`ShaderName`) in cards/scenes/embedded characters.
- Uncensor Selector / BetterPenetration body/penis/balls IDs are read from `<KK_UncensorSelector>` in mod manifests and matched against `BodyGUID`, `PenisGUID`, and `BallsGUID` in cards. Legacy `UncensorGUID` values use manifest `<migration>` entries.
- `KK_UncensorSelector Base` is treated as base support and marked used when a card contains Uncensor Selector data.
- Matching marks mods Used; unmatched built-in/default names and IDs are ignored, not reported as missing.
 
## Cleanup
 
- Requires loaded cards and a completed analysis.
- Moved mods go to `unusedMods` next to the first mods root (extra roots use subfolders). Cross-volume moves use copy and delete.
- "Select all unused" asks for a strong confirmation. "Select unused except Possible refs" excludes possible references.
 
## Settings and logs
 
`settings.json` and `KKCardsInfo.log` are stored beside the executable, or in `%LOCALAPPDATA%\KKCardsInfo` if that folder is read-only. Logging is disabled by default.
 
