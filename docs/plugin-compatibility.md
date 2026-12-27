# Plugin compatibility review

This document summarizes the Koikatsu / Koikatsu Sunshine plugin review used to
validate KKCardsInfo's reference extraction and the **Possible references**
heuristic. It is based on real card/scene payloads from the test library and on
public plugin source where available.

## Reference model

- **Authoritative structured references:** `com.bepis.sideloader.universalautoresolver`
  (and legacy `EC.Core.Sideloader.UniversalAutoResolver`), plus verified
  plugin-owned dependency definitions declared by mods (Material Editor shader
  names and Uncensor Selector body/penis/balls IDs, including BetterPenetration
  variants). These are counted as **Used**, **Used via migration**, **Missing**,
  **Disabled**, or **Game mismatch**. Unmatched plugin-owned names/IDs (built-in
  shaders, `Default.Body.*`, etc.) are ignored rather than reported as missing.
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

### `com.deathweasel.bepinex.uncensorselector` and BetterPenetration

- Stores `BodyGUID`, `PenisGUID`, and `BallsGUID` (and legacy `UncensorGUID`)
  in extended data.
- Mod manifests declare `<KK_UncensorSelector><body|penis|balls><guid>...`
  entries. KKCardsInfo reads those definitions from root `manifest.xml`, matches
  them by category against the card fields, and marks the matching loaded mod
  **Used** with source **Uncensor Selector** in the References tab.
- BetterPenetration body/penis/balls variants use the same Uncensor Selector
  manifest definitions, so they are matched through the same mechanism.
- Legacy `UncensorGUID` values are resolved through `<migration>` entries in
  manifests (for example the `KK_UncensorSelector Base` mod).
- `KK_UncensorSelector Base` is marked used as base support whenever a loaded
  card contains Uncensor Selector data.
- Built-in/default IDs such as `Default.Body.Male` that match no loaded mod are
  ignored and never reported as missing.
- When multiple loaded mods declare the same used selector ID, all matching
  loaded mods are marked Used conservatively.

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

### Material Editor shader dependencies

- Shader mods declare their shaders in root `manifest.xml` as
  `<MaterialEditor><Shader Name="...">`.
- Cards, scenes, and embedded characters store assigned shaders in Material
  Editor's `MaterialShaderList` data (`ShaderName`).
- KKCardsInfo reads only `MaterialShaderList` through selective streaming
  parsing and matches those shader names against loaded mods' manifest
  definitions. Matches mark the mod **Used** with source **Material Editor
  shader**; unmatched/built-in shader names are ignored.
- If multiple loaded mods declare the same used shader name, all matching
  loaded mods are marked Used conservatively.

### Texture and binary-data plugins

The following plugins store embedded textures, serialized plugin state, or
free-form blobs that are not dependency sources. Their large values are skipped
by the streaming KKEx parser:

- `com.deathweasel.bepinex.materialeditor` (`TextureDictionary`, material
  property blobs; observed up to ~570 MB inside an embedded character). Only
  its manifest shader definitions and `MaterialShaderList` are used for
  dependency matching.
- `KSOX` / `KCOX` (Koi overlay texture storage, `_TextureID_*`, `Lookup`,
  `Overlays`)
- `com.deathweasel.bepinex.studioimageembed` (`FrameData`, `BGData`)
- `vnge_*`, `timeline`, `kkpe`, `Additional_Card_Info`, `KKVMDPlayExtSave`,
  `PluginListTool`, `madevil.kk.ca`, and similar metadata containers

These remain listed in Other plugins but their embedded contents are not
treated as mod dependencies.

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
