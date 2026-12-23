using System;
using System.Collections.Generic;
using System.IO;
using OnirismVR.Game;
using UnityEngine;

namespace OnirismVR.VR
{
    /// <summary>
    /// Developer command channel (enabled with General.DevCommands): write commands, one per line, into
    /// BepInEx/OnirismVR_cmd.txt; they run on the main thread and results go to the BepInEx log.
    ///   scenes | newsave [SLOT] | load SCENE | weapon NAME | weapons | umbrella | gun SLOT | dump | recenter | timescale X | report
    /// </summary>
    public static class VRDevCommands
    {
        static float _next, _resumeAt;
        static bool _waitPlayer, _waitMenu;
        static float _playerSince = -1;
        static readonly System.Collections.Generic.Queue<string> _queue = new System.Collections.Generic.Queue<string>();
        static string Path_ => Path.Combine(BepInEx.Paths.BepInExRootPath, "OnirismVR_cmd.txt");

        public static void Tick()
        {
            if (!Plugin.Cfg.DevCommands.Value) return;
            TickPendingSit();
            float now = Time.realtimeSinceStartup;
            if (now >= _next)
            {
                _next = now + 1f;
                try
                {
                    if (File.Exists(Path_))
                    {
                        foreach (var raw in File.ReadAllLines(Path_)) { var l = raw.Trim(); if (l.Length > 0 && !l.StartsWith("#")) _queue.Enqueue(l); }
                        File.Delete(Path_);
                    }
                }
                catch { }
            }
            while (_queue.Count > 0)
            {
                if (now < _resumeAt) return;
                if (_waitPlayer) { if (!VRGameplay.PlayerMode) { _playerSince = -1; return; } if (_playerSince < 0) _playerSince = now; if (now - _playerSince < 3f) return; _waitPlayer = false; _playerSince = -1; }
                if (_waitMenu) { var sl = Onirism.SceneLoaderSvc.I; if (sl == null || !sl.isInMainMenuScene || SaveManager.I == null) return; _waitMenu = false; }
                var line = _queue.Dequeue();
                if (line.StartsWith("wait ")) { _resumeAt = now + float.Parse(line.Substring(5), System.Globalization.CultureInfo.InvariantCulture); VRLog.Info("[cmd] " + line); continue; }
                if (line == "waitplayer") { _waitPlayer = true; VRLog.Info("[cmd] waitplayer"); continue; }
                if (line == "waitmenu") { _waitMenu = true; VRLog.Info("[cmd] waitmenu"); continue; }
                try { VRLog.Info($"[cmd] {line} -> {Run(line)}"); }
                catch (Exception e) { VRLog.Error($"[cmd] {line} failed: {e}"); }
            }
        }

        static string Run(string line)
        {
            var sp = line.IndexOf(' ');
            var cmd = (sp < 0 ? line : line.Substring(0, sp)).ToLowerInvariant();
            var arg = sp < 0 ? "" : line.Substring(sp + 1).Trim();
            var inv = VRGameplay.Inv;
            switch (cmd)
            {
                case "scenes": return Onirism.Dev.ConsoleCommands.ListScenes();
                case "upscaler": Plugin.Cfg.Upscaler.Value = arg.Replace("_", " "); VRDlss.SettingsChanged(); return "upscaler " + Plugin.Cfg.Upscaler.Value + " active=" + VRDlss.Active + " " + VRDlss.Status;
                case "maskevent": VRDlss.MaskEvent = (UnityEngine.Rendering.CameraEvent)Enum.Parse(typeof(UnityEngine.Rendering.CameraEvent), arg); return "mask event " + VRDlss.MaskEvent;
                case "maskbias": { var a = Args(arg); VRDlss.MaskDepthBias = F(a[0]); VRDlss.MaskSlopeBias = F(a[1]); return "bias " + arg; }
                case "maskdepth": VRDlss.MaskDepthMode = int.Parse(arg); return "mask depth mode " + arg;
                case "masknodepth": VRDlss.MaskNoDepth = arg == "1"; return "mask no depth " + VRDlss.MaskNoDepth;
                case "maskdump": return VRDlss.DumpMask(int.Parse(arg), System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "OnirismVR_debug"));
                case "dlssdump": return VRDlss.DumpInputs(int.Parse(arg), System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "OnirismVR_debug"));
                case "interop": { var tex = VRManager.Instance.Stereo.Eyes[0]; var dev = XR.D3D11.GetDevice(tex.GetNativeTexturePtr()); var r = XR.Native.ProbeInterop(dev); XR.D3D11.Release(dev); return r; }
                case "mvmode": { var a = Args(arg); VRDlss.UnityPrevMode = int.Parse(a[0]); if (a.Length > 1) VRDlss.UnityYSign = F(a[1]); return $"unity prev mode {VRDlss.UnityPrevMode} ysign {VRDlss.UnityYSign}"; }
                case "mvobj": { var a = Args(arg); VRDlss.DebugMotion = int.Parse(a[0]); if (a.Length > 1) VRDlss.ObjectMotion = a[1] == "1"; return $"debug motion {VRDlss.DebugMotion} object motion {VRDlss.ObjectMotion}"; }
                case "umvdump": VRDlss.UnityDump = arg == "1"; return "dump unity mv " + VRDlss.UnityDump;
                case "reproj": return VRDlss.ReprojTest(int.Parse(arg));
                case "mvmat": return VRDlss.MatrixInfo(int.Parse(arg));
                case "jsign": { var a = Args(arg); VRDlss.JitterSignX = F(a[0]); VRDlss.JitterSignY = F(a[1]); VRDlss.ResetHistory(); return $"jitter sign {VRDlss.JitterSignX},{VRDlss.JitterSignY}"; }
                case "sharp": return VRDlss.Sharpness(VRManager.Instance.Stereo.Eyes[0]);
                case "ngxrt": VRDlss.InitOnMainThread = arg != "1"; return "ngx init on " + (VRDlss.InitOnMainThread ? "main" : "render") + " thread";
                case "ngxversion": XR.Ngx.ForceVersion = Convert.ToInt32(arg, 16); return "ngx version 0x" + arg;
                case "ngxverbose": XR.Ngx.Verbose = true; return "ngx verbose";
                case "ngxvariant": XR.Ngx.ForceVariant = int.Parse(arg); return "forced NGX init variant " + arg;
                case "dlss": return $"active={VRDlss.Active} status={VRDlss.Status} ngx={XR.Ngx.Status}\n  " + VRDlss.MvStats(0) + "\n  " + VRDlss.MvStats(1);
                case "itemhand": Game.VRWeapons.ItemHand = int.Parse(arg); return "item hand " + arg;
                case "intro": Onirism.SceneLoaderSvc.I.LoadNewGameIntro(); return "intro started";
                case "introstate": return $"running={Game.VRIntroSkip.Running} requested={Game.VRIntroSkip.Requested} scene={UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}";
                case "rollinfo": { var c = VRGameplay.Carol; if (!c) return "no carol"; var tr = HarmonyLib.Traverse.Create(c);
                    return $"isRolling={tr.Field("roll").Field("isRolling").GetValue()} sinceSprintPress={Time.time - (float)tr.Field("sprint").Field("sprintPressStart").GetValue():F2} thr={tr.Field("sprint").Field("sprintRollHoldThreshold").GetValue()} onGround={c.onGround} rollDown={tr.Field("rollInputDown").GetValue()} rollUp={tr.Field("rollInputUp").GetValue()} stamina={tr.Field("stamina").Field("stamina").GetValue()} held={Game.VRInputBridge.Held[(int)InputManager.InputType.Roll]} down={Game.VRInputBridge.Down[(int)InputManager.InputType.Roll]}"; }
                case "newsave":
                    { int slot = arg.Length > 0 ? int.Parse(arg) : 0; SaveManager.I.InitSaveAt(slot); SaveManager.I.SetActiveSave(slot); return "active save slot " + SaveManager.I.activeSlot; }
                case "load":
                    if (SaveManager.I.activeSave == null) { SaveManager.I.InitSaveAt(0); SaveManager.I.SetActiveSave(0); }
                    arg = LevelKey(arg); Onirism.Dev.ConsoleCommands.LoadLevel(arg); return "loading " + arg;
                case "loadadd": UnityEngine.SceneManagement.SceneManager.LoadSceneAsync(arg.Replace("_", " "), UnityEngine.SceneManagement.LoadSceneMode.Additive); return "adding " + arg;   // brings a level's prefabs into memory
                case "weapons": return Onirism.Dev.ConsoleCommands.ListWeapons();
                case "weapon": return Onirism.Dev.ConsoleCommands.SpawnWeapon(arg);
                case "god": return Onirism.Dev.ConsoleCommands.ToggleGodMode();
                case "timescale": return Onirism.Dev.ConsoleCommands.Timescale(float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture));
                case "umbrella": if (inv == null) return "no player"; VRWeapons.DrawUmbrella(inv); return "umbrella drawn";
                case "gun": if (inv == null) return "no player"; VRWeapons.DrawGun(inv, int.Parse(arg)); return "active=" + inv.activeWeapon;
                case "recenter": VRGameplay.RequestRecenter(); return "ok";
                case "dump": VRStats.ForceDump(); return "dumping";
                case "report": return Report();
                case "state": return State();
                case "dmginfo": return DmgInfo();
                case "uitargets": return UiTargets();
                case "hudsel": return HudSel();
                case "crossinfo": { var hud = VRGameplay.Player ? VRGameplay.Player.hud : null; if (!hud || !hud.crossHairGroup) return "none"; var sb = new System.Text.StringBuilder(); Tree(sb, hud.crossHairGroup.transform, 0, 4); return sb.ToString(); }
                case "crossstate": return Game.VRCrosshair.Debug;
                case "crossdist": Game.VRCrosshair.DebugDist = F(arg); return "ok";
                case "crossscale": Game.VRCrosshair.DebugScale = F(arg); return "ok";
                case "guninfo": { if (!inv || !inv.activeWeapon) return "no gun"; var w = inv.activeWeapon.GetComponent<Weapon>(); var wt = inv.activeWeapon.transform; var sb = new System.Text.StringBuilder();
                    var pe = w.projectileExit.transform; sb.Append($"exit localPos={wt.InverseTransformPoint(pe.position)} fwd={wt.InverseTransformDirection(pe.forward)} up={wt.InverseTransformDirection(pe.up)}");
                    foreach (var r in inv.activeWeapon.GetComponentsInChildren<Renderer>()) { var b = r.bounds; sb.Append($"\n  {r.name} center={wt.InverseTransformPoint(b.center)} ext={b.extents}"); }
                    foreach (Transform c in wt) sb.Append($"\n  child {c.name} lpos={c.localPosition} lrot={c.localEulerAngles}");
                    var rig = VRManager.Instance.Rig; var hr = rig.Origin.rotation * rig.HeadLocal.rotation;
                    sb.Append($"\n  in head frame: exit-root={Quaternion.Inverse(hr) * (pe.position - wt.position)} model-root={Quaternion.Inverse(hr) * (inv.activeWeapon.GetComponentInChildren<Renderer>().bounds.center - wt.position)} exitFwd={Quaternion.Inverse(hr) * pe.forward}");
                    sb.Append($"\n  weapon path={TPath(wt)} exit path={TPath(pe)} wt.parent={(wt.parent ? wt.parent.name : "-")}");
                    if (inv.PalmR()) foreach (var r in inv.PalmR().GetComponentsInChildren<Renderer>()) sb.Append($"\n  palmR renderer {TPath(r.transform, 4)} enabled={r.enabled}");
                    return sb.ToString(); }
                case "pointsettings": { if (!VRSettingsMenu.Visible) return "settings not visible"; var rig = VRManager.Instance.Rig;
                    var tgt = VRSettingsMenu.RowTarget(int.Parse(arg)); XR.VRDebugInput.SetHandLookAt(1, new Vector3(0.15f, -0.25f, 0.3f), tgt); return "aiming at " + tgt; }
                case "tutorial": { var m = HarmonyLib.AccessTools.Method(typeof(Onirism.Ui.UiManager), "ShowTutorialPopup"); m.Invoke(Onirism.Ui.UiManager.I, new object[] { arg, 10f, null, null }); return "shown " + arg; }
                case "tutorialtext": { var sb = new System.Text.StringBuilder(); foreach (var tp in Resources.FindObjectsOfTypeAll<Onirism.Ui.TutorialPanel>()) if (tp && tp.gameObject.scene.IsValid()) foreach (var tx in tp.GetComponentsInChildren<Component>(true)) { if (!(tx is UnityEngine.UI.Text || tx.GetType().Name.StartsWith("TextMeshPro"))) continue; var pr = tx.GetType().GetProperty("text", typeof(string)); if (pr != null) sb.Append($"\n  {tp.gameObject.activeInHierarchy} {tx.name}: {pr.GetValue(tx)}"); } return sb.ToString(); }
                case "fovoverride": { if (arg == "off") { StereoRenderer.DebugFov = null; return "off"; } var a = Args(arg); float D(int i) => F(a[i]) * Mathf.Deg2Rad;
                    StereoRenderer.DebugFov = new XR.XrFovf { angleLeft = -D(0), angleRight = D(1), angleUp = D(2), angleDown = -D(3) }; return "fov override set"; }
                case "fovsync": StereoRenderer.DebugNoFovSync = arg == "0"; return "fov sync " + arg;
                case "foveation": Plugin.Cfg.FoveatedRendering.Value = arg; return "foveation " + Plugin.Cfg.FoveatedRendering.Value;
                case "gaze": { if (arg == "off") { StereoRenderer.DebugGaze = null; return "off"; } var a = Args(arg); StereoRenderer.DebugGaze = new Vector2(F(a[0]), F(a[1])); return "gaze set"; }
                case "fx": { var a = Args(arg); var e = a[0] == "ao" ? Plugin.Cfg.AmbientOcclusion : a[0] == "vol" ? Plugin.Cfg.Volumetrics : Plugin.Cfg.Reflections; e.Value = a[1]; VRPerf.RefreshAO(); return a[0] + "=" + e.Value; }
                case "outfit": if (inv == null) return "no player"; inv.SwapOutfit(arg, null); return "outfit " + arg;
                case "weaponstats": { var sb = new System.Text.StringBuilder(); if (GameManager.manager == null) return "no gm";
                    sb.Append($"{GameManager.manager.weapons.Count} assets");
                    foreach (var a in GameManager.manager.weapons) { GameObject go = null; try { go = a?.asset ? a.asset : GameManager.manager.GetWeapon(a.name); } catch { }
                        var w = go ? go.GetComponentInChildren<Weapon>(true) : null; if (!w) continue;
                        if (!w.canZoom && w.clipsize <= 1 && w.weaponHoldType != Weapon.WeaponHoldType.TwoHand && arg != "all") continue;
                        sb.Append($"\n  {a.name}: zoom={w.canZoom}/{w.zoomValue} clip={w.clipsize} reload={w.reloadClipTime:F2} hold={w.weaponHoldType} ammo={w.ammoType} clipProp={(w.clipProp ? w.clipProp.name : "-")} charge={w.chargeWeapon}"); }
                    return sb.ToString(); }
                case "guntree": { var go = GameManager.manager.GetWeapon(arg); if (!go) return "none"; var sb = new System.Text.StringBuilder();
                    foreach (var t in go.GetComponentsInChildren<Transform>(true)) { var r = t.GetComponent<Renderer>(); sb.Append($"\n  {TPath(t, 3)} lpos={go.transform.InverseTransformPoint(t.position)}{(r ? " R:" + r.GetType().Name + " b=" + r.bounds.size : "")}"); }
                    var w = go.GetComponent<Weapon>(); if (w && w.projectileExit) sb.Append($"\n  exit={go.transform.InverseTransformPoint(w.projectileExit.transform.position)} fwd={go.transform.InverseTransformDirection(w.projectileExit.transform.forward)}");
                    return sb.ToString(); }
                case "giveweapon": { var go = GameManager.manager.GetWeapon(arg); var wp = go ? go.GetComponent<Weapon>() : null; if (!wp || inv == null) return "no such weapon";
                    bool ok = inv.TryAddWeapon(wp, out var added, 0, false, true, false, 0f); return $"added={ok} {(added ? added.name : "-")}"; }
                case "aimscope": return Game.VRGunExtras.AimScopeDev(VRManager.Instance.Rig, VRManager.Instance.Xr);
                case "tpclimb": { var c = VRGameplay.Carol; var p = VRGameplay.Player; if (!c || !p) return "no player";
                    var hits = Physics.OverlapSphere(p.transform.position, float.Parse(string.IsNullOrEmpty(arg) ? "80" : arg, System.Globalization.CultureInfo.InvariantCulture), c.climb.layer, QueryTriggerInteraction.Ignore);
                    Collider best = null; float bd = float.MaxValue; Vector3 bp = default;
                    foreach (var h in hits) { if (h is MeshCollider mc && !mc.convex) { var q = h.bounds.ClosestPoint(p.transform.position); float d0 = Vector3.Distance(q, p.transform.position); if (d0 < bd) { bd = d0; best = h; bp = q; } continue; }
                        var cp = h.ClosestPoint(p.transform.position); float d = Vector3.Distance(cp, p.transform.position); if (d < bd) { bd = d; best = h; bp = cp; } }
                    if (!best) return $"no climbable collider (layer mask {c.climb.layer.value}, {hits.Length} hits)";
                    var flat = p.transform.position - bp; flat.y = 0; if (flat.sqrMagnitude < 1e-4f) flat = -p.transform.forward; flat.Normalize();
                    // stand on the ground in front of it
                    var stand = bp + flat * 0.6f + Vector3.up * 2f;
                    if (Physics.Raycast(stand, Vector3.down, out var g, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) stand = g.point + Vector3.up * 0.05f;
                    p.transform.SetPositionAndRotation(stand, Quaternion.LookRotation(-flat)); if (c.rigidbody) c.rigidbody.position = stand;
                    VRGameplay.RequestRecenter();
                    return $"at {best.name} ({LayerMask.LayerToName(best.gameObject.layer)}) dist {bd:F1}"; }
                case "sceneindex": { var sb = new System.Text.StringBuilder(); foreach (var i in Args(arg)) sb.Append($" {i}={UnityEngine.SceneManagement.SceneUtility.GetScenePathByBuildIndex(int.Parse(i))}"); return sb.ToString(); }
                case "layerscan": { int L = int.Parse(arg); var sb = new System.Text.StringBuilder(); int n = 0;
                    foreach (var col in Resources.FindObjectsOfTypeAll<Collider>()) { if (!col || !col.gameObject.scene.IsValid() || col.gameObject.layer != L) continue; if (n++ < 12) sb.Append($"\n  {TPath(col.transform, 3)} active={col.gameObject.activeInHierarchy} at {col.bounds.center}"); }
                    var any = new System.Collections.Generic.HashSet<string>();
                    foreach (var t in Resources.FindObjectsOfTypeAll<Transform>()) if (t && t.gameObject.scene.IsValid() && t.name.ToLowerInvariant().Contains("monkey")) any.Add(TPath(t, 2));
                    return $"{n} colliders on layer {L} ({LayerMask.LayerToName(L)}); named *monkey*: {string.Join("; ", any)}" + sb; }
                case "findobj": { var sb = new System.Text.StringBuilder(); int n = 0;
                    foreach (var t in Resources.FindObjectsOfTypeAll<Transform>()) { if (!t || !t.gameObject.scene.IsValid() || !t.name.ToLowerInvariant().Contains(arg.ToLowerInvariant()) || n++ > 6) continue;
                        sb.Append($"\n  {TPath(t, 2)} layer={LayerMask.LayerToName(t.gameObject.layer)}({t.gameObject.layer}) active={t.gameObject.activeInHierarchy} pos={t.position} comps=" + string.Join(",", System.Array.ConvertAll(t.GetComponents<Component>(), c => c ? c.GetType().Name + (c is Collider col ? $"[trig={col.isTrigger}]" : "") : "?"))); }
                    return sb.ToString(); }
                case "spawnbars": { var c = VRGameplay.Carol; var p = VRGameplay.Player; if (!c || !p) return "no player";
                    var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = "OnirismVR_TestMonkeyBars"; go.layer = 9;
                    float h = string.IsNullOrEmpty(arg) ? c.settings.height * 1.35f : F(arg);
                    go.transform.position = p.transform.position + Vector3.up * h + p.transform.forward * 0.6f;
                    go.transform.rotation = p.transform.rotation; go.transform.localScale = new Vector3(0.08f, 0.08f, 4f);
                    return $"test bars at {go.transform.position} (feet+{h:F2}, carol height {c.settings.height:F2}, detect {c.monkeyBar.detectDistance:F2})"; }
                case "tpbars": { var c = VRGameplay.Carol; var p = VRGameplay.Player; if (!c || !p) return "no player";
                    var hits = Physics.OverlapSphere(p.transform.position, string.IsNullOrEmpty(arg) ? 2000f : F(arg), c.monkeyBar.layer, QueryTriggerInteraction.Ignore);
                    Collider best = null; float bd = float.MaxValue;
                    foreach (var h in hits) { float d = Vector3.Distance(h.bounds.center, p.transform.position); if (d < bd) { bd = d; best = h; } }
                    if (!best) return $"no monkey bars (mask {c.monkeyBar.layer.value})";
                    var top = best.bounds.center; var stand = top + Vector3.down * 0.5f;
                    if (Physics.Raycast(top + Vector3.down * 0.2f, Vector3.down, out var g, 20f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) stand = g.point + Vector3.up * 0.05f;
                    p.transform.position = stand; if (c.rigidbody) c.rigidbody.position = stand; VRGameplay.RequestRecenter();
                    return $"under {best.name} bar at {top} (height {top.y - stand.y:F2} above feet, detect {c.monkeyBar.detectDistance:F2}, carol height {c.settings.height:F2})"; }
                case "climbstate": { var c = VRGameplay.Carol; if (!c) return "no player"; return $"canClimb={c.climb.canClimb} climbing={c.climb.climbing} bars={c.monkeyBar.isGrabbing} grab=[{Game.VRClimb.LastGrab}] bargrab=[{Game.VRClimb.LastBarGrab}] pulling={Game.VRClimb.Pulling} fling={Game.VRClimb.LastFlingSpeed:F1} pull={Game.VRClimb.PullVelocity} pos={c.transform.position} vel={(c.rigidbody ? c.rigidbody.linearVelocity : Vector3.zero)} kin={(c.rigidbody ? c.rigidbody.isKinematic : false)} unlocked={c.climb.unlocked}"; }
                case "handreload": return Game.VRGunExtras.HandReloadDev();
                case "gunx": return Game.VRGunExtras.Describe() + $" clip={(inv && inv.activeWeapon ? inv.activeWeapon.GetComponent<Weapon>().clipCount : -1)}";
                case "setclip": { var wp = inv && inv.activeWeapon ? inv.activeWeapon.GetComponent<Weapon>() : null; if (!wp) return "no gun"; wp.clipCount = int.Parse(arg); return "clip " + wp.clipCount; }
                case "handto": { var a = Args(arg); int hi = XR.VRDebugInput.HandIndex(a[0]); var rig = VRManager.Instance.Rig; var xr = VRManager.Instance.Xr;
                    Vector3 trackRig;
                    int zi = System.Array.IndexOf(new[] { "-", "lhip", "rhip", "rshoulder", "back", "pouch", "gadget" }, a[1]);
                    if (a[1] == "mouth") trackRig = rig.HeadLocal.position + rig.HeadLocal.rotation * new Vector3(0, -0.08f, 0.06f);
                    else if (zi > 0) trackRig = Game.VRWeapons.ZoneCenters[zi];
                    else { if (!Game.VRGunExtras.DebugPoint(a[1], out var wpt)) return "no gun"; trackRig = rig.Origin.InverseTransformPoint(wpt); }
                    var track = trackRig - Vector3.up * rig.FloorOffset;
                    var headYaw = Quaternion.Euler(0, xr.Head.rotation.eulerAngles.y, 0);
                    var off = Quaternion.Inverse(headYaw) * (track - xr.Head.position);
                    XR.VRDebugInput.SetHand(hi, off, a.Length >= 5 ? V(a, 2) : Vector3.zero); return "hand " + a[0] + " -> " + a[1] + " " + off; }
                case "camcomps": { var c = VRManager.Instance.Stereo.Target; if (!c) return "no camera"; var sb = new System.Text.StringBuilder(c.name + ":");
                    foreach (var b in c.GetComponents<Behaviour>()) sb.Append($" {b.GetType().Name}{(b.enabled ? "" : "(off)")}"); return sb.ToString(); }
                case "fxall": { var c = VRManager.Instance.Stereo.Target; if (!c) return "no camera"; int n = 0; bool on = arg == "1";
                    foreach (var b in c.GetComponents<Behaviour>()) { if (b is Camera || b is AudioListener) continue; if (on ? _fxOff.Remove(b) : (b.enabled && _fxOff.Add(b))) { b.enabled = on; n++; } } return $"{n} components {(on ? "on" : "off")}"; }
                case "camcomp": { var a = Args(arg); var c = VRManager.Instance.Stereo.Target; if (!c) return "no camera"; int n = 0;
                    foreach (var b in c.GetComponents<Behaviour>()) if (b.GetType().Name == a[0]) { b.enabled = a[1] == "1"; n++; } return $"{a[0]} -> {a[1]} ({n})"; }
                case "sellayer": return Game.VRWeaponSelector.SetLayer(int.Parse(arg));
                case "selinfo": return Game.VRWeaponSelector.Describe(VRManager.Instance.Rig);
                case "handbind": return HandBind();
                case "tutorials": return Tutorials();
                case "loc": { var sb = new System.Text.StringBuilder(); foreach (var k in Args(arg)) { string t; try { t = LocalizationIndex.GetLine(k); } catch (Exception e) { t = "!" + e.Message; } sb.Append($"\n  [{k}] {t?.Replace("\n", " / ")}"); } return sb.ToString(); }
                case "menuscene": return MenuScene(arg);
                case "toybox": if (!VRGameplay.Player) return "no player"; Onirism.Ui.UiManager.I.OpenToybox(VRGameplay.Player, null); return "toybox opened";
                case "pointui": { var a = Args(arg); return PointUi(F(a[0]), F(a[1])); }
                case "meleeinfo": return Game.VRWeapons.Describe(VRManager.Instance.Rig);
                // ---- scripted input (hand offsets are head-relative meters: x right, y up, z forward)
                case "hand": { var a = Args(arg); XR.VRDebugInput.SetHand(XR.VRDebugInput.HandIndex(a[0]), V(a, 1), a.Length >= 7 ? V(a, 4) : Vector3.zero); return "ok"; }
                case "handfree": XR.VRDebugInput.FreeHand(XR.VRDebugInput.HandIndex(arg)); return "ok";
                case "btn": { var a = Args(arg); XR.VRDebugInput.SetButton(XR.VRDebugInput.HandIndex(a[0]), a[1], F(a[2])); return "ok"; }
                case "tap": { var a = Args(arg); XR.VRDebugInput.Tap(XR.VRDebugInput.HandIndex(a[0]), a[1], a.Length > 2 ? F(a[2]) : 0.15f); return "ok"; }
                case "stick": { var a = Args(arg); XR.VRDebugInput.SetStick(XR.VRDebugInput.HandIndex(a[0]), new Vector2(F(a[1]), F(a[2]))); return "ok"; }
                case "swing": { var a = Args(arg); XR.VRDebugInput.Swing(XR.VRDebugInput.HandIndex(a[0]), V(a, 1), V(a, 4), F(a[7])); return "ok"; }
                case "head": { var a = Args(arg); XR.VRDebugInput.SetHead(O(a, 0), O(a, 1), O(a, 2)); return "ok"; }
                case "clearinput": XR.VRDebugInput.Clear(); return "ok";
                case "holds": { if (inv == null) return "no player"; var g = inv.activeWeapon; var lh = inv.lastHeld;
                    return $"gun={(g ? g.name : "-")} gunShown={(g && g.activeInHierarchy)} lastHeld={(lh ? lh.name + "/" + lh.activeInHierarchy : "-")} umbrella={VRGameplay.MeleeVisible} dual={Game.VRWeapons.Dual} itemHand={Game.VRWeapons.HeldHand} umbrellaHand={Game.VRWeapons.UmbrellaHand} fires={Game.Patches.FireCount} {Game.VRGunExtras.Describe()}"; }
                case "mirrorcheck": return MirrorCheck();
                case "gunplane": { var g = inv ? inv.activeWeapon : null; var w = g ? g.GetComponent<Weapon>() : null; if (!w || !w.projectileExit) return "no gun"; var gt = g.transform;
                    Vector3 barrel = gt.InverseTransformDirection(w.projectileExit.transform.forward).normalized, up = VRWeapons.GunUpLocalFor(w, barrel), side = Vector3.Cross(barrel, up).normalized;
                    float ex = Vector3.Dot(gt.InverseTransformPoint(w.projectileExit.transform.position), side); float lo = 1e9f, hi = -1e9f; var sb = new System.Text.StringBuilder();
                    foreach (var r in g.GetComponentsInChildren<Renderer>(false)) { if (r is ParticleSystemRenderer || !r.enabled) continue; var lb = r.localBounds; float rl = 1e9f, rh = -1e9f;
                        for (int k = 0; k < 8; k++) { var c = lb.center + Vector3.Scale(lb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)); float d = Vector3.Dot(gt.InverseTransformPoint(r.transform.TransformPoint(c)), side); rl = Mathf.Min(rl, d); rh = Mathf.Max(rh, d); }
                        float vol = lb.size.x * lb.size.y * lb.size.z; lo = Mathf.Min(lo, rl); hi = Mathf.Max(hi, rh); sb.Append($" [{r.name} {rl:F3}..{rh:F3}]"); }
                    return $"{g.name}: barrel {barrel:F2} up {up:F2} side {side:F2} muzzle side {ex:F3} | bounds side {lo:F3}..{hi:F3} mid {(lo + hi) / 2:F3}" + sb; }
                case "gunname": { if (inv == null) return "no player"; for (int i = 0; i < inv.pickedWeapons.Count; i++) if (inv.pickedWeapons[i] && inv.pickedWeapons[i].name.StartsWith(arg)) { VRWeapons.DrawGun(inv, i); return $"slot {i} active={inv.activeWeapon?.name}"; }
                    return "not in inventory: " + string.Join(",", inv.pickedWeapons.ConvertAll(g => g ? g.name : "-")); }
                case "gadgettree": { var hud = VRGameplay.Player ? VRGameplay.Player.hud : null; if (!hud || hud.gadgets == null) return "no hud"; var sb = new System.Text.StringBuilder();
                    for (int i = 0; i < hud.gadgets.Count; i++) { var g = hud.gadgets[i]; if (g == null || !g.icon) continue; sb.Append($"\n slot {i} icon {g.icon.name} sprite={(g.icon.sprite ? g.icon.sprite.name : "-")} rect {g.icon.rectTransform.rect.size:F0} scale {g.icon.transform.localScale:F2} lossy {g.icon.transform.lossyScale.x:F5}");
                        for (var t = g.icon.transform.parent; t && t.name != "GADGETS"; t = t.parent) sb.Append($" < {t.name}({t.localScale.x:F2})");
                        foreach (var gr in g.icon.transform.parent.GetComponentsInChildren<UnityEngine.UI.Graphic>(false)) sb.Append($"\n    {gr.name} {gr.GetType().Name} rect {gr.rectTransform.rect.size:F0} scale {gr.transform.localScale.x:F2} a={gr.color.a:F2} {(gr is UnityEngine.UI.Image im && im.sprite ? im.sprite.name : "")}"); }
                    return sb.ToString(); }
                case "hudtree": { var hud = VRGameplay.Player ? VRGameplay.Player.hud : null; if (!hud) return "no hud"; var sb = new System.Text.StringBuilder();
                    string P(Component c) { if (!c) return "-"; var s2 = c.name; for (var t = c.transform.parent; t && t != hud.transform; t = t.parent) s2 = t.name + "/" + s2; return s2; }
                    sb.Append($"\n hp {P(hud.hpText)} | HpPercent {P(hud.HpPercent)} | face {P(hud.CarolHealthFace)} | stamina {(hud.staminaBar ? P(hud.staminaBar.transform) : "-")} | life {P(hud.lifeText)} | shield {P(hud.shieldBar)} | ammo {P(hud.ammoText)} | gadgets {(hud.gadgetIconContainer ? P(hud.gadgetIconContainer.transform) : "-")}");
                    int depth = arg.Length > 0 ? int.Parse(arg) : 3;
                    void Walk(Transform t, int d) { if (d > depth) return; var rt = t as RectTransform; bool vis = t.gameObject.activeInHierarchy;
                        sb.Append($"\n{new string(' ', d * 2)}{t.name}{(vis ? "" : " (off)")}{(rt ? $" pos {rt.anchoredPosition:F0} size {rt.rect.size:F0} anchor {rt.anchorMin:F1}" : "")}");
                        foreach (Transform c in t) Walk(c, d + 1); }
                    Walk(hud.transform, 0); return sb.ToString(); }
                case "fistcheck": return Game.VRFingers.FistCheck();
                case "skincheck": return SkinCheck(arg.Length > 0 ? F(arg) : 0.05f);
                case "handshot": { var a = Args(arg); return VRStats.QueueHandShot(XR.VRDebugInput.HandIndex(a[0]), a.Length > 1 ? a[1] : "eye"); }
                case "gripcheck": { if (inv == null) return "no player"; var sb = new System.Text.StringBuilder();
                    int uh = Game.VRWeapons.UmbrellaHand; if (uh >= 0 && Game.VRWeapons.LiveShaft(out var b0, out var dir, out _)) { var palm = Game.VRBody.PalmBone(uh);
                        var c = b0 + dir * Vector3.Dot(palm.position - b0, dir); sb.Append($"umbrella hand {uh} palm scale {palm.lossyScale.x:F3}: shaft passes the palm at {palm.InverseTransformPoint(c):F3} (palm units), shaft dir {palm.InverseTransformDirection(dir):F2}, root {palm.InverseTransformPoint(b0):F3}"); }
                    if (inv.activeWeapon) { var palm = Game.VRBody.PalmBone(Game.VRWeapons.HeldHand); var gt = inv.activeWeapon.transform; var w = inv.activeWeapon.GetComponent<Weapon>();
                        sb.Append($" | gun hand {Game.VRWeapons.HeldHand} root {palm.InverseTransformPoint(gt.position):F3}");
                        foreach (var r in inv.activeWeapon.GetComponentsInChildren<Renderer>(false)) { if (r is ParticleSystemRenderer || !r.enabled) continue; var lb = r.localBounds;
                            sb.Append($"\n   {r.name} centre in gun {gt.InverseTransformPoint(r.transform.TransformPoint(lb.center)):F3} size {lb.size:F3} in palm {palm.InverseTransformPoint(r.transform.TransformPoint(lb.center)):F3}"); }
                        if (w && w.projectileExit) sb.Append($"\n   barrel {gt.InverseTransformDirection(w.projectileExit.transform.forward):F2} exit {gt.InverseTransformPoint(w.projectileExit.transform.position):F3} up {Game.VRWeapons.GunUpLocalFor(w, gt.InverseTransformDirection(w.projectileExit.transform.forward)):F2}"); }
                    return sb.ToString(); }
                case "floorjump": XR.VRDebugInput.FloorJump += F(arg); return $"raw tracking height offset {XR.VRDebugInput.FloorJump:F2}, floor offset {VRManager.Instance.Rig.FloorOffset:F3}, eye height {VRGameplay.PlayerEyeHeight:F2}, scale {VRManager.Instance.Rig.Scale:F3}";
                // ---- world helpers
                case "seatinfo":
                {
                    var p = VRGameplay.Player;
                    if (!p) return "no player";
                    var seat = p.transform.parent;
                    return $"parent={seat?.name} root={p.transform.root.name} cam={VRGameplay.Cam?.vehicle?.name} mode={VRVehicles.Current}";
                }
                case "vehicles": return Vehicles();
                case "vehscan": return VehScan();
                case "vehjump":   // let the vehicle Carol sits in jump, to test the button; reports its height and upward speed
                {
                    var v = VRGameplay.Player ? VRGameplay.Player.transform.root.GetComponentInChildren<VehicleContainer>() : null; if (!v) return "not in a car";
                    v.canJump = true; v.settings.height = 1f; v.settings.groundDistance = 3f; v.settings.groundWalkLayers = ~0; v.mech.jumpForce = 3f;
                    Time.fixedDeltaTime = 0.08f;   // fewer steps than frames, as in a headset
                    return $"{v.name} jump held={Game.VRInputBridge.Held[(int)InputManager.InputType.Jump]} y={v.transform.position.y:F2} vy={v.GetComponent<Rigidbody>().linearVelocity.y:F2} jumpTime={Time.time - v.mech.jumpTime:F2}";
                }
                case "ride": return Ride(arg);
                case "sit": return SitIn(Args(arg));
                case "cabin": { var a = Args(arg); int hi = XR.VRDebugInput.HandIndex(a[0]);   // hand onto cabin button N or the wheel ("cabin L wheel")
                    var rig = VRManager.Instance.Rig; var xr = VRManager.Instance.Xr;
                    var headYaw = Quaternion.Euler(0, xr.Head.rotation.eulerAngles.y, 0);
                    Vector3 target;
                    if (a[1] == "wheel") { if (!Game.VRVehicles.WheelHandle(hi, out target)) return "no wheel"; }
                    else
                    {
                        int n = int.Parse(a[1]);
                        if (n >= Game.VRDashboard.ButtonCount) return "no such button";
                        target = Game.VRDashboard.Button(n, out _) - rig.ToWorld(new Pose(Vector3.zero, headYaw)).rotation * Vector3.forward * (.08f * rig.Scale);
                    }
                    var off = Quaternion.Inverse(headYaw) * (rig.Origin.InverseTransformPoint(target) - Vector3.up * rig.FloorOffset - xr.Head.position);
                    XR.VRDebugInput.SetHand(hi, off, Vector3.zero); return $"hand {a[0]} -> {a[1]} {off:F2}"; }
                case "openspot":   // stand on dry, flat ground with room to drive ahead
                {
                    var p = VRGameplay.Player; if (!p) return "no player";
                    var from = p.transform.position; var rnd = new System.Random(1);
                    bool Ground(Vector3 at, out Vector3 hit)
                    {
                        hit = default;
                        if (!Physics.Raycast(at + Vector3.up * 12f, Vector3.down, out var h, 30f, ~0, QueryTriggerInteraction.Collide)) return false;
                        hit = h.point; return !h.collider.isTrigger && h.collider.gameObject.layer != LayerMask.NameToLayer("Water") && h.normal.y > .95f;
                    }
                    for (int n = 0; n < 4000; n++)
                    {
                        double r = 8 + n * .05, t = rnd.NextDouble() * 6.283; float yaw = rnd.Next(360);
                        if (!Ground(from + new Vector3((float)(r * Math.Cos(t)), 0, (float)(r * Math.Sin(t))), out var spot)) continue;
                        var dir = Quaternion.Euler(0, yaw, 0) * Vector3.forward; bool ok = true; float last = spot.y;
                        for (int k = 1; k <= 14 && ok; k++) { ok = Ground(spot + dir * (3f * k), out var g) && Mathf.Abs(g.y - last) < .25f; last = g.y; }
                        if (!ok || Physics.CheckSphere(spot + Vector3.up * 2.4f, 2f, ~0, QueryTriggerInteraction.Ignore) || Physics.SphereCast(spot + Vector3.up * 2.2f, 1.6f, dir, out _, 42f, ~0, QueryTriggerInteraction.Ignore)) continue;
                        p.transform.SetPositionAndRotation(spot + Vector3.up * .3f, Quaternion.Euler(0, yaw, 0));
                        if (VRGameplay.Carol?.rigidbody) VRGameplay.Carol.rigidbody.position = p.transform.position;
                        VRGameplay.RequestRecenter(); return $"at {spot} yaw {yaw} after {n}";
                    }
                    return "none found";
                }
                case "sitfrom": _sitFrom = V(Args(arg), 0); return "ok";   // "ride" boards from this far off the seat
                case "eyeoffset": { var pt = VRGameplay.Player.transform; if (!pt.parent) return "not seated"; var rig = VRManager.Instance.Rig;   // eye from the seat, in the vehicle's yaw frame
                    return $"eye from seat {Quaternion.Inverse(Quaternion.Euler(0, pt.parent.eulerAngles.y, 0)) * (rig.ToWorldPoint(rig.HeadLocal.position) - pt.parent.position):F3} seat={pt.parent.eulerAngles:F1} root={pt.root.eulerAngles:F1}"; }
                case "hull":   // hull PART info|original|layer0|standard : change one thing about a part that is not drawn
                {
                    var h = Args(arg); MeshRenderer part = null;
                    foreach (var r in VRGameplay.Player.transform.root.GetComponentsInChildren<MeshRenderer>()) if (r.name == h[0]) { part = r; break; }
                    if (!part) return "no such part";
                    var mf = part.GetComponent<MeshFilter>(); var me = mf.sharedMesh; var sb = new System.Text.StringBuilder($"{part.name} {h[1]} mesh={me.name}#{me.GetInstanceID()} readable={me.isReadable} fmt={me.indexFormat} streams={me.vertexBufferCount} subs={me.subMeshCount}");
                    for (int i = 0; i < me.subMeshCount; i++) { var sm = me.GetSubMesh(i); sb.Append($" [{sm.topology} start {sm.indexStart} count {sm.indexCount} base {sm.baseVertex} verts {sm.firstVertex}+{sm.vertexCount} {sm.bounds}]"); }
                    using (var ib = me.GetIndexBuffer()) { sb.Append($" ib={ib.count}x{ib.stride}"); var d = new ushort[8]; ib.GetData(d, 0, 3000, 8); sb.Append(" idx@3000=" + string.Join(",", d)); }
                    using (var vb = me.GetVertexBuffer(0)) { sb.Append($" vb={vb.count}x{vb.stride}"); var d = new float[vb.stride / 4]; foreach (int at in new[] { 10, 3000, 6000 }) if (at < vb.count) { vb.GetData(d, 0, at * d.Length, d.Length); sb.Append($" v{at}=({d[0]:F2},{d[1]:F2},{d[2]:F2})"); } }
                    if (h[1] == "original") { foreach (var o in Resources.FindObjectsOfTypeAll<Mesh>()) if (o != me && o.vertexCount == me.vertexCount && me.name.StartsWith(o.name)) { mf.sharedMesh = o; sb.Append(" -> " + o.name + "#" + o.GetInstanceID()); break; } }
                    else if (h[1] == "layer0") part.gameObject.layer = 0;
                    else if (h[1] == "standard") { var ms = part.sharedMaterials; for (int i = 0; i < ms.Length; i++) ms[i] = new Material(Shader.Find("Standard")); part.sharedMaterials = ms; }
                    return sb.ToString();
                }
                case "rends":   // why is a part of the vehicle not drawn?
                {
                    var top = VRGameplay.Player.GetComponentInParent<VehicleContainer>() is VehicleContainer c1 && c1 ? c1.transform : VRGameplay.Player.GetComponentInParent<VehiclePlaneContainer>() is VehiclePlaneContainer c2 && c2 ? c2.transform : null;
                    if (!top) return "not seated";
                    var gc = VRGameplay.Cam.GetComponentInChildren<Camera>(); var sb = new System.Text.StringBuilder($"mask={gc.cullingMask:X} near={gc.nearClipPlane} far={gc.farClipPlane} cull25={(gc.layerCullDistances)[25]} cull0={(gc.layerCullDistances)[0]}");
                    foreach (var r in top.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (r.transform.IsChildOf(VRGameplay.Player.transform)) continue;
                        var mf = r.GetComponent<MeshFilter>(); var m = r.sharedMaterial;
                        sb.Append($"\n  {r.name} on={r.enabled && r.gameObject.activeInHierarchy} vis={r.isVisible} off={r.forceRenderingOff} layer={r.gameObject.layer} mesh={(mf && mf.sharedMesh ? mf.sharedMesh.name + "/" + mf.sharedMesh.vertexCount : "-")} bounds={r.bounds.center - gc.transform.position:F2}/{r.bounds.extents:F2} mat={(m ? m.name + "/" + m.shader.name + "/q" + m.renderQueue + "/sup=" + m.shader.isSupported : "NONE")} batch={r.isPartOfStaticBatch} rl={r.renderingLayerMask:X}");
                    }
                    return sb.ToString();
                }
                case "feet": return Game.VRFeet.Describe();
                case "legs":   // leg bones in the seat's yaw frame, the frame of the cockpit models
                {
                    var pt = VRGameplay.Player ? VRGameplay.Player.transform : null; if (!pt || !pt.parent) return "not seated";
                    var inv3 = Quaternion.Inverse(Quaternion.Euler(0, pt.parent.eulerAngles.y, 0)); var sb = new System.Text.StringBuilder($"{pt.root.name} seatlocal={pt.localPosition:F3} {Game.VRVehicles.PoseInfo()} timescale={Time.timeScale:F2} container={(pt.GetComponentInParent<VehicleContainer>() is VehicleContainer vv && vv ? vv.isActiveAndEnabled.ToString() : "-")} body={(pt.GetComponent<Rigidbody>() is Rigidbody rr && rr ? rr.interpolation + " " + rr.position : "-")} at={pt.position}");
                    foreach (var b in pt.GetComponentsInChildren<Transform>(false))
                        if (System.Text.RegularExpressions.Regex.IsMatch(b.name, "thigh|calf|leg|foot|toe|knee|ankle|pelvis|hips", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        { var q = inv3 * (b.position - pt.parent.position); sb.Append($" | {b.name} {q.x:F3},{q.y:F3},{q.z:F3}"); }
                    return sb.ToString();
                }
                case "carstate": return Game.VRVehicles.CarState();
                case "exitvehicle":
                    if (VehicleContainer.list != null) foreach (var vc in VehicleContainer.list) if (vc && vc.GetDriver() == VRGameplay.Carol) { vc.ExitNow(); return "exited " + vc.name; }
                    if (VehiclePlaneContainer.list != null) foreach (var pc in VehiclePlaneContainer.list) if (pc && VRGameplay.Player && VRGameplay.Player.transform.IsChildOf(pc.transform)) { pc.ExitNow(); return "exited " + pc.name; }
                    return "not in a vehicle";
                case "gadgets": return Gadgets();
                case "vrgadget": { var inv2 = VRGameplay.Inv; var sb = new System.Text.StringBuilder($"selected={Game.VRGadgets.Selected} holding={Game.VRGadgets.Holding} last='{Game.VRGadgets.Debug}' cooldown={(VRGameplay.Carol ? VRGameplay.Carol.gadgetCooldownCountdown : 0):F2}");
                    for (int i = 0; inv2 && inv2.gadgets != null && i < inv2.gadgets.Count; i++) { var g = Game.VRGadgets.At(inv2, i); sb.Append($"\n  [{i}] {(g ? g.name : "-")} type={(g ? g.type.ToString() : "-")} amount={(g ? g.amount : 0)} canHold={(g ? g.canHold : false)} throw={(g ? g.throwVector : Vector3.zero)} delay={(g ? g.useDelay : 0)}/{(g ? g.disappearDelay : 0)}"); }
                    if (Game.VRGadgets.Selected >= 0) { } if (arg == "next") Game.VRGadgets.Cycle(1); return sb.ToString(); }
                case "projectiles": { var sb = new System.Text.StringBuilder(); foreach (var pr in UnityEngine.Object.FindObjectsByType<Projectile>(FindObjectsSortMode.None)) if (pr.originGadget != null) { var rb = pr.GetComponent<Rigidbody>(); sb.Append($"\n  {pr.name} pos={pr.transform.position - (VRGameplay.Player ? VRGameplay.Player.transform.position : Vector3.zero)} vel={(rb ? rb.linearVelocity : Vector3.zero)}"); } return sb.Length == 0 ? "none" : sb.ToString(); }
                case "shaders": { var f = arg.ToLowerInvariant(); var seen = new System.Collections.Generic.Dictionary<string, int>(); var sb = new System.Text.StringBuilder();
                    foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                    {
                        var m = r.sharedMaterial; var key = $"{(m && m.shader ? m.shader.name : "-")} [{r.GetType().Name}]";
                        if (f.Length > 0 && !r.name.ToLowerInvariant().Contains(f) && !key.ToLowerInvariant().Contains(f)) continue;
                        seen[key] = seen.TryGetValue(key, out var c) ? c + 1 : 1;
                    }
                    foreach (var kv in seen) sb.Append($"\n  {kv.Value}x {kv.Key}");
                    foreach (var b in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)) { var n = b.GetType().FullName; if (n.Contains("Grass") || n.Contains("Flower") || n.Contains("Foliage") || n.Contains("Wind") || n.Contains("Vegetation") || n.Contains("Instanc")) sb.Append($"\n  comp {n} on {b.name}"); }
                    return sb.ToString(); }
                case "shaderprops": { foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                    { var m = r.sharedMaterial; if (m == null || m.shader == null || !m.shader.name.Contains(arg)) continue; var sh = m.shader; var sb = new System.Text.StringBuilder($"{sh.name} on {r.name} queue {m.renderQueue} keywords [{string.Join(",", m.shaderKeywords)}] passes {m.passCount}:");
                      for (int i = 0; i < sh.GetPropertyCount(); i++) sb.Append($" {sh.GetPropertyName(i)}");
                      for (int i = 0; i < m.passCount; i++) sb.Append($" | pass {m.GetPassName(i)}");
                      return sb.ToString(); } return "none"; }
                case "terrains": { var sb = new System.Text.StringBuilder();
                    foreach (var t in Terrain.activeTerrains)
                    {
                        var td = t.terrainData; sb.Append($"\n  {t.name} drawDetails={t.drawTreesAndFoliage} detailDist={t.detailObjectDistance} density={t.detailObjectDensity} wind={td.wavingGrassStrength}/{td.wavingGrassSpeed}/{td.wavingGrassAmount} trees={td.treeInstanceCount} treeBillboardDist={t.treeBillboardDistance}");
                        foreach (var dp in td.detailPrototypes) sb.Append($"\n    detail {(dp.prototype ? dp.prototype.name : dp.prototypeTexture ? dp.prototypeTexture.name : "-")} mode={dp.renderMode} instancing={dp.useInstancing} usePrototypeMesh={dp.usePrototypeMesh}");
                    }
                    return sb.Length == 0 ? "no terrains" : sb.ToString(); }
                case "glance": return Game.VRWristHud.Glance(VRManager.Instance.Rig, int.Parse(arg));
                case "wristshot": return Game.VRWristHud.Shot(int.Parse(arg));
                case "wrist": return Game.VRWristHud.Describe(VRManager.Instance.Rig);
                case "spine": return Game.VRBody.SpineInfo + " " + Game.VRBody.SpineDebug(VRManager.Instance.Rig);
                case "fingers": { var ht = XR.XrRuntime.Instance?.HandTracking; return $"{Game.VRFingers.Status} handTracking={(ht != null)} active={(ht != null ? ht.Active[0] + "/" + ht.Active[1] : "-")}"; }
                case "shotpath": return Game.VRCrosshair.PathInfo + " | " + Game.VRCrosshair.Debug;
                case "zones": { var rig = VRManager.Instance.Rig; var sb = new System.Text.StringBuilder($"torsoYaw={Game.VRWeapons.TorsoRot.eulerAngles.y:F0} head={rig.HeadLocal.position}");
                    for (int z = 1; z < 7; z++) sb.Append($"\n  {Game.VRWeapons.ZoneName(z)} {Game.VRWeapons.ZoneCenters[z]}"); sb.Append($"\n  zones L={Game.VRWeapons.Zone[0]} R={Game.VRWeapons.Zone[1]}"); return sb.ToString(); }
                case "givegadget": return GiveGadget(arg);
                case "gadget": return Onirism.Dev.ConsoleCommands.SpawnGadget(arg);
                case "costumes": return Onirism.Dev.ConsoleCommands.ListCostumes();
                case "tp": { var a = Args(arg); var p = VRGameplay.Player; if (!p) return "no player"; var pos = V(a, 0); p.transform.position = pos; if (VRGameplay.Carol?.rigidbody) VRGameplay.Carol.rigidbody.position = pos; VRGameplay.RequestRecenter(); return "ok"; }
                case "enemies": return Enemies();
                case "tpenemy": return TpEnemy(arg.Length > 0 ? F(arg) : 1.2f);
                case "dump3p": return VRStats.QueueThirdPerson(arg.Length > 0 ? float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture) : 35f);
                case "bones": return Bones();
                case "perfprobe": return PerfProbe();
                case "eyecost": return EyeCost(arg);
                case "camstats": VRManager.Instance.StartCoroutine(CamStats()); return "counting cameras for 60 frames";
                case "fxcost": VRManager.Instance.StartCoroutine(FxCost(arg)); return "measuring each camera effect (60 frames each)";
                case "shadowshare": if (arg == "0" || arg == "1") ShadowShare.DevOff = arg == "0"; return ShadowShare.Describe();
                case "fxdump": return FxDump(arg);
                case "fxdiff": return FxDiff(arg);
                case "gpuseg": return GpuSegment(arg);
                case "hxgate": VRPerf.HxGateDevOff = arg == "0"; return "Hx gate " + (VRPerf.HxGateDevOff ? "off" : "on");
                case "abbeautify": VRManager.Instance.StartCoroutine(AbTest("Beautify VR one-pass (ON) vs game (OFF)", on => VRBeautify.DevOff = !on, string.IsNullOrEmpty(arg) ? 16 : int.Parse(arg))); return "A/B Beautify";
                case "beautifylite": VRBeautify.DevOff = arg == "0"; return "Beautify VR one-pass " + (VRBeautify.DevOff ? "off" : "on");
                case "beautifytest": { VRBeautify.DevOff = true; var a1 = FxRender(); VRBeautify.DevOff = false; var a2 = FxRender();
                    var dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "OnirismVR_debug"); VRStats.Dump(a1, System.IO.Path.Combine(dir, "beautify_game.png")); VRStats.Dump(a2, System.IO.Path.Combine(dir, "beautify_vr.png"));
                    var r = StereoRenderer.Diff(a1, a2); RenderTexture.ReleaseTemporary(a1); RenderTexture.ReleaseTemporary(a2); return "Beautify game vs VR one-pass: " + r; }
                case "matdump": { var a = Args(arg); return MatDump(a[0], a[1]); }
                case "fxset": { var a = Args(arg); return SetFx(a[0], a[1], a[2]); }
                case "abset": { var a = Args(arg); int rounds = a.Length > 4 ? int.Parse(a[4]) : 20;
                    VRManager.Instance.StartCoroutine(AbTest($"{a[0]}.{a[1]} {a[2]} (ON) vs {a[3]} (OFF)", on => SetFx(a[0], a[1], on ? a[2] : a[3]), rounds, restoreOn: false)); return "A/B " + arg; }
                case "abfx": VRManager.Instance.StartCoroutine(AbFx(string.IsNullOrEmpty(arg) ? 12 : int.Parse(arg))); return "A/B: each camera component";
                case "abscope": VRManager.Instance.StartCoroutine(AbTest("scope light (small, no shadows) vs full", on => Game.VRGunExtras.ScopeDevMode = on ? 2 : 1, string.IsNullOrEmpty(arg) ? 30 : int.Parse(arg))); return "A/B: scope";
                case "scopemode": Game.VRGunExtras.ScopeDevMode = int.Parse(arg); return Game.VRGunExtras.Describe();
                case "abfov": { var a = Args(arg); int rounds = a.Length > 2 ? int.Parse(a[2]) : 30; string was = Plugin.Cfg.FoveatedRendering.Value;
                    VRManager.Instance.StartCoroutine(Then(AbTest($"foveation {a[0]} (ON) vs {a[1]} (OFF)", on => Plugin.Cfg.FoveatedRendering.Value = on ? a[0] : a[1], rounds, restoreOn: false), () => Plugin.Cfg.FoveatedRendering.Value = was));
                    return "A/B foveation " + arg; }
                case "fovinset": Plugin.Cfg.FoveationInsetDegrees.Value = F(arg); return $"inset {Plugin.Cfg.FoveationInsetDegrees.Value}";
                case "rdm": return VRDensityMask.Status;
                case "flipcheck": VRManager.Instance.StartCoroutine(FlipCheck()); return "checking the flip copy";
                case "abshadow": VRManager.Instance.StartCoroutine(AbTest("shared shadows", on => ShadowShare.DevOff = !on, string.IsNullOrEmpty(arg) ? 40 : int.Parse(arg))); return "A/B: shared shadows on/off";
                case "sharetest": StereoRenderer.ShareTestPending = true; return "comparing the second eye with and without the shared shadow map next frame";
                default: return "unknown command";
            }
        }

        /// <summary>Eye render cost since the last call (main thread per eye render), plus the engine's own frame timings.
        /// "eyecost shadows|noshadows|empty|full" switches what the eyes render.</summary>
        static float _costT0; static int _costF0;
        static string EyeCost(string arg)
        {
            var r = $"eye render {StereoRenderer.ProbeMs / Math.Max(1, StereoRenderer.ProbeRenders):F3} ms/eye x{StereoRenderer.ProbeRenders} (noShadows={StereoRenderer.ProbeNoShadows} empty={StereoRenderer.ProbeEmpty} sharedShadows={Plugin.Cfg.ShareShadows.Value && !ShadowShare.DevOff})";
            var tm = XR.Native.TimingRead();
            r += $"; GPU {tm.gpu:F3} ms/frame (worst {tm.gpuMax:F2}), render thread {tm.rt:F3} ms/frame";
            float now = Time.realtimeSinceStartup;
            if (_costT0 > 0f) r += $"; {(Time.frameCount - _costF0) / Mathf.Max(now - _costT0, 1e-3f):F1} fps";
            _costT0 = now; _costF0 = Time.frameCount;
            if (_countFrames0 > 0) { int fr = Time.frameCount - _countFrames0; r += $"; per frame: {XR.Native.LastCounter / Math.Max(1, fr):F2} shadow maps, {_preCulls / (float)Math.Max(1, fr):F2} game-camera culls"; }
            if (arg == "count") StartCounting();
            _countFrames0 = _countFrames0 > 0 ? Time.frameCount : 0; _preCulls = 0;
            FrameTimingManager.CaptureFrameTimings();
            var ft = new FrameTiming[8]; uint n = FrameTimingManager.GetLatestTimings(8, ft);
            if (n > 0)
            {
                double m = 0, rt = 0, g = 0, cpu = 0; for (int i = 0; i < n; i++) { m += ft[i].cpuMainThreadFrameTime; rt += ft[i].cpuRenderThreadFrameTime; g += ft[i].gpuFrameTime; cpu += ft[i].cpuFrameTime; }
                r += $"; engine timings ({n}): cpu {cpu / n:F2}, main {m / n:F2}, render thread {rt / n:F2}, gpu {g / n:F2} ms";
            }
            else r += "; no engine frame timings (enabled=" + FrameTimingManager.IsFeatureEnabled() + ")";
            StereoRenderer.ProbeMs = 0; StereoRenderer.ProbeRenders = 0;
            if (arg == "noshadows") StereoRenderer.ProbeNoShadows = true;
            else if (arg == "shadows") StereoRenderer.ProbeNoShadows = false;
            else if (arg == "empty") StereoRenderer.ProbeEmpty = true;
            else if (arg == "full") StereoRenderer.ProbeEmpty = false;
            return r;
        }

        /// <summary>Every camera culled per frame (hidden extra renders: reflections, probes, UI...).</summary>
        static System.Collections.IEnumerator CamStats()
        {
            var counts = new System.Collections.Generic.Dictionary<string, int>();
            Camera.CameraCallback cb = c => { var k = $"{c.name} [{(c.targetTexture ? c.targetTexture.width + "x" + c.targetTexture.height : "screen")}, mask 0x{c.cullingMask:X}]"; counts.TryGetValue(k, out var n); counts[k] = n + 1; };
            Camera.onPreCull += cb;
            for (int i = 0; i < 60; i++) yield return null;
            Camera.onPreCull -= cb;
            var sb = new System.Text.StringBuilder("culls per frame:");
            foreach (var kv in counts) sb.Append($"\n  {kv.Value / 60f:F2}  {kv.Key}");
            VRLog.Info(sb.ToString());
        }

        /// <summary>Per-eye main-thread cost of each enabled component on the game camera (switched off one at a time).</summary>
        static System.Collections.IEnumerator FxCost(string arg)
        {
            var cam = VRManager.Instance.Stereo.Target; if (cam == null) { VRLog.Info("fxcost: no camera"); yield break; }
            int frames = 60;
            double Measure() { var r = StereoRenderer.ProbeMs / Math.Max(1, StereoRenderer.ProbeRenders); StereoRenderer.ProbeMs = 0; StereoRenderer.ProbeRenders = 0; return r; }
            Measure(); for (int i = 0; i < frames; i++) yield return null;
            double baseMs = Measure(); var gb = XR.Native.TimingRead();
            var sb = new System.Text.StringBuilder($"fxcost: baseline {baseMs:F3} ms/eye, GPU {gb.gpu:F2} ms/frame");
            foreach (var b in cam.GetComponents<Behaviour>())
            {
                if (b == null || !b.enabled || b is Camera || b is AudioListener) continue;
                b.enabled = false; Measure(); XR.Native.TimingRead();
                for (int i = 0; i < frames; i++) yield return null;
                double ms = Measure(); var g = XR.Native.TimingRead();
                b.enabled = true;
                for (int i = 0; i < 10; i++) yield return null;
                sb.Append($"\n  without {b.GetType().Name}: {ms:F3} ms/eye ({ms - baseMs:+0.000;-0.000}), GPU {g.gpu:F2} ms/frame");
            }
            Measure(); for (int i = 0; i < frames; i++) yield return null;
            sb.Append($"\n  baseline again: {Measure():F3} ms/eye, GPU {XR.Native.TimingRead().gpu:F2}");
            VRLog.Info(sb.ToString());
        }

        static readonly System.Collections.Generic.HashSet<Behaviour> _fxOff = new System.Collections.Generic.HashSet<Behaviour>();
        /// <summary>Interleaved A/B timing: a setting switched every 12 frames (the first 2 after each switch skipped), main-thread
        /// eye render, render-thread and GPU time averaged per side over <paramref name="rounds"/> rounds.</summary>
        static System.Collections.IEnumerator AbTest(string what, Action<bool> set, int rounds, bool restoreOn = true)
        {
            // paired rounds (OFF then ON, 12 frames each, 2 skipped after a switch): the median of the per-pair
            // differences is robust against the simulator's frame-to-frame GPU noise
            var dEye = new List<double>(); var dRt = new List<double>(); var dGpu = new List<double>(); var dSeg = new List<double>(); double sOn = 0, sOff = 0;
            double eOn = 0, eOff = 0; int n = 0;
            for (int r = 0; r < rounds; r++)
            {
                double[] eye = new double[2], rt = new double[2], gpu = new double[2], seg = new double[2];
                for (int side = 0; side < 2; side++)
                {
                    set(side == 1);
                    for (int i = 0; i < 2; i++) yield return null;
                    StereoRenderer.ProbeMs = 0; StereoRenderer.ProbeRenders = 0; XR.Native.TimingRead(); XR.Native.SegmentRead(out _);
                    for (int i = 0; i < 10; i++) yield return null;
                    eye[side] = StereoRenderer.ProbeMs / Math.Max(1, StereoRenderer.ProbeRenders);
                    var tm = XR.Native.TimingRead(); rt[side] = tm.rt; gpu[side] = tm.gpu;
                    double ss = XR.Native.SegmentRead(out int sn); seg[side] = sn > 0 ? ss / sn : double.NaN;
                }
                if (double.IsNaN(gpu[0]) || double.IsNaN(gpu[1])) continue;
                dEye.Add(eye[1] - eye[0]); dRt.Add(rt[1] - rt[0]); dGpu.Add(gpu[1] - gpu[0]); eOn += gpu[1]; eOff += gpu[0]; n++;
                if (!double.IsNaN(seg[0]) && !double.IsNaN(seg[1])) { dSeg.Add(seg[1] - seg[0]); sOn += seg[1]; sOff += seg[0]; }
            }
            set(restoreOn);
            string Med(List<double> l) { if (l.Count == 0) return "n/a"; l.Sort(); double m = l[l.Count / 2], q1 = l[l.Count / 4], q3 = l[l.Count * 3 / 4]; return $"{m:+0.000;-0.000} (IQR {q1:+0.00;-0.00}..{q3:+0.00;-0.00})"; }
            VRLog.Info($"A/B {what}: ON minus OFF, median over {n} pairs: main thread {Med(dEye)} ms/eye, render thread {Med(dRt)} ms/frame, GPU {Med(dGpu)} ms/frame (GPU means ON {eOn / Math.Max(1, n):F2} / OFF {eOff / Math.Max(1, n):F2})" +
                (dSeg.Count > 0 ? $"; timed segment {Med(dSeg)} ms per eye render (means ON {sOn / dSeg.Count:F3} / OFF {sOff / dSeg.Count:F3})" : ""));
        }

        /// <summary>Dev aid: the render thread's flip copy of the left eye into a test texture, compared with the eye image read
        /// both ways up (mean absolute difference per channel; the flipped comparison should be near 0).</summary>
        static System.Collections.IEnumerator FlipCheck()
        {
            var st = VRManager.Instance.Stereo; var xr = VRManager.Instance.Xr;
            if (!st.FlipCopy) { VRLog.Info("flipcheck: flip copy not in use"); yield break; }
            var e = st.Eyes[0];
            var test = new RenderTexture(e.width, e.height, 0, e.format, RenderTextureReadWrite.sRGB) { name = "OnirismVR_FlipCheck" }; test.Create();
            xr.DevFlipDone = false; xr.DevFlipTarget = test.GetNativeTexturePtr();
            for (int i = 0; i < 10 && !xr.DevFlipDone; i++) yield return null;
            Color32[] Read(RenderTexture rt)
            {
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false); t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); t.Apply();
                RenderTexture.active = prev; var px = t.GetPixels32(); UnityEngine.Object.Destroy(t); return px;
            }
            var a = Read(test); var b = Read(e);
            int w = e.width, h = e.height; double flipped = 0, straight = 0; int n = 0;
            for (int y = 0; y < h; y += 4) for (int x = 0; x < w; x += 4)
            {
                var p = a[y * w + x]; var q = b[(h - 1 - y) * w + x]; var r = b[y * w + x];
                flipped += Math.Abs(p.r - q.r) + Math.Abs(p.g - q.g) + Math.Abs(p.b - q.b);
                straight += Math.Abs(p.r - r.r) + Math.Abs(p.g - r.g) + Math.Abs(p.b - r.b); n += 3;
            }
            VRLog.Info($"flipcheck: done={xr.DevFlipDone} mean difference vs the eye image flipped {flipped / n:F2}, unflipped {straight / n:F2}");
            test.Release(); UnityEngine.Object.Destroy(test);
        }

        static System.Collections.IEnumerator Then(System.Collections.IEnumerator first, Action after) { yield return first; after(); }

        static System.Collections.IEnumerator AbFx(int rounds)
        {
            var cam = VRManager.Instance.Stereo.Target; if (cam == null) yield break;
            foreach (var b in cam.GetComponents<Behaviour>())
            {
                if (b == null || !b.enabled || b is Camera || b is AudioListener) continue;
                var bb = b;
                yield return AbTest(bb.GetType().Name, on => { if (bb != null) bb.enabled = on; }, rounds);
            }
            VRLog.Info("abfx done");
        }

        /// <summary>Every field (public and serialized private) and readable property of the camera components whose type name
        /// contains <paramref name="filter"/>, written to OnirismVR_debug/fx_*.txt.</summary>
        static string FxDump(string filter)
        {
            var cam = VRManager.Instance.Stereo.Target; if (cam == null) return "no camera";
            var dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "OnirismVR_debug"); System.IO.Directory.CreateDirectory(dir);
            var done = new System.Text.StringBuilder();
            foreach (var b in cam.GetComponents<Behaviour>())
            {
                var t = b.GetType(); if (filter.Length > 0 && t.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var sb = new System.Text.StringBuilder($"{t.FullName} enabled={b.enabled}\n");
                void Dump(object o, string prefix, int depth)
                {
                    if (o == null || depth > 2) return;
                    var ot = o.GetType();
                    for (var tt = ot; tt != null && tt != typeof(MonoBehaviour) && tt != typeof(object); tt = tt.BaseType)
                        foreach (var f in tt.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                        {
                            object v; try { v = f.GetValue(o); } catch { continue; }
                            string vs = v is UnityEngine.Object uo ? (uo ? uo.name + " (" + uo.GetType().Name + ")" : "null") : v?.ToString() ?? "null";
                            sb.Append($"{prefix}{f.Name} = {vs}\n");
                            if (v != null && !(v is UnityEngine.Object) && !f.FieldType.IsPrimitive && !f.FieldType.IsEnum && f.FieldType != typeof(string) && !f.FieldType.IsArray && f.FieldType.Namespace != "UnityEngine" && !(v is System.Collections.IEnumerable))
                                Dump(v, prefix + "  " + f.Name + ".", depth + 1);
                        }
                }
                Dump(b, "  ", 0);
                var file = System.IO.Path.Combine(dir, "fx_" + t.Name + ".txt");
                System.IO.File.WriteAllText(file, sb.ToString());
                done.Append(" " + t.Name);
            }
            return "dumped:" + done;
        }

        /// <summary>Sets a field or property (by reflection, enum names / numbers / bools / floats) on the camera component of that type.</summary>
        static string SetFx(string type, string member, string value)
        {
            var cam = VRManager.Instance.Stereo.Target; if (cam == null) return "no camera";
            foreach (var b in cam.GetComponents<Behaviour>())
            {
                var t = b.GetType(); if (t.Name != type) continue;
                const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                object Conv(Type ty) => ty.IsEnum ? Enum.Parse(ty, value, true) : Convert.ChangeType(value, ty, System.Globalization.CultureInfo.InvariantCulture);
                var p = t.GetProperty(member, F);
                if (p != null && p.CanWrite) { p.SetValue(b, Conv(p.PropertyType)); return $"{type}.{member} = {p.GetValue(b)}"; }
                for (var tt = t; tt != null; tt = tt.BaseType)
                {
                    var f = tt.GetField(member, F | System.Reflection.BindingFlags.DeclaredOnly);
                    if (f != null) { f.SetValue(b, Conv(f.FieldType)); return $"{type}.{member} = {f.GetValue(b)}"; }
                }
                return "no member " + member;
            }
            return "no component " + type;
        }

        /// <summary>A material held in a field (instance or static) of a camera component type: shader, pass count, enabled
        /// keywords and every property value, written to OnirismVR_debug/mat_*.txt.</summary>
        static string MatDump(string type, string field)
        {
            Type t = HarmonyLib.AccessTools.TypeByName(type); if (t == null) return "no type " + type;
            var f = HarmonyLib.AccessTools.Field(t, field); if (f == null) return "no field " + field;
            object owner = null;
            if (!f.IsStatic) { var cam = VRManager.Instance.Stereo.Target; owner = cam != null ? cam.GetComponent(t) : null; if (owner == null) return "no component"; }
            var m = f.GetValue(owner) as Material; if (m == null) return "null material";
            var sh = m.shader;
            var sb = new System.Text.StringBuilder($"material {m.name} shader '{sh.name}' passes {m.passCount}\nkeywords: {string.Join(" ", m.shaderKeywords)}\n");
            sb.Append("global keywords on: "); foreach (var gk in Shader.enabledGlobalKeywords) sb.Append(gk.name + " "); sb.Append("\n");
            for (int i = 0; i < sh.GetPropertyCount(); i++)
            {
                var n = sh.GetPropertyName(i); var pt = sh.GetPropertyType(i); string v;
                switch (pt)
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Color: v = m.GetColor(n).ToString("F4"); break;
                    case UnityEngine.Rendering.ShaderPropertyType.Vector: v = m.GetVector(n).ToString("F4"); break;
                    case UnityEngine.Rendering.ShaderPropertyType.Float: case UnityEngine.Rendering.ShaderPropertyType.Range: v = m.GetFloat(n).ToString("F5"); break;
                    case UnityEngine.Rendering.ShaderPropertyType.Texture: { var tx = m.GetTexture(n); v = tx ? tx.name + " " + tx.width + "x" + tx.height : "null"; break; }
                    default: v = "?"; break;
                }
                sb.Append($"  {n} ({pt}) = {v}\n");
            }
            var dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "OnirismVR_debug"); System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, $"mat_{t.Name}_{field}.txt"), sb.ToString());
            return $"{sh.name}: {m.shaderKeywords.Length} keywords";
        }

        /// <summary>The game camera rendered flat twice in this frame, with the named component on and off: how much the
        /// effect changes the picture (and both images saved).</summary>
        static string FxDiff(string type)
        {
            var cam = VRManager.Instance.Stereo.Target; if (cam == null) return "no camera";
            Behaviour fx = null; foreach (var b in cam.GetComponents<Behaviour>()) if (b.GetType().Name == type) fx = b;
            if (fx == null) return "no component " + type;
            bool was = fx.enabled; var saved = cam.targetTexture;
            var on = RenderTexture.GetTemporary(960, 540, 24, RenderTextureFormat.ARGB32); var off = RenderTexture.GetTemporary(960, 540, 24, RenderTextureFormat.ARGB32);
            try
            {
                fx.enabled = true; cam.targetTexture = on; cam.Render();
                fx.enabled = false; cam.targetTexture = off; cam.Render();
            }
            finally { fx.enabled = was; cam.targetTexture = saved; }
            var dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "OnirismVR_debug");
            VRStats.Dump(on, System.IO.Path.Combine(dir, $"fxdiff_{type}_on.png")); VRStats.Dump(off, System.IO.Path.Combine(dir, $"fxdiff_{type}_off.png"));
            var r = StereoRenderer.Diff(on, off);
            RenderTexture.ReleaseTemporary(on); RenderTexture.ReleaseTemporary(off);
            return $"{type} on vs off: {r}";
        }

        static RenderTexture FxRender()
        {
            var cam = VRManager.Instance.Stereo.Target; var saved = cam.targetTexture;
            var rt = RenderTexture.GetTemporary(960, 540, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt; try { cam.Render(); } finally { cam.targetTexture = saved; }
            return rt;
        }

        /// <summary>"gpuseg FromEvent ToEvent": GPU time of the game camera's render between two CameraEvents (both eyes,
        /// per render), e.g. AfterGBuffer AfterReflections for the AO stage. "gpuseg read" reports, "gpuseg off" removes.</summary>
        static UnityEngine.Rendering.CommandBuffer _segA, _segB; static Camera _segCam; static UnityEngine.Rendering.CameraEvent _segEvA, _segEvB;
        static string GpuSegment(string arg)
        {
            var a = Args(arg);
            if (a.Length > 0 && (a[0] == "read" || a[0] == "off"))
            {
                double sum = XR.Native.SegmentRead(out int n);
                string r = n > 0 ? $"segment {_segEvA}..{_segEvB}: {sum / n:F3} ms GPU per render ({n} renders)" : "no samples";
                if (a[0] == "off" && _segCam != null) { _segCam.RemoveCommandBuffer(_segEvA, _segA); _segCam.RemoveCommandBuffer(_segEvB, _segB); _segCam = null; }
                return r;
            }
            var cam = VRManager.Instance.Stereo.Target; if (cam == null) return "no camera";
            if (_segCam != null) { _segCam.RemoveCommandBuffer(_segEvA, _segA); _segCam.RemoveCommandBuffer(_segEvB, _segB); }
            _segEvA = (UnityEngine.Rendering.CameraEvent)Enum.Parse(typeof(UnityEngine.Rendering.CameraEvent), a[0]);
            _segEvB = (UnityEngine.Rendering.CameraEvent)Enum.Parse(typeof(UnityEngine.Rendering.CameraEvent), a[1]);
            _segA = new UnityEngine.Rendering.CommandBuffer { name = "OnirismVR segment begin" }; _segA.IssuePluginEvent(XR.Native.TimingEventPtr, 30);
            _segB = new UnityEngine.Rendering.CommandBuffer { name = "OnirismVR segment end" }; _segB.IssuePluginEvent(XR.Native.TimingEventPtr, 31);
            // the begin marker goes first at its event (before the game's buffers there), the end marker last at its event
            var existing = cam.GetCommandBuffers(_segEvA);
            foreach (var cb in existing) cam.RemoveCommandBuffer(_segEvA, cb);
            cam.AddCommandBuffer(_segEvA, _segA);
            foreach (var cb in existing) cam.AddCommandBuffer(_segEvA, cb);
            cam.AddCommandBuffer(_segEvB, _segB);
            _segCam = cam; XR.Native.SegmentRead(out _);
            return $"timing {_segEvA}..{_segEvB} on {cam.name}";
        }

        static int _countFrames0, _preCulls; static UnityEngine.Rendering.CommandBuffer _shadowCb;
        /// <summary>Counts shadow map renders (a render event at the sun's BeforeShadowMap) and the game camera's culls.</summary>
        static void StartCounting()
        {
            if (_shadowCb != null) return;
            Light sun = RenderSettings.sun;
            if (sun == null) foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) if (l.type == LightType.Directional && l.shadows != LightShadows.None) { sun = l; break; }
            if (sun == null) { VRLog.Info("count: no shadowed directional light"); return; }
            _shadowCb = new UnityEngine.Rendering.CommandBuffer { name = "OnirismVR shadow counter" };
            _shadowCb.IssuePluginEvent(XR.Native.TimingEventPtr, 3);
            sun.AddCommandBuffer(UnityEngine.Rendering.LightEvent.BeforeShadowMap, _shadowCb);
            Camera.onPreCull += c => { if (c == VRManager.Instance.Stereo.Target) _preCulls++; };
            _countFrames0 = Time.frameCount;
            VRLog.Info($"count: sun '{sun.name}' shadows={sun.shadows} cascades={QualitySettings.shadowCascades} distance={QualitySettings.shadowDistance}");
        }

        /// <summary>Main-thread cost (and garbage) of the lookups the mod does periodically or per frame, in this scene.</summary>
        static string PerfProbe()
        {
            var sw = new System.Diagnostics.Stopwatch(); var sb = new System.Text.StringBuilder();
            void T(string name, int n, Action a)
            {
                a();   // warm up
                long m0 = GC.GetTotalMemory(false);
                sw.Reset(); sw.Start(); for (int i = 0; i < n; i++) a(); sw.Stop();
                long m1 = GC.GetTotalMemory(false);
                sb.Append($"\n  {name}: {sw.Elapsed.TotalMilliseconds / n:F3} ms/call, ~{Math.Max(0, m1 - m0) / n} B/call");
            }
            T("FindObjectsByType<Canvas> (UI scan)", 10, () => UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None));
            var lm = HarmonyLib.AccessTools.TypeByName("FuseBox.Lugh.LughMouseModule");
            if (lm != null) T("FindObjectsByType(LughMouseModule, inactive too)", 10, () => UnityEngine.Object.FindObjectsByType(lm, FindObjectsInactive.Include, FindObjectsSortMode.None));
            var les = HarmonyLib.AccessTools.TypeByName("FuseBox.Lugh.LughEventSystem");
            if (les != null) T("FindObjectsByType(LughEventSystem) (menu laser)", 10, () => UnityEngine.Object.FindObjectsByType(les, FindObjectsInactive.Exclude, FindObjectsSortMode.None));
            T("FindObjectsByType<ReflectionProbe>", 10, () => UnityEngine.Object.FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None));
            var cam = VRGameplay.Cam;
            if (cam != null) T("player camera GetComponents<Behaviour>", 100, () => cam.GetComponents<Behaviour>());
            T("VRDlss.Current (cached)", 1000, () => { var c = VRDlss.Current; });
            T("VRDlss.Parse (the old per-call cost)", 1000, () => VRDlss.Parse(Plugin.Cfg.Upscaler.Value));
            if (VRGameplay.Player != null) T("VRBody.FrontClearance", 3, () => VRBody.FrontClearance(VRGameplay.CarolEyeHeight, VRGameplay.Player.transform.lossyScale.y));
            return sb.ToString();
        }

        static string HPath(Transform t) { var s = t.name; while (t.parent != null) { t = t.parent; s = t.name + "/" + s; } return s; }

        static string Bones()
        {
            var inv = VRGameplay.Inv; if (inv == null) return "no player";
            var sb = new System.Text.StringBuilder();
            void P(string n, GameObject g) => sb.Append($"\n  {n}: {(g ? HPath(g.transform) + " pos=" + g.transform.position + " fwd=" + g.transform.forward + " up=" + g.transform.up : "null")}");
            P("armBone", inv.UpperArmR()); P("armBoneL", inv.UpperArmL()); P("weaponBone", inv.PalmR()); P("weaponBoneL", inv.PalmL());
            P("headBone", inv.Head()); P("backBone", inv.Spine()); P("lowerBackBone", inv.Pelvis());
            P("player", VRGameplay.Player.gameObject);
            if (inv.PalmR()) foreach (Transform c in inv.PalmR().transform) sb.Append("\n    palm child: " + c.name);
            if (inv.PalmR() && inv.PalmR().transform.parent) foreach (Transform c in inv.PalmR().transform.parent) sb.Append("\n    hand child: " + c.name + " pos=" + c.position);
            return sb.ToString();
        }

        /// <summary>Dev: is the left palm the mirror image of the right one (bind pose), and where is each hand's mesh in its palm frame.</summary>
        static string MirrorCheck()
        {
            var inv = VRGameplay.Inv; if (!inv || !inv.PalmR() || !inv.PalmL()) return "no palms";
            var sb = new System.Text.StringBuilder();
            Transform pr = inv.PalmR().transform, pl = inv.PalmL().transform;
            foreach (var smr in VRGameplay.Player.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var bones = smr.bones; var mesh = smr.sharedMesh; if (mesh == null || !mesh.isReadable) continue;
                int ir = Array.IndexOf(bones, pr), il = Array.IndexOf(bones, pl); if (ir < 0 || il < 0) continue;
                var bp = mesh.bindposes;
                Matrix4x4 R = bp[ir].inverse, L = bp[il].inverse;   // palm -> mesh space at bind
                Vector3 rp = R.GetColumn(3), lp = L.GetColumn(3);
                sb.Append($"mesh '{smr.name}': R palm {rp:F3} L palm {lp:F3}");
                sb.Append($"\n  R axes x{(Vector3)R.GetColumn(0):F2} y{(Vector3)R.GetColumn(1):F2} z{(Vector3)R.GetColumn(2):F2}");
                sb.Append($"\n  L axes x{(Vector3)L.GetColumn(0):F2} y{(Vector3)L.GetColumn(1):F2} z{(Vector3)L.GetColumn(2):F2}");
                // which mesh axis is lateral: the one the two palms differ most in
                Vector3 d = lp - rp; int ax = Mathf.Abs(d.x) > Mathf.Abs(d.y) ? (Mathf.Abs(d.x) > Mathf.Abs(d.z) ? 0 : 2) : (Mathf.Abs(d.y) > Mathf.Abs(d.z) ? 1 : 2);
                var M = Matrix4x4.identity; M[ax, ax] = -1f;
                var A = L.inverse * M * R;   // right palm local -> mirrored -> left palm local
                sb.Append($"\n  lateral mesh axis {ax}; right-palm-local -> left-palm-local mirror:\n    [{A.m00:F2} {A.m01:F2} {A.m02:F2} | {A.m03:F3}]\n    [{A.m10:F2} {A.m11:F2} {A.m12:F2} | {A.m13:F3}]\n    [{A.m20:F2} {A.m21:F2} {A.m22:F2} | {A.m23:F3}]");
                // hand mesh centroid (vertices mostly skinned to the palm or below it) in each palm frame
                var w = mesh.boneWeights; var v = mesh.vertices;
                bool Under(int bi, Transform palm) { var t = bi >= 0 && bi < bones.Length ? bones[bi] : null; return t != null && t.IsChildOf(palm); }
                Vector3 cr = Vector3.zero, cl = Vector3.zero; int nr = 0, nl = 0;
                for (int i = 0; i < v.Length && i < w.Length; i++)
                {
                    if (w[i].weight0 < 0.5f) continue;
                    if (Under(w[i].boneIndex0, pr)) { cr += bp[ir].MultiplyPoint3x4(v[i]); nr++; }
                    else if (Under(w[i].boneIndex0, pl)) { cl += bp[il].MultiplyPoint3x4(v[i]); nl++; }
                }
                if (nr > 0) cr /= nr; if (nl > 0) cl /= nl;
                sb.Append($"\n  hand mesh centre: right {cr:F3} ({nr} verts), left {cl:F3} ({nl}), right mirrored by A {A.MultiplyPoint3x4(cr):F3}, by z-flip {new Vector3(cr.x, cr.y, -cr.z):F3}");
            }
            // live: the umbrella's offset in the right palm (game grip)
            if (inv.pickedMelee) sb.Append($"\n  umbrella parent {inv.pickedMelee.transform.parent?.name} local {inv.pickedMelee.transform.localPosition:F3} {inv.pickedMelee.transform.localEulerAngles:F0}");
            return sb.Length > 0 ? sb.ToString() : "no skinned mesh with both palms";
        }

        /// <summary>Dev: the posed skin around each palm (baked), in that palm's frame; the right one mirrored (z flipped).</summary>
        static string SkinCheck(float radius)
        {
            var inv = VRGameplay.Inv; if (!inv || !inv.PalmR() || !inv.PalmL()) return "no palms";
            Transform[] palms = { inv.PalmL().transform, inv.PalmR().transform };
            var sb = new System.Text.StringBuilder();
            var baked = new Mesh();
            foreach (var smr in VRGameplay.Player.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (!smr.enabled) continue;
                try { smr.BakeMesh(baked, true); } catch (Exception e) { sb.Append($"\n {smr.name}: bake failed {e.Message}"); continue; }
                var v = baked.vertices; if (v.Length == 0) continue;
                var tr = smr.transform;
                for (int h = 0; h < 2; h++)
                {
                    var palm = palms[h]; Vector3 sum = Vector3.zero, mn = Vector3.one * 9, mx = -Vector3.one * 9; int n = 0;
                    foreach (var lv in v)
                    {
                        var w = tr.TransformPoint(lv);
                        if ((w - palm.position).magnitude > radius) continue;
                        var p = palm.InverseTransformPoint(w); if (h == 1) p.z = -p.z;
                        sum += p; mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p); n++;
                    }
                    if (n > 0) sb.Append($"\n {smr.name} {(h == 0 ? "L" : "R mirrored")}: {n} verts, centre {sum / n:F3}, min {mn:F3}, max {mx:F3}");
                }
            }
            UnityEngine.Object.Destroy(baked);
            return sb.ToString();
        }

        static string[] Args(string a) => a.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        static float F(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        static float? O(string[] a, int i) => a.Length > i && a[i] != "-" ? F(a[i]) : (float?)null;
        static Vector3 V(string[] a, int i) => new Vector3(F(a[i]), F(a[i + 1]), F(a[i + 2]));

        static string State()
        {
            var m = VRManager.Instance; var inv = VRGameplay.Inv;
            var melee = inv?.pickedMeleeWeapon;
            bool unlocked = melee != null && SaveManager.I != null && SaveManager.I.activeSave != null &&
                SaveManager.I.CheckCurrentSaveForEvent(melee.chargeEvent);
            return $"selectorOpen={Game.VRWeaponSelector.IsOpen} selHand={Game.VRWeaponSelector.Hand} hover={Game.VRWeaponSelector.Hover} itemHand={Game.VRWeapons.HeldHand} stroke=[{Game.VRWeapons.StrokeState}] posture={Game.VRPosture.Current}/{Game.VRPosture.Physical} drop={Game.VRPosture.ViewDrop:F2} active={(inv && inv.activeWeapon ? inv.activeWeapon.name : "-")} sel={(inv ? inv.selectedPickedWeapon : -1)} " +
                   $"umbrella={VRGameplay.UmbrellaOut} guard={VRInputBridge.GuardHeld} blocking={VRGameplay.Player?.blocking} charging={melee?.charging} unlocked={unlocked} meleeHeld={VRInputBridge.Held[(int)InputManager.InputType.Melee]} chargeAge={Time.time - melee?.lastTriggered:F2} hipDist={Game.VRWeapons.LastHipDistance:F2} hitbox={Game.VRWeapons.HitboxActive} swingSpeed={Game.VRWeapons.LastSwingSpeed:F2} fires={Game.Patches.FireCount} meleeHits={Game.Patches.MeleeHitCount} contacts={Game.Patches.MeleeContactCount} otherDamage={Game.Patches.OtherDamageCount} vehAim={Game.Patches.VehicleAimSwaps} vehShots={Game.Patches.VehicleShots} " +
                   $"muzzleAim={VRGameplay.MuzzleAiming} vehicle[{Game.VRVehicles.Describe()}] seated={VRGameplay.Seated} crouched={Game.VRInputBridge.PhysicallyCrouched} " +
                   $"haptics={Game.VRHaptics.Played}/{Game.VRHaptics.Last} zones={Game.VRWeapons.ZoneName(Game.VRWeapons.Zone[0])}/{Game.VRWeapons.ZoneName(Game.VRWeapons.Zone[1])} climb={Game.VRInputBridge.Held[(int)InputManager.InputType.Climb]} " +
                   $"map={(MapUIController.controller ? MapUIController.controller.mapToggled : false)} scooter={(VRGameplay.Carol ? VRGameplay.Carol.onScooter : false)} gadget={(VRGameplay.Inv && VRGameplay.Inv.gadgetSelected ? VRGameplay.Inv.gadgetSelected.name : "-")} " +
                   $"cutscene={(GameManager.manager ? GameManager.manager.isInCutscene : false)} camActive={(VRGameplay.Cam ? VRGameplay.Cam.gameObject.activeInHierarchy : false)} " +
                   $"menuUI={m.UI.Interactive} pointerOnPanel={m.UI.PointerOnPanel} fade={m.Stereo.Fade.a:F2} playerMode={VRGameplay.PlayerMode} scale={m.Rig.Scale:F2} " +
                   $"playerPos={(VRGameplay.Player ? VRGameplay.Player.transform.position.ToString() : "-")} playerYaw={(VRGameplay.Player ? VRGameplay.Player.transform.eulerAngles.y : 0):F0} timeScale={Time.timeScale}";
        }

        static string Vehicles()
        {
            var sb = new System.Text.StringBuilder();
            int i = 0;
            if (VehicleContainer.list != null) foreach (var v in VehicleContainer.list) { if (v) sb.Append($"\n  car[{i}] {v.name} pos={v.transform.position} chair={v.chairMode} mech={v.mechType}"); i++; }
            i = 0;
            if (VehiclePlaneContainer.list != null) foreach (var v in VehiclePlaneContainer.list) { if (v) sb.Append($"\n  plane[{i}] {v.name} pos={v.transform.position}"); i++; }
            return sb.Length == 0 ? "none in scene" : sb.ToString();
        }

        /// <summary>Every vehicle-like object in the loaded scene (incl. inactive) and in spawn crates, with the flags
        /// that decide which VR control scheme applies.</summary>
        static string VehScan()
        {
            var sb = new System.Text.StringBuilder();
            string Extras(VehicleContainer v) { var s = ""; if (v.mech?.extraAttack != null) foreach (var f in v.mech.extraAttack) if (f != null) s += f.fireInput + ","; return s; }
            string Car(VehicleContainer v) => $"VehicleContainer {v.name} canJump={v.canJump} extra=[{Extras(v)}] " +
                $"active={v.gameObject.activeInHierarchy} chair={v.chairMode} mechType={v.mechType} mech={(v.mech != null && v.mech.isMech)} " +
                $"carCtrl={(v.GetComponent<UnityStandardAssets.Vehicles.Car.CarController>() != null)} boatFloor={(v.floor != null)} weapon={(v.weapon != null)} props={(v.propellers?.Count ?? 0)} seats={(v.sitPoints?.Count ?? 0)} vnum={v.vehicleNumber} rb={(v.GetComponent<Rigidbody>() != null)}";
            string Plane(VehiclePlaneContainer v) => $"VehiclePlaneContainer {v.name} active={v.gameObject.activeInHierarchy} mech={(v.mech != null && v.mech.isMech)} boatFloor={(v.floor != null)} weapon={(v.weapon != null)} props={(v.propellers?.Count ?? 0)} seats={(v.sitPoints?.Count ?? 0)}";
            foreach (var v in Resources.FindObjectsOfTypeAll<VehicleContainer>()) if (v) sb.Append((v.gameObject.scene.IsValid() ? "\n  " : "\n  Prefab ") + Car(v));
            foreach (var v in Resources.FindObjectsOfTypeAll<VehiclePlaneContainer>()) if (v && v.gameObject.scene.IsValid()) sb.Append("\n  " + Plane(v));
            foreach (var sp in Resources.FindObjectsOfTypeAll<VehicleSpawner>())
            {
                if (!sp || !sp.gameObject.scene.IsValid()) continue;
                var drop = sp.vehicleDrop ? sp.vehicleDrop.GetComponent<VehicleDrop>() : null;
                var pf = drop ? drop.vehiclePrefab : null;
                string kind = pf == null ? "?" : pf.GetComponentInChildren<VehicleContainer>(true) ? Car(pf.GetComponentInChildren<VehicleContainer>(true))
                            : pf.GetComponentInChildren<VehiclePlaneContainer>(true) ? Plane(pf.GetComponentInChildren<VehiclePlaneContainer>(true)) : "no vehicle component";
                sb.Append($"\n  Spawner {sp.name} at {sp.transform.position} -> {(pf ? pf.name : "-")}: {kind}");
            }
            var gl = GameManager.manager?.gadgets;
            if (gl != null) foreach (var a in gl) { var g = a?.asset ? a.asset.GetComponent<Gadget>() : null; if (g && g.isVehicle) sb.Append($"\n  Gadget {a.name} isVehicle vnum={g.vehicleNumber}"); }
            return sb.Length == 0 ? "nothing" : sb.ToString();
        }

        /// <summary>Spawn the named vehicle (from a spawn crate's prefab, or an existing one) next to Carol and seat her as driver.</summary>
        // Level names in the build and the game's own level keys differ in places ("Pinewood"): accept any part of either.
        static string LevelKey(string name)
        {
            var all = Onirism.SceneLoaderSvc.I.allScenes;
            foreach (var s in all) if (s.sceneKey == name) return name;
            string want = name.Replace('_', ' ');
            foreach (var s in all)
                if ((s.sceneKey + "|" + s.name).Replace('_', ' ').IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0) return s.sceneKey;
            return name;
        }

        static readonly HashSet<string> _seenErrors = new HashSet<string>();
        /// <summary>The game's own exceptions reach no log under BepInEx here: record each one once.</summary>
        public static void LogGameErrors() => Application.logMessageReceived += (msg, stack, type) =>
        {
            if (type != LogType.Exception && type != LogType.Error) return;
            string first = stack == null ? "" : string.Join(" < ", stack.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries), 0, Math.Min(3, stack.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Length));
            if (_seenErrors.Count < 200 && _seenErrors.Add(msg + first)) VRLog.Info("[game error] " + msg.Split('\n')[0] + " @ " + first);
        };

        static string Ride(string name)
        {
            var p = VRGameplay.Player; if (!p) return "no player";
            GameObject prefab = null; MonoBehaviour existing = null; Vector3? at = null;
            foreach (var sp in Resources.FindObjectsOfTypeAll<VehicleSpawner>())
            {
                var drop = sp && sp.vehicleDrop ? sp.vehicleDrop.GetComponent<VehicleDrop>() : null;
                if (drop && drop.vehiclePrefab && drop.vehiclePrefab.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    prefab = drop.vehiclePrefab;
                    if (!sp.gameObject.scene.IsValid()) continue;
                    at = sp.spawnPoint ? sp.spawnPoint.transform.position : sp.transform.position;   // scene position (the drop is a prefab)
                    break;
                }
            }
            if (prefab == null)
                foreach (var v in Resources.FindObjectsOfTypeAll<VehicleContainer>())
                    if (v && v.gameObject.scene.IsValid() && v.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) { existing = v; break; }
            if (prefab == null && existing == null) Resources.Load<GameObject>("GADGETS/Ggt" + name);   // mechs come with the gadget that calls them in
            if (prefab == null && existing == null)
                foreach (var v in Resources.FindObjectsOfTypeAll<VehicleContainer>())
                    if (v && !v.gameObject.scene.IsValid() && v.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) { prefab = v.transform.root.gameObject; break; }
            if (prefab == null && existing == null)
                foreach (var v in Resources.FindObjectsOfTypeAll<VehiclePlaneContainer>())
                    if (v && v.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (v.gameObject.scene.IsValid()) { existing = v; break; }
                        prefab = v.transform.root.gameObject;
                    }
            if (existing) prefab = null;
            if (prefab == null && existing == null) return "not found: " + name;
            GameObject go;
            var pos = at.HasValue ? at.Value + Vector3.up * 1.0f : p.transform.position + p.transform.forward * 3f * p.transform.lossyScale.y + Vector3.up * 0.5f;
            if (at.HasValue)
            {
                // use the level's own spawn location (e.g. on water for boats/hovercraft): bring Carol there first
                p.transform.position = pos + Vector3.up; var crb = VRGameplay.Carol ? VRGameplay.Carol.rigidbody : null; if (crb) crb.position = pos + Vector3.up;
            }
            if (prefab != null) { go = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.Euler(0, p.transform.eulerAngles.y, 0)); go.SetActive(true); }
            else { go = existing.gameObject; go.transform.SetParent(null); go.SetActive(true); go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0, p.transform.eulerAngles.y, 0)); }
            var vc = go.GetComponentInChildren<VehicleContainer>(true); var pc = go.GetComponentInChildren<VehiclePlaneContainer>(true);
            _pendingSit = vc != null ? (MonoBehaviour)vc : pc; _sitAt = Time.realtimeSinceStartup + 1.0f;   // let Awake/Start run first
            return $"spawned {go.name} ({(vc ? "VehicleContainer" : pc ? "VehiclePlaneContainer" : "?")}); sitting in 1 s";
        }
        static MonoBehaviour _pendingSit; static float _sitAt; static Vector3 _sitFrom;

        public static void TickPendingSit()
        {
            if (_pendingSit == null || Time.realtimeSinceStartup < _sitAt) return;
            var p = VRGameplay.Player; var v = _pendingSit; _pendingSit = null;
            if (!p) return;
            try
            {
                if (v is VehicleContainer vc) { p.transform.position = vc.sitPoints[0].transform.position + _sitFrom; vc.exitVehicleInWater = false; vc.Sit(p.gameObject); }
                else if (v is VehiclePlaneContainer pc) { p.transform.position = pc.sitPoints[0].transform.position; pc.Sit(p.gameObject); }
                VRLog.Info("[cmd] seated in " + v.name);
            }
            catch (Exception e) { VRLog.Error("sit failed: " + e); }
        }

        static string SitIn(string[] a)
        {
            var p = VRGameplay.Player; if (!p) return "no player";
            int idx = int.Parse(a[1]);
            if (a[0] == "car") { var v = VehicleContainer.list[idx]; p.transform.position = v.sitPoints[0].transform.position; v.Sit(p.gameObject); return "sitting in " + v.name; }
            var pl = VehiclePlaneContainer.list[idx]; p.transform.position = pl.sitPoints[0].transform.position; pl.Sit(p.gameObject); return "sitting in " + pl.name;
        }

        static string Gadgets()
        {
            var sb = new System.Text.StringBuilder();
            var list = GameManager.manager?.gadgets;
            if (list == null) return "no gadget list";
            foreach (var a in list)
            {
                var g = a?.asset ? a.asset.GetComponent<Gadget>() : null;
                sb.Append($"\n  {a?.name} vehicle={(g ? g.isVehicle : false)}");
            }
            return $"{list.Count} gadgets" + sb;
        }

        static string GiveGadget(string name)
        {
            var inv = VRGameplay.Inv; if (inv == null) return "no player";
            var prefab = GameManager.manager.GetGadget(name);
            if (prefab == null) return "not found: " + name;
            var g = inv.AddGadget(prefab, 0);
            if (g != null) inv.gadgetSelected = g.gameObject;
            return $"added {name} -> {(g ? g.name : "null")} selected={(inv.gadgetSelected ? inv.gadgetSelected.name : "-")}";
        }

        static string DmgInfo()
        {
            var t = typeof(Damage); var sb = new System.Text.StringBuilder();
            object hb = Game.VRWeapons.HitboxDamage;
            if (hb == null) return "no hitbox";
            foreach (var n in new[] { "amount", "damages", "areaOfEffect", "dontDestroy", "hitOnce", "hitOnceDeactiveate", "damageParent", "noRigidBody", "origin", "originMelee", "element", "team", "carolOrigin" })
            {
                var f = t.GetField(n, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (f != null) sb.Append($"{n}={f.GetValue(hb)} ");
            }
            var p = VRGameplay.Player; if (p) sb.Append($"| carol type={p.type} team={p.team}");
            return sb.ToString();
        }

        static string UiTargets()
        {
            var t = HarmonyLib.AccessTools.TypeByName("FuseBox.Lugh.LughSelectable");
            var sb = new System.Text.StringBuilder();
            var ui = VRManager.Instance.UI;
            sb.Append($"menu={VRManager.Instance.MenuMode} screen={VRManager.Instance.ScreenMode} pointerOnPanel={ui.PointerOnPanel} pointer={ui.PointerScreen} lughMouse={Game.LughMouseInput.Active} imSuspended={(InputManager.manager ? InputManager.manager.suspended : false)} over='{ui.PointerTarget}' control={ui.PointerOverLughControl}");
            if (t == null) return sb + " (no Lugh)";
            // every active UI element carrying a Lugh component (selectables, buttons, interactables)
            var found = new System.Collections.Generic.List<Component>();
            foreach (var mb in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (mb == null) continue;
                var tn = mb.GetType().FullName ?? "";
                if (tn.StartsWith("FuseBox.Lugh.") && (tn.Contains("Selectable") || tn.Contains("Button")) && mb.transform is RectTransform) found.Add(mb);
            }
            sb.Append($" lughElements={found.Count}");
            foreach (Component c in found)
            {
                var rt = c.transform as RectTransform; if (rt == null) continue;
                var canvas = rt.GetComponentInParent<Canvas>(); if (canvas == null) continue;
                var cam = canvas.rootCanvas.worldCamera;
                Vector2 p = RectTransformUtility.WorldToScreenPoint(cam, rt.TransformPoint(rt.rect.center));
                string label = "";
                var tmp = c.GetComponentInChildren<TMPro.TMP_Text>(); if (tmp) label = tmp.text;
                if (label == "") { var tx = c.GetComponentInChildren<UnityEngine.UI.Text>(); if (tx) label = tx.text; }
                if (label.Length > 30) label = label.Substring(0, 30);
                sb.Append($"\n  {c.name} [{c.GetType().Name}] '{label.Replace("\n", " ")}' at {p.x:F0},{p.y:F0}");
            }
            return sb.ToString();
        }

        /// <summary>Aim the scripted right hand so the laser hits UI-texture pixel (x, y).</summary>
        static string PointUi(float x, float y)
        {
            var ui = VRManager.Instance.UI;
            var local = new Vector3((x / ui.Texture.width - 0.5f) * ui.PanelSize.x, (y / ui.Texture.height - 0.5f) * ui.PanelSize.y, 0);
            var target = ui.PanelLocal.position + ui.PanelLocal.rotation * local;
            XR.VRDebugInput.SetHandLookAt(1, new Vector3(0.18f, -0.25f, 0.3f), target);
            return $"aiming at panel point {target}";
        }

        static string TPath(Transform t, int max = 8) { var s = t.name; for (int i = 0; i < max && t.parent != null; i++) { t = t.parent; s = t.name + "/" + s; } return s; }

        static void Tree(System.Text.StringBuilder sb, Transform t, int depth, int maxDepth)
        {
            var rt = t as RectTransform;
            var img = t.GetComponent<UnityEngine.UI.Image>();
            sb.Append($"\n{new string(' ', depth * 2)}{t.name} active={t.gameObject.activeSelf} " +
                      (rt ? $"pos={rt.anchoredPosition} size={rt.sizeDelta} " : $"lpos={t.localPosition} ") +
                      (img ? $"img={(img.sprite ? img.sprite.name : "-")} " : "") +
                      string.Join(",", System.Array.ConvertAll(t.GetComponents<MonoBehaviour>(), m => m ? m.GetType().Name : "?")));
            if (depth < maxDepth) foreach (Transform c in t) Tree(sb, c, depth + 1, maxDepth);
        }

        static string HudSel()
        {
            var p = VRGameplay.Player; if (!p || !p.hud) return "no hud";
            var sb = new System.Text.StringBuilder();
            var icons = p.hud.switchIcons;
            sb.Append($"switchIcons={icons?.Count}");
            if (icons != null && icons.Count > 0 && icons[0]) sb.Append(" first=" + TPath(icons[0].transform));
            foreach (var t in p.hud.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("NewWeaponSelection") || t.name == "Radial") { sb.Append("\nROOT " + TPath(t)); Tree(sb, t, 0, 3); }
            if (icons != null && icons.Count > 0 && icons[0] && icons[0].transform.parent) { sb.Append("\nICON PARENT"); Tree(sb, icons[0].transform.parent, 0, 2); }
            return sb.ToString();
        }

        /// <summary>Bind-pose geometry of the palms (to map controller grips onto Carol's hand bones).</summary>
        static string HandBind()
        {
            var inv = VRGameplay.Inv; if (!inv) return "no player";
            var sb = new System.Text.StringBuilder();
            foreach (var palmGo in new[] { inv.PalmL(), inv.PalmR() })
            {
                if (!palmGo) continue;
                var palm = palmGo.transform;
                sb.Append($"\nPALM {TPath(palm, 4)} worldFwd={palm.forward} up={palm.up} right={palm.right}");
                foreach (Transform c in palm) sb.Append($"\n  child {c.name} local={palm.InverseTransformPoint(c.position)}");
                foreach (var smr in VRGameplay.Player.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    var bones = smr.bones; var bp = smr.sharedMesh ? smr.sharedMesh.bindposes : null;
                    if (bones == null || bp == null) continue;
                    int pi = System.Array.IndexOf(bones, palm); if (pi < 0) continue;
                    var palmBind = bp[pi].inverse;
                    sb.Append($"\n  SMR {smr.name}: palm bind pos={palmBind.GetColumn(3)} fwd={palmBind.MultiplyVector(Vector3.forward)} up={palmBind.MultiplyVector(Vector3.up)} right={palmBind.MultiplyVector(Vector3.right)}");
                    for (int i = 0; i < bones.Length; i++)
                        if (bones[i] && bones[i].parent == palm) { var m = bp[i].inverse; sb.Append($"\n    finger {bones[i].name} bindPos={m.GetColumn(3)}"); }
                    break;
                }
            }
            return sb.ToString();
        }

        static string Tutorials()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var t in Resources.FindObjectsOfTypeAll<Onirism.Levels.TutorialTrigger>())
            {
                if (!t || !t.gameObject.scene.IsValid()) continue;
                string text; try { text = LocalizationIndex.GetLine(t.locKey); } catch { text = "?"; }
                sb.Append($"\n  [{t.locKey}] mode={t.mode} controls=[{(t.injectedControls == null ? "" : string.Join(",", t.injectedControls))}] :: {text?.Replace("\n", " / ")}");
            }
            return sb.Length == 0 ? "none" : sb.ToString();
        }

        static string MenuScene(string filter)
        {
            var sb = new System.Text.StringBuilder();
            var cam = Camera.main; sb.Append($"mainCam={(cam ? cam.name + " at " + cam.transform.position + " fwd " + cam.transform.forward : "-")}");
            var f = string.IsNullOrEmpty(filter) ? "lamp" : filter.ToLowerInvariant();
            int n = 0;
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                if (r.name.ToLowerInvariant().Contains(f) && n++ < 15) sb.Append($"\n  {TPath(r.transform, 4)} at {r.bounds.center} size {r.bounds.size}");
            foreach (var e in UnityEngine.Object.FindObjectsByType<Entity>(FindObjectsSortMode.None))
                sb.Append($"\n  Entity {e.name} at {e.transform.position} fwd {e.transform.forward} menuDummy={e.menuDummy}");
            return sb.ToString();
        }

        static string Enemies()
        {
            var p = VRGameplay.Player; if (!p) return "no player";
            var sb = new System.Text.StringBuilder();
            foreach (var e in Entity.entities)
                if (e && e.type == Entity.EntityType.Enemy && e.gameObject.activeInHierarchy)
                    sb.Append($"\n  {e.name} d={Vector3.Distance(e.transform.position, p.transform.position):F1}");
            return sb.Length == 0 ? "no enemies" : sb.ToString();
        }

        /// <summary>Move the nearest enemy right in front of Carol (melee/fire tests).</summary>
        static string TpEnemy(float dist)
        {
            var p = VRGameplay.Player; if (!p) return "no player";
            Entity best = null; float bd = float.MaxValue;
            foreach (var e in Entity.entities)
                if (e && e.type == Entity.EntityType.Enemy && e.gameObject.activeInHierarchy)
                { float d = Vector3.Distance(e.transform.position, p.transform.position); if (d < bd) { bd = d; best = e; } }
            if (best == null) return "no enemies";
            var head = VRManager.Instance.Rig.ToWorld(VRManager.Instance.Rig.HeadLocal);
            var fwd = Vector3.ProjectOnPlane(head.rotation * Vector3.forward, Vector3.up).normalized;
            var pos = p.transform.position + fwd * dist * p.transform.lossyScale.y;
            best.transform.position = pos;
            var rb = best.GetComponent<Rigidbody>(); if (rb) { rb.position = pos; rb.linearVelocity = Vector3.zero; }
            return $"moved {best.name} to {pos}";
        }

        static string Report()
        {
            var m = VRManager.Instance;
            var p = VRGameplay.Player;
            var s = $"playerMode={VRGameplay.PlayerMode} seated={VRGameplay.Seated} scale={m.Rig.Scale:F2} origin={m.Rig.Origin.position} yaw={m.Rig.Yaw:F0} headLocal={m.Rig.HeadLocal.position}";
            if (p != null)
            {
                var inv = VRGameplay.Inv;
                s += $" player={p.name} pos={p.transform.position} rot={p.transform.eulerAngles.y:F0} anim={p.anim?.runtimeAnimatorController?.name} human={p.anim?.isHuman}" +
                     $" head={(inv?.Head() ? inv.Head().transform.position.ToString() : "-")} active={inv?.activeWeapon} umbrellaOut={VRGameplay.UmbrellaOut}" +
                     $" weapons=[{(inv == null ? "" : string.Join(",", inv.pickedWeapons.ConvertAll(w => w ? w.name : "null")))}] cam={VRGameplay.Cam?.name} camPos={VRGameplay.Cam?.transform.position}";
            }
            return s;
        }
    }
}
