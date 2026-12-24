# Plugin source

`KerbalAirforceProgram.cs` is the whole source of `KerbalAirforceProgram.dll`. The plugin has no compile-time dependency on BDArmory: its modules are found by name at run time.

| Module | What it does |
|---|---|
| `KAPCountermeasureBay` | Opens the flare and chaff doors before a salvo, closes them afterwards |
| `KAPGunDoor` | Opens the gun door while the gun fires, spins the barrels |
| `KAPStealth` | Radar signature: grows with open bays, landing gear and air brake |
| `KAPBayCloser` | Closes the weapon bay after its last missile has left |
| `KAPMissileDoor` | YK-23 bay door that carries an AIM-9X on its inner face |
| `KAPNodeKeeper` | Keeps free attach nodes of old craft files at the positions of the current config |
| `KAPSteadySignature` | Vessel module: refreshes BDArmory's reference mass after a missile launch, so the radar cross section is not re-rendered |

## Building

The release DLL is compiled with the C# 5 compiler that comes with Windows. References are the KSP assemblies in `KSP_x64_Data\Managed`. Run in this folder, with `KSP` set to your game folder:

```bat
set "KSP=C:\Path\To\Kerbal Space Program"
set "M=%KSP%\KSP_x64_Data\Managed"
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /noconfig /nostdlib+ /optimize+ /target:library /out:KerbalAirforceProgram.dll /r:"%M%\mscorlib.dll" /r:"%M%\System.dll" /r:"%M%\System.Core.dll" /r:"%M%\Assembly-CSharp.dll" /r:"%M%\UnityEngine.dll" /r:"%M%\UnityEngine.CoreModule.dll" /r:"%M%\UnityEngine.AnimationModule.dll" /r:"%M%\UnityEngine.PhysicsModule.dll" /r:"%M%\UnityEngine.UI.dll" KerbalAirforceProgram.cs
```
