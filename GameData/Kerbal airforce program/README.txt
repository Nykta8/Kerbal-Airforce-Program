KERBAL AIRFORCE PROGRAM 2.0
by Nykta
For Kerbal Space Program 1.12.5

Stockalike, Kerbal-scale stealth fighters:
  K-35 Lightning II      (Lockheed Martin F-35, variants A, B and C)      NEW
  K-22 Raptor            (Lockheed Martin F-22)
  YK-23 Black Widow II   (Northrop/McDonnell Douglas YF-23)


INSTALLATION
------------
1. Install the required mods listed below.
2. Copy the folder "Kerbal airforce program" from GameData in this archive into the GameData folder of the game.
   Do not rename it: the parts find their textures by this path.
   Updating from 1.0 or 1.1: delete the old folder first. Craft files keep working.
3. In the editor all parts are in their own category "Kerbal Airforce Program" (advanced mode), one group per aircraft.


REQUIRED MODS
-------------
- ModuleManager
- B9PartSwitch                    left/right parts, variants, liveries

STRONGLY RECOMMENDED
- BDArmory Plus                   missiles, bombs, guns, radar, EOTS, countermeasures, stealth
- RasterPropMonitor               working screens, HUD, helmet symbols and switches in the cockpits
- Waterfall + Restock Waterfall Expansion     engine plumes and sounds

OPTIONAL
- AARS (Automated Aerial Refueling System)    aerial refueling of the K-22 and the K-35
- Aircraft Carrier Accessories                arresting wires for the hook of the K-35

The mod does not need any DLC.


ASSEMBLY
--------
- Start with the fuselage. Every part has its own node: wings first, then the flaps and ailerons on the wings.
- Left/right parts: choose the side in the part menu, then snap the part onto its node. Do not rotate it.
- K-35: choose the same variant (A, B or C) in the menu of every part that has the switch.
  K-35B: add the lift fan. K-35C: add the folding wing panels to the ends of the wings.
- K-35 wing pylon: choose the type in the part menu before you snap it on (bomb pylon, AIM-9X rail left, AIM-9X rail right).
- YK-23 liveries (PAV-1 Black Widow II, PAV-2 Gray Ghost) are switched in the part menu.


DEFAULT ACTION GROUPS
---------------------
  6       K-35C: fold and unfold the wing (on the ground)
  7       K-22, K-35: release flares and chaff (the doors open by themselves)
  8       weapons bays: K-22 main bay, YK-23 and K-35 bay doors
  9       K-22: refueling receptacle, K-35A: refueling receptacle, K-35B and C: refueling probe
  0       K-35A and C: landing hook, K-35B: STOVL mode (hover)
  Light   K-22, K-35: navigation lights, YK-23: red beacons on the engine nacelles, all: canopy glow
The formation light strips of the K-35 have their own action "Formation lights": put it into any group you like.


K-35B: HOVER
------------
- Group 0 opens the doors, turns the nozzle down and starts the lift fan. Press it again in the air to fly away: the aircraft
  accelerates by itself and closes everything when the wing carries it.
- Throttle 50 % holds the height, more climbs, less sinks. W S forward and back, Q E sideways, A D turn.


WEAPONS (BDArmory Plus)
-----------------------
- K-35, inside: one AIM-120D on each bay door, and on the roof of each bay one more AIM-120D or a bomb:
    K-35A  GBU-31, GBU-32 or a BRU-61/A rack with four GBU-53/B
    K-35B  GBU-32
    K-35C  GBU-31, GBU-32 or AGM-154
- K-35, outside: two bomb pylons and one AIM-9X rail under each wing. External weapons spoil the small radar signature.
- Bombs: look at the target with the EOTS camera of the K-35, lock the point, then drop. The EOTS sets the GPS target by itself.
- K-35A: GAU-22/A gun with 181 rounds behind a door over the left intake.
- K-22: up to six AIM-120D in the main bay, one AIM-9X in each side bay, M61A2 gun behind its own door.
  Side bay: use "Toggle deployment" in the editor before you attach the missile to the rail.
- YK-23: four AIM-120D in the bay and one AIM-9X on each bay door.
  For the AIM-9X on the doors set "In Custom Cargo Bay" to AG8 in the menu of the missile.
- The bay opens by itself when you select a weapon in it.
- All aircraft are hard to see on radar while everything is closed. Open bays, gear, hook and pylons make them visible.


WHAT'S NEW IN 2.0
-----------------
- New aircraft: K-35 Lightning II in three variants.
    K-35A  air force version with the gun and the refueling receptacle
    K-35B  short take-off and vertical landing with a lift fan, a swiveling nozzle and roll nozzles in the wings
    K-35C  carrier version with the big folding wing, the landing hook and the refueling probe
- K-35 cockpit with one wide touch screen, helmet symbols that follow your head, and an ejection seat.
- EOTS under the nose: infrared camera, target tracking, laser.
- New weapons: GBU-31 and GBU-32 JDAM, AGM-154 JSOW, GBU-53/B StormBreaker with the BRU-61/A rack.
- External pylons for the K-35 ("beast mode").
- K-22: the navigation lights now work on both wings.
- K-22 and YK-23: the PULL UP warning now works for aircraft.


CREDITS AND LICENSES
--------------------
See LICENSE.txt. In short: this mod is free, non-commercial, CC BY-NC-SA 4.0. Aircraft models are based on the work of bohmerang.
