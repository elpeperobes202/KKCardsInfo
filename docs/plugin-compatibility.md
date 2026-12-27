# Plugin compatibility review

This document summarizes the Koikatsu / Koikatsu Sunshine plugin review used to
validate KKCardsInfo's reference extraction and the **Possible references**
heuristic. It is based on real card/scene payloads from the test library and on
public plugin source where available.

## Reference model

- **Authoritative structured references:** `com.bepis.sideloader.universalautoresolver`
  (and legacy `EC.Core.Sideloader.UniversalAutoResolver`). These are the only
  fields counted as **Used**, **Used via migration**, **Missing**, **Disabled**,
  or **Game mismatch**.
- **Plugin IDs:** every other KKEx plugin ID/version is listed separately and
  is never checked as a missing mod.
- **Possible references:** a separate raw-GUID heuristic search. Matches are
  never counted as used or missing, and structured UAR GUIDs are excluded from
  the heuristic results. Short GUIDs (under 6 characters) are ignored, and a
  match must be delimited by non-token bytes (ASCII letters, digits, `_`, `-`,
  and `.` adjacent to a match cause it to be rejected). This prevents GUIDs
  embedded inside longer tokens (for example `RandomPlay` inside `RandomPlay5`)
  from appearing as possible references. Large non-UAR binary values (64 KB or
  more, such as embedded textures) are skipped by the heuristic scanner.

## Findings

### `com.bepis.sideloader.universalautoresolver`

- Present in all reviewed cards and scenes.
- Character data uses `info`; scenes use `itemInfo`, `patternInfo`, and the
  `mapInfoGUID` / `filterInfoGUID` / `rampInfoGUID` / `bgmInfoGUID` fields with
  their stored name/author/website metadata.
- Verified as the only plugin containing authoritative zipmod GUID dependencies
  in the reviewed corpus.

### `com.deathweasel.bepinex.uncensorselector`

- Stores `BodyGUID`, `PenisGUID`, and `BallsGUID` in extended data.
- These are **uncensor manifest selection IDs**, read from the plugin's own
  uncensor XML (`BodyData`, `PenisData`, `BallsData`), not Sideloader/zipmod
  GUIDs.
- Examples observed: `Default.Body.Male`, `SoS`, `balls.color_match_big`.
- Treated as plugin-only data; never checked as missing mods.

### `org.njaecha.plugins.treenodenaming`

- Stores a MessagePack dictionary of workspace tree-node IDs to display names in
  the `names` field. Source confirms it only saves/restores those names.
- Can contain arbitrary names such as `RandomPlay1..5`, which previously caused
  false possible-reference matches for the `RandomPlay` mod.
- Token-boundary filtering prevents those matches; the plugin remains listed as
  a plugin ID only.

### `MigrationHelper`

- Stores a binary info list in `Info` containing mod GUID/version metadata.
- Matches seen in the sample were already covered by UAR references in the same
  characters/scenes. Public source was not located; the payload behaves like
  auxiliary migration/version metadata rather than the authoritative item
  resolution data.
- Kept as plugin-only metadata. It is not promoted to structured Used/Missing
  references.

### `madevil.kk.wtf`

- `WhateverTheFuckRules` and `MigrationInfos` contain fields such as `SrcGUID`
  with mod GUID strings (for example `[Grafko]Danzai Bunny`).
- Values observed in the sample were also present in UAR and look like copied
  accessory/source metadata.
- Kept as plugin-only metadata; not promoted to structured dependencies.

### Texture and binary-data plugins

The following plugins store embedded textures, serialized plugin state, or
free-form blobs and are not dependency sources. Their large values are skipped
by the streaming KKEx parser when extracting UAR references:

- `com.deathweasel.bepinex.materialeditor` (`TextureDictionary`, material
  property blobs; observed up to ~570 MB inside an embedded character)
- `KSOX` / `KCOX` (Koi overlay texture storage, `_TextureID_*`, `Lookup`,
  `Overlays`)
- `com.deathweasel.bepinex.studioimageembed` (`FrameData`, `BGData`)
- `vnge_*`, `timeline`, `kkpe`, `Additional_Card_Info`, `KKVMDPlayExtSave`,
  `PluginListTool`, `madevil.kk.ca`, and similar metadata containers

These remain listed in Other plugins but their contents are not treated as mod
dependencies.

### Other metadata-only fields

Fields such as `KKABMPlugin.ABMData`, `moreAccessories`, `Accessory_States`,
`HairAccessoryCustomizer`, `ClothingUnlocker`, `Pushup`, `DynamicBoneEditor`,
and similar plugins store per-item/accessory indices or serialized plugin state.
Sideloader/UAR resolves the actual zipmod identity; these fields do not define
mod dependencies and are kept as plugin-only information.

## Heuristic notes

- Possible references can still report a real GUID string found in free-form
  text, XML/JSON, or plugin metadata that is not in UAR. This is intentional:
  the tab is labeled heuristic and never affects Used/Missing/Unused results.
- Disabling **Enable raw-GUID heuristic scan** in High Performance mode skips
  this scan entirely and leaves the Possible references tab empty.
