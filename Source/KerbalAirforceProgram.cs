// Kerbal Airforce Program - part modules of the mod. No compile-time dependency on BDArmory: its modules are found by name.
// Build with the C# 5 compiler of Windows: F-22\scripts\plugin\build_plugin.py
using System;
using System.Collections;
using System.Collections.Generic;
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
            Animation[] a = part.FindModelAnimators(animationName);
            if (a.Length > 0)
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
            if (anim == null) return;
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
            float len = Mathf.Max(0.05f, anim[animationName].length), rate = want ? 1f / len : 0.5f / len;     // they snap open and close slower
            Openness = Mathf.MoveTowards(Openness, target, rate * Time.deltaTime);
            Apply();
        }

        private void Apply() { AnimationState s = anim[animationName]; s.enabled = true; s.weight = 1f; s.normalizedTime = Openness; anim.Sample(); }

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
            while (anim != null && Openness < openFraction && Time.time - t0 < 2f) yield return null;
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
        [KSPField] public string barrelTransformName = "gunBarrels";          // spins about its own Z
        [KSPField] public float openTime = 0.1f;
        [KSPField] public float closeTime = 1.5f;
        [KSPField] public float closeDelay = 2f;                              // s after the last round
        [KSPField] public float barrelSpeed = 6000f;                          // deg/s: 6000 rounds/min on six barrels = 1000 rpm
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Gun door"), UI_Toggle(enabledText = "Held open", disabledText = "Automatic")]
        public bool holdOpen = false;

        private Animation anim;
        private Transform barrels;
        private PartModule weapon;
        private FieldInfo fCharging, fCharged, fTimeFired;
        private float open, spin, lastNeed = -1000f;

        [KSPAction("Toggle gun door")]
        public void ToggleGunDoorAction(KSPActionParam p) { holdOpen = !holdOpen; }

        public override void OnStart(StartState state)
        {
            Animation[] a = part.FindModelAnimators(animationName);
            if (a.Length > 0)
            {
                anim = a[0]; anim.playAutomatically = false;
                AnimationState s = anim[animationName];
                s.wrapMode = WrapMode.ClampForever; s.speed = 0f; s.layer = 8;
                open = holdOpen ? 1f : 0f; Apply();
            }
            else Debug.LogWarning("[KAP] animation " + animationName + " not found on " + part.name);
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
            if (anim == null) return;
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

        private void Apply() { AnimationState s = anim[animationName]; s.enabled = true; s.weight = 1f; s.normalizedTime = open; anim.Sample(); }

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
            partCount = vessel.parts.Count; info = null; doors.Clear();
            foreach (Part p in vessel.parts) { KAPMissileDoor d = p.FindModuleImplementing<KAPMissileDoor>(); if (d != null) doors.Add(d); }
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
            foreach (KAPMissileDoor d in doors) if (d != null) r += missileDoor * d.Openness;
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
        [KSPField] public float openTime = 1f;
        [KSPField] public string missileNode = "aim9";
        [KSPField] public string bayGroup = "8";                              // BDArmory "custom cargo bay" of the missiles on this door
        [KSPField] public string shieldNodes = "";                            // nodes of the fuselage whose missiles are out of the airflow while this door is closed
        [KSPField(isPersistant = true)] public bool open = true;              // editor: new doors start open, the node is reachable

        private const string Holder = "kapDoorHolder";
        private class Held { public Part part; public Transform holder; public Vector3 com; }
        private readonly List<Held> loads = new List<Held>();
        private Transform pivot;
        private AttachNode node;
        private AttachNode.NodeType nodeType;
        private float nodeRadius, t, nextCheck;
        private bool ready, dirty;

        public float Openness { get { return t; } }

        public override void OnStart(StartState state)
        {
            pivot = part.FindModelTransform(pivotName);
            if (pivot == null) { Debug.LogError("[KAP] " + pivotName + " not found on " + part.name); return; }
            node = part.FindAttachNode(missileNode);
            if (node != null) { nodeType = node.nodeType; nodeRadius = node.radius; }
            if (HighLogic.LoadedSceneIsFlight) open = false;                  // BDArmory takes every bay as closed at the start
            t = open ? 1f : 0f; ready = true; dirty = true;
            SetNode();
        }

        [KSPAction("Toggle bay doors", KSPActionGroup.Custom08)]
        public void ToggleDoorAction(KSPActionParam p) { Set(!open); }

        [KSPEvent(guiActive = true, guiActiveEditor = true, guiName = "Close bay doors")]
        public void ToggleDoor()                                              // the menu button moves all doors of the bay
        {
            bool want = !open; List<Part> all = HighLogic.LoadedSceneIsEditor ? EditorLogic.fetch.ship.parts : vessel.parts; Set(want);
            foreach (Part p in all) { KAPMissileDoor d = p.FindModuleImplementing<KAPMissileDoor>(); if (d != null && d != this && d.bayGroup == bayGroup) d.Set(want); }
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
                if (n != null && n.attachedPart != null && n.attachedPart.vessel == vessel && IsMissile(n.attachedPart)) n.attachedPart.ShieldedFromAirstream = closed;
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
            if (Time.realtimeSinceStartup >= nextCheck) { nextCheck = Time.realtimeSinceStartup + 0.2f; Check(); Shield(); if (HighLogic.LoadedSceneIsEditor && part.partInfo != null && part.partInfo.partPrefab != null) KAPNodeKeeper.Renew(part, node); }
            float want = open ? 1f : 0f;
            if (t != want) { t = Mathf.MoveTowards(t, want, Time.deltaTime / Mathf.Max(0.05f, openTime)); dirty = true; if (t == want) Shield(); }
            if (!dirty) return;
            dirty = false;
            Quaternion now = Quaternion.AngleAxis(openAngle * t * t * (3f - 2f * t), Vector3.up), back = now * Quaternion.Inverse(Quaternion.AngleAxis(openAngle, Vector3.up));
            pivot.localRotation = now;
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
            if (partCount != vessel.parts.Count) { partCount = vessel.parts.Count; ours = Ours(); }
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
            fMass.SetValue(info, (float)vessel.GetTotalMass());
            if (!reported) Debug.Log("[KAP] steady radar signature: active on " + vessel.vesselName);
            reported = true;
        }
    }
}
