// Kerbal Airforce Program - part modules of the mod. No compile-time dependency on BDArmory: its modules are found by name.
// Build with the C# 5 compiler of Windows: F-22\scripts\plugin\build_plugin.py
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace KerbalAirforceProgram
{
    // Doors of the flare / chaff bays: they open BEFORE anything is released.
    // Manual: "Release countermeasures" (action, menu button) = open, wait for the doors, salvo, close.
    // BDArmory guard mode: the doors open as soon as BDArmory reports an incoming missile (missileIsIncoming), which normally happens before it fires.
    public class KAPCountermeasureBay : PartModule
    {
        [KSPField] public string animationName = "k22CM";
        [KSPField] public string doors = "";                                  // instead of a clip: "transform:degrees, ..", each turns about its own X (K-35)
        [KSPField] public float doorTime = 0.25f;                             // s, with "doors"
        [KSPField] public bool paired = true;                                 // false: one dispenser on one side, the settings count single cartridges
        [KSPField] public float closeDelay = 1.5f;                            // s after the last release / the last missile warning
        [KSPField] public float openFraction = 0.85f;                         // doors must be this far open before the salvo starts

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Flare pairs per salvo"), UI_FloatRange(minValue = 0f, maxValue = 10f, stepIncrement = 1f)]
        public float salvoFlares = 3f;
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Chaff pairs per salvo"), UI_FloatRange(minValue = 0f, maxValue = 10f, stepIncrement = 1f)]
        public float salvoChaff = 1f;
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Salvo interval (s)"), UI_FloatRange(minValue = 0.1f, maxValue = 1f, stepIncrement = 0.05f)]
        public float salvoInterval = 0.2f;
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Countermeasure doors"), UI_Toggle(enabledText = "Held open", disabledText = "Automatic")]
        public bool holdOpen = false;

        public float Openness { get; private set; }                           // 0 closed .. 1 open

        private Animation anim;
        private class Lid { public Transform t; public Quaternion rest; public float angle; }
        private readonly List<Lid> lids = new List<Lid>(); private bool Ready { get { return anim != null || lids.Count > 0; } }
        private readonly List<PartModule> flares = new List<PartModule>();
        private readonly List<PartModule> chaffs = new List<PartModule>();
        private PartModule weaponManager;
        private FieldInfo fIncoming, fFlaring, fChaffing;
        private MethodInfo mDrop;
        private float lastNeed = -1000f;
        private double lastAmount = -1;
        private bool salvo;
        private float nextSearch;

        [KSPAction("Release countermeasures")]
        public void ReleaseAction(KSPActionParam p) { Release(); }
        [KSPEvent(guiActive = true, guiName = "Release countermeasures", active = true)]
        public void ReleaseEvent() { Release(); }
        [KSPAction("Toggle countermeasure doors")]
        public void ToggleDoorsAction(KSPActionParam p) { holdOpen = !holdOpen; }

        public override void OnStart(StartState state)
        {
            Part prefab = part.partInfo == null ? null : part.partInfo.partPrefab;
            foreach (string d in doors.Split(','))
            {
                string[] kv = d.Split(':'); float v; if (kv.Length != 2 || !float.TryParse(kv[1].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) continue;
                Transform t = part.FindModelTransform(kv[0].Trim()), t0 = prefab == null ? null : prefab.FindModelTransform(kv[0].Trim()); if (t == null) { Debug.LogWarning("[KAP] countermeasure doors: no transform " + kv[0].Trim()); continue; }
                lids.Add(new Lid { t = t, rest = t0 != null ? t0.localRotation : t.localRotation, angle = v });      // a copy made in the editor may stand open
            }
            if (!paired) { Fields["salvoFlares"].guiName = "Flares per salvo"; Fields["salvoChaff"].guiName = "Chaff per salvo"; }
            Animation[] a = lids.Count > 0 ? new Animation[0] : part.FindModelAnimators(animationName);
            if (lids.Count > 0) { Openness = holdOpen ? 1f : 0f; Apply(); }
            else if (a.Length > 0)
            {
                anim = a[0];
                anim.playAutomatically = false;
                AnimationState s = anim[animationName];
                s.wrapMode = WrapMode.ClampForever; s.speed = 0f; s.enabled = true; s.weight = 1f; s.layer = 7;
                Openness = holdOpen ? 1f : 0f;
                Apply();
            }
            else Debug.LogWarning("[KAP] animation " + animationName + " not found on " + part.name);
            if (HighLogic.LoadedSceneIsFlight) StartCoroutine(FindDroppers());
        }

        private IEnumerator FindDroppers()
        {
            // the two droppers of each kind (left, right) share one resource of the part; BDArmory adds their counters up, so each takes half
            for (int i = 0; i < part.Modules.Count; i++)
            {
                PartModule m = part.Modules[i];
                if (m.moduleName != "CMDropper") continue;
                object kind = Get(m, "countermeasureType");
                bool chaff = kind != null && kind.ToString().ToLower() == "chaff";
                (chaff ? chaffs : flares).Add(m);
                if (mDrop == null) mDrop = m.GetType().GetMethod("DropCM", Type.EmptyTypes);
            }
            Share(flares); Share(chaffs);                                       // before BDArmory sums the counters (two physics steps after start)
            yield return null;
            foreach (PartModule m in flares) if (m.Events["EventDropCM"] != null) m.Events["EventDropCM"].guiActive = false;   // our button opens the doors first
            foreach (PartModule m in chaffs) if (m.Events["EventDropCM"] != null) m.Events["EventDropCM"].guiActive = false;
        }

        private void Share(List<PartModule> l)
        {
            if (l.Count < 2) return;
            foreach (PartModule m in l)
            {
                FieldInfo c = m.GetType().GetField("cmCount"), x = m.GetType().GetField("maxCMCount");
                if (c == null || x == null || c.FieldType != typeof(int) || x.FieldType != typeof(int)) return;
                c.SetValue(m, (int)c.GetValue(m) / l.Count); x.SetValue(m, Mathf.Max(1, (int)x.GetValue(m) / l.Count));
            }
        }

        private static object Get(PartModule m, string f) { FieldInfo i = m.GetType().GetField(f); return i == null ? null : i.GetValue(m); }

        private void FindWeaponManager()
        {
            if (weaponManager != null && weaponManager.vessel == vessel) return;
            weaponManager = null;
            if (Time.time < nextSearch) return;
            nextSearch = Time.time + 2f;
            foreach (Part p in vessel.parts)
                for (int i = 0; i < p.Modules.Count; i++)
                    if (p.Modules[i].moduleName == "MissileFire")
                    {
                        weaponManager = p.Modules[i]; Type t = weaponManager.GetType();
                        fIncoming = t.GetField("missileIsIncoming"); fFlaring = t.GetField("isFlaring"); fChaffing = t.GetField("isChaffing");
                        return;
                    }
        }

        private static bool Flag(FieldInfo f, object o) { return f != null && f.FieldType == typeof(bool) && (bool)f.GetValue(o); }

        private double Amount()
        {
            double a = 0; PartResource r = part.Resources["CMFlare"]; if (r != null) a += r.amount;
            r = part.Resources["CMChaff"]; if (r != null) a += r.amount; return a;
        }

        public void Update()
        {
            if (!Ready) return;
            bool want = holdOpen;
            if (HighLogic.LoadedSceneIsFlight)
            {
                FindWeaponManager();
                double a = Amount();
                if (lastAmount >= 0 && a < lastAmount) lastNeed = Time.time;                       // something was released
                lastAmount = a;
                if (weaponManager != null && (Flag(fIncoming, weaponManager) || Flag(fFlaring, weaponManager) || Flag(fChaffing, weaponManager))) lastNeed = Time.time;
                want |= salvo || Time.time - lastNeed < closeDelay;
            }
            float target = want ? 1f : 0f;
            if (Openness == target) return;
            float len = Mathf.Max(0.05f, anim != null ? anim[animationName].length : doorTime), rate = want ? 1f / len : 0.5f / len;     // they snap open and close slower
            Openness = Mathf.MoveTowards(Openness, target, rate * Time.deltaTime);
            Apply();
        }

        private void Apply()
        {
            foreach (Lid l in lids) l.t.localRotation = l.rest * Quaternion.AngleAxis(l.angle * Mathf.SmoothStep(0f, 1f, Openness), Vector3.right);
            if (anim == null) return; AnimationState s = anim[animationName]; s.enabled = true; s.weight = 1f; s.normalizedTime = Openness; anim.Sample();
        }

        public void Release()
        {
            if (salvo || !HighLogic.LoadedSceneIsFlight) return;
            if (mDrop == null) { ScreenMessages.PostScreenMessage("Countermeasures need BDArmory", 3f, ScreenMessageStyle.UPPER_CENTER); return; }
            StartCoroutine(Salvo());
        }

        private IEnumerator Salvo()
        {
            salvo = true;
            float t0 = Time.time;
            while (Ready && Openness < openFraction && Time.time - t0 < 2f) yield return null;
            int n = Mathf.Max((int)salvoFlares, (int)salvoChaff);
            for (int i = 0; i < n; i++)
            {
                if (i < (int)salvoFlares) foreach (PartModule m in flares) mDrop.Invoke(m, null);
                if (i < (int)salvoChaff) foreach (PartModule m in chaffs) mDrop.Invoke(m, null);
                lastNeed = Time.time;
                if (i < n - 1) yield return new WaitForSeconds(salvoInterval);
            }
            salvo = false;
        }

        public override string GetInfo() { return "Flares and chaff behind doors.\nThe doors open before the release.\nAutomatic with BDArmory guard mode."; }
    }

    // Door of the internal gun: snaps open when BDArmory's ModuleWeapon on this part starts its "charge" (trigger pulled; ChargeTime = delay before
    // the first round), stays open while firing, closes slowly. Also spins the barrels. Without BDArmory only the manual switch works.
    public class KAPGunDoor : PartModule
    {
        [KSPField] public string animationName = "k22Gun";
        [KSPField] public string doorTransformName = "";                       // instead of a clip: this transform turns about its own X ...
        [KSPField] public float doorAngle = 108f;                             // ... by this many degrees
        [KSPField] public string barrelTransformName = "gunBarrels";          // spins about its own Z
        [KSPField] public float openTime = 0.1f;
        [KSPField] public float closeTime = 1.5f;
        [KSPField] public float closeDelay = 2f;                              // s after the last round
        [KSPField] public float barrelSpeed = 6000f;                          // deg/s: 6000 rounds/min on six barrels = 1000 rpm
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Gun door"), UI_Toggle(enabledText = "Held open", disabledText = "Automatic")]
        public bool holdOpen = false;

        private Animation anim;
        private Transform barrels, door; private Quaternion doorRest;
        private PartModule weapon;
        private FieldInfo fCharging, fCharged, fTimeFired;
        private float open, spin, lastNeed = -1000f;
        public float Openness { get { return open; } }

        [KSPAction("Toggle gun door")]
        public void ToggleGunDoorAction(KSPActionParam p) { holdOpen = !holdOpen; }

        public override void OnStart(StartState state)
        {
            if (doorTransformName != "")
            {
                door = part.FindModelTransform(doorTransformName); Part prefab = part.partInfo == null ? null : part.partInfo.partPrefab; Transform p0 = prefab == null ? null : prefab.FindModelTransform(doorTransformName);
                if (door != null) { doorRest = p0 != null ? p0.localRotation : door.localRotation; open = holdOpen ? 1f : 0f; Apply(); } else Debug.LogWarning("[KAP] gun door: no transform " + doorTransformName);
            }
            Animation[] a = door != null ? new Animation[0] : part.FindModelAnimators(animationName);
            if (a.Length > 0)
            {
                anim = a[0]; anim.playAutomatically = false;
                AnimationState s = anim[animationName];
                s.wrapMode = WrapMode.ClampForever; s.speed = 0f; s.layer = 8;
                open = holdOpen ? 1f : 0f; Apply();
            }
            else if (door == null) Debug.LogWarning("[KAP] animation " + animationName + " not found on " + part.name);
            barrels = part.FindModelTransform(barrelTransformName);
            for (int i = 0; i < part.Modules.Count; i++)
                if (part.Modules[i].moduleName == "ModuleWeapon")
                {
                    weapon = part.Modules[i]; Type t = weapon.GetType(); BindingFlags b = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                    fCharging = t.GetField("isCharging", b); fCharged = t.GetField("hasCharged", b); fTimeFired = t.GetField("timeFired", b);
                    if (fCharging == null || fTimeFired == null) Debug.LogWarning("[KAP] this BDArmory version hides the gun state, the gun door opens with the first round");
                    break;
                }
        }

        private bool Flag(FieldInfo f) { return f != null && f.FieldType == typeof(bool) && (bool)f.GetValue(weapon); }

        public void Update()
        {
            if (anim == null && door == null) return;
            bool firing = false, want = holdOpen;
            if (weapon != null && HighLogic.LoadedSceneIsFlight)
            {
                float fired = fTimeFired != null && fTimeFired.FieldType == typeof(float) ? (float)fTimeFired.GetValue(weapon) : 0f;
                firing = Flag(fCharging) || (fired > 0f && Time.time - fired < 0.12f);
                if (firing) lastNeed = Time.time;
                want |= Flag(fCharged) || Time.time - lastNeed < closeDelay;
            }
            float target = want ? 1f : 0f;
            if (open != target) { open = Mathf.MoveTowards(open, target, Time.deltaTime / Mathf.Max(0.02f, want ? openTime : closeTime)); Apply(); }
            spin = Mathf.MoveTowards(spin, firing ? 1f : 0f, Time.deltaTime / (firing ? 0.2f : 0.8f));
            if (barrels != null && spin > 0f) barrels.Rotate(0f, 0f, barrelSpeed * spin * Time.deltaTime, Space.Self);
        }

        private void Apply() { if (door != null) { door.localRotation = doorRest * Quaternion.AngleAxis(doorAngle * Mathf.SmoothStep(0f, 1f, open), Vector3.right); return; } AnimationState s = anim[animationName]; s.enabled = true; s.weight = 1f; s.normalizedTime = open; anim.Sample(); }

        public override string GetInfo() { return "The gun door opens only while the gun fires."; }
    }

    // Radar signature: drives the rcsReductionFactor of the ModuleECMJammer on this part. BDArmory multiplies its own (geometric) RCS by it.
    // Signature = clean + everything that is open, never above the geometric value.
    public class KAPStealth : PartModule
    {
        [KSPField] public float referenceRCS = 13.63f;      // m2, geometric value of BDArmory; only used until BDArmory has measured this very craft (v32)
        [KSPField] public float cleanRCS = 0.0001f;
        [KSPField] public float countermeasureDoors = 0.05f;
        [KSPField] public float gearDown = 3f;
        [KSPField] public float airbrake = 0.2f;            // brakes action group in flight = control surfaces spread
        [KSPField] public float missileDoor = 0f;           // m2 for every open KAPMissileDoor of the vessel
        [KSPField] public float gunDoor = 0f;               // m2 when open or out (K-35): door of the gun,
        [KSPField] public float hook = 0f;                  // lowered hook,
        [KSPField] public float receptacle = 0f, probe = 0f;   // refuelling receptacle of the A, probe of the B / C,
        [KSPField] public float liftSystem = 0f;            // all doors of the lift system
        [KSPField] public float weaponOutside = 0f;         // every missile or bomb that hangs in the airflow
        [KSPField] public float pylon = 0f;                 // v101: every external pylon,
        [KSPField] public string pylonParts = "";           // names of these parts, comma separated
        private int pylons;
        [KSPField(guiActive = true, guiActiveEditor = false, guiName = "Radar signature", guiFormat = "F4", guiUnits = " m2")]
        public float currentRCS = 0f;

        private class Exposure { public string clip; public float rcs; public List<Animation> anims = new List<Animation>(); }
        private readonly List<Exposure> list = new List<Exposure>();
        [KSPField] public string exposures = "";            // "clip:m2 when open, clip:m2" - animations anywhere on the vessel
        private PartModule jammer;
        private FieldInfo fFactor;
        private float next;
        private int partCount = -1;
        private readonly List<KAPMissileDoor> doors = new List<KAPMissileDoor>();
        private readonly List<Part> weapons = new List<Part>(); private KAPGunDoor gun; private KAPTailhook tail; private KAPRefuel fuel; private KAPLiftSystem lift;
        public bool Works { get { return jammer != null && fFactor != null; } }
        private Component info;                             // BDArmory TargetInfo of the vessel: radarBaseSignature = measured geometric value
        private FieldInfo fBase, fTotal;

        public override void OnStart(StartState state)
        {
            for (int i = 0; i < part.Modules.Count; i++)
                if (part.Modules[i].moduleName == "ModuleECMJammer") { jammer = part.Modules[i]; fFactor = jammer.GetType().GetField("rcsReductionFactor"); foreach (BaseEvent e in jammer.Events) { e.guiActive = false; e.guiActiveEditor = false; } foreach (BaseField f in jammer.Fields) { f.guiActive = false; f.guiActiveEditor = false; } }
            foreach (string s in exposures.Split(','))
            {
                string[] kv = s.Split(':'); float v;
                if (kv.Length == 2 && float.TryParse(kv[1].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) list.Add(new Exposure { clip = kv[0].Trim(), rcs = v });
            }
            if (jammer != null) { Type u = jammer.GetType().Assembly.GetType("BDArmory.Radar.RadarUtils"); if (u != null) fTotal = u.GetField("rcsTotal", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static); if (fTotal != null && fTotal.FieldType != typeof(float)) fTotal = null; }
            Set(cleanRCS);
        }

        // the value BDArmory measured itself: for the craft in flight, or by its analysis window in the editor
        private void Reference()
        {
            float v = 0f;
            if (HighLogic.LoadedSceneIsEditor) { if (fTotal != null) v = (float)fTotal.GetValue(null); }
            else
            {
                if (info == null) { info = vessel.gameObject.GetComponent("TargetInfo"); if (info != null) { fBase = info.GetType().GetField("radarBaseSignature"); if (fBase != null && fBase.FieldType != typeof(float)) fBase = null; } }
                if (info != null && fBase != null) v = (float)fBase.GetValue(info);
            }
            if (v > 0.05f) referenceRCS = v;
        }

        private void Set(float rcs)
        {
            currentRCS = Mathf.Clamp(rcs, 0f, referenceRCS);
            if (jammer != null && fFactor != null) fFactor.SetValue(jammer, currentRCS / referenceRCS);
        }

        private void Collect()
        {
            partCount = vessel.parts.Count; info = null; doors.Clear(); pylons = 0; string[] names = pylonParts.Split(',');
            weapons.Clear(); gun = null; tail = null; fuel = null; lift = null;
            foreach (Part p in vessel.parts)
            {
                KAPMissileDoor d = p.FindModuleImplementing<KAPMissileDoor>(); if (d != null) doors.Add(d);
                if (gun == null) gun = p.FindModuleImplementing<KAPGunDoor>(); if (tail == null) tail = p.FindModuleImplementing<KAPTailhook>(); if (fuel == null) fuel = p.FindModuleImplementing<KAPRefuel>(); if (lift == null) lift = p.FindModuleImplementing<KAPLiftSystem>();
                for (int i = 0; i < p.Modules.Count; i++) if (p.Modules[i].moduleName == "MissileLauncher") { weapons.Add(p); break; }
                if (p.partInfo != null) foreach (string n in names) if (p.partInfo.name == n.Trim()) { pylons++; break; }
            }
            foreach (Exposure e in list)
            {
                e.anims.Clear();
                foreach (Part p in vessel.parts) foreach (Animation a in p.FindModelAnimators(e.clip)) e.anims.Add(a);
            }
        }

        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || vessel == null || Time.time < next) return;
            next = Time.time + 0.2f;
            if (partCount != vessel.parts.Count) Collect();
            Reference();
            float r = cleanRCS;
            foreach (KAPMissileDoor d in doors) if (d != null) r += missileDoor * Mathf.Clamp01(d.Openness);
            if (gun != null) r += gunDoor * gun.Openness;
            if (tail != null && tail.deployed) r += hook;
            if (fuel != null) r += (fuel.Boom ? receptacle : probe) * fuel.Out;
            if (lift != null) r += liftSystem * Mathf.Clamp01(lift.Doors);
            if (weaponOutside > 0f) foreach (Part w in weapons) if (w != null && w.vessel == vessel && !w.ShieldedFromAirstream) r += weaponOutside;
            r += pylon * pylons;
            foreach (Exposure e in list)
                foreach (Animation a in e.anims) if (a != null && a[e.clip] != null) r += e.rcs * Mathf.Clamp01(a[e.clip].normalizedTime);
            if (vessel.ActionGroups[KSPActionGroup.Gear]) r += gearDown;
            if (vessel.ActionGroups[KSPActionGroup.Brakes]) r += airbrake;
            KAPCountermeasureBay cm = part.FindModuleImplementing<KAPCountermeasureBay>();
            if (cm != null) r += countermeasureDoors * cm.Openness;
            Set(r);
        }

        public void Update()
        {
            if (!HighLogic.LoadedSceneIsEditor || Time.time < next) return;
            next = Time.time + 0.5f; Reference(); Set(cleanRCS);
        }

        public override string GetInfo() { return "Radar signature, everything closed: " + cleanRCS.ToString("0.####") + " m2\nOpen bays and landing gear raise it."; }
    }

    // v73: closes a custom weapon bay (action group) after its last missile is gone. BDArmory toggles the group again only when another weapon is selected,
    // so after the last launch the doors stayed open. The closing is done by BDArmory's own method, its list of open bays stays right.
    // A bay opened by hand is left alone: only bays on BDArmory's list are closed.
    public class KAPBayCloser : PartModule
    {
        [KSPField] public int bayGroup = 8;                                   // customBayGroup of the missiles
        [KSPField] public float closeDelay = 2f;                              // s after the last missile has left

        private PartModule wm;
        private FieldInfo fOpen, fMissile;
        private MethodInfo mSet;
        private float next, nextSearch, emptySince = -1f;

        private void FindWeaponManager()
        {
            if (wm != null && wm.vessel == vessel) return;
            wm = null;
            if (Time.time < nextSearch) return;
            nextSearch = Time.time + 2f;
            foreach (Part p in vessel.parts)
                for (int i = 0; i < p.Modules.Count; i++)
                    if (p.Modules[i].moduleName == "MissileFire")
                    {
                        wm = p.Modules[i]; Type t = wm.GetType(); BindingFlags b = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                        fOpen = t.GetField("baysOpened", b); fMissile = t.GetField("CurrentMissile", b); mSet = t.GetMethod("SetCargoBays", b, null, Type.EmptyTypes, null);
                        if (fOpen == null || mSet == null) Debug.LogWarning("[KAP] this BDArmory version hides its weapon bays, close the bay by hand after the last missile");
                        return;
                    }
        }

        private bool Loaded()                                                  // a missile of this bay is still on board
        {
            string g = bayGroup.ToString();
            foreach (Part p in vessel.parts)
                for (int i = 0; i < p.Modules.Count; i++)
                {
                    FieldInfo f = p.Modules[i].GetType().GetField("customBayGroup");
                    if (f == null) continue;
                    object v = f.GetValue(p.Modules[i]); if (v != null && v.ToString().Trim() == g) return true;
                }
            return false;
        }

        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || vessel == null || !vessel.loaded || Time.time < next) return;
            next = Time.time + 0.25f;
            FindWeaponManager();
            if (wm == null || fOpen == null || mSet == null) return;
            HashSet<uint> open = fOpen.GetValue(wm) as HashSet<uint>;
            if (open == null || !open.Contains((uint)bayGroup) || Loaded()) { emptySince = -1f; return; }
            if (emptySince < 0f) emptySince = Time.time;
            if (Time.time - emptySince < closeDelay) return;
            emptySince = -1f;
            if (fMissile != null)
            {
                PartModule m = fMissile.GetValue(wm) as PartModule;            // BDArmory may still point at the missile that has just left
                if (m == null || m.vessel != vessel) fMissile.SetValue(wm, null);
            }
            mSet.Invoke(wm, null);
            Debug.Log("[KAP] weapon bay " + bayGroup + " is empty: " + (open.Contains((uint)bayGroup) ? "BDArmory keeps it open" : "closed"));
        }
    }

    // v28 (YK-23): weapons bay door that carries a missile on a rail on its inner face. Replaces the robotic hinge of the Breaking Ground DLC: no servo physics, so the
    // door can't be pushed open in manoeuvres, and no DLC is needed.
    // The attach node of the missile is its position with the door OPEN and the missile part really stays there. While the door is closed only the model of the
    // missile (with its colliders and centre of mass) is moved into the bay together with the door - the way BDArmory's own deployable rail does it.
    // So a launch with the door open needs no special care: BDArmory fires the missile like any other one.
    public class KAPMissileDoor : PartModule
    {
        [KSPField] public string pivotName = "doorServo";                     // turns about its own Y axis
        [KSPField] public float openAngle = 150f;
        [KSPField] public string pivotName2 = "";                              // K-35: second (outer) door of the same bay, moves together with the first one
        [KSPField] public float openAngle2 = 0f;
        [KSPField] public float openTime = 1f;
        [KSPField] public string missileNode = "aim9";
        [KSPField] public string bayGroup = "8";                              // BDArmory "custom cargo bay" of the missiles on this door
        [KSPField] public string shieldNodes = "";                            // nodes of the fuselage whose missiles are out of the airflow while this door is closed
        [KSPField] public bool onlySelected = false;                          // v82 (K-35): BDArmory opens the group of ALL bays; only the doors of the selected missile follow it
        [KSPField] public float closeDelay = 2f;                              // s: the other bay closes that long after the selection has left it (the missile just fired is clear by then)
        [KSPField(isPersistant = true)] public bool open = true;              // editor: new doors start open, the node is reachable

        [NonSerialized] public bool hover;                                    // v89 (K-35B): KAPLiftSystem keeps the inner door open in hover, the outer one stays closed and the missile shielded
        [KSPField] public float hoverAngle = 45f;
        private float th;
        private const string Holder = "kapDoorHolder";
        private class Held { public Part part; public Transform holder; public Vector3 com; }
        private readonly List<Held> loads = new List<Held>();
        private Transform pivot, pivot2;
        private AttachNode node;
        private AttachNode.NodeType nodeType;
        private float nodeRadius, t, nextCheck;
        private bool ready, dirty;
        private bool cmd, listed, forced;                                             // flight: state of the action group / the group is on BDArmory's list of open bays
        private float keepUntil, nextSearch;
        private PartModule wm;
        private FieldInfo fOpen, fMissile;

        public float Openness { get { return Mathf.Max(t, th * hoverAngle / Mathf.Max(1f, Mathf.Abs(openAngle))); } }

        public override void OnStart(StartState state)
        {
            pivot = part.FindModelTransform(pivotName);
            if (pivot == null) { Debug.LogError("[KAP] " + pivotName + " not found on " + part.name); return; }
            if (pivotName2.Length > 0) { pivot2 = part.FindModelTransform(pivotName2); if (pivot2 == null) Debug.LogError("[KAP] " + pivotName2 + " not found on " + part.name); }
            node = part.FindAttachNode(missileNode);
            if (node != null) { nodeType = node.nodeType; nodeRadius = node.radius; }
            if (HighLogic.LoadedSceneIsFlight) open = false;                  // BDArmory takes every bay as closed at the start
            t = open ? 1f : 0f; cmd = open; ready = true; dirty = true;
            SetNode();
        }

        [KSPAction("Toggle bay doors", KSPActionGroup.Custom08)]
        public void ToggleDoorAction(KSPActionParam p) { cmd = !cmd; if (onlySelected && HighLogic.LoadedSceneIsFlight) return; Set(cmd); }   // onlySelected: see Follow()

        [KSPEvent(guiActive = true, guiActiveEditor = true, guiName = "Close bay doors")]
        public void ToggleDoor()                                              // the menu button moves all doors of the bay
        {
            bool want = !open; List<Part> all = HighLogic.LoadedSceneIsEditor ? EditorLogic.fetch.ship.parts : vessel.parts; cmd = want; Set(want);
            foreach (Part p in all) { KAPMissileDoor d = p.FindModuleImplementing<KAPMissileDoor>(); if (d != null && d != this && d.bayGroup == bayGroup) { d.cmd = want; d.Set(want); } }
        }

        // ---- v82: one bay at a time. BDArmory knows one action group per missile and toggles it when a missile of the group is selected, so both bays opened together.
        // The doors now look at BDArmory's own list of open bays and at its selected missile: on the list -> only the doors of that missile open;
        // the group switched by hand (key 8, part menu) -> all doors, as before.
        private void FindWeaponManager()
        {
            if (wm != null && wm.vessel == vessel) return;
            wm = null; if (Time.time < nextSearch) return;
            nextSearch = Time.time + 2f;
            foreach (Part p in vessel.parts)
                for (int i = 0; i < p.Modules.Count; i++)
                    if (p.Modules[i].moduleName == "MissileFire")
                    {
                        wm = p.Modules[i]; Type c = wm.GetType(); BindingFlags b = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                        fOpen = c.GetField("baysOpened", b); fMissile = c.GetField("CurrentMissile", b);
                        if (fOpen == null || fMissile == null) Debug.LogWarning("[KAP] this BDArmory version hides its weapon bays: all bays open together");
                        return;
                    }
        }

        private bool Holds(Part missile)                                      // on this door or on the roof of the same bay
        {
            if (missile.parent == part) return true;
            if (part.parent == null || shieldNodes.Length == 0) return false;
            foreach (string id in shieldNodes.Split(',')) { AttachNode n = part.parent.FindAttachNode(id.Trim()); if (n != null && n.attachedPart != null && (n.attachedPart == missile || missile.parent == n.attachedPart)) return true; }      // v95: also on a bomb rack at the station
            return false;
        }

        // v98: bombs on a rack. BDArmory takes them from the left and the right bay in turn and drops them without looking at the doors, so a quick series fell on a door
        // that was still opening. While such a bomb is selected, the other bay stays open too as long as its rack has the same bomb.
        private bool Twin(Part missile)
        {
            if (missile.parent == null || part.parent == null || shieldNodes.Length == 0 || missile.parent == part.parent || missile.parent.FindModuleImplementing<KAPMissileDoor>() != null) return false;
            foreach (string id in shieldNodes.Split(','))
            {
                AttachNode n = part.parent.FindAttachNode(id.Trim()); if (n == null || n.attachedPart == null || n.attachedPart.vessel != vessel) continue;
                foreach (Part c in n.attachedPart.children) if (c.partInfo != null && missile.partInfo != null && c.partInfo.name == missile.partInfo.name) return true;
            }
            return false;
        }

        // v98: a store of the roof station dropped before the door is fully open passes the door instead of lying on it
        private class Loose { public Part part; public float until; }
        private readonly List<Part> roof = new List<Part>();
        private readonly List<Loose> loose = new List<Loose>();
        private List<Collider> mine;

        private void Roof()                                                   // what hangs in the bay; only adds, FixedUpdate takes out what has left (a drop between two looks must not get lost)
        {
            if (part.parent == null || shieldNodes.Length == 0) return;
            foreach (string id in shieldNodes.Split(','))
            {
                AttachNode n = part.parent.FindAttachNode(id.Trim()); if (n == null || n.attachedPart == null || n.attachedPart.vessel != vessel) continue;
                if (IsMissile(n.attachedPart) && !roof.Contains(n.attachedPart)) roof.Add(n.attachedPart);
                foreach (Part c in n.attachedPart.children) if (IsMissile(c) && !roof.Contains(c)) roof.Add(c);
            }
        }

        public void FixedUpdate()
        {
            if (!ready || !HighLogic.LoadedSceneIsFlight || shieldNodes.Length == 0) return;
            for (int i = roof.Count - 1; i >= 0; i--)
            {
                Part p = roof[i]; if (p != null && p.vessel == vessel) continue;
                roof.RemoveAt(i); if (p != null && t < 1f) loose.Add(new Loose { part = p, until = Time.time + 1.5f });
            }
            if (loose.Count == 0) return;
            if (mine == null) { mine = new List<Collider>(); foreach (Collider c in part.GetComponentsInChildren<Collider>(true)) if (c.GetComponentInParent<Part>() == part) mine.Add(c); }
            for (int i = loose.Count - 1; i >= 0; i--)                        // every step: the game sets its own list anew after a separation
            {
                if (loose[i].part == null || Time.time > loose[i].until) { loose.RemoveAt(i); continue; }
                foreach (Collider c in loose[i].part.GetComponentsInChildren<Collider>()) foreach (Collider d in mine) if (c != null && d != null) Physics.IgnoreCollision(c, d, true);
            }
        }

        private bool Outside(Part missile)                                    // hangs under a wing, not in or at the body
        {
            Part p = missile.parent;
            for (int i = 0; p != null && p != part.parent && i < 20; i++, p = p.parent) if (p.FindModuleImplementing<ModuleLiftingSurface>() != null) return true;
            return false;
        }

        private bool Same(Part missile)                                       // the same weapon in this bay
        {
            if (missile.partInfo == null) return false;
            foreach (Part p in roof) if (p != null && p.vessel == vessel && p.partInfo != null && p.partInfo.name == missile.partInfo.name) return true;
            foreach (Held l in loads) if (l.part != null && l.part.vessel == vessel && l.part.partInfo != null && l.part.partInfo.name == missile.partInfo.name) return true;
            return false;
        }

        private void Follow()
        {
            FindWeaponManager();
            HashSet<uint> bays = wm != null && fOpen != null ? fOpen.GetValue(wm) as HashSet<uint> : null; uint g;
            bool now = bays != null && uint.TryParse(bayGroup, out g) && bays.Contains(g);
            if (now != listed) { listed = now; cmd = now; forced = false; }                   // BDArmory has just opened / closed the group
            bool want = cmd;
            if (cmd && listed && fMissile != null)
            {
                PartModule m = fMissile.GetValue(wm) as PartModule;
                if (m == null || m.part == null || m.vessel != vessel) want = open;                                              // just fired, the next one is not selected yet
                else
                {
                    bool mine = Holds(m.part), any = mine;
                    if (!any) foreach (Part p in vessel.parts) { KAPMissileDoor d = p.FindModuleImplementing<KAPMissileDoor>(); if (d != null && d.bayGroup == bayGroup && d.Holds(m.part)) { any = true; break; } }
                    if (!any && Outside(m.part)) { mine = Same(m.part); any = true; }      // v101: it hangs under a wing. The bay opens only if the same weapon hangs in it too: BDArmory may take that one next
                    if (mine || !any) keepUntil = Time.time + closeDelay;
                    want = mine || !any || open && Time.time < keepUntil || Twin(m.part);
                }
            }
            Set(want || forced);
        }

        public static void Hand(Part body, bool left)                         // one bay by hand (touch screen of the cockpit)
        {
            List<KAPMissileDoor> l = new List<KAPMissileDoor>(); bool any = false;
            foreach (Part p in body.vessel.parts)
            {
                KAPMissileDoor d = p.FindModuleImplementing<KAPMissileDoor>(); if (d == null || (body.transform.InverseTransformPoint(p.transform.position).x < 0f) != left) continue;
                l.Add(d); any |= d.open;
            }
            foreach (KAPMissileDoor d in l) { d.forced = !any && d.onlySelected; if (any) d.cmd = false; else if (!d.onlySelected) d.cmd = true; d.Set(!any); }
        }

        public void Set(bool want) { if (!ready || open == want) return; open = want; SetNode(); Shield(); }

        private void SetNode()                                                // the node belongs to the open door: hidden while it is closed (editor)
        {
            Events["ToggleDoor"].guiName = open ? "Close bay doors" : "Open bay doors";
            if (node == null || !HighLogic.LoadedSceneIsEditor) return;
            node.nodeType = open ? nodeType : AttachNode.NodeType.Dock; node.radius = open ? nodeRadius : 0.001f;
        }

        private static bool IsMissile(Part p)
        {
            for (int i = 0; i < p.Modules.Count; i++) if (p.Modules[i].GetType().GetField("customBayGroup") != null) return true;
            return false;
        }

        private void Shield()                                                 // BDArmory does not launch a shielded missile: free only with the door fully open
        {
            if (!HighLogic.LoadedSceneIsFlight) return;
            bool closed = t < 1f || !open;
            foreach (Held l in loads) if (l.part != null) l.part.ShieldedFromAirstream = closed;
            if (part.parent == null || shieldNodes.Length == 0) return;
            foreach (string id in shieldNodes.Split(','))
            {
                AttachNode n = part.parent.FindAttachNode(id.Trim());
                if (n == null || n.attachedPart == null || n.attachedPart.vessel != vessel) continue;
                if (IsMissile(n.attachedPart)) n.attachedPart.ShieldedFromAirstream = closed;
                foreach (Part c in n.attachedPart.children) if (IsMissile(c)) c.ShieldedFromAirstream = closed;
            }
        }

        private void Take(Part p)
        {
            Transform model = p.partTransform.Find("model"); if (model == null) return;
            Transform h = model.Find(Holder);                                 // a copy of a part (alt + click) already has one, maybe displaced
            if (h == null)
            {
                h = new GameObject(Holder).transform; h.gameObject.layer = model.gameObject.layer; h.SetParent(model, false);
                List<Transform> all = new List<Transform>(); foreach (Transform c in model) if (c != h) all.Add(c);
                foreach (Transform c in all) c.SetParent(h, false);
            }
            Vector3 com = p.partInfo != null && p.partInfo.partPrefab != null ? p.partInfo.partPrefab.CoMOffset : p.CoMOffset;
            loads.Add(new Held { part = p, holder = h, com = com });
            for (int i = 0; i < p.Modules.Count; i++)                         // "in custom cargo bay" of the missile: no need to set it by hand
            {
                FieldInfo f = p.Modules[i].GetType().GetField("customBayGroup"); if (f == null || f.FieldType != typeof(string)) continue;
                string v = (string)f.GetValue(p.Modules[i]); if (string.IsNullOrEmpty(v) || v.Trim() == "0") f.SetValue(p.Modules[i], bayGroup);
            }
        }

        private static void Release(Held l)
        {
            if (l.part == null) return;
            if (l.holder != null) { l.holder.localPosition = Vector3.zero; l.holder.localRotation = Quaternion.identity; }
            l.part.CoMOffset = l.com; if (HighLogic.LoadedSceneIsFlight) l.part.ShieldedFromAirstream = false;
        }

        private bool Mine(Held l) { return l.part != null && l.part.parent == part && (!HighLogic.LoadedSceneIsFlight || l.part.vessel == vessel); }

        private void Check()
        {
            for (int i = loads.Count - 1; i >= 0; i--) if (!Mine(loads[i])) { Release(loads[i]); loads.RemoveAt(i); }
            foreach (Part c in part.children)
            {
                if (c == null || c.State == PartStates.DEAD) continue;
                bool known = false; foreach (Held l in loads) if (l.part == c) known = true;
                if (!known && IsMissile(c)) { Take(c); dirty = true; }
            }
        }

        public void Update()
        {
            if (!ready) return;
            for (int i = loads.Count - 1; i >= 0; i--) if (!Mine(loads[i])) { Release(loads[i]); loads.RemoveAt(i); }
            if (Time.realtimeSinceStartup >= nextCheck) { nextCheck = Time.realtimeSinceStartup + 0.2f; Check(); if (HighLogic.LoadedSceneIsFlight) { if (onlySelected) Follow(); Roof(); } Shield(); if (HighLogic.LoadedSceneIsEditor && part.partInfo != null && part.partInfo.partPrefab != null) KAPNodeKeeper.Renew(part, node); }
            float want = open ? 1f : 0f;
            if (t != want) { t = Mathf.MoveTowards(t, want, Time.deltaTime / Mathf.Max(0.05f, openTime)); dirty = true; if (t == want) Shield(); }
            float wh = hover ? 1f : 0f; if (th != wh) { th = Mathf.MoveTowards(th, wh, Time.deltaTime / Mathf.Max(0.05f, openTime * 2f)); dirty = true; }
            if (!dirty) return;
            dirty = false; float inner = Mathf.Sign(openAngle) * Mathf.Max(Mathf.Abs(openAngle) * t * t * (3f - 2f * t), hoverAngle * th * th * (3f - 2f * th));
            Quaternion now = Quaternion.AngleAxis(inner, Vector3.up), back = now * Quaternion.Inverse(Quaternion.AngleAxis(openAngle, Vector3.up));
            pivot.localRotation = now; if (pivot2 != null) pivot2.localRotation = Quaternion.AngleAxis(openAngle2 * t * t * (3f - 2f * t), Vector3.up);
            Transform b = pivot.parent;                                       // the hinge line and the missile, in the frame of the hinge
            foreach (Held l in loads)
            {
                if (l.holder == null) continue;
                Transform m = l.holder.parent;
                if (t >= 1f) { l.holder.localPosition = Vector3.zero; l.holder.localRotation = Quaternion.identity; l.part.CoMOffset = l.com; continue; }
                l.holder.position = b.TransformPoint(pivot.localPosition + back * (b.InverseTransformPoint(m.position) - pivot.localPosition));
                l.holder.rotation = b.rotation * back * Quaternion.Inverse(b.rotation) * m.rotation;
                l.part.CoMOffset = l.part.partTransform.InverseTransformPoint(l.holder.TransformPoint(m.InverseTransformPoint(l.part.partTransform.TransformPoint(l.com))));
            }
        }

        public void OnDestroy() { foreach (Held l in loads) Release(l); }

        public override string GetInfo() { return "Bay door with a missile rail, opens " + Mathf.Abs(openAngle).ToString("0") + " degrees.\nThe missile rides out on the door.\nAttach it with the door open."; }
    }

    // v99 (KU-57): one weapon bay of a fuselage - two doors hinged on their outer edges, the missiles hang on fixed launchers on nodes of the fuselage.
    // One module per bay. BDArmory toggles the action group of the missile (8) and so asks for all bays at once; as with KAPMissileDoor.onlySelected
    // only the bay of the selected missile follows it, the key and the menu buttons work by hand.
    public class KAPWeaponBay : PartModule
    {
        [KSPField] public string bayName = "front";
        [KSPField] public string doorNames = "";                              // transforms, each turns about its own X axis
        [KSPField] public float openAngle = 95f;
        [KSPField] public float openTime = 1.2f;
        [KSPField] public string nodes = "";                                  // attach nodes of the missiles in this bay
        [KSPField] public string bayGroup = "8";
        [KSPField] public float closeDelay = 2f;
        [KSPField(isPersistant = true)] public bool open = false;

        private class Lid { public Transform t; public Quaternion rest; }
        private readonly List<Lid> lids = new List<Lid>();
        private readonly List<Part> loads = new List<Part>();
        private float t, nextCheck, keepUntil, nextSearch;
        private bool ready, cmd, listed;
        private PartModule wm;
        private FieldInfo fOpen, fMissile;

        public float Openness { get { return t; } }

        public override void OnStart(StartState state)
        {
            foreach (string n in doorNames.Split(','))
            {
                Transform d = part.FindModelTransform(n.Trim()); if (d == null) { Debug.LogError("[KAP] " + n + " not found on " + part.name); continue; }
                lids.Add(new Lid { t = d, rest = d.localRotation });
            }
            if (lids.Count == 0) return;
            if (HighLogic.LoadedSceneIsFlight) open = false;                  // BDArmory takes every bay as closed at the start
            t = open ? 1f : 0f; cmd = open; ready = true; Actions["ToggleBayAction"].guiName = "Toggle " + bayName + " weapon bay"; Pose(); Label();
        }

        [KSPAction("Toggle weapon bay", KSPActionGroup.Custom08)]
        public void ToggleBayAction(KSPActionParam p) { cmd = !cmd; if (!HighLogic.LoadedSceneIsFlight) Set(cmd); }           // flight: see Follow()

        [KSPEvent(guiActive = true, guiActiveEditor = true, guiName = "Open weapon bay")]
        public void ToggleBay() { bool want = !open; cmd = want; keepUntil = 0f; byHand = want; Set(want); }
        private bool byHand;

        private void Set(bool want) { if (!ready || open == want) return; open = want; Label(); Shield(); }
        private void Label() { Events["ToggleBay"].guiName = (open ? "Close " : "Open ") + bayName + " weapon bay"; }
        private void Pose() { float k = t * t * (3f - 2f * t); foreach (Lid l in lids) if (l.t != null) l.t.localRotation = l.rest * Quaternion.AngleAxis(openAngle * k, Vector3.right); }

        private void FindWeaponManager()
        {
            if (wm != null && wm.vessel == vessel) return;
            wm = null; if (Time.time < nextSearch) return;
            nextSearch = Time.time + 2f;
            foreach (Part p in vessel.parts)
                for (int i = 0; i < p.Modules.Count; i++)
                    if (p.Modules[i].moduleName == "MissileFire")
                    {
                        wm = p.Modules[i]; Type c = wm.GetType(); BindingFlags b = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                        fOpen = c.GetField("baysOpened", b); fMissile = c.GetField("CurrentMissile", b);
                        if (fOpen == null || fMissile == null) Debug.LogWarning("[KAP] this BDArmory version hides its weapon bays: all bays open together");
                        return;
                    }
        }

        private static FieldInfo GroupField(PartModule m) { FieldInfo f = m.GetType().GetField("customBayGroup"); return f != null && f.FieldType == typeof(string) ? f : null; }

        private void Adopt(Part p)                                            // a missile (or the missiles of an adapter) on one of the nodes
        {
            for (int i = 0; i < p.Modules.Count; i++)
            {
                FieldInfo f = GroupField(p.Modules[i]); if (f == null) continue;
                loads.Add(p); string v = (string)f.GetValue(p.Modules[i]); if (string.IsNullOrEmpty(v) || v.Trim() == "0") f.SetValue(p.Modules[i], bayGroup);
                return;
            }
        }

        private void Check()
        {
            loads.Clear();
            foreach (string id in nodes.Split(','))
            {
                AttachNode n = part.FindAttachNode(id.Trim()); Part a = n == null ? null : n.attachedPart;
                if (a == null || a.State == PartStates.DEAD || HighLogic.LoadedSceneIsFlight && a.vessel != vessel) continue;
                Adopt(a); foreach (Part c in a.children) Adopt(c);
            }
        }

        private void Shield()                                                 // BDArmory does not launch a shielded missile: free only with the doors fully open
        {
            if (!HighLogic.LoadedSceneIsFlight) return;
            bool closed = t < 1f || !open;
            foreach (Part p in loads) if (p != null && p.vessel == vessel) p.ShieldedFromAirstream = closed;
        }

        private bool Holds(Part missile) { return loads.Contains(missile); }

        private void Follow()
        {
            FindWeaponManager();
            HashSet<uint> bays = wm != null && fOpen != null ? fOpen.GetValue(wm) as HashSet<uint> : null; uint g;
            bool now = bays != null && uint.TryParse(bayGroup, out g) && bays.Contains(g);
            if (now != listed) { listed = now; cmd = now; byHand = false; }                   // BDArmory has just opened / closed the group
            bool want = cmd;
            if (cmd && listed && fMissile != null)
            {
                PartModule m = fMissile.GetValue(wm) as PartModule;
                if (m == null || m.part == null || m.vessel != vessel) want = open;           // just fired, the next one is not selected yet
                else
                {
                    bool mine = Holds(m.part), any = mine;
                    if (!any) foreach (KAPWeaponBay b in vessel.FindPartModulesImplementing<KAPWeaponBay>()) if (b.bayGroup == bayGroup && b.Holds(m.part)) { any = true; break; }
                    if (mine || !any) keepUntil = Time.time + closeDelay;
                    want = mine || !any || open && Time.time < keepUntil;
                }
            }
            Set(want || byHand);
        }

        public void Update()
        {
            if (!ready) return;
            if (Time.realtimeSinceStartup >= nextCheck)
            {
                nextCheck = Time.realtimeSinceStartup + 0.2f; Check();
                if (HighLogic.LoadedSceneIsFlight) { Follow(); Shield(); }
            }
            float want = open ? 1f : 0f; if (t == want) return;
            t = Mathf.MoveTowards(t, want, Time.deltaTime / Mathf.Max(0.05f, openTime)); Pose();
            if (t == want) Shield();
        }

        public override string GetInfo() { return "Weapon bay (" + bayName + "): two doors, action group 8.\nOpens by itself for the selected missile."; }
    }

    // v80: parts with two shapes (K-35 "A/B" and "C"): B9PartSwitch shows the meshes, this module gives the chosen shape its own lift.
    // B9 cannot do it itself without its experimental MODULE DATA, which AtmosphereAutopilot's replacement of ModuleControlSurface breaks.
    // (v79 also switched the whole aircraft together; dropped at the author's request: every part is switched on its own.)
    public class KAPVariant : PartModule
    {
        [KSPField] public string switchID = "variant";
        [KSPField] public string altSubtype = "A";                            // subtype(s) with their own lift, comma separated
        [KSPField] public float altLiftScale = 1f;                            // lift of that subtype / lift in the cfg
        [KSPField] public string altModules = "";                              // modules that only that subtype has (built-in gun), comma separated
        [KSPField] public string altResources = "";                            // and its resources
        [KSPField] public Vector3 mainCentre = Vector3.zero;                   // v95: centre of mass and lift of the other shape (right side), when it differs from the one the side switch gives

        private PartModule b9;
        private PropertyInfo current;
        private string last;

        private bool Find()
        {
            if (b9 != null) return true;
            foreach (PartModule m in part.Modules)
            {
                if (m.GetType().Name != "ModuleB9PartSwitch") continue;
                FieldInfo f = m.GetType().GetField("moduleID"); if (f == null || (string)f.GetValue(m) != switchID) continue;
                current = m.GetType().GetProperty("CurrentSubtypeName");
                if (current == null) { Debug.LogWarning("[KAP] B9PartSwitch has no CurrentSubtypeName: the lift of " + part.name + " stays that of variant C"); return false; }
                b9 = m; return true;
            }
            return false;
        }

        private bool Alt { get { foreach (string n in altSubtype.Split(',')) if (n.Trim() == last) return true; return false; } }
        private void Lift()                                                   // the prefab holds the value of the cfg
        {
            last = (string)current.GetValue(b9, null);
            Part prefab = part.partInfo == null ? null : part.partInfo.partPrefab; if (prefab == null) return;
            float k = Alt ? altLiftScale : 1f; List<ModuleLiftingSurface> now = part.FindModulesImplementing<ModuleLiftingSurface>(), old = prefab.FindModulesImplementing<ModuleLiftingSurface>();
            for (int n = 0; n < now.Count && n < old.Count; n++) now[n].deflectionLiftCoeff = old[n].deflectionLiftCoeff * k;
        }

        // Switched off = disabled, not in the part menu, and on a weapon channel no weapon manager has, so BDArmory does not list the gun. The resource is emptied and hidden.
        private void Only(bool fill)
        {
            if (altModules == "" && altResources == "") return;
            bool has = Alt; Part prefab = part.partInfo == null ? null : part.partInfo.partPrefab;
            foreach (string n in altModules.Split(','))
                foreach (PartModule m in part.Modules)
                {
                    if (m.moduleName != n.Trim()) continue;
                    m.isEnabled = has; m.enabled = has; FieldInfo f = m.GetType().GetField("weaponChannel"); if (f != null && f.FieldType == typeof(float)) { float c = (float)f.GetValue(m); if (!has) f.SetValue(m, 99f); else if (c > 90f) f.SetValue(m, 0f); }
                }
            foreach (string n in altResources.Split(','))
            {
                if (!part.Resources.Contains(n.Trim())) continue; PartResource r = part.Resources[n.Trim()]; PartResource p = prefab != null && prefab.Resources.Contains(n.Trim()) ? prefab.Resources[n.Trim()] : null;
                if (!has) { r.amount = 0; r.maxAmount = 0; } else if (p != null) { bool was = r.maxAmount < p.maxAmount; r.maxAmount = p.maxAmount; if (fill && was) r.amount = p.maxAmount; }
                r.isVisible = has; r.isTweakable = has;
            }
            if (HighLogic.LoadedSceneIsEditor) MonoUtilities.RefreshContextWindows(part);
        }

        // The side switch of B9PartSwitch writes the centre of the "alt" shape; for the other shape it is replaced here, mirrored on the left side.
        private Vector3 altCentre; private bool moved; private PartModule sideSwitch;
        private void Centre()
        {
            if (mainCentre == Vector3.zero) return;
            if (sideSwitch == null) foreach (PartModule m in part.Modules) if (m.GetType().Name == "ModuleB9PartSwitch") { FieldInfo f = m.GetType().GetField("moduleID"); if (f != null && (string)f.GetValue(m) == "side") sideSwitch = m; }
            Vector3 want = mainCentre; if (sideSwitch != null && (string)current.GetValue(sideSwitch, null) == "Left") want.x = -want.x;
            if (!Alt) { if (part.CoMOffset != want) { altCentre = part.CoMOffset; moved = true; part.CoMOffset = want; part.CoLOffset = want; part.CoPOffset = want; } }
            else if (moved) { moved = false; part.CoMOffset = altCentre; part.CoLOffset = altCentre; part.CoPOffset = altCentre; }
        }

        public override void OnStartFinished(StartState state) { if (Find()) { Lift(); Only(false); Centre(); } }

        public void Update()
        {
            if (HighLogic.LoadedSceneIsEditor && b9 != null && (string)current.GetValue(b9, null) != last) { Lift(); Only(true); }
            if (b9 != null && HighLogic.LoadedSceneIsEditor) Centre();
        }
    }

    // Arresting hook of the K-35. Two hooks in one part, the B9PartSwitch variant decides which one lives:
    //   C "Landing hook": three doors, damper; up and down as often as needed. The two long doors close again behind the lowered leg, as on photos of the real aircraft.
    //   A "Emergency hook": spring arm in a fairing. Goes down any time, comes up only after the aircraft has stopped.
    // The hook catches the wires of Aircraft Carrier Accessories (module Arrestwire, found by name: no compile-time dependency). Without that mod the hook only moves.
    public class KAPTailhook : PartModule
    {
        [KSPField] public string switchID = "variant", altSubtype = "A", noSubtype = "B";      // the F-35B has no hook
        [KSPField] public float legAngleC = 72f, legAngleA = 56f;                // deg from the stowed position
        [KSPField] public float doorTime = 0.8f, legTime = 1.2f;                 // s
        [KSPField] public float stopDistance = 67f;                              // m: run-out of a carrier wire, 340 ft, at the 0.645 scale of the mod
        [KSPField] public float minDecel = 20f, maxDecel = 42f;                  // m/s2; the wire's "Force Ratio" multiplies them. 42 is the limit of the ACA hook
        [KSPField] public bool altOneWay = true;                                 // the emergency hook cannot be raised while moving
        [KSPField(isPersistant = true)] public bool deployed = false;

        private const BindingFlags ANY = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private class Joint { public Transform t; public Quaternion rest; public float open; public void Set(float k) { if (t != null) t.localRotation = rest * Quaternion.AngleAxis(open * k, Vector3.right); } }
        private readonly List<Joint> front = new List<Joint>(), sides = new List<Joint>(), doorsA = new List<Joint>();
        private Joint legC, legA; private Transform cyl, rod, tipC, tipA;
        private PartModule b9; private PropertyInfo current;
        private bool isA, none, ready; private float front_, long_, leg, limit = 999f; private bool nearGround;
        private int group = -1;

        private class Wire { public PartModule m; public Transform a, b; public FieldInfo hooked, ratio; public float side; public bool seen; }
        private readonly List<Wire> wires = new List<Wire>(); private float nextScan; private Wire caught; private float speed0, since; private LineRenderer rope;

        [KSPAction("Landing hook", KSPActionGroup.Custom10)] public void ToggleHookAction(KSPActionParam p) { ToggleHook(); }
        [KSPEvent(guiActive = true, guiActiveEditor = true, active = true, guiName = "Landing hook")]
        public void ToggleHook()
        {
            if (none) return;
            if (!deployed) deployed = true;
            else if (isA && altOneWay && HighLogic.LoadedSceneIsFlight && !(vessel.LandedOrSplashed && vessel.srfSpeed < 1.0))
                ScreenMessages.PostScreenMessage("Emergency hook: stop on the ground first, then raise it", 3f, ScreenMessageStyle.UPPER_CENTER);
            else { deployed = false; Release(); }
            Labels();
        }

        private void Labels()
        {
            string n = isA ? "Emergency hook" : "Landing hook"; Events["ToggleHook"].guiName = n + (deployed ? ": raise" : ": lower"); Actions["ToggleHookAction"].guiName = n; Events["ToggleHook"].active = !none; Actions["ToggleHookAction"].active = !none;
        }

        private Joint Get(string n, float open)
        {
            Joint j = new Joint(); j.t = part.FindModelTransform(n); j.open = open; if (j.t == null) { Debug.LogWarning("[KAP] tail hook: no transform " + n); return j; }
            Part prefab = part.partInfo == null ? null : part.partInfo.partPrefab; Transform p = prefab == null ? null : prefab.FindModelTransform(n);      // a copy made in the editor may stand open
            j.rest = p != null ? p.localRotation : j.t.localRotation; return j;
        }

        public override void OnStart(StartState state)
        {
            front.Add(Get("hookDoorF", 52f)); sides.Add(Get("hookDoorL", 92f)); sides.Add(Get("hookDoorR", -92f)); legC = Get("hookLeg", -1f);
            foreach (string k in new[] { "F", "B" }) { doorsA.Add(Get("hookADoor" + k + "L", 100f)); doorsA.Add(Get("hookADoor" + k + "R", -100f)); }
            legA = Get("hookALeg", -1f); cyl = part.FindModelTransform("hookCyl"); rod = part.FindModelTransform("hookRod"); tipC = part.FindModelTransform("hookPoint"); tipA = part.FindModelTransform("hookAPoint");
            foreach (PartModule m in part.Modules)
            {
                if (m.GetType().Name != "ModuleB9PartSwitch") continue;
                FieldInfo f = m.GetType().GetField("moduleID"); if (f != null && (string)f.GetValue(m) == switchID) { b9 = m; current = m.GetType().GetProperty("CurrentSubtypeName"); }
            }
            group = BaseAction.GetGroupIndex(KSPActionGroup.Custom10);
        }

        public override void OnStartFinished(StartState state)
        {
            Variant(); ready = legC.t != null && legA.t != null && tipC != null && tipA != null; Labels();
            if (deployed) { front_ = 1f; leg = LegMax; long_ = isA ? 1f : 0f; }
            Pose();
        }

        private float LegMax { get { return isA ? legAngleA : legAngleC; } }
        private Transform Tip { get { return isA ? tipA : tipC; } }

        private bool Variant() { bool was = isA, wn = none; if (b9 != null && current != null) { string v = (string)current.GetValue(b9, null); isA = v == altSubtype; none = v == noSubtype; } if (none) deployed = false; return was != isA || wn != none; }

        public void Update()
        {
            if (!ready) return;
            if (HighLogic.LoadedSceneIsEditor && Variant()) { bool a = isA; front_ = long_ = leg = 0f; isA = !a; Pose(); isA = a; Pose(); deployed = false; Labels(); }
            if (none) return;
            float dt = Time.deltaTime, was = leg, wf = front_, wl = long_, shut = LegMax - 6f;
            float want = deployed ? Mathf.Min(LegMax, limit) : 0f;
            bool wantLong = isA ? deployed || leg > 0.3f : leg > 0.3f && leg < shut || deployed && leg < shut || !deployed && leg > 0.3f || deployed && nearGround;
            front_ = Mathf.MoveTowards(front_, deployed || leg > 0.3f ? 1f : 0f, dt / doorTime);
            long_ = Mathf.MoveTowards(long_, wantLong ? 1f : 0f, dt / (nearGround ? 0.3f : doorTime));
            bool clear = front_ > 0.98f && (long_ > 0.98f || leg >= shut && want >= shut);      // the leg waits for the doors
            if (leg > limit) leg = Mathf.MoveTowards(leg, limit, (caught != null ? 90f : 600f) * dt);      // pushed up by the ground or lifted by the wire
            else if (clear) leg = Mathf.MoveTowards(leg, want, LegMax / legTime * dt);
            if (leg != was || front_ != wf || long_ != wl) Pose();
        }

        private void Pose()
        {
            if (isA) { foreach (Joint j in doorsA) j.Set(Mathf.SmoothStep(0f, 1f, long_)); legA.Set(leg); return; }
            foreach (Joint j in front) j.Set(Mathf.SmoothStep(0f, 1f, front_)); foreach (Joint j in sides) j.Set(Mathf.SmoothStep(0f, 1f, long_)); legC.Set(leg);
            if (cyl == null || rod == null) return;
            Vector3 d = (rod.position - cyl.position).normalized, r = cyl.parent.right; cyl.rotation = Quaternion.LookRotation(d, Vector3.Cross(d, r)); rod.rotation = Quaternion.LookRotation(-d, Vector3.Cross(-d, r));
        }

        public void FixedUpdate()
        {
            if (!ready || !HighLogic.LoadedSceneIsFlight || vessel == null) return;
            if (none) { if (!vessel.packed && part.rb != null) Guard(); return; }
            BaseAction act = Actions["ToggleHookAction"];                                       // the lamp of the group shows the hook, also when it was moved from the part menu
            if (group >= 0 && act != null && (act.actionGroup & KSPActionGroup.Custom10) != 0 && group < vessel.ActionGroups.groups.Count) vessel.ActionGroups.groups[group] = deployed;
            if (vessel.packed || part.rb == null) return;
            Guard(); Ground(); Scan(); if (caught != null) Pull();
            if (caught != null) Brake(); else if (deployed && leg > 10f) Look();
        }

        // AtmosphereAutopilot learns the aircraft from its own motion and stops learning while the vessel counts as landed. A deck of a floating carrier does not count as ground: there it would
        // take the pull of a catapult, of the wire and of the wheels for the answer of the control surfaces. While a wheel stands on something the learning is paused, with AA's own flag.
        private List<ModuleWheelBase> wheels; private int wheelParts = -1; private readonly KAPPauseAA pause = new KAPPauseAA();
        private void Guard()
        {
            if (vessel.LandedOrSplashed) return;
            if (wheelParts != vessel.parts.Count) { wheelParts = vessel.parts.Count; wheels = vessel.FindPartModulesImplementing<ModuleWheelBase>(); }
            bool on = caught != null; for (int i = 0; i < wheels.Count && !on; i++) on = wheels[i] != null && wheels[i].isGrounded;
            if (on) pause.Pause(vessel);
        }

        // Angle at which the hook point rests on the ground or on a deck.
        private void Ground()
        {
            limit = 999f; nearGround = false; if (!deployed || vessel.heightFromTerrain > 60f && vessel.situation == Vessel.Situations.FLYING && !DeckNear()) return;
            Transform tip = Tip; Joint j = isA ? legA : legC; Vector3 up = -FlightGlobals.getGeeForceAtPosition(tip.position).normalized, pivot = j.t.position; RaycastHit best = new RaycastHit(); float bd = float.MaxValue;
            Vector3 from = tip.position + up * Mathf.Max(0.3f, Vector3.Dot(pivot - tip.position, up));
            foreach (RaycastHit h in Physics.RaycastAll(from, -up, 4f, 1 | 1 << 15, QueryTriggerInteraction.Ignore))
            {
                if (h.distance >= bd) continue; Part p = h.collider.GetComponentInParent<Part>(); if (p != null && (p.vessel == vessel || p.Modules.Contains("Arrestwire"))) continue; best = h; bd = h.distance;
            }
            if (bd == float.MaxValue) return;
            nearGround = Vector3.Dot(tip.position - best.point, up) < 1.5f;
            Quaternion now = j.t.localRotation; Vector3 local = j.t.InverseTransformPoint(tip.position); float lo = 0f, hi = LegMax;
            for (int i = 0; i < 12; i++) { float mid = (lo + hi) * 0.5f; j.Set(mid); if (Vector3.Dot(j.t.TransformPoint(local) - best.point, best.normal) > 0.01f) lo = mid; else hi = mid; }
            j.t.localRotation = now; limit = hi >= LegMax - 0.05f ? 999f : lo;
        }
        // The tight wire lifts the leg until it lies in line with the pull.
        private void Pull()
        {
            if (caught.a == null || caught.b == null) return;
            Joint j = isA ? legA : legC; Quaternion now = j.t.localRotation; Vector3 local = j.t.InverseTransformPoint(Tip.position), to = (caught.a.position + caught.b.position) * 0.5f - j.t.position; if (to.magnitude < 3f) return;
            float best = LegMax, ba = 999f; for (float a = 0f; a <= LegMax; a += 2f) { j.Set(a); float e = Vector3.Angle(j.t.TransformPoint(local) - j.t.position, to); if (e < ba) { ba = e; best = a; } }
            j.t.localRotation = now; limit = Mathf.Min(limit, Mathf.Max(best, 12f));
        }
        private bool DeckNear() { foreach (Wire w in wires) if (w.a != null && (w.a.position - part.transform.position).sqrMagnitude < 90000f) return true; return false; }

        private void Scan()
        {
            if (Time.time < nextScan) return; nextScan = Time.time + 1f;
            for (int i = wires.Count - 1; i >= 0; i--) if (wires[i].m == null || wires[i].a == null || wires[i].b == null) wires.RemoveAt(i);
            if (!deployed) return;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (v == vessel) continue;
                foreach (Part p in v.parts)
                {
                    if (!p.Modules.Contains("Arrestwire")) continue;
                    PartModule m = p.Modules["Arrestwire"]; if (wires.Exists(w => w.m == m)) continue;
                    Wire n = new Wire(); n.m = m; n.a = p.FindModelTransform("ARP1"); n.b = p.FindModelTransform("ARP2"); n.hooked = m.GetType().GetField("IsHooked", ANY); n.ratio = m.GetType().GetField("ForceRatio", ANY);
                    if (n.a != null && n.b != null && n.hooked != null) wires.Add(n); else Debug.LogWarning("[KAP] tail hook: unknown kind of arresting wire on " + v.vesselName);
                }
            }
        }

        // The hook point crosses the line between the two ends of the wire, not above 0.6 m.
        private void Look()
        {
            foreach (Wire w in wires)
            {
                if (w.a == null || w.b == null) continue;
                Vector3 up = -FlightGlobals.getGeeForceAtPosition(w.a.position).normalized, line = w.b.position - w.a.position, r = Tip.position - w.a.position; float len = line.magnitude; if (len < 0.1f) continue; line /= len;
                Vector3 ahead = Vector3.Cross(up, line).normalized; float x = Vector3.Dot(r, line), h = Vector3.Dot(r, Vector3.Cross(line, ahead).normalized), s = Vector3.Dot(r, ahead); bool crossed = w.seen && (s > 0f) != (w.side > 0f) && Mathf.Abs(s - w.side) < 20f; w.side = s; w.seen = true;
                if (!crossed || x < 0f || x > len || h > 0.6f || h < -0.8f || (bool)w.hooked.GetValue(w.m)) continue;
                Vector3 v = Relative(w); if (v.magnitude < 3f) continue;
                caught = w; speed0 = v.magnitude; since = 0f; w.hooked.SetValue(w.m, true); ScreenMessages.PostScreenMessage("Wire caught at " + speed0.ToString("0") + " m/s", 3f, ScreenMessageStyle.UPPER_CENTER); break;
            }
        }
        private Vector3 Relative(Wire w) { Rigidbody b = w.m.part.rb; return part.rb.velocity - (b != null ? b.GetPointVelocity(w.a.position) : Vector3.zero); }

        // Even deceleration over the whole run-out, shared by all parts of the aircraft by mass: nothing hangs on one joint.
        private void Brake()
        {
            Wire w = caught;
            if (w.m == null || w.a == null || w.b == null || !deployed || (Tip.position - w.a.position).magnitude > stopDistance * 2.5f) { Release(); return; }
            since += Time.fixedDeltaTime; float k = w.ratio != null ? Convert.ToSingle(w.ratio.GetValue(w.m)) : 1f;
            Vector3 v = Relative(w), up = -FlightGlobals.getGeeForceAtPosition(part.transform.position).normalized; v -= up * Vector3.Dot(v, up); float s = v.magnitude; if (s < 0.01f) return;
            float a = Mathf.Clamp(speed0 * speed0 / (2f * stopDistance), minDecel, maxDecel) * k * Mathf.Clamp01(since / 0.2f); a = Mathf.Min(a, s / Time.fixedDeltaTime * 0.5f); Vector3 acc = v * (-a / s);
            foreach (Part p in vessel.parts) if (p.rb != null) p.rb.AddForce(acc, ForceMode.Acceleration);
        }

        private void Release()
        {
            if (caught != null && caught.m != null) caught.hooked.SetValue(caught.m, false);
            caught = null; if (rope != null) Destroy(rope.gameObject); rope = null;
        }

        public void LateUpdate()
        {
            if (caught == null || caught.a == null || caught.b == null) return;
            if (rope == null)
            {
                GameObject g = new GameObject("KAPArrestingWire"); rope = g.AddComponent<LineRenderer>(); rope.material = new Material(Shader.Find("KSP/Diffuse")); Texture t = GameDatabase.Instance.GetTexture("KFC/Textures/SteelWire", false); if (t != null) rope.material.mainTexture = t; else rope.material.color = new Color(0.25f, 0.25f, 0.26f);
                rope.startWidth = rope.endWidth = 0.05f; rope.positionCount = 3; rope.useWorldSpace = true; rope.textureMode = LineTextureMode.Tile;
            }
            rope.SetPosition(0, caught.a.position); rope.SetPosition(1, Tip.position); rope.SetPosition(2, caught.b.position);
        }

        public void OnDestroy() { Release(); }
    }

    // ==== K-35B lift system (stovl/LiftCore.cs, LiftSystem.cs) ====
    // Flight control of the lift system: no Unity types inside, so the same code runs in the test simulation (F-35/scripts/stovl/sim.cs).
    // Body axes: R right wing, F nose, U up. Angles in radians, forces in kN, mass in t. Moments: pitch nose up, roll right wing down, yaw nose right.
    public class KAPLiftCore
    {
        public struct V { public double r, f, u; public V(double a, double b, double c) { r = a; f = b; u = c; } }
        // ---- what the aircraft is
        public double fanMax = 105, nozMax = 106, nozMaxDry = 120, rollMax = 8.7;
        public double vaneAft = 48 * D2R, vaneFwd = 14 * D2R, vaneRate = 40 * D2R, nozFwd = 5 * D2R, nozRate = 38 * D2R, yawMax = 12.25 * D2R;
        public double hoverPitch = 2 * D2R, brakePitch = 10 * D2R, climbPitch = 8 * D2R;
        public double climbMax = 12, sinkMax = 6, fwdMax = 20, backMax = 8, sideMax = 10;
        // ---- input, every physics step
        public double dt, mass, g = 9.81, Ip, Ir, Iy, power, height = 1000, stickP, stickR, stickY, throttle, qdyn = -1;                                   // q: dynamic pressure, kPa (below 0 = from the speed at sea level)
        public V up, vel, rate, fanPos, nozPos, rollPosL, rollPosR;      // world up / velocity / positions from the centre of mass in body axes; rate: r = nose up, f = right wing down, u = nose right
        public bool ground, leave, assist = true;
        // ---- output
        public double fan, noz, rollL, rollR, vane, tilt = 90 * D2R, yaw, engine, sPitch, sRoll, sYaw; // forces kN; vane, tilt: from straight down, + = pushes the aircraft forward
        public bool heavy, done; public double needed, wantVz, wantVf;
        const double D2R = Math.PI / 180;
        double refV, distV, distH, lift, tFan, tNoz, tL, tR, lastVz, lastVf, thF, thV, doneT, heavyT, pitchI, thD, bankD, trim, trimP, trimR; bool started, wasGround, parked; public bool Parked { get { return parked; } }
        static double C(double x, double a, double b) { return x < a ? a : x > b ? b : x; }
        static double To(double x, double goal, double step) { return x + C(goal - x, -step, step); }
        public void Reset(double nozzleTilt) { started = false; tilt = nozzleTilt; vane = C(nozzleTilt, -vaneFwd, vaneAft); fan = noz = rollL = rollR = yaw = 0; tFan = tNoz = tL = tR = distV = distH = lift = lastVz = lastVf = doneT = heavyT = pitchI = trim = trimP = trimR = 0; sPitch = sRoll = sYaw = 0; done = heavy = parked = false; }
        public void Step()
        {
            double th = Math.Asin(C(up.f, -1, 1)), ph = Math.Atan2(-up.r, up.u), ct = Math.Max(.2, Math.Cos(th)), cp = Math.Max(.3, Math.Cos(ph)), W = mass * g;
            // speeds in the horizon frame
            double vz = vel.r * up.r + vel.f * up.f + vel.u * up.u, vf = (vel.f - vz * up.f) / ct;
            double hx = 1 - up.r * up.r, sr = -up.r * up.f / ct, su = -up.r * up.u;            // right wing direction laid on the horizon and made square to the nose
            double nx = -up.f * up.r / ct, ny = (1 - up.f * up.f) / ct, nz = -up.f * up.u / ct; // horizontal nose direction
            double ex = ny * up.u - nz * up.f, ey = nz * up.r - nx * up.u, ez = nx * up.f - ny * up.r, vs = vel.r * ex + vel.f * ey + vel.u * ez;
            if (!started) { started = true; refV = vf; lastVz = vz; lastVf = vf; thD = th; bankD = ph; wasGround = ground; thV = thF = 0; }
            // ---- what the air (and the ground) does: measured acceleration minus own thrust
            double az = (vz - lastVz) / dt, af = (vf - lastVf) / dt, k = 1 - Math.Exp(-dt / .25); lastVz = vz; lastVf = vf;
            if (ground || parked) { distV = distH = 0; } else if (Math.Abs(az) < 60) { distV += k * (C(mass * az - (thV - W), -.6 * W, 1.5 * W) - distV); distH += k * (C(mass * af - thF, -1.5 * W, .5 * W) - distH); }
            // ---- vertical speed
            double t2 = (throttle - .5) / .45, vzd = Math.Abs(throttle - .5) < .05 ? 0 : t2 > 0 ? C((t2 - .11) / .89, 0, 1) * climbMax : C((t2 + .11) / .89, -1, 0) * sinkMax;
            if (leave) vzd = Math.Max(vzd, C((60 - height) / 8, 1, 3)) ; if (vzd < 0) vzd = Math.Max(vzd, -(1.0 + Math.Max(0, height) * .3)); wantVz = vzd;
            double azd = C(1.3 * (vzd - vz), -3.5, 4), Fv = assist ? mass * (g + azd) - distV : 1.35 * W * throttle;
            // ---- forward speed
            double fast = C((vf - 15) / 25, 0, 1), goal = -stickP * (stickP < 0 ? fwdMax : backMax), axd;
            if (leave) { axd = 9; refV = vf; }
            else { refV = C(To(refV, goal, (refV > goal && refV > 25 ? 3.5 : 2.5) * dt), vf - 6, vf + 6); wantVf = goal; axd = C(.8 * (refV - vf), -4, 3); }
            double Fh = mass * axd - distH;
            if ((ground || parked) && !leave) { refV = vf; Fh = 0; }
            // on the wheels the thrust comes and goes gently
            if (ground && vzd <= 0 && !leave) parked = true; else if (vzd > .1 || leave || height > 1.5) parked = false;
            if (parked) { lift = Math.Max(0, Math.Min(lift, .8 * W) - .8 * W * dt); Fv = lift; }
            else if (lift < 1) { lift = Math.Min(1.0001 * W, lift) ; if (ground || wasGround) { lift += .7 * W * dt; if (lift < 1.02 * W) Fv = Math.Min(Fv, lift); else lift = 2 * W; } else lift = 2 * W; }
            else if (lift < 1.5 * W) { lift += .7 * W * dt; if (lift > 1.02 * W || !ground) lift = 2 * W; else Fv = Math.Min(Fv, lift); }
            wasGround = ground;
            trim = leave || ground ? 0 : C(trim + (.18 - Fv / W) * 25 * D2R * dt * .4, 0, 9 * D2R);                 // the wing carries everything: nose lower, so that the jets have work and can brake
            Fv = Math.Max(leave || ground || parked ? 0 : .1 * W, Fv);
            // ---- attitude
            double thWant = leave ? climbPitch - stickP * 0 + stickP * 8 * D2R : hoverPitch + (brakePitch - hoverPitch) * fast * C((vf - Math.Max(goal, 0)) / 15, 0, 1);
            if (!leave) thWant += -C(axd, -3, 3) / 3 * 3 * D2R * (1 - fast) + stickP * 6 * D2R * fast - trim;
            double ay = C(.7 * (stickR * sideMax - vs), -2.5, 2.5), bankHover = Math.Atan(ay / g), bankFast = stickR * 30 * D2R, bWant = bankHover * (1 - fast) + bankFast * fast;
            thD = To(thD, thWant, 12 * D2R * dt); bankD = To(bankD, bWant, 40 * D2R * dt);
            double qd = C(2.2 * (thD - th), -.35, .35), pd = C(2.6 * (bankD - ph), -.9, .9), rd = stickY * .5 + (fast > 0 ? g * Math.Tan(C(ph, -.7, .7)) / Math.Max(vf, 25) * fast : 0);
            if (ground || parked) { qd = pd = 0; if (Fv < .9 * W) rd = rate.u; }
            double soft = ground || parked ? .25 : 1, own = leave ? C(1.3 - vf / 80, .15, 1) : C(1.4 - vf / 110, .35, 1);
            if (!ground && Math.Abs(thD - th) < .15) pitchI = C(pitchI + (thD - th) * dt * 1.2, -.6, .6); else if (ground) pitchI = 0;
            double M = Ip * soft * own * (5 * (qd - rate.r) + pitchI), L = Ir * soft * own * 6 * (pd - rate.f), N = Iy * soft * own * 3 * (rd - rate.u);
            // the same wish for the control surfaces (or for AtmosphereAutopilot): they take over as the speed grows
            // Their strength is known roughly (areas and arms of the K-35 parts, full travel): moments in kNm per kPa. The wish is an angular acceleration, so the loop stays equally calm at every speed;
            // v18 had fixed gains: above 80 m/s they shook the surfaces from stop to stop (40 deg/s actuators) and nothing was left to hold the bank
            double qk = qdyn >= 0 ? qdyn : 6e-4 * vf * vf, s = C((vf - 25) / 20, 0, 1), aP = 157.0 / 6 * qk / Ip, aR = 168.0 / 6 * qk / Ir, aY = 36.0 / 6 * qk / Iy;
            if (s <= 0 || ground) { sPitch = sRoll = sYaw = trimP = trimR = 0; }
            else
            {
                double cp0 = 2.5 * (qd - rate.r) / Math.Max(aP, .3), cr0 = 4.0 * (pd - rate.f) / Math.Max(aR, .5), cy0 = 1.5 * (rd - rate.u) / Math.Max(aY, .2);
                trimP = C(trimP + .8 * cp0 * dt, -.7, .7); trimR = C(trimR + .7 * cr0 * dt, -.25, .25);
                sPitch = C(cp0 + trimP, -1, 1) * s; sRoll = C(cr0 + trimR, -1, 1) * s; sYaw = C(cy0, -.6, .6) * s;
            }
            // ---- roll nozzles
            double P = C(power, 0, 1.2), rl = rollMax * P, on = C(Fv / (.5 * W), 0, 1), dF = C(L / Math.Max(.5, rollPosR.r - rollPosL.r), -.5 * rl, .5 * rl);      // left up = right wing down
            tL = on * (.5 * rl + dF); tR = on * (.5 * rl - dF);
            // ---- directions
            double Fu = Math.Max(0, (Fv * ct - Fh * Math.Sin(th)) / cp - (rollL + rollR)), Ff = Fh * ct + Fv * Math.Sin(th);
            double a = fanPos.f, b = -nozPos.f, share = b / (a + b), nzU = Fu * (1 - share), nMax = (nozMaxDry + (nozMax - nozMaxDry) * C(fan / (.5 * fanMax), 0, 1)) * P, FfMax = Math.Sqrt(Math.Max(0, nMax * nMax - nzU * nzU)) + Fu * share * Math.Tan(vaneAft);
            Ff = C(Ff, -Fu * .35, FfMax);
            double all = Math.Atan2(Ff, Math.Max(Fu, .02 * W)), va = C(all, -vaneFwd, vaneAft), rest = Ff - Fu * share * Math.Tan(va), ti = C(Math.Atan2(rest, Math.Max(nzU, .005 * W)), -nozFwd, Math.PI / 2);
            if ((ground || parked) && !leave) { va = 0; ti = 0; }
            if (!leave && !ground) ti = Math.Min(ti, 55 * D2R);
            vane = To(vane, va, vaneRate * dt); tilt = To(tilt, ti, nozRate * dt);
            // ---- how hard: height first, but balance goes before height
            double cv = Math.Cos(vane), sv = Math.Sin(vane), cn = Math.Cos(tilt), sn = Math.Sin(tilt), ma = cv * fanPos.f - sv * fanPos.u, mn = cn * nozPos.f - sn * nozPos.u, ma0 = ma * fanMax * P, M2 = M - (rollL * rollPosL.f + rollR * rollPosR.f);
            double det = cv * mn - cn * ma, x1, x2;
            if (Math.Abs(det) > .05 && cn > (leave ? .02 : .15)) { x1 = (Fu * mn - cn * M2) / det; x2 = (cv * M2 - ma * Fu) / det; } else { x2 = leave ? Ff : .1 * nMax; x1 = C((M2 - mn * x2) / ma, 0, fanMax * P); }
            if (leave && tilt > 75 * D2R) { x2 = nMax; x1 = C((M2 - mn * x2) / ma, 0, fanMax * P); }
            needed = Math.Max(x1 / fanMax, x2 / Math.Max(1, nMax / Math.Max(P, .01)));
            double f1 = fanMax * P, f2 = nMax, over = Math.Max(1, Math.Max(x1 / Math.Max(f1, .01), x2 / Math.Max(f2, .01)));
            if (over > 1 && P > .02 && Math.Abs(det) > .05 && cn > .02) { double lo = 0, hi = 1; for (int i = 0; i < 14; i++) { double m = (lo + hi) / 2, u1 = (m * Fu * mn - cn * M2) / det, u2 = (cv * M2 - ma * m * Fu) / det; if (u1 <= f1 && u2 <= f2) lo = m; else hi = m; } x1 = (lo * Fu * mn - cn * M2) / det; x2 = (cv * M2 - ma * lo * Fu) / det; }
            tFan = C(x1, 0, f1); tNoz = C(x2, 0, f2);
            double q = 1 - Math.Exp(-dt / .08); fan += q * (tFan - fan); noz += q * (tNoz - noz); rollL += q * (tL - rollL); rollR += q * (tR - rollR);
            // ---- yaw: the nozzle swings sideways
            double yw = Math.Asin(C(-N / Math.Max(5, noz * Math.Max(.3, cn) * b), -Math.Sin(yawMax), Math.Sin(yawMax))); if (ground && Fv < .9 * W) yw = 0; yaw = To(yaw, yw, 40 * D2R * dt);
            thV = ((fan * cv + noz * cn + rollL + rollR) * cp) * ct + (fan * sv + noz * sn) * Math.Sin(th); thF = (fan * sv + noz * sn) * ct - (fan * cv + noz * cn + rollL + rollR) * cp * Math.Sin(th);
            // ---- engine: a little more than needed, the rest is trimmed at once by the guide vanes
            engine = leave ? 1 : C(needed * 1.2 + .04, parked ? 0 : .25, 1); if (parked && Fv <= 0) engine = 0;
            heavyT = !ground && !leave && needed > 1.02 * Math.Max(P, .9) && vz < vzd - 1 && az < .3 ? heavyT + dt : 0; heavy = heavyT > 1.5;
            doneT = leave && vf > 55 && Fu < .12 * W && tilt > 70 * D2R ? doneT + dt : 0; done = doneT > .4 || (leave && vf > 110);
        }
    }

    // AtmosphereAutopilot learns the aircraft from its own motion. Where something else moves the aircraft (deck, catapult, wire, lift fan) the learning is paused with AA's own flag.
    public class KAPPauseAA
    {
        private const BindingFlags ANY = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private object model; private FieldInfo flag; private bool missing; private float next; private Vessel of;
        public void Pause(Vessel v)
        {
            if (missing || v == null) return;
            if (model == null || of != v || Time.time > next) { next = Time.time + 2f; of = v; Find(v); }
            if (model != null) flag.SetValue(model, false);
        }
        private void Find(Vessel v)
        {
            model = null;
            try
            {
                Type t = null; foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies) if (a.assembly.GetName().Name == "AtmosphereAutopilot") { t = a.assembly.GetType("AtmosphereAutopilot.AtmosphereAutopilot"); break; }
                if (t == null) { missing = true; return; }
                PropertyInfo ip = t.GetProperty("Instance", ANY | BindingFlags.Static); FieldInfo lf = t.GetField("autopilot_module_lists", ANY); object inst = ip != null ? ip.GetValue(null, null) : null; if (inst == null || lf == null) { if (lf == null) missing = true; return; }
                IDictionary all = lf.GetValue(inst) as IDictionary; if (all == null || !all.Contains(v)) return;
                foreach (DictionaryEntry e in (IDictionary)all[v])
                    if (((Type)e.Key).Name == "FlightModel") { flag = e.Value.GetType().GetField("sequential_dt", ANY); if (flag != null) model = e.Value; else { missing = true; Debug.LogWarning("[KAP] this AtmosphereAutopilot version hides its learning flag"); } }
            }
            catch (Exception ex) { missing = true; Debug.LogWarning("[KAP] AtmosphereAutopilot: " + ex.Message); }
        }
    }

    // Three-bearing swivel nozzle of the K-35B engine: moves the ducts, hangs the whole nozzle (petals, thrust transform, plume) on the last one and opens the nacelle doors. KAPLiftSystem commands it.
    public class KAPSwivelNozzle : PartModule
    {
        [KSPField] public string rootName = "swivelB", headName = "nozzleHead";
        [KSPField] public float doorAngle = 72f;
        private Transform root, s1, s2, s3, tip, head, dl, dr; private Quaternion q1, q2, q3, ql, qr, hq0, hr; private Vector3 hp0, hp; private bool ok; private float g1 = 1f, g3 = -1f;
        private readonly float[] bend = new float[91], turn = new float[91];
        public bool Fitted { get { return ok && root.gameObject.activeSelf; } }

        private Transform Get(string n, out Quaternion rest)
        {
            Transform t = part.FindModelTransform(n); Part prefab = part.partInfo == null ? null : part.partInfo.partPrefab; Transform p = prefab == null ? null : prefab.FindModelTransform(n);
            rest = p != null ? p.localRotation : t != null ? t.localRotation : Quaternion.identity; if (t == null) Debug.LogWarning("[KAP] swivel nozzle: no transform " + n); else t.localRotation = rest; return t;
        }

        public override void OnStart(StartState state)
        {
            Quaternion x; root = Get(rootName, out x); s1 = Get("sw1", out q1); s2 = Get("sw2", out q2); s3 = Get("sw3", out q3); tip = Get("swHead", out x); head = Get(headName, out hq0); dl = Get("door_nacL", out ql); dr = Get("door_nacR", out qr);
            ok = root != null && s1 != null && s2 != null && s3 != null && tip != null && head != null && dl != null && dr != null; if (!ok) return;
            Part prefab = part.partInfo == null ? null : part.partInfo.partPrefab; Transform ph = prefab == null ? null : prefab.FindModelTransform(headName); hp0 = ph != null ? ph.localPosition : head.localPosition; head.localPosition = hp0;
            hp = tip.InverseTransformPoint(head.position); hr = Quaternion.Inverse(tip.rotation) * head.rotation;
            g3 = 1f; Ducts(0f, 90f); float a = Bend(); g3 = -1f; Ducts(0f, 90f); if (a > Bend()) g3 = 1f;
            Ducts(0f, 90f); float t0 = Turn(); Ducts(10f, 90f); g1 = Mathf.DeltaAngle(t0, Turn()) > 0f ? 1f : -1f;
            for (int i = 0; i <= 90; i++) { Ducts(0f, i * 2f); bend[i] = Bend(); turn[i] = Turn(); }
            turn[0] = turn[1]; Pose(0f, 0f, 0f);
        }

        private void Ducts(float one, float two) { s1.localRotation = q1 * Quaternion.AngleAxis(one, Vector3.right); s2.localRotation = q2 * Quaternion.AngleAxis(two, Vector3.right); s3.localRotation = q3 * Quaternion.AngleAxis(g3 * two, Vector3.right); }
        private float Bend() { Vector3 d = part.transform.InverseTransformDirection(tip.forward); return Mathf.Acos(Mathf.Clamp(-d.y, -1f, 1f)) * Mathf.Rad2Deg; }
        private float Turn() { Vector3 d = part.transform.InverseTransformDirection(tip.forward); return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg; }      // 0 = towards the belly, + = right

        // down: 0 = straight aft, 90 = straight down; side: the jet leans to the right
        public void Pose(float down, float side, float doors)
        {
            if (!ok) return;
            if (!Fitted) { head.localPosition = hp0; head.localRotation = hq0; return; }
            down = Mathf.Clamp(down, 0f, bend[90]); int i = 0; while (i < 89 && bend[i + 1] < down) i++;
            float k = Mathf.Clamp01((down - bend[i]) / Mathf.Max(0.001f, bend[i + 1] - bend[i])), w = (i + k) * 2f, a = Mathf.LerpAngle(turn[i], turn[i + 1], k);
            Ducts(g1 * Mathf.DeltaAngle(a, side), w); head.position = tip.TransformPoint(hp); head.rotation = tip.rotation * hr;
            float d = Mathf.SmoothStep(0f, 1f, doors); dl.localRotation = ql * Quaternion.AngleAxis(doorAngle * d, Vector3.right); dr.localRotation = qr * Quaternion.AngleAxis(-doorAngle * d, Vector3.right);
        }

        // The same switch as on the lift fan, also here on the engine. Without a lift fan the nozzle can only be tried in the editor: alone it would throw the aircraft on its nose.
        private KAPLiftSystem lift; private bool own; private float ownDown, ownDoors, nextLook;
        private KAPLiftSystem Lift()
        {
            if (lift != null && (HighLogic.LoadedSceneIsEditor || lift.vessel == vessel)) return lift; if (Time.time < nextLook) return null; nextLook = Time.time + 0.5f; lift = null;
            List<Part> all = HighLogic.LoadedSceneIsEditor ? (EditorLogic.fetch != null && EditorLogic.fetch.ship != null ? EditorLogic.fetch.ship.parts : null) : vessel != null ? vessel.parts : null; if (all == null) return null;
            foreach (Part p in all) { KAPLiftSystem l = p.FindModuleImplementing<KAPLiftSystem>(); if (l != null) lift = l; } return lift;
        }
        [KSPEvent(guiActive = true, guiActiveEditor = true, active = false, guiName = "Nozzle: turn down")]
        public void ToggleNozzle()
        {
            nextLook = 0f; KAPLiftSystem l = Lift(); if (l != null) l.Toggle(); else if (HighLogic.LoadedSceneIsEditor) own = !own; else ScreenMessages.PostScreenMessage("STOVL: the K-35B Lift Fan part is missing", 4f, ScreenMessageStyle.UPPER_CENTER);
        }
        public void Update()
        {
            if (!ok) return; bool fit = Fitted; BaseEvent e = Events["ToggleNozzle"]; if (e.active != fit) { e.active = fit; if (!fit) { own = false; ownDown = ownDoors = 0f; Pose(0f, 0f, 0f); } MonoUtilities.RefreshContextWindows(part); }
            if (!fit) return; KAPLiftSystem l = Lift(); e.guiName = (l != null ? l.On : own) ? "Nozzle: straight (STOVL off)" : "Nozzle: turn down (STOVL)";
            if (l != null || !HighLogic.LoadedSceneIsEditor) { own = false; ownDown = ownDoors = 0f; return; }
            float d = Time.deltaTime; ownDoors = Mathf.MoveTowards(ownDoors, own || ownDown > 3f ? 1f : 0f, d / 3f); ownDown = Mathf.MoveTowards(ownDown, own && ownDoors >= 1f ? 90f : 0f, 38f * d); Pose(ownDown, 0f, ownDoors);
        }
    }

    // Roll nozzle in a wing of the variant B: door and two flaps, moved by KAPLiftSystem. The wing part holds both sides, B9PartSwitch leaves one of them.
    public class KAPRollNozzle : PartModule
    {
        [KSPField] public float doorAngle = 88f, flapAngle = 75f;
        private class Side { public Transform door, a, b, point; public Quaternion rd, ra, rb; public float s; }
        private readonly List<Side> sides = new List<Side>(); private float flap;
        private Transform Get(string n, out Quaternion rest) { Transform t = part.FindModelTransform(n), p = part.partInfo == null || part.partInfo.partPrefab == null ? null : part.partInfo.partPrefab.FindModelTransform(n); rest = p != null ? p.localRotation : t != null ? t.localRotation : Quaternion.identity; if (t != null) t.localRotation = rest; return t; }
        public override void OnStart(StartState state)
        {
            foreach (string k in new[] { "R", "L" }) { Side d = new Side(); Quaternion x; d.door = Get("rollDoor" + k, out d.rd); d.a = Get("rollFlapA" + k, out d.ra); d.b = Get("rollFlapB" + k, out d.rb); d.point = Get("rollPoint" + k, out x); d.s = k == "R" ? -1f : 1f; if (d.door != null && d.a != null && d.b != null && d.point != null) sides.Add(d); else Debug.LogWarning("[KAP] roll nozzle: transforms of side " + k + " are missing"); }
        }
        private Side Now { get { foreach (Side d in sides) if (d.point.gameObject.activeInHierarchy) return d; return null; } }
        public Transform Point { get { Side d = Now; return d == null ? null : d.point; } }
        public void Set(float doors, float flow)                              // both 0..1
        {
            Side d = Now; if (d == null) return; flap = Mathf.MoveTowards(flap, doors > 0.7f ? flow : 0f, 4f * Time.deltaTime);
            d.door.localRotation = d.rd * Quaternion.AngleAxis(d.s * doorAngle * Mathf.SmoothStep(0f, 1f, doors), Vector3.right); d.a.localRotation = d.ra * Quaternion.AngleAxis(-flapAngle * flap, Vector3.right); d.b.localRotation = d.rb * Quaternion.AngleAxis(flapAngle * flap, Vector3.right);
        }
    }

    // Lift system of the K-35B: lift fan behind the cockpit (this part), swivel nozzle (engine part, variant B), roll nozzles in the wings. One switch does everything:
    //   on:  doors open, nozzle swings down, fan starts; the aircraft brakes to a hover. Throttle = climb / hold / sink, W S = forward / back, Q E = sideways, A D = turn.
    //   off: accelerates by itself until the wing carries it, then doors close and the normal engine is back.
    // The thrust of nozzle, fan and roll nozzles is applied here, balanced around the centre of mass at every step (KAPLiftCore). The engine module keeps burning its fuel, but its own push is switched off meanwhile.
    public class KAPLiftSystem : PartModule
    {
        [KSPField] public float fanThrust = 105f, nozzleThrust = 106f, rollThrust = 8.7f;   // kN
        [KSPField] public float doorTime = 3f, maxSpeed = 125f;                            // s, m/s
        [KSPField] public Vector3 rollNozzle = new Vector3(2.03f, -2.83f, 0.08f);            // right roll nozzle in the frame of this part (= frame of the fuselage)
        [KSPField(isPersistant = true)] public bool engaged = false;
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = false, guiName = "Hover assist"), UI_Toggle(enabledText = "On", disabledText = "Off")] public bool assist = true;
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Bay doors in hover"), UI_Toggle(enabledText = "Open", disabledText = "Closed")] public bool bays = true;      // like the real one, see Bays()
        [KSPField(guiActive = true, guiName = "Lift system")] public string status = "off";
        [KSPField] public string soundClip = ""; [KSPField] public float soundVolume = 0.8f, dust = 1f;

        private enum Phase { Off, Opening, Active, Leaving, Closing }
        private Phase phase = Phase.Off; private bool restart, preview, rollShown; private float doors, down, side, spin;
        private readonly KAPLiftCore core = new KAPLiftCore(); private readonly KAPPauseAA pause = new KAPPauseAA();
        private class Joint { public Transform t; public Quaternion rest; public float open; public void Set(float k) { if (t != null) t.localRotation = rest * Quaternion.AngleAxis(open * k, Vector3.right); } }
        private readonly List<Joint> lids = new List<Joint>(), vanes = new List<Joint>(); private Joint fanA, fanB; private Transform push;
        private KAPSwivelNozzle nozzle; private ModuleEngines dry; private MultiModeEngine modes; private Vessel hooked; private bool sas, saved, wasDamage, wasIndependent; private float wasUp, wasDown, nextInertia, nextText; private string lastText = ""; private ScreenMessage line;
        private float sp, sr, sy, thr; private Vector3 inertia = Vector3.one * 50f; private List<ModuleWheelBase> wheels; private int parts = -1, group = -1;

        [KSPAction("STOVL mode", KSPActionGroup.Custom10)] public void ToggleAction(KSPActionParam p) { Toggle(); }
        [KSPEvent(guiActive = true, guiActiveEditor = true, active = true, guiName = "STOVL mode")]
        public void Toggle()
        {
            if (!HighLogic.LoadedSceneIsFlight) { preview = !preview; return; }
            if (phase == Phase.Off || phase == Phase.Closing) Begin(); else if (phase == Phase.Opening) { phase = Phase.Closing; engaged = false; } else if (phase == Phase.Leaving) { phase = Phase.Active; Say("STOVL: back to hover", 3f); } else Leave();
        }

        // numbers for the cockpit page
        public float Doors { get { return doors; } }
        public float Down { get { return down; } }
        public float FanForce { get { return phase == Phase.Active || phase == Phase.Leaving ? (float)core.fan : 0f; } }
        public float NozzleForce { get { return phase == Phase.Active || phase == Phase.Leaving ? (float)core.noz : 0f; } }
        public bool TooHeavy { get { return phase == Phase.Active && core.heavy; } }

        public bool On { get { return HighLogic.LoadedSceneIsFlight ? phase == Phase.Opening || phase == Phase.Active : preview; } }

        private Joint Get(string n, float open)
        {
            Joint j = new Joint(); j.t = part.FindModelTransform(n); j.open = open; if (j.t == null) { Debug.LogWarning("[KAP] lift system: no transform " + n); return j; }
            Part prefab = part.partInfo == null ? null : part.partInfo.partPrefab; Transform p = prefab == null ? null : prefab.FindModelTransform(n); j.rest = p != null ? p.localRotation : j.t.localRotation; return j;
        }

        public override void OnStart(StartState state)
        {
            lids.Add(Get("door_top", -65f)); lids.Add(Get("door_auxL", 88f)); lids.Add(Get("door_auxR", -88f)); lids.Add(Get("door_botL", -80f)); lids.Add(Get("door_botR", 80f));
            for (int i = 0; i < 6; i++) { Joint v = Get("vane" + i, 1f); if (v.t != null) { v.t.localRotation = v.rest; v.open = Vector3.Dot(Quaternion.AngleAxis(10f, v.t.right) * v.t.forward, part.transform.up) < 0f ? 1f : -1f; } vanes.Add(v); }
            fanA = Get("fanA", 1f); fanB = Get("fanB", -1f); push = part.FindModelTransform("liftThrust"); group = BaseAction.GetGroupIndex(KSPActionGroup.Custom10); Pose();
        }
        public override void OnStartFinished(StartState state)
        {
            if (!HighLogic.LoadedSceneIsFlight) return;
            if (engaged && vessel.situation == Vessel.Situations.FLYING) { restart = true; doors = 1f; down = 90f; } else engaged = false;
        }

        private void Say(string s, float t) { ScreenMessages.PostScreenMessage(s, t, ScreenMessageStyle.UPPER_CENTER); }

        private bool Find()
        {
            if (nozzle != null && nozzle.vessel == vessel && nozzle.Fitted && dry != null) return true;
            nozzle = null; dry = null; modes = null;
            foreach (KAPSwivelNozzle n in vessel.FindPartModulesImplementing<KAPSwivelNozzle>()) if (n.Fitted) nozzle = n;
            if (nozzle == null) return false;
            foreach (ModuleEngines e in nozzle.part.FindModulesImplementing<ModuleEngines>()) if (e.engineID == "Dry") dry = e; modes = nozzle.part.FindModuleImplementing<MultiModeEngine>();
            return dry != null;
        }

        private void Begin()
        {
            if (!Find()) { Say("STOVL: the engine has to be the variant B", 4f); return; }
            if (!dry.EngineIgnited && (modes == null || modes.runningPrimary || modes.SecondaryEngine == null || !modes.SecondaryEngine.EngineIgnited)) { Say("STOVL: start the engine first", 4f); return; }
            if (vessel.srfSpeed > maxSpeed) { Say("STOVL: slow down below " + maxSpeed.ToString("0") + " m/s", 4f); return; }
            Rolls(vessel.parts, true); if (rollR == null || rollL == null) { Say("STOVL: both wings have to be the variant B (roll nozzles)", 5f); return; }
            Say("STOVL mode: doors opening", 3f); phase = Phase.Opening; engaged = true;
        }

        private void Engage()
        {
            bool ground = Grounded(); if (modes != null && !modes.runningPrimary) modes.SetPrimary(true);
            if (!saved) { saved = true; wasDamage = dry.exhaustDamage; wasIndependent = dry.independentThrottle; wasUp = dry.engineAccelerationSpeed; wasDown = dry.engineDecelerationSpeed; sas = vessel.ActionGroups[KSPActionGroup.SAS]; }
            dry.exhaustDamage = false; dry.engineAccelerationSpeed = 2.5f; dry.engineDecelerationSpeed = 2.5f; vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
            core.fanMax = fanThrust; core.nozMax = nozzleThrust; core.nozMaxDry = dry.maxThrust; core.rollMax = rollThrust; core.Reset((90f - down) * Mathf.Deg2Rad); core.noz = dry.finalThrust;
            if (vessel == FlightGlobals.ActiveVessel) FlightInputHandler.state.mainThrottle = ground ? 0f : 0.5f; vessel.ctrlState.mainThrottle = thr = ground ? 0f : 0.5f;
            if (hooked != vessel) { Unhook(); hooked = vessel; vessel.OnPreAutopilotUpdate += Pre; vessel.OnPostAutopilotUpdate += Post; }
            nextInertia = 0f; phase = Phase.Active; Say(ground ? "STOVL: throttle above 55 % = climb, 50 % = hold, below = sink" : "STOVL: throttle 50 % holds the height. W S Q E = move, A D = turn", 6f);
        }

        private void Leave()
        {
            if (Grounded() && core.Parked) { Say("STOVL mode off", 3f); Release(false); return; }
            phase = Phase.Leaving; Say("STOVL off: accelerating, S = climb, W = level", 4f);
        }

        // back to the ordinary engine
        private void Release(bool flying)
        {
            Unhook(); engaged = false; phase = Phase.Closing;
            if (dry != null && saved)
            {
                dry.exhaustDamage = wasDamage; dry.independentThrottle = wasIndependent; dry.engineAccelerationSpeed = wasUp; dry.engineDecelerationSpeed = wasDown; for (int i = 0; i < dry.thrustTransformMultipliers.Count; i++) dry.thrustTransformMultipliers[i] = 1f / dry.thrustTransformMultipliers.Count;
                if (sas && vessel != null) vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
            }
            saved = false; if (vessel != null) { if (vessel == FlightGlobals.ActiveVessel) FlightInputHandler.state.mainThrottle = flying ? 1f : 0f; vessel.ctrlState.mainThrottle = flying ? 1f : 0f; }
        }
        private void Unhook() { if (hooked != null) { hooked.OnPreAutopilotUpdate -= Pre; hooked.OnPostAutopilotUpdate -= Post; } hooked = null; }
        public void OnDestroy() { Unhook(); if (cloud != null) { FloatingOrigin.UnregisterParticleSystem(cloud); Destroy(cloud.gameObject, 2f); } }

        // The stick goes to the lift system; the control surfaces (SAS, AtmosphereAutopilot) get what the lift system wants, more and more with the speed.
        // SAS and AtmosphereAutopilot run between the two: they get a neutral stick and what they make of it is thrown away. They know nothing about fan and swivel nozzle and only fight with them.
        private void Pre(FlightCtrlState s) { sp = Mathf.Clamp(s.pitch, -1f, 1f); sr = Mathf.Clamp(s.roll, -1f, 1f); sy = Mathf.Clamp(s.yaw, -1f, 1f); thr = s.mainThrottle; s.pitch = s.roll = s.yaw = 0f; }
        private void Post(FlightCtrlState s) { s.pitch = (float)core.sPitch; s.roll = (float)core.sRoll; s.yaw = (float)core.sYaw; }

        // Roll nozzles of the two wings; which one is right and which one left follows from where they are.
        private KAPRollNozzle rollR, rollL; private int rollParts = -1; private float rollNext;
        private void Rolls(List<Part> all, bool again)
        {
            if (!again && rollParts == all.Count && Time.time < rollNext) return; rollParts = all.Count; rollNext = Time.time + 1f; rollR = rollL = null;
            foreach (Part p in all) { KAPRollNozzle n = p.FindModuleImplementing<KAPRollNozzle>(); if (n == null || n.Point == null) continue; if (part.transform.InverseTransformPoint(n.Point.position).x > 0f) rollR = n; else rollL = n; }
        }
        private void Flaps(float flowR, float flowL) { float k = Mathf.Clamp01(doors * 1.6f - 0.3f); if (rollR != null) rollR.Set(k, flowR); if (rollL != null) rollL.Set(k, flowL); }

        private bool Grounded()
        {
            if (parts != vessel.parts.Count) { parts = vessel.parts.Count; wheels = vessel.FindPartModulesImplementing<ModuleWheelBase>(); }
            for (int i = 0; i < wheels.Count; i++) if (wheels[i] != null && wheels[i].isGrounded) return true; return false;
        }

        private KAPLiftCore.V Axes(Vector3 v) { Transform t = part.transform; return new KAPLiftCore.V(Vector3.Dot(v, t.right), Vector3.Dot(v, t.up), -Vector3.Dot(v, t.forward)); }      // right, nose, up

        private Vector3 com; private float mass;
        private void Weigh(bool full)
        {
            com = Vector3.zero; mass = 0f; foreach (Part p in vessel.parts) if (p.rb != null) { com += p.rb.worldCenterOfMass * p.rb.mass; mass += p.rb.mass; } if (mass > 0f) com /= mass;
            if (!full) return; Vector3 a = part.transform.right, b = part.transform.up, c = part.transform.forward, sum = Vector3.zero;
            foreach (Part p in vessel.parts)
            {
                if (p.rb == null) continue; Vector3 d = p.rb.worldCenterOfMass - com; float x = Vector3.Dot(d, a), y = Vector3.Dot(d, b), z = Vector3.Dot(d, c); Quaternion q = p.rb.rotation * p.rb.inertiaTensorRotation; Vector3 I = p.rb.inertiaTensor; float m = p.rb.mass;
                float ia = 0f, ib = 0f, ic = 0f; for (int i = 0; i < 3; i++) { Vector3 e = q * (i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward); float u = Vector3.Dot(e, a), v = Vector3.Dot(e, b), w = Vector3.Dot(e, c); ia += I[i] * u * u; ib += I[i] * v * v; ic += I[i] * w * w; }
                sum += new Vector3(ia + m * (y * y + z * z), ib + m * (x * x + z * z), ic + m * (x * x + y * y));
            }
            inertia = sum;                                                       // pitch, roll, yaw
        }

        private float Height(Vector3 up)                                         // of the wheels over ground or deck
        {
            float best = 300f; foreach (RaycastHit h in Physics.RaycastAll(com, -up, 300f, 1 | 1 << 15, QueryTriggerInteraction.Ignore)) { if (h.distance >= best) continue; Part p = h.collider.GetComponentInParent<Part>(); if (p != null && p.vessel == vessel) continue; best = h.distance; }
            if (vessel.mainBody.ocean && vessel.altitude < best) best = Mathf.Max(0f, (float)vessel.altitude); return Mathf.Max(0f, best - 1.45f);
        }

        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || vessel == null) return;
            BaseAction act = Actions["ToggleAction"]; if (group >= 0 && act != null && (act.actionGroup & KSPActionGroup.Custom10) != 0 && group < vessel.ActionGroups.groups.Count) vessel.ActionGroups.groups[group] = engaged && phase != Phase.Leaving;
            if (vessel.packed || part.rb == null) return; float dt = Time.fixedDeltaTime;
            if (restart) { restart = false; if (Find() && dry.EngineIgnited) Engage(); else { engaged = false; phase = Phase.Closing; } }
            if (phase == Phase.Opening) { doors = Mathf.MoveTowards(doors, 1f, dt / doorTime); if (doors >= 1f) { if (Find()) Engage(); else phase = Phase.Closing; } status = "doors opening"; return; }
            if (phase == Phase.Closing) { side = 0f; down = Mathf.MoveTowards(down, 0f, 38f * dt); if (down < 3f) doors = Mathf.MoveTowards(doors, 0f, dt / doorTime); status = "doors closing"; if (doors <= 0f && down <= 0f) { phase = Phase.Off; status = "off"; } return; }
            if (phase != Phase.Active && phase != Phase.Leaving) return;
            if (!Find() || push == null) { Say("STOVL: no engine", 4f); Unhook(); saved = false; engaged = false; phase = Phase.Closing; return; }
            if (hooked != vessel) { Unhook(); hooked = vessel; vessel.OnPreAutopilotUpdate += Pre; vessel.OnPostAutopilotUpdate += Post; }
            if (modes != null && !modes.runningPrimary) modes.SetPrimary(true);
            bool full = Time.time > nextInertia; if (full) nextInertia = Time.time + 0.5f; Weigh(full); if (mass <= 0f) return;
            Vector3 up = (Vector3)vessel.upAxis, w = part.rb.angularVelocity, F = part.transform.up, U = -part.transform.forward, R = part.transform.right; Transform j = dry.thrustTransforms[0];
            core.dt = dt; core.mass = mass; core.g = vessel.graviticAcceleration.magnitude; core.Ip = inertia.x; core.Ir = inertia.y; core.Iy = inertia.z; core.power = dry.finalThrust / dry.maxThrust; core.ground = Grounded(); core.height = core.ground ? 0.0 : Height(up); core.leave = phase == Phase.Leaving; core.qdyn = vessel.dynamicPressurekPa; core.assist = assist;
            core.stickP = sp; core.stickR = sr; core.stickY = sy; core.throttle = thr; core.up = Axes(up); core.vel = Axes((Vector3)vessel.srf_velocity); core.rate = new KAPLiftCore.V(Vector3.Dot(Vector3.Cross(w, F), U), -Vector3.Dot(Vector3.Cross(w, R), U), Vector3.Dot(Vector3.Cross(w, F), R));
            Rolls(vessel.parts, false); Transform rt = rollR != null ? rollR.Point : null, lt = rollL != null ? rollL.Point : null;
            Vector3 rp = rt != null ? rt.position : part.transform.TransformPoint(rollNozzle), lp = lt != null ? lt.position : part.transform.TransformPoint(new Vector3(-rollNozzle.x, rollNozzle.y, rollNozzle.z)); core.fanPos = Axes(push.position - com); core.nozPos = Axes(j.position - com); core.rollPosR = Axes(rp - com); core.rollPosL = Axes(lp - com);
            if (core.fanPos.f < 0.3 || core.nozPos.f > -0.3) { Say("STOVL: the centre of mass is not between fan and nozzle", 5f); Release(false); return; }
            core.Step(); if (double.IsNaN(core.fan) || double.IsNaN(core.noz)) { Debug.LogWarning("[KAP] lift system: bad numbers, off"); Release(true); return; }
            down = 90f - (float)core.tilt * Mathf.Rad2Deg; side = -(float)core.yaw * Mathf.Rad2Deg; nozzle.Pose(down, side, doors);
            dry.independentThrottle = true; dry.independentThrottlePercentage = (float)core.engine * 100f; for (int i = 0; i < dry.thrustTransformMultipliers.Count; i++) dry.thrustTransformMultipliers[i] = 0f;
            Part body = part.parent != null && part.parent.rb != null ? part.parent : part;            // the fuselage takes the forces: nothing hangs on the joints of fan and engine
            Vector3 fd = U * Mathf.Cos((float)core.vane) + F * Mathf.Sin((float)core.vane);
            body.AddForceAtPosition((Vector3d)(fd * (float)core.fan), (Vector3d)push.position); body.AddForceAtPosition((Vector3d)(-j.forward * (float)core.noz), (Vector3d)j.position); body.AddForceAtPosition((Vector3d)(U * (float)core.rollL), (Vector3d)lp); body.AddForceAtPosition((Vector3d)(U * (float)core.rollR), (Vector3d)rp);
            pause.Pause(vessel);
            if (phase == Phase.Leaving && core.done) { Say("Wing-borne flight, doors closing", 3f); Release(true); return; }
            if (dry.flameout) Say("STOVL: ENGINE OUT", 1f);
            Text();
        }

        private void Text()
        {
            string s; double v = core.wantVz;
            if (phase == Phase.Leaving) s = "STOVL: accelerating " + vessel.srfSpeed.ToString("0") + " m/s"; else if (core.Parked) s = "STOVL ready: throttle up to lift off"; else if (core.heavy) s = "STOVL: TOO HEAVY TO HOVER"; else if (!assist) s = "STOVL: manual thrust"; else s = Math.Abs(v) < 0.05 ? "STOVL: holding height" : v > 0 ? "STOVL: climb " + v.ToString("0.0") + " m/s" : "STOVL: sink " + (-v).ToString("0.0") + " m/s";
            status = string.Format("fan {0:0} kN, nozzle {1:0} kN, engine {2:0} %", core.fan, core.noz, dry.currentThrottle * 100f); if (s == lastText && Time.time < nextText || Time.time < nextText - 0.8f) return;
            lastText = s; nextText = Time.time + 1f; if (vessel != FlightGlobals.ActiveVessel) return; if (line != null) ScreenMessages.RemoveMessage(line); line = ScreenMessages.PostScreenMessage(s, 1.2f, ScreenMessageStyle.LOWER_CENTER);
        }

        public void Update()
        {
            if (HighLogic.LoadedSceneIsEditor)
            {
                if (EditorLogic.fetch == null) return; float d = Time.deltaTime; doors = Mathf.MoveTowards(doors, preview && down < 3f || preview || down > 3f ? 1f : 0f, d / doorTime); down = Mathf.MoveTowards(down, preview && doors >= 1f ? 90f : 0f, 38f * d);
                if (nozzle == null) foreach (Part p in EditorLogic.fetch.ship.parts) { KAPSwivelNozzle n = p.FindModuleImplementing<KAPSwivelNozzle>(); if (n != null) nozzle = n; }
                if (nozzle != null) nozzle.Pose(down, 0f, doors);
                if (doors > 0f || rollShown) { Rolls(EditorLogic.fetch.ship.parts, false); Flaps(doors, doors); rollShown = doors > 0f; }
            }
            else if (phase != Phase.Off || rollShown)
            {
                if ((phase == Phase.Opening || phase == Phase.Closing) && (nozzle != null || Find())) nozzle.Pose(down, side, doors);
                bool run = phase == Phase.Active || phase == Phase.Leaving; float m = 1f / Mathf.Max(0.1f, rollThrust); Rolls(vessel.parts, false); Flaps(run ? Mathf.Clamp01((float)core.rollR * m) : 0f, run ? Mathf.Clamp01((float)core.rollL * m) : 0f); rollShown = doors > 0f;
            }
            Pose(); Bays(); if (HighLogic.LoadedSceneIsFlight) { Sound(); Dust(); }
        }

        // The inner doors of both weapon bays stand at 45 deg in hover and vertical landing: side walls that hold the fountain of air under the belly (Code One Magazine, F-35 vs X-35). Closed on short take-off (video 1pRKp2XMMig). Only if the option is on.
        private float bayNext; private bool bayOpen;
        private void Bays()
        {
            bool want = bays && (HighLogic.LoadedSceneIsEditor ? doors > 0.35f : phase == Phase.Active && (bayOpen ? vessel.srfSpeed < 30.0 : vessel.srfSpeed < 20.0 && !Grounded())); if (want == bayOpen && Time.time < bayNext) return; if (!want && !bayOpen) return; bayNext = Time.time + 1f; bayOpen = want;
            List<Part> all = HighLogic.LoadedSceneIsEditor ? EditorLogic.fetch.ship.parts : vessel.parts; foreach (Part p in all) { KAPMissileDoor d = p.FindModuleImplementing<KAPMissileDoor>(); if (d != null && d.pivotName2.Length > 0) d.hover = want; }
        }

        // Fan: own loop, pitch follows the speed of the rotor.
        private AudioSource snd; private bool noSound;
        private void Sound()
        {
            float k = spin / 1500f; if (snd == null)
            {
                if (k < 0.02f || noSound || soundClip.Length == 0) return; AudioClip c = GameDatabase.Instance.GetAudioClip(soundClip); if (c == null) { noSound = true; Debug.LogWarning("[KAP] no sound " + soundClip); return; }
                snd = gameObject.AddComponent<AudioSource>(); snd.clip = c; snd.loop = true; snd.playOnAwake = false; snd.spatialBlend = 1f; snd.rolloffMode = AudioRolloffMode.Logarithmic; snd.minDistance = 8f; snd.maxDistance = 900f; snd.dopplerLevel = 0.3f;
            }
            bool quiet = k < 0.02f || FlightDriver.Pause || vessel == null || vessel.packed; if (quiet) { if (snd.isPlaying) snd.Pause(); return; }
            float inside = vessel == FlightGlobals.ActiveVessel && CameraManager.Instance != null && (CameraManager.Instance.currentCameraMode == CameraManager.CameraMode.IVA || CameraManager.Instance.currentCameraMode == CameraManager.CameraMode.Internal) ? 0.45f : 1f;
            snd.volume = GameSettings.SHIP_VOLUME * soundVolume * inside * Mathf.Clamp01(k * 1.1f) * Mathf.Clamp01((float)vessel.staticPressurekPa / 20f); snd.pitch = 0.35f + 0.65f * k; if (!snd.isPlaying) snd.Play();
        }

        // Cold air of the fan is invisible, what it does to the ground is not: dust on soil, spray on water, a little on decks and runways.
        private ParticleSystem cloud; private float dustDue;
        private void Dust()
        {
            if (dust <= 0f || push == null || vessel.packed || !(phase == Phase.Active || phase == Phase.Leaving)) return; Vector3 up = (Vector3)vessel.upAxis, at = push.position; const float reach = 16f; float best = reach; Vector3 hit = Vector3.zero; int kind = -1;
            foreach (RaycastHit h in Physics.RaycastAll(at, -up, reach, 1 | 1 << 15, QueryTriggerInteraction.Ignore)) { if (h.distance >= best) continue; Part p = h.collider.GetComponentInParent<Part>(); if (p != null && p.vessel == vessel) continue; best = h.distance; hit = h.point; kind = p != null || h.collider.gameObject.layer != 15 || h.collider.GetComponentInParent<PQS>() == null ? 1 : 0; }
            if (vessel.mainBody.ocean) { float sea = (float)FlightGlobals.getAltitudeAtPos((Vector3d)at, vessel.mainBody); if (sea < best) { best = sea; hit = at - up * sea; kind = 2; } }
            if (kind < 0) return; float force = Mathf.Clamp01((float)(core.fan / Math.Max(1.0, core.fanMax))), k = force * Mathf.Clamp01(1.15f - best / reach); if (k < 0.05f) return; if (cloud == null) cloud = Cloud(); if (cloud == null) return;
            dustDue += Time.deltaTime * (kind == 1 ? 25f : 70f) * k; Vector3 a = Vector3.Cross(up, part.transform.up).normalized, b = Vector3.Cross(up, a); Vector3 drift = (Vector3)Krakensbane.GetFrameVelocity();
            while (dustDue >= 1f)
            {
                dustDue -= 1f; float q = UnityEngine.Random.value * 6.2832f, r = UnityEngine.Random.value; Vector3 o = a * Mathf.Cos(q) + b * Mathf.Sin(q); ParticleSystem.EmitParams e = new ParticleSystem.EmitParams();
                e.position = hit + o * (0.6f + 1.2f * r) + up * 0.15f; e.velocity = o * (6f + 9f * r) * (0.4f + k) + up * (0.5f + 1.8f * UnityEngine.Random.value) * k - drift; e.startSize = Mathf.Lerp(0.8f, 1.9f, r); e.startLifetime = Mathf.Lerp(0.7f, 1.5f, UnityEngine.Random.value); e.rotation = q * 57.3f;
                float s = 0.85f + 0.25f * UnityEngine.Random.value; Color c = kind == 0 ? new Color(0.58f * s, 0.52f * s, 0.43f * s, 0.30f) : kind == 1 ? new Color(0.6f * s, 0.6f * s, 0.58f * s, 0.10f) : new Color(0.92f, 0.95f, 0.97f, 0.34f); c.a *= dust * (0.4f + 0.6f * k); e.startColor = c; cloud.Emit(e, 1);
            }
        }
        private static Material dustMat;
        private ParticleSystem Cloud()
        {
            if (dustMat == null)
            {
                Shader sh = Shader.Find("KSP/Particles/Alpha Blended"); if (sh == null) sh = Shader.Find("Legacy Shaders/Particles/Alpha Blended"); if (sh == null) { dust = 0f; return null; }
                const int n = 64; Texture2D t = new Texture2D(n, n, TextureFormat.ARGB32, true); for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f, d = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v)), w = 0.55f + 0.9f * (Mathf.PerlinNoise(x * 0.11f + 3f, y * 0.11f + 7f) - 0.2f); t.SetPixel(x, y, new Color(1f, 1f, 1f, d * d * (3f - 2f * d) * Mathf.Clamp01(w))); }
                t.wrapMode = TextureWrapMode.Clamp; t.Apply(true); dustMat = new Material(sh); dustMat.mainTexture = t; if (dustMat.HasProperty("_TintColor")) dustMat.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f)); if (dustMat.HasProperty("_InvFade")) dustMat.SetFloat("_InvFade", 0.6f);
            }
            GameObject g = new GameObject("kapFanDust"); ParticleSystem ps = g.AddComponent<ParticleSystem>(); ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule m = ps.main; m.loop = true; m.playOnAwake = false; m.simulationSpace = ParticleSystemSimulationSpace.World; m.maxParticles = 220; m.startSpeed = 0f; ParticleSystem.EmissionModule em = ps.emission; em.enabled = false; ParticleSystem.ShapeModule shp = ps.shape; shp.enabled = false;
            ParticleSystem.SizeOverLifetimeModule z = ps.sizeOverLifetime; z.enabled = true; z.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(1f, 2.6f)));
            ParticleSystem.LimitVelocityOverLifetimeModule lv = ps.limitVelocityOverLifetime; lv.enabled = true; lv.limit = 1.5f; lv.dampen = 0.06f;
            Gradient gr = new Gradient(); gr.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }, new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) }); ParticleSystem.ColorOverLifetimeModule cl = ps.colorOverLifetime; cl.enabled = true; cl.color = gr;
            ParticleSystemRenderer rd = g.GetComponent<ParticleSystemRenderer>(); rd.sharedMaterial = dustMat; rd.renderMode = ParticleSystemRenderMode.Billboard; rd.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; rd.receiveShadows = false; ps.Play(); FloatingOrigin.RegisterParticleSystem(ps); return ps;
        }

        private void Pose()
        {
            float k = Mathf.SmoothStep(0f, 1f, doors); for (int i = 0; i < lids.Count; i++) lids[i].Set(i == 0 ? k : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(doors * 1.6f - 0.3f)));
            bool run = phase == Phase.Active || phase == Phase.Leaving; float a = run ? (float)core.vane * Mathf.Rad2Deg : 0f; foreach (Joint v in vanes) v.Set(a);
            spin = Mathf.MoveTowards(spin, run ? 400f + 1100f * Mathf.Clamp01((float)(core.fan / Math.Max(1.0, core.fanMax))) : 0f, 500f * Time.deltaTime);
            if (spin > 0f) { if (fanA.t != null) fanA.t.Rotate(Vector3.right, spin * Time.deltaTime, Space.Self); if (fanB.t != null) fanB.t.Rotate(Vector3.right, -spin * Time.deltaTime, Space.Self); }
        }
    }

    // ==== end of the K-35B lift system ====

    // v81: navigation light of a wing that is switched Left / Right by B9PartSwitch. Two stock lights on one part (red, green) do not work: the light button of the part menu
    // passes the command to the symmetric part through GetModule<ModuleLight>(), the FIRST light there, which on the right wing is the disabled red one. The green lamp missed the
    // command, and from then on the action group switched the two wings in turn. Here every wing has one light, which takes the lamp, the lens and the colour of its side.
    public class KAPSideLight : ModuleLight
    {
        [KSPField] public string switchID = "side";
        [KSPField] public string rightSubtype = "Right";
        [KSPField] public string lampL = "navLampL", lampR = "navLampR", lensL = "navLightL", lensR = "navLightR";
        [KSPField] public Vector3 colorL = new Vector3(1f, 0.12f, 0.08f), colorR = new Vector3(0.10f, 1f, 0.35f);

        private const BindingFlags ANY = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private PartModule b9;
        private FieldInfo subtype;
        private PropertyInfo subtypeName;
        private bool right, started;

        private bool IsRight()
        {
            if (b9 == null)
                foreach (PartModule m in part.Modules)
                {
                    if (m.GetType().Name != "ModuleB9PartSwitch") continue;
                    FieldInfo f = m.GetType().GetField("moduleID"); if (f == null || (string)f.GetValue(m) != switchID) continue;
                    b9 = m; subtypeName = m.GetType().GetProperty("CurrentSubtypeName"); subtype = m.GetType().GetField("currentSubtypeName", ANY);
                    if (subtypeName == null && subtype == null) Debug.LogWarning("[KAP] B9PartSwitch has no CurrentSubtypeName: the light of " + part.name + " stays that of the left side");
                    break;
                }
            if (b9 == null) return false;
            string s = subtypeName != null ? (string)subtypeName.GetValue(b9, null) : subtype != null ? (string)subtype.GetValue(b9) : null;
            return s == rightSubtype;
        }

        private void Pick()
        {
            right = IsRight(); lightName = right ? lampR : lampL; lightMeshRendererName = right ? lensR : lensL;
            Vector3 c = right ? colorR : colorL; lightR = c.x; lightG = c.y; lightB = c.z;
        }

        private void Set(string field, object value)
        {
            FieldInfo f = typeof(ModuleLight).GetField(field, ANY);
            if (f == null) Debug.LogWarning("[KAP] ModuleLight has no field " + field); else f.SetValue(this, value);
        }

        [KSPField] public string extraLenses = "";                            // v95: more meshes that glow with this light (the same strip on the other shapes of the part), comma separated
        private readonly List<Renderer> extra = new List<Renderer>();
        private MeshRenderer main;

        public override void OnStart(StartState state)
        {
            Pick(); base.OnStart(state); started = true; if (extraLenses == "") return;
            foreach (string n in extraLenses.Split(',')) { Renderer q = part.FindModelComponent<MeshRenderer>(n.Trim()); if (q != null) extra.Add(q); }
            main = part.FindModelComponent<MeshRenderer>(lightMeshRendererName);
        }

        public void LateUpdate()
        {
            if (extra.Count == 0 || main == null) return;
            Color c = main.material.GetColor("_EmissiveColor");
            foreach (Renderer q in extra) if (q != null && q.material.GetColor("_EmissiveColor") != c) q.material.SetColor("_EmissiveColor", c);
        }

        public void Update()                                                  // the side was switched in the editor
        {
            if (!started || !HighLogic.LoadedSceneIsEditor || IsRight() == right) return;
            bool on = isOn; if (on) SetLightState(false, false);
            Pick(); Color c = new Color(lightR, lightG, lightB);
            lights = part.FindModelComponents<Light>(lightName); Set("lightMeshRenderer", part.FindModelComponent<MeshRenderer>(lightMeshRendererName));
            Set("lightColor", c); Set("lastColor", c); Set("tempOnLightColor", c);
            for (int n = 0; n < lights.Count; n++) lights[n].color = c;
            if (extra.Count > 0) main = part.FindModelComponent<MeshRenderer>(lightMeshRendererName);
            if (on) SetLightState(true, false);
        }
    }

    // v97: formation strips. Not in the light group (wish of the author): they have their own button and one action, "Formation lights", which the player puts into any group.
    // Fuselage and fins carry a strip each; whichever is used, all strips of the vessel switch together. The buttons and actions of the stock light are taken away,
    // also in crafts that were saved while the strips still belonged to the light group.
    public class KAPFormationLight : KAPSideLight
    {
        private static Vessel lastVessel; private static int lastFrame = -1;

        private void Own()
        {
            foreach (BaseAction a in Actions) if (a.name != "FormationToggle" && a.name != "FormationOn" && a.name != "FormationOff") { a.actionGroup = KSPActionGroup.None; a.defaultActionGroup = KSPActionGroup.None; a.active = false; a.activeEditor = false; }
            foreach (BaseEvent e in Events) if (e.name != "FormationButton") { e.guiActive = false; e.guiActiveEditor = false; e.guiActiveUnfocused = false; }
            foreach (BaseField f in Fields) { f.guiActive = false; f.guiActiveEditor = false; }
        }

        public override void OnAwake() { base.OnAwake(); Own(); }
        public override void OnStart(StartState state) { base.OnStart(state); Own(); Name(); }
        private void Name() { Events["FormationButton"].guiName = isOn ? "Formation lights: on" : "Formation lights: off"; }

        private void All(bool on)
        {
            List<Part> parts = HighLogic.LoadedSceneIsEditor ? (EditorLogic.fetch != null && EditorLogic.fetch.ship != null ? EditorLogic.fetch.ship.parts : null) : vessel != null ? vessel.parts : null;
            One(on); if (parts == null) return;
            foreach (Part p in parts) { KAPFormationLight l = p == part ? null : p.FindModuleImplementing<KAPFormationLight>(); if (l != null) l.One(on); }
        }
        private void One(bool on) { if (isOn != on) SetLightState(on, false); Own(); Name(); }

        [KSPEvent(guiActive = true, guiActiveEditor = true, guiName = "Formation lights: off", active = true)] public void FormationButton() { All(!isOn); }
        [KSPAction("Formation lights")] public void FormationToggle(KSPActionParam p)
        {
            if (lastFrame == Time.frameCount && lastVessel == vessel) return;       // the action of several parts in one group: once is enough
            lastFrame = Time.frameCount; lastVessel = vessel; All(!isOn);
        }
        [KSPAction("Formation lights on")] public void FormationOn(KSPActionParam p) { All(true); }
        [KSPAction("Formation lights off")] public void FormationOff(KSPActionParam p) { All(false); }
    }

    // v95: lamp on a landing gear leg. It answers to the light group like any stock light, but it burns only while the leg is fully out: it goes off when the gear starts
    // to retract and comes back by itself after the next extension.
    public class KAPGearLight : ModuleLight
    {
        [KSPField(isPersistant = true)] public bool wanted = false;
        private ModuleWheels.ModuleWheelDeployment leg;
        private bool ready;

        public override void OnStart(StartState state) { base.OnStart(state); leg = part.FindModuleImplementing<ModuleWheels.ModuleWheelDeployment>(); ready = true; }

        public void Update()
        {
            if (!ready || leg == null) return;
            bool down = leg.position > 0.97f == (leg.deployedPosition > 0.5f);
            if (isOn && !down) { wanted = true; SetLightState(false, false); }
            else if (wanted && down) { wanted = false; SetLightState(true, false); }
        }
    }

    // v95: approach lights on the nose leg of the K-35C, for the landing signal officer: green = slow (nose too high), amber = on speed, red = fast (nose too low).
    // They work by themselves: gear down, weight off the wheels, hook down. Only the shape with the box has them (switchID / subtype).
    public class KAPApproachLight : PartModule
    {
        [KSPField] public string lensG = "aoa_lensG", lensY = "aoa_lensY", lensR = "aoa_lensR", lampG = "aoaLampG", lampY = "aoaLampY", lampR = "aoaLampR";
        [KSPField] public string switchID = "variant", subtype = "C";
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Approach lights"), UI_Toggle(enabledText = "Auto", disabledText = "Off")] public bool auto = true;
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "On-speed AoA", guiUnits = "\u00b0"), UI_FloatRange(minValue = 4f, maxValue = 16f, stepIncrement = 0.5f)] public float onSpeed = 9f;
        [KSPField] public float band = 1.5f;                                   // +- degrees of the amber light

        private MeshRenderer[] lens;
        private Light[] lamp;
        private ModuleWheels.ModuleWheelDeployment leg;
        private PartModule b9;
        private PropertyInfo sub;
        private KAPTailhook hook;
        private float next, aoa;
        private int shown = -2;

        public override void OnStart(StartState state)
        {
            lens = new MeshRenderer[] { part.FindModelComponent<MeshRenderer>(lensG), part.FindModelComponent<MeshRenderer>(lensY), part.FindModelComponent<MeshRenderer>(lensR) };
            lamp = new Light[] { part.FindModelComponent<Light>(lampG), part.FindModelComponent<Light>(lampY), part.FindModelComponent<Light>(lampR) };
            leg = part.FindModuleImplementing<ModuleWheels.ModuleWheelDeployment>();
            foreach (PartModule m in part.Modules)
            {
                if (m.GetType().Name != "ModuleB9PartSwitch") continue;
                FieldInfo f = m.GetType().GetField("moduleID"); if (f != null && (string)f.GetValue(m) == switchID) { b9 = m; sub = m.GetType().GetProperty("CurrentSubtypeName"); }
            }
            Show(-1);
        }

        private bool Has() { return b9 == null || sub == null || (string)sub.GetValue(b9, null) == subtype; }

        private void Show(int n)
        {
            if (n == shown) return; shown = n;
            for (int i = 0; i < 3; i++)
            {
                if (lens[i] != null) lens[i].material.SetColor("_EmissiveColor", i != n ? Color.black : i == 0 ? new Color(0.05f, 1f, 0.3f) : i == 1 ? new Color(1f, 0.5f, 0.03f) : new Color(1f, 0.07f, 0.04f));
                if (lamp[i] != null) lamp[i].enabled = i == n;
            }
        }

        public void Update()
        {
            if (lens == null || Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 0.1f; bool has = Has();
            Fields["auto"].guiActive = Fields["auto"].guiActiveEditor = has; Fields["onSpeed"].guiActive = Fields["onSpeed"].guiActiveEditor = has;
            if (!has || !auto || !HighLogic.LoadedSceneIsFlight || vessel == null || !vessel.loaded || vessel.LandedOrSplashed || vessel.srfSpeed < 15 || leg == null || leg.position < 0.97f) { Show(-1); return; }
            if (hook == null || hook.vessel != vessel) { hook = null; foreach (Part p in vessel.parts) { KAPTailhook h = p.FindModuleImplementing<KAPTailhook>(); if (h != null) { hook = h; break; } } }
            if (hook == null || !hook.deployed) { Show(-1); return; }
            // the leg stands upright in the aircraft frame: +Z of this part = nose, +Y = up
            Vector3 v = vessel.srf_velocity; Transform t = part.transform; float a = -Mathf.Atan2(Vector3.Dot(v, t.up), Vector3.Dot(v, t.forward)) * Mathf.Rad2Deg;
            aoa = Mathf.Lerp(aoa, a, 0.35f); float d = aoa - onSpeed, h_ = shown == 1 ? band + 0.2f : band; Show(d > h_ ? 0 : d < -h_ ? 2 : 1);
        }

        public override string GetInfo() { return "Approach lights of the carrier version:\ngreen = slow, amber = on speed, red = fast.\nThey burn with gear and hook down."; }
    }

    // v95: folding wing panel of the K-35C (idea of the author: one part with the aileron inside, like the wing pieces of OPT). Only the model turns, with its colliders and lamps;
    // the part itself stays where it is, so no joint is released and nothing can flex or break. Folded: no lift, aileron locked. Moves only on the ground at low speed, or in the editor.
    public class KAPWingFold : PartModule
    {
        [KSPField] public string pivotName = "foldPivot";
        [KSPField] public float foldAngle = 90f, foldTime = 9f, maxSpeed = 25f, warnSpeed = 35f;
        [KSPField] public string slatName = "slat_pivot", innerSlat = "leflap_pivot";      // the outer half of the leading-edge flap follows the inner one, which is a part of its own
        [KSPField(isPersistant = true)] public bool folded = false;
        [KSPField(isPersistant = true)] public float angle = 0f;

        private Transform pivot, slat, inner;
        private Quaternion rest, slatRest, innerRest;
        private PartModule b9;
        private PropertyInfo sub;
        private readonly List<ModuleLiftingSurface> wings = new List<ModuleLiftingSurface>();
        private readonly List<float> lift = new List<float>(), range = new List<float>();
        private float side = 1f, next, warned;
        private bool locked;

        [KSPEvent(guiActive = true, guiActiveEditor = true, guiName = "Fold wing", active = true)]
        public void ToggleFold() { Set(!folded, true); }
        [KSPAction("Fold / unfold wing", KSPActionGroup.Custom06)] public void ToggleFoldAction(KSPActionParam p) { Set(p.type == KSPActionType.Activate, false); }
        [KSPAction("Fold wing")] public void FoldAction(KSPActionParam p) { Set(true, false); }
        [KSPAction("Unfold wing")] public void UnfoldAction(KSPActionParam p) { Set(false, false); }

        // on the deck of a ship that is a vessel of its own the game may not count the aircraft as landed: ask the wheels too
        private bool OnWheels()
        {
            if (vessel.LandedOrSplashed) return true;
            foreach (Part p in vessel.parts) { ModuleWheelBase w = p.FindModuleImplementing<ModuleWheelBase>(); if (w != null && w.isGrounded) return true; }
            return false;
        }

        private void Set(bool fold, bool both)
        {
            if (fold == folded) return;
            if (HighLogic.LoadedSceneIsFlight && (!OnWheels() || vessel.srfSpeed > maxSpeed)) { ScreenMessages.PostScreenMessage("The wing folds only on the ground, below " + maxSpeed.ToString("0") + " m/s", 3f, ScreenMessageStyle.UPPER_CENTER); return; }
            folded = fold; Names();
            if (both)                                                          // the button moves the panels of both sides
            {
                List<Part> all = HighLogic.LoadedSceneIsEditor ? (EditorLogic.fetch != null && EditorLogic.fetch.ship != null ? EditorLogic.fetch.ship.parts : null) : vessel.parts;
                if (all != null) foreach (Part p in all) { KAPWingFold w = p == part ? null : p.FindModuleImplementing<KAPWingFold>(); if (w != null) w.Set(fold, false); }
            }
        }

        private void Names() { Events["ToggleFold"].guiName = folded ? "Unfold wing" : "Fold wing"; }

        private void Side()
        {
            if (b9 == null) foreach (PartModule m in part.Modules)
            {
                if (m.GetType().Name != "ModuleB9PartSwitch") continue;
                FieldInfo f = m.GetType().GetField("moduleID"); if (f != null && (string)f.GetValue(m) == "side") { b9 = m; sub = m.GetType().GetProperty("CurrentSubtypeName"); }
            }
            side = b9 != null && sub != null && (string)sub.GetValue(b9, null) == "Left" ? -1f : 1f;
        }

        public override void OnStart(StartState state)
        {
            pivot = part.FindModelTransform(pivotName); slat = part.FindModelTransform(slatName);
            if (pivot == null) { Debug.LogError("[KAP] wing fold: no transform " + pivotName); return; }
            rest = pivot.localRotation; if (slat != null) slatRest = slat.localRotation;
            foreach (ModuleLiftingSurface m in part.FindModulesImplementing<ModuleLiftingSurface>()) { wings.Add(m); lift.Add(m.deflectionLiftCoeff); ModuleControlSurface c = m as ModuleControlSurface; range.Add(c == null ? 0f : c.ctrlSurfaceRange); }
            Side(); Names(); Turn(); Lock(angle > 0.5f);
        }

        private void Turn() { pivot.localRotation = rest * Quaternion.AngleAxis(angle * side, Vector3.up); }

        private void Lock(bool on)
        {
            if (on == locked) return; locked = on;
            for (int i = 0; i < wings.Count; i++)
            {
                wings[i].deflectionLiftCoeff = on ? 0f : lift[i]; ModuleControlSurface c = wings[i] as ModuleControlSurface;
                if (c != null) c.ctrlSurfaceRange = on ? 0f : range[i];
            }
        }

        public void FixedUpdate() { if (HighLogic.LoadedSceneIsFlight) Step(TimeWarp.fixedDeltaTime); }

        private void Step(float dt)
        {
            if (pivot == null) return;
            float goal = folded ? foldAngle : 0f;
            if (Mathf.Abs(angle - goal) > 0.001f)
            {
                if (angle < 0.5f) Lock(true);
                float edge = Mathf.Min(Mathf.Abs(angle), Mathf.Abs(foldAngle - angle)), k = Mathf.Lerp(0.25f, 1.15f, Mathf.Clamp01(edge / 12f));      // soft start and stop
                angle = Mathf.MoveTowards(angle, goal, foldAngle / Mathf.Max(foldTime, 0.1f) * k * dt); Turn();
                if (angle == 0f) Lock(false);
            }
        }

        public void Update()
        {
            if (pivot == null) return;
            if (HighLogic.LoadedSceneIsEditor)
            {
                Step(Time.deltaTime * 2f);
                if (Time.realtimeSinceStartup > next) { next = Time.realtimeSinceStartup + 0.25f; float was = side; Side(); if (was != side) Turn(); }
            }
            else if (HighLogic.LoadedSceneIsFlight && angle > 0.5f && vessel != null && vessel.loaded && vessel.srfSpeed > warnSpeed && Time.time > warned)
            { warned = Time.time + 4f; ScreenMessages.PostScreenMessage("<color=#ffb000>CAUTION: WING FOLDED</color>", 3f, ScreenMessageStyle.UPPER_CENTER); }
        }

        // v101: what hangs on the panel (pylon, rail, missile) goes up with it. As with the panel itself only the models turn (the colliders are part of them), the parts and their joints stay.
        // The rest position of a model is that of the prefab, so a copied or detached part finds its way back.
        private readonly List<Part> carried = new List<Part>(), now = new List<Part>();
        private void Below(Part p) { foreach (Part c in p.children) if (c != null) { now.Add(c); Below(c); } }
        private static bool Rest(Part p, out Transform m, out Vector3 pos, out Quaternion rot)
        {
            pos = Vector3.zero; rot = Quaternion.identity; m = p == null || p.partTransform == null ? null : p.partTransform.Find("model"); if (m == null) return false;
            Transform q = p.partInfo == null || p.partInfo.partPrefab == null ? null : p.partInfo.partPrefab.transform.Find("model"); if (q != null) { pos = q.localPosition; rot = q.localRotation; }
            return true;
        }
        private void Carry()
        {
            now.Clear(); if (angle > 0.01f && part.State != PartStates.DEAD) Below(part);
            Transform m; Vector3 pos; Quaternion rot;
            for (int i = carried.Count - 1; i >= 0; i--) if (!now.Contains(carried[i])) { if (Rest(carried[i], out m, out pos, out rot)) { m.localPosition = pos; m.localRotation = rot; } carried.RemoveAt(i); }
            if (now.Count == 0) return;
            Quaternion turn = Quaternion.AngleAxis(angle * side, pivot.parent.rotation * rest * Vector3.up);
            foreach (Part p in now)
            {
                if (!carried.Contains(p)) carried.Add(p);
                if (!Rest(p, out m, out pos, out rot)) continue;
                m.position = pivot.position + turn * (p.partTransform.TransformPoint(pos) - pivot.position); m.rotation = turn * p.partTransform.rotation * rot;
            }
        }
        public void OnDestroy() { angle = 0f; if (pivot != null) Carry(); }

        public void LateUpdate()
        {
            if (pivot != null && (angle > 0.01f || carried.Count > 0)) Carry();
            if (slat == null) return;
            if (inner == null || part.parent == null)
            {
                inner = null; if (part.parent == null) { slat.localRotation = slatRest; return; }
                if (Time.frameCount % 20 != 0) return;
                foreach (Part p in part.parent.children) { Transform t = p.FindModelTransform(innerSlat); if (t != null) { inner = t; Part f = p.partInfo == null ? null : p.partInfo.partPrefab; Transform q = f == null ? null : f.FindModelTransform(innerSlat); innerRest = q == null ? Quaternion.identity : q.localRotation; } }
                if (inner == null) return;
            }
            slat.localRotation = slatRest * (Quaternion.Inverse(innerRest) * inner.localRotation);
        }

        public override string GetInfo() { return "Folds " + foldAngle.ToString("0") + " degrees up for the carrier deck.\nOnly on the ground, below " + maxSpeed.ToString("0") + " m/s.\nThe button moves both wings."; }
    }

    // v96: nozzle that swings in one canted plane (KU-57). The left and the right engine need mirrored planes; the part finds out by itself on which side of the aircraft it sits,
    // so there is nothing to switch and symmetry works. cantTransform is the parent of the gimbal transform, uncantTransform its child: the nozzle itself keeps its position.
    // An engine on the centre line gets a vertical plane.
    public class KAPNozzleCant : PartModule
    {
        [KSPField] public string cantTransform = "gimbalCant", uncantTransform = "gimbalUncant", rollTransform = "";    // v100: rollTransform turns with the nozzle plane (plume of the flat nozzle)
        [KSPField] public float cantAngle = 32f;                                 // deg from the vertical plane, nozzle up = outboard
        private Transform cant, uncant, roll; private float next; private int side = 9;

        public override void OnStart(StartState state) { cant = part.FindModelTransform(cantTransform); uncant = part.FindModelTransform(uncantTransform); roll = rollTransform.Length > 0 ? part.FindModelTransform(rollTransform) : null; side = 9; Turn(); }

        public void Update() { if (!HighLogic.LoadedSceneIsEditor || Time.realtimeSinceStartup < next) return; next = Time.realtimeSinceStartup + 0.25f; Turn(); }

        private int Side()                                                        // 1 right, -1 left, 0 middle
        {
            Part host = part.parent != null ? part.parent : part.children.Count > 0 ? part.children[0] : null; if (host == null) return 0;
            for (int i = 0; host != null && i < 50; i++, host = host.parent) { float x = host.transform.InverseTransformPoint(part.transform.position).x; if (Mathf.Abs(x) > 0.05f) return x > 0f ? 1 : -1; }
            return 0;
        }

        private void Turn()
        {
            if (cant == null || uncant == null) return; int s = Side(); if (s == side) return; side = s;
            cant.localRotation = Quaternion.Euler(0f, -cantAngle * s, 0f); uncant.localRotation = Quaternion.Euler(0f, cantAngle * s, 0f); if (roll != null) roll.localRotation = cant.localRotation;
        }
    }

    // v100 (KU-57): moving nozzle of an engine with several nozzles in one part (B9PartSwitch shows one of them). Every hinge turns about its own X axis;
    // joints = "name a b c d v; ..." : all transforms name00, name01 ... (or name), angles for engine off / idle / full dry / full afterburner, v = share of the gimbal angle (flat nozzle: the
    // flaps themselves steer, the body stays). The inside of the nozzle glows in afterburner and cools down slowly.
    public class KAPNozzle : PartModule
    {
        [KSPField] public string joints = "";
        [KSPField] public string dryEngine = "Dry", wetEngine = "Wet";
        [KSPField] public string gimbalTransform = "gimbal";
        [KSPField] public float moveTime = 1.4f;                                 // s from one end position to the other
        [KSPField] public bool glow = true;

        private class Joint { public Transform t; public Quaternion rest; public float[] a; public float v, last; }
        private readonly List<Joint> all = new List<Joint>();
        private ModuleEnginesFX dry, wet; private Transform gimbal; private Quaternion gimbalRest;
        private readonly float[] w = new float[] { 1f, 0f, 0f, 0f };                 // weights of the four positions
        private Material hot; private float heat, heatSet = -1f;

        public override void OnStart(StartState state)
        {
            all.Clear();
            foreach (string part_ in joints.Split(';'))
            {
                string[] f = part_.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries); if (f.Length < 5) continue;
                float[] n = new float[5]; bool ok = true; for (int i = 1; i < 6 && i < f.Length; i++) ok &= float.TryParse(f[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out n[i - 1]);
                if (!ok) { Debug.LogError("[KAP] nozzle: cannot read '" + part_ + "'"); continue; }
                int found = 0;
                for (int i = -1; i < 40; i++)
                {
                    Transform t = part.FindModelTransform(i < 0 ? f[0] : f[0] + i.ToString("00")); if (t == null) { if (i >= 0) break; continue; }
                    all.Add(new Joint { t = t, rest = t.localRotation, a = n, v = n[4], last = 0f }); found++;
                }
                if (found == 0) Debug.LogError("[KAP] nozzle: " + f[0] + " not found on " + part.name);
            }
            foreach (ModuleEnginesFX e in part.FindModulesImplementing<ModuleEnginesFX>()) { if (e.engineID == dryEngine) dry = e; else if (e.engineID == wetEngine) wet = e; }
            gimbal = part.FindModelTransform(gimbalTransform); if (gimbal != null) gimbalRest = gimbal.localRotation;
            if (glow)
                foreach (Renderer r in part.partTransform.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.sharedMaterial == null || !r.sharedMaterial.HasProperty("_EmissiveColor") || r.GetComponentInParent<Part>() != part) continue;
                    if (hot == null) hot = new Material(r.sharedMaterial);          // one own copy per engine: the neighbour may be cold
                    r.sharedMaterial = hot;
                }
            w[0] = 1f; w[1] = w[2] = w[3] = 0f; Pose(); Heat(0f);
        }

        private static bool Runs(ModuleEnginesFX e) { return e != null && e.isEnabled && e.EngineIgnited && !e.flameout; }

        public void Update()
        {
            if (all.Count == 0) return;
            float t0 = 1f, t1 = 0f, t2 = 0f, t3 = 0f, h = 0f, dt = Time.deltaTime;
            if (HighLogic.LoadedSceneIsFlight)
            {
                if (Runs(wet)) { t3 = Mathf.Clamp01(wet.currentThrottle); t0 = 0f; t1 = 1f - t3; h = t3; }
                else if (Runs(dry)) { t2 = Mathf.Clamp01(dry.currentThrottle); t0 = 0f; t1 = 1f - t2; }
                float k = dt / Mathf.Max(0.05f, moveTime); w[0] = Mathf.MoveTowards(w[0], t0, k); w[1] = Mathf.MoveTowards(w[1], t1, k); w[2] = Mathf.MoveTowards(w[2], t2, k); w[3] = Mathf.MoveTowards(w[3], t3, k);
                heat = Mathf.Lerp(heat, h, 1f - Mathf.Exp(-dt * (h > heat ? 2.0f : 0.7f))); Heat(heat);
            }
            Pose();
        }

        private void Pose()
        {
            float s = Mathf.Max(0.001f, w[0] + w[1] + w[2] + w[3]), g = 0f;
            if (gimbal != null) { Quaternion q = Quaternion.Inverse(gimbalRest) * gimbal.localRotation; g = 2f * Mathf.Atan2(q.x, q.w) * Mathf.Rad2Deg; if (g > 180f) g -= 360f; else if (g < -180f) g += 360f; }
            for (int i = 0; i < all.Count; i++)
            {
                Joint j = all[i]; if (j.t == null || !j.t.gameObject.activeInHierarchy) continue;
                float a = (j.a[0] * w[0] + j.a[1] * w[1] + j.a[2] * w[2] + j.a[3] * w[3]) / s + j.v * g; if (Mathf.Abs(a - j.last) < 0.005f) continue;
                j.last = a; j.t.localRotation = j.rest * Quaternion.AngleAxis(a, Vector3.right);
            }
        }

        private void Heat(float h)                                                // red - orange - yellow, the same curve as the nozzles of the K-22 and the K-35
        {
            if (hot == null || Mathf.Abs(h - heatSet) < 0.002f) return; heatSet = h;
            float r = h < 0.12f ? 0f : h < 0.55f ? 0.75f * (h - 0.12f) / 0.43f : 0.75f + 0.25f * (h - 0.55f) / 0.45f;
            hot.SetColor("_EmissiveColor", new Color(r, Mathf.Clamp01((h - 0.3f) / 0.7f), Mathf.Clamp01((h - 0.5f) / 0.5f), 1f));
        }

        public void OnDestroy() { if (hot != null) Destroy(hot); }
    }

    // v100 (KU-57): thrust of the engine chosen with B9PartSwitch. values = "subtype dry wet; ..." in kN. The fuel flow is set the way the game itself does it from the cfg (specific impulse unchanged).
    public class KAPEngineVariant : PartModule
    {
        [KSPField] public string switchID = "engine";
        [KSPField] public string values = "";
        [KSPField] public string dryEngine = "Dry", wetEngine = "Wet";
        private PartModule b9; private PropertyInfo current; private string last; private float next;

        private bool Find()
        {
            if (b9 != null) return true;
            foreach (PartModule m in part.Modules)
            {
                if (m.GetType().Name != "ModuleB9PartSwitch") continue; FieldInfo f = m.GetType().GetField("moduleID"); if (f == null || (string)f.GetValue(m) != switchID) continue;
                current = m.GetType().GetProperty("CurrentSubtypeName"); if (current == null) { Debug.LogWarning("[KAP] B9PartSwitch has no CurrentSubtypeName: the thrust of " + part.name + " stays that of the cfg"); return false; }
                b9 = m; return true;
            }
            return false;
        }

        private void Apply()
        {
            if (!Find()) return; string now = (string)current.GetValue(b9, null); if (now == last) return; last = now;
            foreach (string v in values.Split(';'))
            {
                string[] f = v.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries); float d, w; System.Globalization.CultureInfo c = System.Globalization.CultureInfo.InvariantCulture;
                if (f.Length < 3 || f[0] != now || !float.TryParse(f[1], System.Globalization.NumberStyles.Float, c, out d) || !float.TryParse(f[2], System.Globalization.NumberStyles.Float, c, out w)) continue;
                foreach (ModuleEnginesFX e in part.FindModulesImplementing<ModuleEnginesFX>())
                {
                    float t = e.engineID == dryEngine ? d : e.engineID == wetEngine ? w : 0f; if (t <= 0f) continue;
                    e.maxThrust = t; e.maxFuelFlow = t / (e.atmosphereCurve.Evaluate(0f) * e.g);
                }
                if (HighLogic.LoadedSceneIsEditor) { MonoUtilities.RefreshContextWindows(part); GameEvents.onEditorShipModified.Fire(EditorLogic.fetch.ship); }
                return;
            }
        }

        public override void OnStartFinished(StartState state) { last = null; Apply(); }
        public void Update() { if (!HighLogic.LoadedSceneIsEditor || Time.realtimeSinceStartup < next) return; next = Time.realtimeSinceStartup + 0.25f; Apply(); }
    }

    // v75: craft files store the position of every attach node. A craft saved before a node was moved in the cfg brings the old position back (K-22: the first two
    // missiles of each side stayed at the four-missile spacing and ran into the third one). In the editor every FREE node gets the position of the current cfg;
    // a node with a part on it is left alone until the part is taken off.
    public class KAPNodeKeeper : PartModule
    {
        private float next;
        private bool off;

        public override void OnStart(StartState state)
        {
            off = !HighLogic.LoadedSceneIsEditor || part.partInfo == null || part.partInfo.partPrefab == null;
            for (int i = 0; i < part.Modules.Count; i++) if (part.Modules[i].moduleName == "TweakScale") off = true;   // it scales the nodes itself
        }

        public static bool Renew(Part part, AttachNode n)
        {
            if (n == null || n.attachedPart != null) return false;
            AttachNode o = part.partInfo.partPrefab.FindAttachNode(n.id);
            if (o == null || ((o.position - n.position).sqrMagnitude < 1e-6f && (o.orientation - n.orientation).sqrMagnitude < 1e-6f)) return false;
            n.position = o.position; n.originalPosition = o.originalPosition; n.orientation = o.orientation; n.originalOrientation = o.originalOrientation;
            return true;
        }

        public void Update()
        {
            if (off || Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 0.25f;
            foreach (AttachNode n in part.attachNodes) if (Renew(part, n)) Debug.Log("[KAP] " + part.name + ": node " + n.id + " moved to its position in the cfg (older craft file)");
        }
    }

    // v92: roof stations of the K-35 bays. An AMRAAM hangs on its ejector launcher, a bomb on the bomb rack: the meshes follow the weapon on the node.
    // A ground point locked with the EOTS camera becomes the GPS target of the weapon manager at once while a GPS guided weapon is selected (no "Send GPS" by hand).
    public class KAPBayStation : PartModule
    {
        [KSPField] public string nodes = "aamRoofL, aamRoofR";
        [KSPField] public string launcherMeshes = "station_aamL, station_aamR";
        [KSPField] public string rackMeshes = "station_bombL, station_bombR";
        [KSPField] public string switchID = "variant", shortSubtype = "B";      // the variant with the short bays
        [KSPField] public string tooLong = "kapGBU31";                           // parts that do not fit there, comma separated
        [KSPField] public string tooLongHint = "The GBU-31 is too long for the weapon bay of the K-35B. Use the GBU-32.";
        [KSPField] public string carriers = "kapBRU61";                          // v95: racks with several bombs, they hang from the bomb hooks too
        [KSPField] public string onlyFor = "";                                    // v95: "part|variants that carry it|hint; ..." - only a hint in the editor, nothing is forbidden
        [KSPField] public bool autoGPS = true;
        [KSPField(isPersistant = true)] public string racks = "";                // stations with a bomb rack, stays after the release

        private string[] ids, aam, bomb;
        private bool[] rack;
        private readonly HashSet<uint> told = new HashSet<uint>();
        private float next;
        private PartModule wm, cam;
        private Vector3 sent;
        private static readonly BindingFlags ANY = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static string[] Cut(string s) { string[] a = s.Split(','); for (int i = 0; i < a.Length; i++) a[i] = a[i].Trim(); return a; }
        public static PartModule Store(Part p)
        {
            if (p != null) for (int i = 0; i < p.Modules.Count; i++) if (p.Modules[i].GetType().GetField("customBayGroup") != null) return p.Modules[i];
            return null;
        }
        public static bool IsStore(Part p) { return Store(p) != null; }
        private static string Text(object o, string field) { FieldInfo f = o == null ? null : o.GetType().GetField(field, ANY); object v = f == null ? null : f.GetValue(o); return v == null ? "" : v.ToString().ToLowerInvariant(); }

        public override void OnStart(StartState state)
        {
            ids = Cut(nodes); aam = Cut(launcherMeshes); bomb = Cut(rackMeshes); rack = new bool[ids.Length];
            for (int i = 0; i < ids.Length; i++) rack[i] = i < racks.Length && racks[i] == '1';
            if (aam.Length != ids.Length || bomb.Length != ids.Length) { Debug.LogError("[KAP] bay stations: nodes, launcherMeshes and rackMeshes differ in length"); ids = null; return; }
            Look(true);
        }

        private void Look(bool force)
        {
            for (int i = 0; i < ids.Length; i++)
            {
                AttachNode n = part.FindAttachNode(ids[i]); Part w = n == null ? null : n.attachedPart; PartModule m = Store(w); bool now = rack[i];
                if (m != null) now = Text(m, "missileType") == "bomb"; else if (w != null && w.partInfo != null && Array.IndexOf(Cut(carriers), w.partInfo.name) >= 0) now = true; else if (HighLogic.LoadedSceneIsEditor) now = false;      // in flight the empty rack stays
                if (now != rack[i] || force)
                {
                    rack[i] = now; Show(aam[i], !now); Show(bomb[i], now);
                    char[] c = new char[ids.Length]; for (int k = 0; k < c.Length; k++) c[k] = rack[k] ? '1' : '0'; racks = new string(c);
                }
                if (m != null && HighLogic.LoadedSceneIsEditor && !told.Contains(w.craftID) && w.partInfo != null && Array.IndexOf(Cut(tooLong), w.partInfo.name) >= 0 && Subtype() == shortSubtype)
                { told.Add(w.craftID); ScreenMessages.PostScreenMessage(tooLongHint, 6f, ScreenMessageStyle.UPPER_CENTER); }
                if (w != null && onlyFor != "" && HighLogic.LoadedSceneIsEditor && !told.Contains(w.craftID) && w.partInfo != null)
                    foreach (string rule in onlyFor.Split(';'))
                    {
                        string[] k = rule.Split('|'); if (k.Length != 3 || k[0].Trim() != w.partInfo.name || Array.IndexOf(Cut(k[1]), Subtype()) >= 0) continue;
                        told.Add(w.craftID); ScreenMessages.PostScreenMessage(k[2].Trim(), 6f, ScreenMessageStyle.UPPER_CENTER);
                    }
            }
        }

        private void Show(string name, bool on) { foreach (Transform t in part.FindModelTransforms(name)) t.gameObject.SetActive(on); }

        private string Subtype()
        {
            foreach (PartModule m in part.Modules)
            {
                if (m.GetType().Name != "ModuleB9PartSwitch") continue;
                FieldInfo f = m.GetType().GetField("moduleID"); if (f == null || (string)f.GetValue(m) != switchID) continue;
                PropertyInfo q = m.GetType().GetProperty("CurrentSubtypeName"); return q == null ? "" : (string)q.GetValue(m, null);
            }
            return "";
        }

        private void Designate()
        {
            if (vessel == null || !vessel.loaded) return;
            if (wm == null || wm.vessel != vessel) { wm = null; foreach (PartModule m in part.Modules) if (m.moduleName == "MissileFire") wm = m; }
            if (cam == null) foreach (PartModule m in part.Modules) if (m.moduleName == "ModuleTargetingCamera") cam = m;
            if (wm == null || cam == null || Text(cam, "cameraEnabled") != "true" || Text(cam, "groundStabilized") != "true") { sent = Vector3.zero; return; }
            FieldInfo fm = wm.GetType().GetField("CurrentMissile", ANY); PartModule sel = fm == null ? null : fm.GetValue(wm) as PartModule; if (sel == null || Text(sel, "targetingType") != "gps") return;
            FieldInfo fp = null; object at = null; PropertyInfo pp = cam.GetType().GetProperty("bodyRelativeGTP", ANY); if (pp != null) at = pp.GetValue(cam, null); else { fp = cam.GetType().GetField("bodyRelativeGTP", ANY); if (fp != null) at = fp.GetValue(cam); }
            if (!(at is Vector3) || (Vector3)at == Vector3.zero || (Vector3)at == sent) return;
            FieldInfo fg = wm.GetType().GetField("designatedGPSInfo", ANY); if (fg == null) { Debug.LogWarning("[KAP] BDArmory keeps its GPS target elsewhere: use Send GPS of the camera window"); autoGPS = false; return; }
            object g = Activator.CreateInstance(fg.FieldType); FieldInfo fc = fg.FieldType.GetField("gpsCoordinates"), fn = fg.FieldType.GetField("name"); if (fc == null) { autoGPS = false; return; }
            Vector3 v = (Vector3)at; fc.SetValue(g, new Vector3d(v.x, v.y, v.z)); if (fn != null) fn.SetValue(g, "EOTS"); fg.SetValue(wm, g);
            if (sent == Vector3.zero) ScreenMessages.PostScreenMessage("GPS target set by the EOTS", 2f, ScreenMessageStyle.UPPER_CENTER);
            sent = v;
        }

        public void Update()
        {
            if (ids == null || Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 0.25f; Look(false);
            if (autoGPS && HighLogic.LoadedSceneIsFlight) Designate();
        }
    }

    // Aerial refuelling of the K-35: receptacle doors of the K-35A, swinging probe with its door and folding brace of the K-35B and K-35C. One switch (action group 9) for all of them.
    // Works without AARS; with it (k35_aars.cfg) the fuel port of that mod is switched on only when everything is fully out, and off before it goes back in.
    public class KAPRefuel : PartModule
    {
        [KSPField] public float probeTime = 5f, doorTime = 3f;                   // s
        [KSPField] public float probeFlow = 20f, portFlow = 70f;                  // units/s: hose and drogue, boom
        [KSPField] public string receptacle = "aarReceptacle", probe = "aarProbe";
        [KSPField(isPersistant = true)] public bool deployed = false;
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Refuelling light"), UI_Toggle(enabledText = "On", disabledText = "Off")] public bool lamp = true;

        private class Pose { public Vector3 p; public Quaternion q; public Pose(Transform t) { p = t.localPosition; q = t.localRotation; } }
        private Transform rec, prb, mast, door, linkA, linkB, knee, lug, tip, refPoint, point; private readonly Transform[] flap = new Transform[2];
        private Pose mast0, mast1, door0, door1, linkA0, linkB0; private readonly Pose[] f0 = new Pose[2], fm = new Pose[2], f1 = new Pose[2];
        private float l1, l2, side = 1f, k, drawn = -1f; private bool ready, boom, contact, fed; private Light[] lights = new Light[2]; private Renderer[] lens = new Renderer[2];
        private PartModule port; private FieldInfo active, touching, isProbe, flow; private float shown = -1f;

        public bool Boom { get { return boom; } }                                // receptacle for a boom (K-35A)
        public float Out { get { return k; } }                                   // 0 stowed .. 1 out
        public bool Linked { get { return port != null; } }
        public bool Connected { get { return contact; } }

        private Transform Find(string n) { Transform t = part.FindModelTransform(n); if (t == null) Debug.LogWarning("[KAP] refuelling: no transform " + n); return t; }
        private Pose Rest(string n, Transform t)                                 // pose of the prefab: a copied part may be out already
        {
            Part f = part.partInfo == null ? null : part.partInfo.partPrefab; Transform p = f == null ? null : f.FindModelTransform(n); return new Pose(p != null ? p : t);
        }
        private static void Put(Transform t, Pose a) { t.localPosition = a.p; t.localRotation = a.q; }
        private static void Mix(Transform t, Pose a, Pose b, float w) { t.localPosition = Vector3.Lerp(a.p, b.p, w); t.localRotation = Quaternion.Slerp(a.q, b.q, w); }
        private static float Ease(float t, float a, float b) { return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t)); }

        public override void OnStart(StartState state)
        {
            rec = Find(receptacle); prb = Find(probe); mast = Find("probeMast"); door = Find("probeDoor"); linkA = Find("probeLinkA"); linkB = Find("probeLinkB"); knee = Find("probeKnee"); lug = Find("probeLug"); tip = Find("probeTip"); refPoint = Find("refPoint"); point = Find("ProbeTransform"); flap[0] = Find("refDoorL"); flap[1] = Find("refDoorR");
            Transform m1 = Find("probeMast_open"), d1 = Find("probeDoor_open"); if (rec == null || prb == null || mast == null || door == null || linkA == null || linkB == null || knee == null || lug == null || tip == null || refPoint == null || flap[0] == null || flap[1] == null || m1 == null || d1 == null) return;
            mast0 = Rest("probeMast", mast); mast1 = new Pose(m1); door0 = Rest("probeDoor", door); door1 = new Pose(d1); linkA0 = Rest("probeLinkA", linkA); linkB0 = Rest("probeLinkB", linkB);
            for (int i = 0; i < 2; i++)
            {
                string n = i == 0 ? "refDoorL" : "refDoorR"; Transform a = Find(n + "_mid"), b = Find(n + "_open"); if (a == null || b == null) return; f0[i] = Rest(n, flap[i]); fm[i] = new Pose(a); f1[i] = new Pose(b);
            }
            Put(mast, mast0); Put(linkA, linkA0); Put(linkB, linkB0);
            Vector3 f = prb.InverseTransformPoint(linkA.position), n0 = prb.InverseTransformPoint(knee.position), g = prb.InverseTransformPoint(lug.position), ax = prb.InverseTransformDirection(linkA.right);
            l1 = (n0 - f).magnitude; l2 = (n0 - g).magnitude; side = Vector3.Dot(Vector3.Cross(g - f, n0 - f), ax) >= 0f ? 1f : -1f;
            string[] ln = { "refLamp", "probeLamp" }, gn = { "ref_lens", "probe_lens" };
            for (int i = 0; i < 2; i++) { Transform t = Find(ln[i]), u = Find(gn[i]); lights[i] = t == null ? null : t.GetComponentInChildren<Light>(true); lens[i] = u == null ? null : u.GetComponent<Renderer>(); }
            ready = true; k = deployed ? 1f : 0f; Variant(); Draw(); Port(); Names();
        }
        public override void OnStartFinished(StartState state) { if (ready) { Variant(); Port(); Names(); } }

        private bool Variant()                                                   // B9PartSwitch leaves one of the two active
        {
            bool b = rec.gameObject.activeSelf && !prb.gameObject.activeSelf; Transform at = b ? refPoint : tip; bool same = b == boom && (point == null || point.parent == at);
            boom = b; if (point != null && point.parent != at) { point.SetParent(at, false); point.localPosition = Vector3.zero; point.localRotation = Quaternion.identity; }
            return !same;
        }

        private void Port()                                                      // AARS, if it is installed
        {
            if (port == null)
                foreach (PartModule m in part.Modules)
                {
                    if (m.moduleName != "FuelProbe") continue; Type t = m.GetType(); active = t.GetField("IsActivate"); touching = t.GetField("IsContact"); isProbe = t.GetField("IsProbe"); flow = t.GetField("DrainSpeed");
                    if (active == null || touching == null || isProbe == null) { Debug.LogWarning("[KAP] refuelling: this version of AARS has other fields, the port is not used"); return; }
                    port = m; BaseAction a = m.Actions["Toggle"]; if (a != null) { a.active = false; a.actionGroup = KSPActionGroup.None; }
                }
            if (port == null) return; isProbe.SetValue(port, !boom);
            if (flow != null) { float w = boom ? portFlow : probeFlow; flow.SetValue(port, Convert.ChangeType(w, flow.FieldType)); }
        }
        private bool Active { get { return port != null && (bool)active.GetValue(port); } }
        private void Call(string n) { MethodInfo m = port.GetType().GetMethod(n, Type.EmptyTypes); if (m != null) m.Invoke(port, null); }

        private void Names()
        {
            string s = boom ? (deployed ? "Refuelling receptacle: close" : "Refuelling receptacle: open") : (deployed ? "Refuelling probe: retract" : "Refuelling probe: extend"); Events["ToggleRefuel"].guiName = s;
        }

        [KSPEvent(guiActive = true, guiActiveEditor = true, guiName = "Refuelling: extend")]
        public void ToggleRefuel()
        {
            if (!ready) return; deployed = !deployed; fed = false;
            if (HighLogic.LoadedSceneIsEditor) foreach (Part p in part.symmetryCounterparts) { KAPRefuel o = p.FindModuleImplementing<KAPRefuel>(); if (o != null) o.deployed = deployed; }
            if (!deployed && Active) Call("Deactivate"); Names();
        }
        [KSPAction("Toggle refuelling probe / receptacle")] public void ToggleRefuelAction(KSPActionParam p) { ToggleRefuel(); }

        public void Update()
        {
            if (!ready) return; if (HighLogic.LoadedSceneIsEditor && Variant()) { drawn = -1f; Names(); }
            if (port != null && Active && !deployed && HighLogic.LoadedSceneIsFlight) { deployed = true; Names(); }      // switched on in the menu of AARS: come out first
            k = Mathf.MoveTowards(k, deployed ? 1f : 0f, Time.deltaTime / Mathf.Max(0.1f, boom ? doorTime : probeTime)); if (k != drawn) Draw(); Lamps();
        }

        public void FixedUpdate()
        {
            if (!ready || port == null || !HighLogic.LoadedSceneIsFlight) return; bool on = Active, was = contact; contact = on && (bool)touching.GetValue(port);
            if (deployed && k >= 1f && !on && !fed) { Port(); Call("Activate"); fed = true; }      // once per extension; after a disconnect AARS offers its own Activate
            if (on && k < 1f) Call("Deactivate");
            if (contact != was) ScreenMessages.PostScreenMessage(contact ? "Refuelling: contact" : "Refuelling: disconnected", 3f, ScreenMessageStyle.UPPER_CENTER);
        }

        private void Aim(Transform t, Vector3 to, Vector3 axis) { Vector3 d = to - t.position; if (d.sqrMagnitude > 1e-8f) t.rotation = Quaternion.LookRotation(d, Vector3.Cross(d, axis)); }

        private void Draw()
        {
            drawn = k; float s = Ease(k, 0.12f, 1f);
            if (boom)
            {
                float a = Ease(k, 0f, 0.45f), b = Ease(k, 0.36f, 1f);
                for (int i = 0; i < 2; i++) { Mix(flap[i], f0[i], fm[i], a); Vector3 p = flap[i].localPosition; Quaternion q = flap[i].localRotation; flap[i].localPosition = Vector3.Lerp(p, f1[i].p, b); flap[i].localRotation = Quaternion.Slerp(q, f1[i].q, b); }
                return;
            }
            Mix(mast, mast0, mast1, s); door.localPosition = Vector3.Lerp(door0.p, door1.p, Ease(k, 0f, 0.12f)); door.localRotation = Quaternion.Slerp(door0.q, door1.q, s);
            // brace: two arms between the foot in the well and the lug on the mast
            Vector3 ax = prb.InverseTransformDirection(linkA.right).normalized, f = prb.InverseTransformPoint(linkA.position), v = prb.InverseTransformPoint(lug.position) - f; float d = Mathf.Clamp(v.magnitude, Mathf.Abs(l1 - l2) + 1e-4f, l1 + l2 - 1e-4f);
            float c = (l1 * l1 + d * d - l2 * l2) / (2f * l1 * d); Vector3 u = v.normalized, w = Vector3.Cross(ax, u) * side, kn = prb.TransformPoint(f + u * (l1 * c) + w * (l1 * Mathf.Sqrt(Mathf.Max(0f, 1f - c * c)))), axw = prb.TransformDirection(ax);
            Aim(linkA, kn, axw); Aim(linkB, kn, axw);
        }

        private void Lamps()
        {
            float g = lamp ? Mathf.InverseLerp(0.35f, 0.7f, k) : 0f, key = g + (boom ? 10f : 0f); if (key == shown) return; shown = key;
            for (int i = 0; i < 2; i++)
            {
                float a = (i == 0) == boom ? g : 0f; if (lights[i] != null) { lights[i].enabled = a > 0.01f; lights[i].intensity = 1.1f * a; } if (lens[i] != null) lens[i].material.SetColor("_EmissiveColor", new Color(a, a, a * 0.96f, 1f));
            }
        }
    }

    // v72: no more jolts after a missile launch. BDArmory re-measures the radar signature of an aircraft when a part leaves it and the mass has dropped by
    // more than 2.5 % since the last measurement (TargetInfo.UpdateRCSDelayed). For that it moves the FLYING aircraft 1 km away, turns it to a fixed attitude,
    // renders it and puts it back (RadarUtils.RenderVesselRadarSnapshot): the camera jumps and the aircraft is thrown off its path. Burned fuel counts as
    // lost mass, so the first launch after 2.5 % of fuel triggers it. This module keeps BDArmory's reference mass up to date: fuel and a missile no longer
    // reach the limit, the loss of a wing still does.
    // Works for vessels with a part of this mod; KAP_SETTINGS { steadySignatureAllCraft = True } in KAP_Settings.cfg extends it to every craft.
    public class KAPSteadySignature : VesselModule
    {
        private const float Interval = 0.25f;                                 // s
        private Component info;
        private FieldInfo fMass, fPending;
        private float next, nextSearch;
        private int partCount = -1;
        private readonly List<Part> stores = new List<Part>();
        private bool ours, reported;
        private static int allCraft = -1;

        public override bool ShouldBeActive() { return HighLogic.LoadedSceneIsFlight; }

        private static bool AllCraft()
        {
            if (allCraft < 0)
            {
                allCraft = 0;
                foreach (ConfigNode n in GameDatabase.Instance.GetConfigNodes("KAP_SETTINGS"))
                {
                    bool b; if (n.HasValue("steadySignatureAllCraft") && bool.TryParse(n.GetValue("steadySignatureAllCraft").Trim(), out b) && b) allCraft = 1;
                }
            }
            return allCraft == 1;
        }

        private bool Ours()
        {
            if (AllCraft()) return true;
            foreach (Part p in vessel.parts)
                if (p != null && p.partInfo != null && p.partInfo.partUrl != null && p.partInfo.partUrl.StartsWith("Kerbal airforce program/", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || vessel == null || !vessel.loaded || Time.time < next) return;
            next = Time.time + Interval;
            if (partCount != vessel.parts.Count) { partCount = vessel.parts.Count; ours = Ours(); stores.Clear(); foreach (Part p in vessel.parts) if (KAPBayStation.IsStore(p)) stores.Add(p); }
            if (!ours) return;
            if (info == null)
            {
                if (Time.time < nextSearch) return;
                nextSearch = Time.time + 2f;
                info = vessel.gameObject.GetComponent("TargetInfo");            // BDArmory adds it to every vessel with a weapon manager
                if (info == null) return;
                fMass = info.GetType().GetField("radarMassAtUpdate"); fPending = info.GetType().GetField("alreadyScheduledRCSUpdate");
            }
            if (fMass == null || fMass.FieldType != typeof(float))
            {
                if (!reported) Debug.LogWarning("[KAP] this BDArmory version keeps its reference mass elsewhere, launch jolts are possible");
                reported = true; return;
            }
            if ((float)fMass.GetValue(info) <= 0f || (fPending != null && fPending.FieldType == typeof(bool) && (bool)fPending.GetValue(info))) return;      // not measured yet, or a real loss is being processed
            float m = (float)vessel.GetTotalMass(); foreach (Part p in stores) if (p != null) m -= p.mass;            // v92: without the weapons, a 2000 lb bomb alone is more than 2.5 %
            fMass.SetValue(info, m);
            if (!reported) Debug.Log("[KAP] steady radar signature: active on " + vessel.vesselName);
            reported = true;
        }
    }

    // ---------------------------------------------------------------- v82: K-35 cockpit. Works together with RasterPropMonitor, reached by reflection only (no hard dependency).

    // A page of a touch screen. RPM calls ShowPage for the text of the page and hands over the touches of the "globalButtons" while the page is active.
    //   text   = path of the text file inside GameData (RPM syntax)
    //   keys   = names of the touch areas, in the order of globalButtons of the monitor
    //   nav    = area:page; area:page ...              opens another page of the same screen
    //   act    = area:AG Custom08; area:SAS StabilityAssist; area:ENGINES; area:TARGET CLEAR; area:TARGET NEXT ...
    public class KAPTouchPage : InternalModule
    {
        [KSPField] public string text = "", keys = "", nav = "", act = "";

        private string content;
        private string[] names;
        private readonly Dictionary<string, string> goTo = new Dictionary<string, string>(), todo = new Dictionary<string, string>();
        private float since;

        private void Parse()
        {
            if (names != null) return;
            names = keys.Split(','); for (int i = 0; i < names.Length; i++) names[i] = names[i].Trim();
            Split(nav, goTo); Split(act, todo);
        }

        private static void Split(string s, Dictionary<string, string> d)
        {
            foreach (string q in s.Split(';')) { int i = q.IndexOf(':'); if (i > 0) d[q.Substring(0, i).Trim()] = q.Substring(i + 1).Trim(); }
        }

        public string ShowPage(int width, int height)
        {
            if (content == null)
            {
                Parse();
                try { content = string.Join(Environment.NewLine, File.ReadAllLines(KSPUtil.ApplicationRootPath + "GameData/" + text.Trim(), System.Text.Encoding.UTF8)); }
                catch (Exception e) { content = "PAGE NOT FOUND"; Debug.LogError("[KAP] touch page: " + e.Message); }
            }
            return content;
        }

        public void PageActive(bool on, int page) { if (on) since = Time.realtimeSinceStartup; }

        // hold a side of the TFLIR picture: the camera moves until the button is released
        private Vector3 slew; private bool slewing;
        public void ButtonRelease(int id) { slewing = false; }
        public void Update()
        {
            if (!slewing) return; if (!Input.GetMouseButton(0)) { slewing = false; return; }
            try { KAPTgp t = KAPTgp.Of(vessel); if (t != null) t.Slew(slew); } catch (Exception e) { slewing = false; Debug.LogError("[KAP] camera slew: " + e.Message); }
        }

        public void ButtonClick(int id)
        {
            Parse(); if (id < 0 || id >= names.Length || Time.realtimeSinceStartup - since < 0.15f) return;
            string v;
            if (goTo.TryGetValue(names[id], out v)) Open(internalProp, v);
            if (todo.TryGetValue(names[id], out v)) Do(v);
        }

        private const BindingFlags ANY = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static void Open(InternalProp prop, string page)
        {
            foreach (InternalModule m in prop.internalModules)
            {
                if (m == null || m.GetType().Name != "RasterPropMonitor") continue;
                MethodInfo find = m.GetType().GetMethod("FindPageByName", ANY), click = m.GetType().GetMethod("PageButtonClick", ANY);
                if (find == null || click == null) { Debug.LogWarning("[KAP] this RasterPropMonitor version has no page switch"); return; }
                object target = find.Invoke(m, new object[] { page });
                if (target == null) Debug.LogWarning("[KAP] touch screen: no page " + page); else click.Invoke(m, new object[] { target });
                return;
            }
        }

        private void Do(string what)
        {
            string[] w = what.Split(' '); Vessel v = vessel; if (v == null) return;
            try
            {
                switch (w[0])
                {
                    case "AG": v.ActionGroups.ToggleGroup((KSPActionGroup)Enum.Parse(typeof(KSPActionGroup), w[1])); break;
                    case "SAS":
                        VesselAutopilot.AutopilotMode mode = (VesselAutopilot.AutopilotMode)Enum.Parse(typeof(VesselAutopilot.AutopilotMode), w[1]);
                        if (!v.ActionGroups[KSPActionGroup.SAS]) v.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
                        if (v.Autopilot.CanSetMode(mode)) v.Autopilot.SetMode(mode); else ScreenMessages.PostScreenMessage("SAS mode not available", 2f, ScreenMessageStyle.UPPER_CENTER);
                        break;
                    case "FINE": if (FlightInputHandler.fetch != null) FlightInputHandler.fetch.precisionMode = !FlightInputHandler.fetch.precisionMode; break;
                    case "BAY": KAPMissileDoor.Hand(part, w[1] == "L"); break;
                    case "ENGINES":
                        bool any = false; List<ModuleEngines> all = v.FindPartModulesImplementing<ModuleEngines>(); foreach (ModuleEngines e in all) any |= e.EngineIgnited;
                        foreach (ModuleEngines e in all) if (any) e.Shutdown(); else if (e.isActiveAndEnabled && e.isEnabled) e.Activate();
                        break;
                    case "TARGET":
                        if (w[1] == "CLEAR") { FlightGlobals.fetch.SetVesselTarget(null); break; }
                        KAPHelmet.NextTarget(v, w[1] == "PREV"); break;
                    case "TGP": KAPTgp t = KAPTgp.Of(v); if (t == null) break; if (w[1] == "SLEW") { slew = new Vector3(float.Parse(w[2]), float.Parse(w[3]), 0f); slewing = true; } else t.Do(w[1]); break;
                }
            }
            catch (Exception e) { Debug.LogError("[KAP] touch screen: " + what + ": " + e.Message); }
        }
    }

    public class KAPClick : MonoBehaviour { public Action hit; public void OnMouseDown() { if (hit != null) hit(); } }

    // The helmet display. The big picture (prop root, an RPM screen) stays on the axis of the aircraft like the virtual HUD of the F-35; when the pilot looks away from it,
    // a small block with speed, altitude and heading follows the head, and the target box stands on the target in every direction, also below the cockpit floor.
    public class KAPHelmet : InternalModule
    {
        [KSPField] public float distance = 0.34f;                             // of the pictures from the eye
        [KSPField] public float lookAngle = 16f;                              // deg off the axis where the head tracked block appears
        [KSPField] public Vector3 lookOffset = new Vector3(0f, 0.062f, 0.30f); // up / forward of the eye
        [KSPField] public string lookProp = "k35_hmdlook";
        [KSPField] public string panelProp = "k35_hmdpanel";
        [KSPField] public string dimProps = "k35_portal,k35_strip,k35_standby";
        [KSPField(isPersistant = true)] public int hmd = 2, mfd = 2;          // knobs: 0 OFF, 1 NIGHT, 2 DAY

        private InternalProp look, panel;
        private Transform block, box, tgp, knobH, knobM;
        private Renderer[] rMain, rBlock, rBox, rTgp;
        private readonly List<Material> screens = new List<Material>();
        private bool ready;
        private float nextCount;
        private double bayL, bayR, missiles;
        private static FieldInfo fVessel; private static PropertyInfo pLocked; private static FieldInfo fLocked;

        public void Start()
        {
            if (!HighLogic.LoadedSceneIsFlight) return;
            foreach (InternalProp p in internalModel.props)
            {
                if (p.propName == lookProp) look = p; else if (p.propName == panelProp) panel = p;
                if (dimProps.IndexOf(p.propName, StringComparison.Ordinal) >= 0 || p.propName.StartsWith("k35_portal", StringComparison.Ordinal)) { Transform s = p.FindModelTransform("screen"); Renderer r = s != null ? s.GetComponent<Renderer>() : null; if (r != null) screens.Add(r.material); }
            }
            rMain = internalProp.GetComponentsInChildren<Renderer>(true);
            if (look != null)
            {
                block = look.FindModelTransform("look"); box = look.FindModelTransform("target");
                rBlock = block != null ? block.GetComponentsInChildren<Renderer>(true) : null; rBox = box != null ? box.GetComponentsInChildren<Renderer>(true) : null;
                tgp = look.FindModelTransform("tgp"); rTgp = tgp != null ? tgp.GetComponentsInChildren<Renderer>(true) : null;
            }
            if (panel != null)
            {
                knobH = panel.FindModelTransform("p_hmd"); knobM = panel.FindModelTransform("p_mfd");
                Key("key_HMD", delegate { hmd = (hmd + 1) % 3; Knobs(); }); Key("key_MFD", delegate { mfd = (mfd + 1) % 3; Knobs(); });
            }
            ready = true; Knobs();
        }

        private void Key(string name, Action a)
        {
            Transform t = panel.FindModelTransform(name); if (t == null) return;
            KAPClick c = t.gameObject.AddComponent<KAPClick>(); c.hit = a;
        }

        private void Knobs()
        {
            if (knobH != null) knobH.localRotation = Quaternion.Euler(0f, 0f, hmd == 0 ? -62f : hmd == 1 ? -22f : 62f);    // local x = the pilot's left: a positive turn is clockwise for him (OFF left, DAY right)
            if (knobM != null) knobM.localRotation = Quaternion.Euler(0f, 0f, mfd == 0 ? -50f : mfd == 1 ? 0f : 50f);
            float k = mfd == 0 ? 0f : mfd == 1 ? 0.40f : 1f; Color c = new Color(k, k, k, 1f);
            foreach (Material m in screens) m.SetColor("_EmissiveColor", c);
            float a = hmd == 1 ? 0.45f : 1f; Dim(rMain, a); Dim(rBlock, a); Dim(rBox, a); Dim(rTgp, a);
        }

        private static void Dim(Renderer[] r, float a) { if (r != null) foreach (Renderer q in r) if (q.material.HasProperty("_Color")) q.material.SetColor("_Color", new Color(1f, 1f, 1f, a)); }
        private static void Show(Renderer[] r, bool on) { if (r != null) foreach (Renderer q in r) if (q.enabled != on) q.enabled = on; }

        public void LateUpdate()
        {
            if (!ready) return;
            InternalCamera cam = InternalCamera.Instance;
            bool inside = cam != null && CameraManager.Instance != null && CameraManager.Instance.currentCameraMode == CameraManager.CameraMode.IVA && vessel != null && vessel.isActiveVessel
                && CameraManager.Instance.IVACameraActiveKerbal != null && CameraManager.Instance.IVACameraActiveKerbal.InPart == part;
            if (!inside || hmd == 0) { Show(rMain, false); Show(rBlock, false); Show(rBox, false); Show(rTgp, false); return; }
            Transform c = cam.transform, m = internalModel.transform; Vector3 nose = m.TransformDirection(Vector3.back), up = m.TransformDirection(Vector3.up);
            Show(rMain, true); internalProp.transform.position = c.position + nose * distance; internalProp.transform.rotation = Quaternion.LookRotation(-nose, up);
            bool away = Vector3.Angle(c.forward, nose) > lookAngle; Show(rBlock, away);
            if (away && block != null) { block.position = c.position + c.forward * lookOffset.z + c.up * lookOffset.y; block.rotation = Quaternion.LookRotation(-c.forward, c.up); }
            Vector3 world;
            if (box != null)
            {
                bool have = TargetPosition(vessel, out world); Show(rBox, have);
                if (have)
                {
                    Vector3 d = (InternalSpace.WorldToInternal(world) - c.position).normalized;
                    box.position = c.position + d * (distance - 0.01f); box.rotation = Quaternion.LookRotation(-d, c.up);
                }
            }
            if (tgp != null)                                                  // diamond: the point the camera under the nose looks at
            {
                KAPTgp t = KAPTgp.Of(vessel); bool have = t != null && t.On && t.eye != null; Show(rTgp, have);
                if (have)
                {
                    Vector3 d = (InternalSpace.WorldToInternal(t.eye.position + t.eye.forward * Mathf.Max(500f, Vector3.Distance(t.Point, t.eye.position))) - c.position).normalized;
                    tgp.position = c.position + d * (distance - 0.012f); tgp.rotation = Quaternion.LookRotation(-d, c.up);
                }
            }
        }

        // the lock of the BDArmory radar first, the target of the game second
        private static bool TargetPosition(Vessel v, out Vector3 p)
        {
            Vessel t = RadarLock(v); if (t != null) { p = t.CoM; return true; }
            ITargetable g = v.targetObject; p = Vector3.zero;
            if (g == null || g is CelestialBody || g.GetTransform() == null) return false;
            p = g.GetVessel() != null && g is Vessel ? g.GetVessel().CoM : g.GetTransform().position; return true;
        }

        public static bool TargetPoint(Vessel v, out Vector3 p, out Vessel t) { t = RadarLock(v); if (t == null) t = v.targetObject as Vessel; return TargetPosition(v, out p); }

        private static Vessel RadarLock(Vessel v)
        {
            Component d = v.gameObject.GetComponent("VesselRadarData"); if (d == null) return null;
            if (fLocked == null)
            {
                fLocked = d.GetType().GetField("locked"); pLocked = d.GetType().GetProperty("lockedTargetData");
                if (pLocked != null) fVessel = pLocked.PropertyType.GetField("vessel");
            }
            if (fLocked == null || pLocked == null || fVessel == null || !(bool)fLocked.GetValue(d)) return null;
            try { Vessel t = fVessel.GetValue(pLocked.GetValue(d, null)) as Vessel; return t != null && t != v ? t : null; } catch (Exception) { return null; }
        }

        public static void NextTarget(Vessel v, bool back)                    // steps through the loaded and nearby vessels by distance
        {
            List<Vessel> l = new List<Vessel>();
            foreach (Vessel q in FlightGlobals.Vessels) if (q != v && q.vesselType != VesselType.Debris && q.vesselType != VesselType.Flag && q.vesselType != VesselType.SpaceObject && q.vesselType != VesselType.Unknown && q.mainBody == v.mainBody) l.Add(q);
            if (l.Count == 0) return;
            l.Sort(delegate (Vessel a, Vessel b) { return Vector3d.Distance(a.GetWorldPos3D(), v.GetWorldPos3D()).CompareTo(Vector3d.Distance(b.GetWorldPos3D(), v.GetWorldPos3D())); });
            int i = v.targetObject is Vessel ? l.IndexOf((Vessel)v.targetObject) : -1; i = i < 0 ? (back ? l.Count - 1 : 0) : (i + (back ? l.Count - 1 : 1)) % l.Count;
            FlightGlobals.fetch.SetVesselTarget(l[i]);
        }

        // ---- numbers for the pages: PLUGIN_KAPHelmet:Name
        private void Count()
        {
            if (Time.time < nextCount || vessel == null) return;
            nextCount = Time.time + 0.5f; bayL = bayR = -1; missiles = 0;
            foreach (Part p in vessel.parts)
                for (int i = 0; i < p.Modules.Count; i++)
                {
                    KAPMissileDoor d = p.Modules[i] as KAPMissileDoor;
                    if (d != null) { bool left = part.transform.InverseTransformPoint(p.transform.position).x < 0f; double o = d.Openness; if (left) bayL = Math.Max(bayL, o); else bayR = Math.Max(bayR, o); continue; }
                    if (p.Modules[i].moduleName == "MissileLauncher") missiles++;
                }
        }
        public double BayLeft() { Count(); return bayL; }                     // -1 no doors, 0 closed .. 1 open
        public double BayRight() { Count(); return bayR; }
        public double Missiles() { Count(); return missiles; }
        public double Lock() { return vessel != null && RadarLock(vessel) != null ? 1 : 0; }
        public double TargetRange() { Vector3 p; return vessel != null && TargetPosition(vessel, out p) ? Vector3.Distance(p, vessel.CoM) : -1; }
        // camera: -1 not there (no BDArmory), 0 off, 1 on
        private KAPTgp Tgp { get { return KAPTgp.Of(vessel); } }
        public double TgpOn() { KAPTgp t = Tgp; return t == null || t.cam == null ? -1 : t.On ? 1 : 0; }
        public double TgpFov() { KAPTgp t = Tgp; return t == null ? 0 : t.Fov; }
        public double TgpLock() { KAPTgp t = Tgp; return t != null && t.Locked ? 1 : 0; }
        public double TgpNight() { KAPTgp t = Tgp; return t != null && t.Night ? 1 : 0; }
        public double TgpLimit() { KAPTgp t = Tgp; return t != null && t.AtLimit ? 1 : 0; }
        public double TgpRange() { KAPTgp t = Tgp; return t != null && t.Surface && t.eye != null ? Vector3.Distance(t.Point, t.eye.position) : -1; }
        public double TgpAz() { KAPTgp t = Tgp; return t != null && t.On ? t.window.LookAngles.x : 0; }
        public double TgpEl() { KAPTgp t = Tgp; return t != null && t.On ? t.window.LookAngles.y : 0; }
        public double Irst() { KAPTgp t = Tgp; return t == null || t.irst == null ? -1 : t.IrstOn ? 1 : 0; }
        public double Engines() { if (vessel == null) return 0; foreach (Part p in vessel.parts) for (int i = 0; i < p.Modules.Count; i++) { ModuleEngines e = p.Modules[i] as ModuleEngines; if (e != null && e.EngineIgnited) return 1; } return 0; }
        // lift system of the K-35B: -1 not fitted, 0 normal flight, 1 STOVL mode
        private KAPLiftSystem lift; private float nextLift;
        private KAPLiftSystem Lift { get { if (vessel == null) return null; if (lift != null && lift.vessel == vessel) return lift; if (Time.time < nextLift) return null; nextLift = Time.time + 1f; lift = null; foreach (Part p in vessel.parts) { KAPLiftSystem l = p.FindModuleImplementing<KAPLiftSystem>(); if (l != null) lift = l; } return lift; } }
        // refuelling: 1 connected, 0 out or moving, -1 stowed; which kind; fuel port of AARS there
        private KAPRefuel aar; private float nextAar;
        private KAPRefuel Aar { get { if (vessel == null) return null; if (aar != null && aar.vessel == vessel) return aar; if (Time.time < nextAar) return null; nextAar = Time.time + 1f; aar = null; foreach (Part p in vessel.parts) { KAPRefuel r = p.FindModuleImplementing<KAPRefuel>(); if (r != null) { aar = r; break; } } return aar; } }
        public double AarState() { KAPRefuel r = Aar; return r == null ? -1 : r.Connected ? 1 : r.Out > 0f ? 0 : -1; }
        public double AarOut() { KAPRefuel r = Aar; return r == null ? 0 : r.Out * 100.0; }
        public double AarBoom() { KAPRefuel r = Aar; return r != null && r.Boom ? 1 : -1; }
        // radar signature (m2, -1 = not modelled) and the doors of the countermeasure bay
        private KAPStealth sig; private float nextSig;
        private KAPStealth Sig { get { if (vessel == null) return null; if (sig != null && sig.vessel == vessel) return sig; if (Time.time < nextSig) return null; nextSig = Time.time + 1f; sig = null; foreach (Part p in vessel.parts) { KAPStealth k = p.FindModuleImplementing<KAPStealth>(); if (k != null) { sig = k; break; } } return sig; } }
        public double Rcs() { KAPStealth k = Sig; return k == null || !k.Works ? -1 : k.currentRCS; }
        public double RcsHigh() { KAPStealth k = Sig; return k == null || !k.Works ? -1 : k.currentRCS > 0.02f ? 1 : 0; }
        public double CmDoors() { KAPStealth k = Sig; KAPCountermeasureBay c = k == null ? null : k.part.FindModuleImplementing<KAPCountermeasureBay>(); return c == null ? -1 : c.Openness > 0.02f ? 1 : 0; }
        public double Stovl() { KAPLiftSystem l = Lift; return l == null ? -1 : l.On ? 1 : 0; }
        public double StovlDoors() { KAPLiftSystem l = Lift; return l == null ? -1 : l.Doors * 100.0; }
        public double StovlNozzle() { KAPLiftSystem l = Lift; return l == null ? -1 : l.Down; }
        public double StovlFan() { KAPLiftSystem l = Lift; return l == null ? -1 : l.FanForce; }
        public double StovlAft() { KAPLiftSystem l = Lift; return l == null ? -1 : l.NozzleForce; }
        public double StovlHeavy() { KAPLiftSystem l = Lift; return l != null && l.TooHeavy ? 1 : 0; }
        public double HookDown() { if (vessel == null || Lift != null) return -1; return vessel.ActionGroups[KSPActionGroup.Custom10] ? 1 : 0; }
        public double Wet() { if (vessel == null) return 0; foreach (Part p in vessel.parts) { MultiModeEngine e = p.FindModuleImplementing<MultiModeEngine>(); if (e != null && !e.runningPrimary) return 1; } return 0; }
    }

    // ---------------------------------------------------------------- camera of the K-35 (EOTS)
    // Everything of BDArmory that the camera needs, found by name: ModuleTargetingCamera, TargetingCamera (the picture) and ModuleIRST.
    public class KAPTgp
    {
        private const BindingFlags ANY = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Dictionary<string, MemberInfo> members = new Dictionary<string, MemberInfo>();
        private static readonly Dictionary<Vessel, KAPTgp> known = new Dictionary<Vessel, KAPTgp>();
        private static FieldInfo fInstance, fPicture; private static bool searched;

        public PartModule cam, irst; public Transform eye; public KAPSensorWindow window; private float[] fovs = { 20f };
        private float again;

        public static KAPTgp Of(Vessel v)
        {
            if (v == null) return null;
            KAPTgp k; if (known.TryGetValue(v, out k) && k.window != null && k.window.vessel == v && Time.time < k.again) return k;
            foreach (Vessel q in new List<Vessel>(known.Keys)) if (q == null) known.Remove(q);
            k = new KAPTgp { again = Time.time + 2f }; k.window = v.FindPartModuleImplementing<KAPSensorWindow>(); known.Remove(v);
            if (k.window == null) return null;
            foreach (PartModule m in k.window.part.Modules) { if (m.moduleName == "ModuleTargetingCamera") k.cam = m; else if (m.moduleName == "ModuleIRST") k.irst = m; }
            k.eye = k.window.Eye;
            if (k.cam != null)
            {
                string s = Get(k.cam, "zoomFOVs") as string; List<float> l = new List<float>(); float f;
                if (s != null) foreach (string q in s.Split(',')) if (float.TryParse(q.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f)) l.Add(f);
                if (l.Count > 0) k.fovs = l.ToArray();
            }
            known[v] = k; return k;
        }

        private static MemberInfo Find(Type t, string name)
        {
            string id = t.FullName + "." + name; MemberInfo m;
            if (members.TryGetValue(id, out m)) return m;
            m = (MemberInfo)t.GetField(name, ANY); if (m == null) foreach (MethodInfo q in t.GetMethods(ANY)) if (q.Name == name) { m = q; break; }
            if (m == null) Debug.LogWarning("[KAP] BDArmory has no " + id); members[id] = m; return m;
        }
        public static object Get(object o, string field) { FieldInfo f = o == null ? null : Find(o.GetType(), field) as FieldInfo; return f == null ? null : f.GetValue(o); }
        public static void Set(object o, string field, object v) { FieldInfo f = o == null ? null : Find(o.GetType(), field) as FieldInfo; if (f != null) f.SetValue(o, v); }
        public static object Call(object o, string method, params object[] a) { MethodInfo m = o == null ? null : Find(o.GetType(), method) as MethodInfo; return m == null ? null : m.Invoke(o, a); }
        private static bool Is(object o, string field) { object v = Get(o, field); return v is bool && (bool)v; }

        public bool On { get { return cam != null && Is(cam, "cameraEnabled"); } }
        public bool Locked { get { return On && Is(cam, "groundStabilized"); } }
        public bool Surface { get { return On && Is(cam, "surfaceDetected"); } }
        public bool Night { get { return cam != null && Is(cam, "nvMode"); } }
        public bool AtLimit { get { return On && Is(cam, "gimbalLimitReached"); } }
        public bool IrstOn { get { return irst != null && Is(irst, "irstEnabled"); } }
        public float IrstAngle { get { object a = irst == null ? null : Get(irst, "currentAngle"); return a is float ? (float)a : 0f; } }
        public float Fov { get { object i = cam == null ? null : Get(cam, "currentFovIndex"); return i is int ? fovs[Mathf.Clamp((int)i, 0, fovs.Length - 1)] : 0f; } }
        public Vector3 Point { get { object p = Get(cam, Locked ? "groundTargetPosition" : "targetPointPosition"); return p is Vector3 ? (Vector3)p : Vector3.zero; } }

        public static RenderTexture Picture()
        {
            if (!searched)
            {
                searched = true;
                foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                {
                    Type t = a.assembly.GetType("BDArmory.Targeting.TargetingCamera"); if (t == null) continue;
                    fInstance = t.GetField("Instance", ANY); fPicture = t.GetField("targetCamRenderTexture", ANY); break;
                }
                if (fInstance == null || fPicture == null) Debug.LogWarning("[KAP] BDArmory camera picture not found");
            }
            if (fInstance == null || fPicture == null) return null;
            object o = fInstance.GetValue(null); return o == null || o.Equals(null) ? null : fPicture.GetValue(o) as RenderTexture;
        }

        public void Do(string what)
        {
            if (what == "IRST") { if (irst != null) Call(irst, "Toggle"); return; }
            if (cam == null) return;
            if (what == "POWER") { if (!On) Set(cam, "CoMLock", true); Call(cam, "ToggleCamera"); return; }          // CoMLock: a locked vehicle is followed, not the ground under it
            if (!On) return;
            switch (what)
            {
                case "IN": Call(cam, "ZoomIn"); break;
                case "OUT": Call(cam, "ZoomOut"); break;
                case "NIGHT": Call(cam, "ToggleNV"); break;
                case "LOCK": window.ahead = false; if (Locked) Call(cam, "ClearTarget"); else Call(cam, "GroundStabilize"); break;
                case "AHEAD": Call(cam, "ClearTarget"); Set(cam, "radarLock", false); window.ahead = true; break;
                case "SLAVE":
                    Vector3 p; Vessel t; window.ahead = false;
                    if (!KAPHelmet.TargetPoint(window.vessel, out p, out t)) { ScreenMessages.PostScreenMessage("TFLIR: no target to slave to", 2f, ScreenMessageStyle.UPPER_CENTER); break; }
                    IEnumerator r = Call(cam, "PointToPositionRoutine", p, 6f, t, true, null) as IEnumerator; if (r != null) cam.StartCoroutine(r); break;
            }
        }
        public void Slew(Vector3 d) { if (!On) return; window.ahead = false; Set(cam, "lockedVessel", null); Call(cam, "SlewCamera", d); }
    }

    // One flat pane of the window. The colour of the real sapphire coating depends on the angle of view; the stock shaders cannot do that, so the colour is set right before each camera draws the pane.
    public class KAPPane : MonoBehaviour
    {
        public Transform frame; public Material mat; public float[] key; public Color[] col;
        public void OnWillRenderObject()
        {
            Camera c = Camera.current; if (c == null || mat == null || frame == null) return;
            float a = Vector3.Angle(c.transform.position - frame.position, frame.forward); if (a > 90f) return;
            int i = 0; while (i < key.Length - 2 && a > key[i + 1]) i++;
            mat.SetColor("_Color", Color.Lerp(col[i], col[i + 1], (a - key[i]) / (key[i + 1] - key[i])));
        }
    }

    // Window of the camera under the nose: colours of the seven panes and the turning unit behind them, which follows the camera of BDArmory.
    public class KAPSensorWindow : PartModule
    {
        [KSPField] public string paneName = "eots_pane", baseName = "eots_base", azName = "eots_az", elName = "eots_el", eyeName = "eots_camera";
        [KSPField] public string coating = "0 108 112 54 0.52; 20 44 98 72 0.53; 38 8 66 82 0.55; 54 24 50 112 0.62; 70 70 48 112 0.70; 82 104 84 130 0.82; 90 120 112 140 0.90"; // angle from the normal (deg), R G B, opacity
        [KSPField] public float slewRate = 200f, parkElevation = -12f;       // deg/s, deg
        [KSPField] public string cameraTitle = "";                            // name of the camera in the module list of the BDArmory weapon manager, which shows the title of the part
        [KSPField] public float glassOpacity = 1f;                            // multiplies the opacity of the coating

        public Transform Eye { get { return eye != null ? eye : eye = part.FindModelTransform(eyeName); } }
        public bool ahead;
        public Vector2 LookAngles { get; private set; }                       // azimuth (right +), elevation (up +) of the line of sight against the aircraft
        private Transform eye, frame, az, el; private float a, e;

        public override void OnStart(StartState state)
        {
            base.OnStart(state); frame = part.FindModelTransform(baseName); az = part.FindModelTransform(azName); el = part.FindModelTransform(elName); a = 0f; e = parkElevation; GameEvents.onPartActionUIShown.Remove(MenuTitle); if (HighLogic.LoadedSceneIsFlight) GameEvents.onPartActionUIShown.Add(MenuTitle);
            List<float> k = new List<float>(); List<Color> c = new List<Color>();
            try
            {
                foreach (string s in coating.Split(';'))
                {
                    string[] w = s.Trim().Split(' '); System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
                    k.Add(float.Parse(w[0], inv)); c.Add(new Color(float.Parse(w[1], inv) / 255f, float.Parse(w[2], inv) / 255f, float.Parse(w[3], inv) / 255f, Mathf.Clamp01(float.Parse(w[4], inv) * glassOpacity)));
                }
            }
            catch (Exception x) { Debug.LogError("[KAP] window coating: " + x.Message); return; }
            if (k.Count < 2) return;
            for (int i = 1; i < 12; i++)
            {
                Transform t = part.FindModelTransform(paneName + i); if (t == null) break;
                Renderer r = t.GetComponentInChildren<Renderer>(true); if (r == null) continue;
                KAPPane p = r.gameObject.GetComponent<KAPPane>(); if (p == null) p = r.gameObject.AddComponent<KAPPane>();
                p.frame = t; p.mat = r.material; p.key = k.ToArray(); p.col = c.ToArray();
            }
        }

        // BDArmory writes part.partInfo.title into its list. While that list is on the screen this one part carries a copy of its AvailablePart with the name of the camera; everything else stays the same.
        private AvailablePart own, named; private static FieldInfo fWindow, fModules, fSetup; private static bool looked;
        private void Title()
        {
            if (cameraTitle.Length == 0 || part.partInfo == null) return;
            if (!looked)
            {
                looked = true; const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                foreach (AssemblyLoader.LoadedAssembly q in AssemblyLoader.loadedAssemblies)
                {
                    Type t = q.assembly.GetType("BDArmory.UI.BDArmorySetup"); if (t == null) continue;
                    fSetup = t.GetField("Instance", any); fWindow = t.GetField("windowBDAToolBarEnabled", any); fModules = t.GetField("showModules", any); break;
                }
            }
            bool show = false;
            if (fSetup != null && fWindow != null && fModules != null && vessel.isActiveVessel && (bool)fWindow.GetValue(null)) { object o = fSetup.GetValue(null); show = o != null && !o.Equals(null) && (bool)fModules.GetValue(o); }
            if (show && part.partInfo != named)
            {
                own = part.partInfo; if (named == null) { named = (AvailablePart)typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(own, null); named.title = cameraTitle; }
                part.partInfo = named;
            }
            else if (!show && named != null && part.partInfo == named) part.partInfo = own;
        }
        private void MenuTitle(UIPartActionWindow w, Part p)                   // the right click menu of the fuselage keeps its own name
        {
            if (p != part || own == null || part.partInfo != named) return;
            FieldInfo f = w.GetType().GetField("titleText"); object t = f != null ? f.GetValue(w) : null; PropertyInfo q = t != null ? t.GetType().GetProperty("text") : null; if (q != null) q.SetValue(t, own.title, null);
        }
        public void OnDestroy() { GameEvents.onPartActionUIShown.Remove(MenuTitle); if (named != null && part != null && part.partInfo == named) part.partInfo = own; }

        public void LateUpdate()
        {
            if (HighLogic.LoadedSceneIsFlight && vessel != null) Title();
            if (!HighLogic.LoadedSceneIsFlight || frame == null || az == null || el == null || vessel == null) return;
            float ta = 0f, te = parkElevation; KAPTgp t = KAPTgp.Of(vessel);
            if (t != null && t.window == this)
            {
                if (t.On && Eye != null)
                {
                    Vector3 d = frame.InverseTransformDirection(Eye.forward); te = Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg; ta = new Vector2(d.x, d.z).magnitude < 0.03f ? a : Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                    LookAngles = new Vector2(ta, te);
                    if (ahead)                                                // back to the axis of the aircraft (the reset of BDArmory never arrives: its rate is an integer division, 2 / 3 = 0)
                    {
                        Vector3 want = Quaternion.AngleAxis(3f, part.transform.right) * part.transform.up; float r = Vector3.Angle(Eye.forward, want);
                        if (r < 0.2f) ahead = false; else Eye.rotation = Quaternion.LookRotation(Vector3.RotateTowards(Eye.forward, want, 60f * Mathf.Deg2Rad * Time.deltaTime, 0f), -part.transform.forward);
                    }
                }
                else { ahead = false; if (t.IrstOn) { ta = t.IrstAngle; te = -3f; } }
            }
            a = Mathf.MoveTowardsAngle(a, ta, slewRate * Time.deltaTime); e = Mathf.MoveTowards(e, te, slewRate * Time.deltaTime);
            az.localRotation = Quaternion.Euler(0f, a, 0f); el.localRotation = Quaternion.Euler(-e, 0f, 0f);
        }
    }

    // Background of the TFLIR page: the picture of the BDArmory camera without distortion, and the dot on the pink ring (field of regard) that shows where the sensor looks. The ring and the marks are a picture of RPM above it.
    public class KAPTflirPage : InternalModule
    {
        [KSPField] public Vector4 picture = new Vector4(0f, 32f, 480f, 448f);  // px of the portal
        [KSPField] public Vector3 ring = new Vector3(240f, 256f, 205f);        // centre, radius = level with the aircraft
        private static Texture2D dot;

        public bool Render(RenderTexture screen, float aspect)
        {
            GL.Clear(true, true, new Color(8f / 255f, 12f / 255f, 30f / 255f, 1f));
            KAPTgp t = KAPTgp.Of(vessel); if (t == null || !t.On) return true;
            RenderTexture p = KAPTgp.Picture(); Rect r = new Rect(picture.x, picture.y, picture.z, picture.w); float k = r.height / r.width;
            if (p != null) Graphics.DrawTexture(r, p, new Rect(0f, (1f - k) * 0.5f, 1f, k), 0, 0, 0, 0);
            if (dot == null)
            {
                dot = new Texture2D(16, 16, TextureFormat.ARGB32, false);
                for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) { float q = Mathf.Sqrt((x - 7.5f) * (x - 7.5f) + (y - 7.5f) * (y - 7.5f)); dot.SetPixel(x, y, new Color(1f, 0.35f, 0.85f, Mathf.Clamp01(7.5f - q))); }
                dot.Apply();
            }
            Vector2 l = t.window.LookAngles; float d = ring.z * Mathf.Clamp01((90f + Mathf.Min(l.y, 0f)) / 90f), g = l.x * Mathf.Deg2Rad;
            Graphics.DrawTexture(new Rect(ring.x + Mathf.Sin(g) * d - 8f, ring.y - Mathf.Cos(g) * d - 8f, 16f, 16f), dot);
            return true;
        }
    }

    // Ejection seat: the lever SAFE / ARMED and the striped loop. The loop fires the abort group only while the lever is ARMED.
    public class KAPSeat : InternalModule
    {
        [KSPField] public string loopProp = "k35_eject", sound = "Squad/Sounds/sound_click_flick";
        [KSPField] public float leverAngle = 55f, pull = 0.02f;
        private bool armed, told; private int tries; private float at = -1f, out_ = 0f, again; private Transform lever, loop, plate, grip; private Bounds bPlate, bGrip; private Vector3 loop0; private AudioSource snd;

        public void Start() { if (HighLogic.LoadedSceneIsFlight) Find(); }

        // The handles are hit through the box around their own mesh: v83 looked for colliders and the game had none for them.
        private void Find()
        {
            again = Time.time + 1f; if (lever == null) lever = internalProp.FindModelTransform("ssLever");
            if (plate == null) Box(internalProp, "ss_plate", 0.012f, out plate, out bPlate);
            foreach (InternalProp p in internalModel.props) if (p.propName == loopProp || p.name == loopProp)
            {
                if (loop == null) { loop = p.FindModelTransform("ejLoop"); if (loop != null) loop0 = loop.localPosition; }
                if (grip == null) Box(p, "ej_loop", 0.004f, out grip, out bGrip);
            }
            tries++; if (!told && tries > 3 && (lever == null || plate == null || loop == null || grip == null)) { told = true; Debug.LogWarning("[KAP] ejection seat: lever " + (lever != null) + ", plate " + (plate != null) + ", loop " + (loop != null) + ", grip " + (grip != null)); }
        }
        private static void Box(InternalProp p, string n, float more, out Transform t, out Bounds b)
        {
            t = p.FindModelTransform(n); b = new Bounds(); MeshFilter f = t != null ? t.GetComponent<MeshFilter>() : null;
            if (f == null || f.sharedMesh == null) { t = null; return; }
            b = f.sharedMesh.bounds; b.Expand(more * 2f);
        }
        private static bool Hit(Transform t, Bounds b, Ray ray, out float d)
        {
            d = 0f; if (t == null) return false;
            if (!b.IntersectRay(new Ray(t.InverseTransformPoint(ray.origin), t.InverseTransformDirection(ray.direction)), out d) || d > 3f) return false;
            foreach (RaycastHit q in Physics.RaycastAll(ray, Mathf.Max(0.01f, d - 0.03f), 1 << 20 | 1 << 16)) { string n = q.collider.name; if (n.StartsWith("key_") && n != "key_SAFE" && n != "key_EJECT" || n.StartsWith("c_") || n.StartsWith("sw_") || n == "gear_wheel") return false; }
            return true;
        }

        public void Update()
        {
            if ((lever == null || plate == null || grip == null) && HighLogic.LoadedSceneIsFlight && Time.time > again) Find();
            if (lever == null) return;
            if (Input.GetMouseButtonDown(0) && CameraManager.Instance != null && CameraManager.Instance.currentCameraMode == CameraManager.CameraMode.IVA && InternalCamera.Instance != null && vessel != null && vessel.isActiveVessel)
            {
                Camera c = InternalCamera.Instance.GetComponentInChildren<Camera>();
                if (c != null)
                {
                    Ray r = c.ScreenPointToRay(Input.mousePosition); float a, b; bool l = Hit(plate, bPlate, r, out a), e = Hit(grip, bGrip, r, out b); if (l && e) { l = a <= b; e = !l; }
                    if (l) { armed = !armed; Play(); }
                    if (e)
                    {
                        Play();
                        if (armed) { out_ = 1f; vessel.ActionGroups.ToggleGroup(KSPActionGroup.Abort); }
                        else ScreenMessages.PostScreenMessage("EJECTION SEAT IS SAFE: move the lever to ARMED first", 3f, ScreenMessageStyle.UPPER_CENTER);
                    }
                }
            }
            at = Mathf.MoveTowards(at, armed ? 1f : -1f, 8f * Time.deltaTime); lever.localRotation = Quaternion.Euler(0f, 0f, at * leverAngle);
            if (loop != null) loop.localPosition = loop0 + new Vector3(0f, pull, pull * 0.3f) * out_;
        }

        private void Play()
        {
            if (snd == null)
            {
                AudioClip k = GameDatabase.Instance.GetAudioClip(sound); if (k == null) return;
                snd = internalProp.gameObject.AddComponent<AudioSource>(); snd.clip = k; snd.spatialBlend = 0f; snd.playOnAwake = false; snd.volume = GameSettings.SHIP_VOLUME;
            }
            snd.Play();
        }
    }

    // PULL UP for aircraft: PLUGIN_KAPAlarm:PullUp. The alarm of RasterPropMonitor asks whether the ENGINES can stop the fall, as for a lander: with a thrust to weight ratio below 1 it is always on.
    // This one follows the idea of the ground collision avoidance of real fighters: reaction time, wings level, a pull up with the load factor the speed allows, checked against the terrain along the path.
    public class KAPAlarm : InternalModule
    {
        private static Vessel last; private static float next, hold; private static bool on;
        public double PullUp()
        {
            Vessel v = vessel; if (v == null) return 0;
            if (v != last || Time.time >= next || Time.time < next - 1f) { last = v; next = Time.time + 0.2f; if (Danger(v)) { on = true; hold = Time.time + 0.7f; } else if (Time.time > hold || hold > Time.time + 1f) on = false; }
            return on ? 1 : 0;
        }
        private static bool Danger(Vessel v)
        {
            CelestialBody b = v.mainBody; double speed = v.srfSpeed, h0 = v.radarAltitude;
            if (b == null || !b.atmosphere || v.LandedOrSplashed || v.packed || speed < 50 || v.altitude > b.atmosphereDepth || h0 > 8000 || v.ActionGroups[KSPActionGroup.Gear]) return false;
            Vector3d up = v.upAxis, vel = v.srf_velocity, flat = vel - up * Vector3d.Dot(vel, up); if (flat.magnitude > 1) flat = flat.normalized; else return Vector3d.Dot(vel, up) < 0 && h0 < speed * 6;
            double climb = Math.Asin(Math.Max(-1, Math.Min(1, Vector3d.Dot(vel, up) / speed))), bank = Vector3d.Angle(up, -v.ReferenceTransform.forward);
            double n = Math.Max(1.3, Math.Min(5, speed * speed / 4900)), turn = (n - 1) * 9.81 / speed, wait = 1.0 + Math.Min(1, bank / 90), z = v.altitude, x = 0, floor = Math.Min(10, h0 * 0.5); const double dt = 0.3;
            for (double t = 0; t < 12; t += dt)
            {
                if (t > wait) climb = Math.Min(climb + turn * dt, Math.Max(climb, 0.30)); z += speed * Math.Sin(climb) * dt; x += speed * Math.Cos(climb) * dt;
                Vector3d p = v.CoMD + flat * x; double g = b.TerrainAltitude(b.GetLatitude(p), b.GetLongitude(p), !b.ocean);
                if (z - g < floor) return true;
                if (climb >= 0.29 && t > wait + 3) break;
            }
            return false;
        }
    }
}
