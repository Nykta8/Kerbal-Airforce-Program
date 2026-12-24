# Kerbal Airforce Program

![YK-23 and K-22 at sunset](docs/images/cover.jpg)

Stockalike, Kerbal-scale replicas of famous jets for **Kerbal Space Program 1.12.5**. Every aircraft is built from just a few parts.

## [Download the latest version](https://github.com/Nykta8/Kerbal-Airforce-Program/releases/latest)

Take `KerbalAirforceProgram-<version>.zip` from the *Assets* of the release.

## Aircraft

| | K-22 | YK-23 |
|---|---|---|
| Based on | F-22 Raptor | YF-23 Black Widow II |
| Weapon bays | Main bay (up to six AIM-120D) and two side bays (one AIM-9X each) | Main bay (four AIM-120D), one AIM-9X on each bay door |
| Gun | M61A2 behind its own door | - |
| Countermeasures | Flares and chaff behind doors | - |
| Aerial refueling | Yes, with AARS | - |
| Cockpit | Custom IVA | Custom IVA |
| Liveries | One | PAV-1 *Black Widow II* and PAV-2 *Gray Ghost* |

| K-22 | YK-23 |
|---|---|
| ![K-22 parts](docs/images/k22_exploded.jpg) | ![YK-23 parts](docs/images/yk23_exploded.jpg) |

![K-22 and YK-23 in formation](docs/images/formation.jpg)

The images on this page are Blender renders of the mod's own models.

## Dependencies

**Required**

- ModuleManager
- B9PartSwitch

**Recommended**

- BDArmory Plus: missiles, gun, radar, countermeasures, stealth
- RasterPropMonitor: cockpit screens, HUD and switches
- Waterfall and Restock Waterfall Expansion: engine plumes
- AARS (Automated Aerial Refueling System): aerial refueling of the K-22

No DLC needed.

## Installation

1. Install the required mods.
2. Copy `GameData/Kerbal airforce program` from the release archive into the `GameData` folder of your game. Do not rename the folder: the parts find their textures by this path.
3. In the editor all parts are in their own category, *Kerbal Airforce Program*, with one group per aircraft.

## Assembly and controls

- Start with the fuselage. Every part has its own node: wings first, then flaps and ailerons on the wings.
- For left and right parts, choose the side in the part menu first, then snap the part onto its node. Do not rotate it.
- K-22 side bays: use *Toggle deployment* in the editor before you attach the missile to the rail.
- YK-23 liveries are switched in the part menu.

| Action group | Function |
|---|---|
| 7 | K-22: release flares and chaff |
| 8 | K-22: main weapon bay. YK-23: weapon bay doors |
| 9 | K-22: refueling receptacle |
| Light | K-22: navigation lights. YK-23: red beacons. Both: canopy glow |

## What is in this repository

| Path | Contents |
|---|---|
| `GameData/Kerbal airforce program/Parts` | Part configs, models (`.mu`) and textures (`.dds`) |
| `GameData/Kerbal airforce program/Spaces` | Cockpits (IVA): models, props and screen pages |
| `GameData/Kerbal airforce program/Plugins` | Compiled plugin |
| [`Source`](Source) | Source code of the plugin and how to build it |

## Bug reports

Please open an [issue](../../issues) and attach your `KSP.log` and a list of installed mods.

## Credits

- Aircraft models based on [F-22 Raptor](https://sketchfab.com/3d-models/f-22-raptor-fighter-jet-free-508de5c48845456bb033fb267ebe1d1e) and [YF-23 Black Widow II](https://sketchfab.com/3d-models/yf-23-black-widow-ii-fighter-jet-free-f61b51dbfb684db6acf14435bac8cd3c) by **bohmerang**, CC BY-NC-SA 4.0
- Missile models from **KerbalField** by BahamutoD & Kerwis, CC BY-SA 4.0
- K-22 afterburner adapted from **Restock Waterfall Expansion / Stock Waterfall Effects** (AtomicTech, KnightofStJohn), CC BY-NC-SA 4.0
- Made with the help of AI tools

## License

[CC BY-NC-SA 4.0](LICENSE.txt), including the plugin source. The missiles in `Parts/Weapons` stay under CC BY-SA 4.0. The full list of adapted works is in [LICENSE.txt](LICENSE.txt).

This is a fan-made mod. It is not affiliated with the makers of the game, any aircraft manufacturer or any air force.
