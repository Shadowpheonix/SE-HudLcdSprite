# SE-HudLcdSprite (HudLcd 3) - Modified

A client-side plugin for **Space Engineers 1** that draws LCD and text-surface content directly on your HUD.

This project is based on [StarCpt/SE-HudLcdSprite](https://github.com/StarCpt/SE-HudLcdSprite), which was based on [Jawastew/HudLCd](https://github.com/Jawastew/HudLcd) but gave no attribution or mention of the licensing.

It incorporates features implemented by Kapitan Oczywisty's [HudLcd v2 1/2 beta w/ Multi-screen blocks](https://steamcommunity.com/sharedfiles/filedetails/?id=2005632342).

!!! NOTE: I have minimal coding skills.  All changes made in this fork were done using AI (including merging of the code written by others).


## Requirements

- Space Engineers 1
- Pulsar Plugin Loader

## Usage

1. Place an LCD or a block with text surfaces (e.g. a cockpit) on the same grid as your cockpit.
2. Tag the surface (see below).
3. Sit in the cockpit. Tagged surfaces appear on your HUD.

The plugin is active only while you control a cockpit.

### Tag syntax

```
hudlcd#:X:Y:Scale:Color
```

| Field | Description | Default |
|---|---|---|
| `#` | Surface number on the block. Optional. | `0` |
| X | Left edge of the surface: `-1` left to `1` right | `-0.98` |
| Y | Top edge of the surface: `1` top to `-1` bottom | `-0.2` |
| Scale | Size multiplier | LCD font size |
| Color | Named color for text (e.g. `red`) | LCD font color |

Leave a field empty to keep its default, e.g. `hudlcd::0.5`.

### Where to put the tag

- **Custom Data** (any block with text surfaces): one line per surface. Case-insensitive. The tag must start the line unless *Scan all text* is enabled.
  ```
  hudlcd:-0.98:0.5:1.0:white
  hudlcd2:0.3:-0.4:0.8:red
  ```
  If several lines target the same surface, the first one is used. Numbers beyond the block's surface count are ignored.
- **Public Title** (LCD panels): a title starting with lowercase `hudlcd` configures surface 0.

### Inline color tags (Text and Images content)

`<color=name>`, `<color=r,g,b>`, `<color=r,g,b,a>`, and `<reset>`. A color stays active until changed or reset, including on following lines.

## Settings

Open the plugin's configuration dialog from your plugin loader.

| Setting | Default | Description |
|---|---|---|
| Enabled | On | Turns HUD drawing on or off. |
| Scan all text | Off | Detect `hudlcd` anywhere in a Custom Data line. |

Stored in `Storage/HudSpriteSettings.json` in your Space Engineers user data folder.

## Changes from the upstream behavior

Previously, tagged Custom Data lines were assigned to surfaces in order (first tagged line to surface 0, second to surface 1, and so on). Now an unnumbered tag always means surface 0, and other surfaces need an explicit number. Existing setups that relied on multiple unnumbered lines must be renumbered.

## Limitations

- Images in Text and Images mode are not drawn; only text is.
- Script surfaces require a working block.
- Multiplayer works fine when loaded on the client side.  Loading on server side Has not been tested.


## Building

Open `SE-HudSprite.sln`. The project targets .NET Framework 4.8 and references game and Pulsar assemblies via the `Bin64` and `%AppData%\Pulsar` paths.

## Credits

Based on [StarCpt/SE-HudLcdSprite](https://github.com/StarCpt/SE-HudLcdSprite). The tag syntax follows the original HudLcd mod. License: see the upstream repository (not verified).
