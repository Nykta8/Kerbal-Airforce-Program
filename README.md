# Kerbal Airforce Program

![K-35A in beast mode, K-35B with its lift doors open and K-35C with folded wings](docs/images/cover_2.0.jpg)

Stockalike, Kerbal-scale replicas of famous jets for **Kerbal Space Program 1.12.5**. Every aircraft is built from just a few parts.

## [Download the latest version](https://github.com/Nykta8/Kerbal-Airforce-Program/releases/latest)

Take `KerbalAirforceProgram-<version>.zip` from the *Assets* of the release.

## Aircraft

| | K-35 | K-22 | YK-23 |
|---|---|---|---|
| Based on | F-35 Lightning II, variants A, B and C | F-22 Raptor | YF-23 Black Widow II |
| Weapon bays | Two bays: one AIM-120D on each door, a second one or a bomb on the roof | Main bay (up to six AIM-120D) and two side bays (one AIM-9X each) | Main bay (four AIM-120D), one AIM-9X on each bay door |
| External weapons | Two bomb pylons and one AIM-9X rail under each wing | - | - |
| Gun | K-35A: GAU-22/A behind its own door | M61A2 behind its own door | - |
| Targeting camera | EOTS under the nose | - | - |
| Countermeasures | Flares and chaff behind doors | Flares and chaff behind doors | - |
| Aerial refueling (AARS) | A: receptacle, B and C: probe | Receptacle | - |
| Cockpit | Custom IVA with touch screen and helmet symbols | Custom IVA | Custom IVA |
| Liveries | One | One | PAV-1 *Black Widow II* and PAV-2 *Gray Ghost* |

### K-35: three variants

Choose the variant in the part menu.

| K-35A | K-35B | K-35C |
|---|---|---|
| ![K-35A with external bombs](docs/images/k35a_beast_mode.jpg) | ![K-35B in hover](docs/images/k35b_hover.jpg) | ![K-35C with folded wings](docs/images/k35c_folded.jpg) |
| Built-in gun, refueling receptacle | Lift fan, swiveling nozzle and roll nozzles: short take-off, hover and vertical landing | Big folding wing, landing hook, launch bar, twin nose wheels |

![K-35B in hover from behind](docs/images/k35b_hover_rear.jpg)

### Weapons

All weapons need BDArmory Plus.

| Weapon | Type | Fits |
|---|---|---|
| AIM-120D AMRAAM | Medium range radar guided missile | All aircraft |
| AIM-9X Sidewinder | Short range infrared missile | K-22 and YK-23 inside, K-35 on the wing rails |
| GBU-31 JDAM | 2000 lb GPS guided bomb | Bays of the K-35A and K-35C, pylons |
| GBU-32 JDAM | 1000 lb GPS guided bomb | Bays of all K-35 variants, pylons |
| AGM-154C JSOW | Glide bomb with fold-out wings | Bays of the K-35C, pylons |
| GBU-53/B StormBreaker | Small glide bomb, four on a BRU-61/A rack | Bays of the K-35A, pylons |

![GBU-31, GBU-53/B, AGM-154C, BRU-61/A rack with GBU-53/B, GBU-32](docs/images/weapons_2.0.jpg)

### K-22 and YK-23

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

- BDArmory Plus: missiles, bombs, guns, radar, EOTS camera, countermeasures, stealth
- RasterPropMonitor: cockpit screens, HUD, helmet symbols and switches
- Waterfall and Restock Waterfall Expansion: engine plumes
- AARS (Automated Aerial Refueling System): aerial refueling of the K-22 and the K-35
- Aircraft Carrier Accessories: arresting wires for the hook of the K-35

No DLC needed.

## Installation

1. Install the required mods.
2. Copy `GameData/Kerbal airforce program` from the release archive into the `GameData` folder of your game. Do not rename the folder: the parts find their textures by this path.
3. When you update, delete the old folder first. Craft files keep working.
4. In the editor all parts are in their own category, *Kerbal Airforce Program*, with one group per aircraft.

## Assembly and controls

- Start with the fuselage. Every part has its own node: wings first, then flaps and ailerons on the wings.
- For left and right parts, choose the side in the part menu first, then snap the part onto its node. Do not rotate it.
- K-35: choose the same variant (A, B or C) in every part that has the switch. The K-35B also needs the lift fan, the K-35C the folding wing panels.
- K-35 wing pylon: choose the type (bomb pylon, AIM-9X rail left or right) before you snap it on.
- K-22 side bays: use *Toggle deployment* in the editor before you attach the missile to the rail.
- YK-23 liveries are switched in the part menu.

| Action group | Function |
|---|---|
| 6 | K-35C: fold and unfold the wing (on the ground) |
| 7 | K-22 and K-35: release flares and chaff |
| 8 | K-22: main weapon bay. YK-23 and K-35: weapon bay doors |
| 9 | K-22 and K-35A: refueling receptacle. K-35B and C: refueling probe |
| 0 | K-35A and C: landing hook. K-35B: STOVL mode (hover) |
| Light | K-22 and K-35: navigation lights. YK-23: red beacons. All: canopy glow |

The formation light strips of the K-35 have their own action, *Formation lights*: put it into any group you like.

**Hovering with the K-35B:** group 0 opens the doors, turns the nozzle down and starts the lift fan. Throttle 50 % holds the height, more climbs, less sinks. W S move forward and back, Q E sideways, A D turn. Group 0 again in the air: the aircraft accelerates by itself and closes the doors when the wing carries it.

**Dropping bombs from the K-35:** look at the target with the EOTS camera, lock the point, then drop. The EOTS sets the GPS target by itself.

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

- Aircraft models based on [F-35 Lightning II](https://sketchfab.com/3d-models/f-35-lightning-ii-fighter-jet-free-b1ab1c0090e34b0fbfe667e706023e6d), [F-22 Raptor](https://sketchfab.com/3d-models/f-22-raptor-fighter-jet-free-508de5c48845456bb033fb267ebe1d1e) and [YF-23 Black Widow II](https://sketchfab.com/3d-models/yf-23-black-widow-ii-fighter-jet-free-f61b51dbfb684db6acf14435bac8cd3c) by **bohmerang**, CC BY-NC-SA 4.0
- Missile models from **KerbalField** by BahamutoD & Kerwis, CC BY-SA 4.0
- K-22 and K-35 engine effects adapted from **Restock Waterfall Expansion / Stock Waterfall Effects** (AtomicTech, KnightofStJohn), CC BY-NC-SA 4.0
- Made with the help of AI tools

## License

[CC BY-NC-SA 4.0](LICENSE.txt), including the plugin source. The missiles AIM-120D and AIM-9X in `Parts/Weapons` stay under CC BY-SA 4.0. The full list of adapted works is in [LICENSE.txt](LICENSE.txt).

This is a fan-made mod. It is not affiliated with the makers of the game, any aircraft manufacturer or any air force.
