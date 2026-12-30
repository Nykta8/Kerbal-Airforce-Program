# Plugin source

`KerbalAirforceProgram.cs` is the whole source of `KerbalAirforceProgram.dll`. The plugin has no compile-time dependency on BDArmory: its modules are found by name at run time.

| Module | What it does |
|---|---|
| `KAPCountermeasureBay` | Opens the flare and chaff doors before a salvo, closes them afterwards |
| `KAPGunDoor` | Opens the gun door while the gun fires, spins the barrels |
| `KAPStealth` | Radar signature: grows with open bays, landing gear, hook, pylons and other things that stick out |
| `KAPBayCloser` | Closes the weapon bay after its last weapon has left |
| `KAPMissileDoor` | Bay door that carries a missile on its inner face (YK-23, K-35) |
| `KAPBayStation` | K-35: roof stations of the bays, GPS target from the EOTS camera |
| `KAPVariant` | K-35: properties of a part that change with the variant A, B or C |
| `KAPLiftSystem`, `KAPLiftCore` | K-35B: hover, transition and the control of the lift system |
| `KAPSwivelNozzle`, `KAPRollNozzle` | K-35B: three-bearing nozzle, roll nozzles in the wings |
| `KAPWingFold` | K-35C: folding wing panel |
| `KAPTailhook` | K-35: hook, catches the wires of Aircraft Carrier Accessories |
| `KAPRefuel` | K-35: refueling receptacle and probe |
| `KAPSensorWindow`, `KAPTflirPage` | K-35: EOTS window and its page in the cockpit |
| `KAPHelmet`, `KAPTouchPage`, `KAPSeat`, `KAPAlarm` | Cockpit: helmet symbols, touch screen, ejection seat, PULL UP warning |
| `KAPSideLight`, `KAPFormationLight`, `KAPGearLight`, `KAPApproachLight` | Navigation, formation, landing and approach lights |
| `KAPNodeKeeper` | Keeps free attach nodes of old craft files at the positions of the current config |
| `KAPSteadySignature` | Vessel module: refreshes BDArmory's reference mass after a missile launch, so the radar cross section is not re-rendered |

The remaining modules (`KAPWeaponBay`, `KAPNozzle`, `KAPNozzleCant`, `KAPEngineVariant`) belong to work in progress and are not used by the parts of this release.

## Building

The release DLL is compiled with the C# 5 compiler that comes with Windows. References are the KSP assemblies in `KSP_x64_Data\Managed`. Run in this folder, with `KSP` set to your game folder:

```bat
set "KSP=C:\Path\To\Kerbal Space Program"
set "M=%KSP%\KSP_x64_Data\Managed"
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /noconfig /nostdlib+ /optimize+ /target:library /out:KerbalAirforceProgram.dll /r:"%M%\mscorlib.dll" /r:"%M%\System.dll" /r:"%M%\System.Core.dll" /r:"%M%\Assembly-CSharp.dll" /r:"%M%\UnityEngine.dll" /r:"%M%\UnityEngine.CoreModule.dll" /r:"%M%\UnityEngine.AnimationModule.dll" /r:"%M%\UnityEngine.PhysicsModule.dll" /r:"%M%\UnityEngine.UI.dll" /r:"%M%\UnityEngine.InputLegacyModule.dll" /r:"%M%\UnityEngine.AudioModule.dll" /r:"%M%\UnityEngine.ParticleSystemModule.dll" /r:"%M%\UnityEngine.IMGUIModule.dll" /r:"%M%\UnityEngine.TextRenderingModule.dll" KerbalAirforceProgram.cs
```
