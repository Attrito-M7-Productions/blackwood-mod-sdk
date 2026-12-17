using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Blackwood.ModSdk.Editor
{
    // Hand-made cutscenes, the way the game's own missions make theirs: the creator works in the Timeline window (cameras,
    // animation clips, keys, audio, actions) and the kit only sets the cutscene up and wires it into the mission. Build
    // never deletes or changes a track here. The game binds the same track names as for a kit-built one: "cameraTrack",
    // "AttackerTrack" (the player), "_GetXEnemy0..n" (enemies from the pool, in the order of the Enemies list).
    public static partial class CutsceneKit
    {
        public const string ActionsTrack = "Actions";
        const string AreaName = "Trigger Area";

        // ------------------------------------------------------------------ build

        static Result BuildHandMade(Component cd, CutsceneSpec spec, PlayableDirector pd, TimelineAsset tl, int waveNo, Component mission,
                                    GameObject wave1Go, Component wave1, bool racing, Result r, List<string> log)
        {
            EnsureShell(cd, pd, tl, racing);

            // enemies: only who they are (body, gun, pool) and so how many _GetXEnemy tracks; how they move is on their tracks
            var props = new List<UnityEngine.Object>();
            int poolType = 0;
            var list = racing ? new List<CutsceneSpec.Enemy>() : spec.enemies;
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                if (e.enemy == null) { r.errors.Add($"Enemy {i + 1} has no enemy type."); continue; }
                int index = props.Count;
                props.Add(e.enemy);
                poolType = e.poolType;
                if (FindTrack<AnimationTrack>(tl, "_GetXEnemy" + index) == null)
                {
                    var t = tl.CreateTrack<AnimationTrack>(null, "_GetXEnemy" + index);
                    t.trackOffset = TrackOffset.ApplyTransformOffsets;
                    r.notes.Add($"Added the track for enemy {index + 1} (_GetXEnemy{index}): put its animation clips on it.");
                }
            }
            r.enemies = props.Count;
            foreach (var t in tl.GetOutputTracks())
                if (t.name.StartsWith("_GetXEnemy") && int.TryParse(t.name.Substring(10), out int k) && k >= props.Count)
                    r.notes.Add($"Track '{t.name}' has no enemy in the Enemies list: nothing plays on it in the game. Add an enemy or delete the track.");

            var cams = FindTrack<CinemachineTrack>(tl, "cameraTrack");
            r.shots = cams != null ? cams.GetClips().Count() : 0;
            foreach (var m in NotHumanoid(cd, tl)) r.notes.Add(m);
            if (r.shots == 0) r.notes.Add("No shots yet: frame the Scene view and press Add Camera (it goes in at the Timeline's playhead).");
            float total = Mathf.Max(0.5f, (float)tl.duration);
            r.duration = total;
            r.notes.Add($"Made by hand: Build set it up and wired it ({total:0.0} s); its tracks are as you left them.");

            var res = Finish(cd, spec, pd, tl, props, poolType, total, waveNo, mission, wave1Go, wave1, racing, r, log);
            if (CutsceneStandIns.IsShowing(cd)) CutsceneStandIns.Show(cd);   // a new enemy track gets its stand-in too
            if (CutscenePreviewCamera.IsShowing(cd)) CutscenePreviewCamera.Show(cd);   // a camera track the shell just added
            return res;
        }

        static T FindTrack<T>(TimelineAsset tl, string name) where T : TrackAsset =>
            tl.GetOutputTracks().OfType<T>().FirstOrDefault(t => t.name == name);

        // the tracks the game knows by name, made once if missing: cameras, the player, actions, subtitles
        static void EnsureShell(Component cd, PlayableDirector pd, TimelineAsset tl, bool racing)
        {
            if (FindTrack<CinemachineTrack>(tl, "cameraTrack") == null) tl.CreateTrack<CinemachineTrack>(null, "cameraTrack");
            if (!racing && FindTrack<AnimationTrack>(tl, "AttackerTrack") == null)
            {
                var at = tl.CreateTrack<AnimationTrack>(null, "AttackerTrack");
                at.trackOffset = TrackOffset.ApplyTransformOffsets;   // clip positions are in the cutscene's space: the game parents the player to it
            }
            ActionTrack(cd, pd, tl);
            var subType = T("BW_SubtitleTrack");
            if (subType != null && !tl.GetOutputTracks().Any(t => t.GetType() == subType)) tl.CreateTrack(subType, null, "Subtitles");
            EditorUtility.SetDirty(tl);
        }

        static SignalTrack ActionTrack(Component cd, PlayableDirector pd, TimelineAsset tl)
        {
            var track = FindTrack<SignalTrack>(tl, ActionsTrack) ?? tl.CreateTrack<SignalTrack>(null, ActionsTrack);
            var receiver = cd.GetComponent<SignalReceiver>() ?? Undo.AddComponent<SignalReceiver>(cd.gameObject);
            if (pd.GetGenericBinding(track) != (UnityEngine.Object)receiver) pd.SetGenericBinding(track, receiver);
            return track;
        }

        /// <summary>Switches a kit-built cutscene to hand-made: its built tracks stay as the starting point.</summary>
        public static void MakeHandMade(Component cd, CutsceneSpec spec)
        {
            Undo.RecordObject(spec, "Make by hand");
            spec.handMade = true;
            EditorUtility.SetDirty(spec);
            AssetDatabase.SaveAssets();
        }

        // ------------------------------------------------------------------ cameras

        /// <summary>
        /// A new camera at the Scene view, as a shot on the camera track at <paramref name="at"/> seconds (3 s long), with
        /// its own animation track to record a move on (like the game's cineCam tracks).
        /// </summary>
        public static GameObject AddCamera(Component cd, double at, double length = 3)
        {
            var pd = cd.GetComponent<PlayableDirector>();
            var tl = pd != null ? pd.playableAsset as TimelineAsset : null;
            if (tl == null) return null;
            Undo.RegisterFullObjectHierarchyUndo(cd.gameObject, "Add camera");
            var root = cd.transform.Find("Cameras") ?? NewChild(cd.transform, "Cameras").transform;
            int n = root.childCount + 1;
            while (root.Find("Camera " + n) != null) n++;
            var camGo = NewChild(root, "Camera " + n);
            var view = SceneView.lastActiveSceneView;
            if (view != null) camGo.transform.SetPositionAndRotation(view.camera.transform.position, view.camera.transform.rotation);
            else camGo.transform.SetPositionAndRotation(cd.transform.position + cd.transform.rotation * new Vector3(0, 1.7f, 4), cd.transform.rotation * Quaternion.Euler(0, 180, 0));
            var vcam = camGo.AddComponent<CinemachineCamera>();
            vcam.Priority = -1;   // never live on its own: only the timeline puts it on screen
            var lens = vcam.Lens; lens.FieldOfView = 40; vcam.Lens = lens;
            var anim = camGo.AddComponent<Animator>();

            var camTrack = FindTrack<CinemachineTrack>(tl, "cameraTrack") ?? tl.CreateTrack<CinemachineTrack>(null, "cameraTrack");
            var shot = camTrack.CreateClip<CinemachineShot>();
            shot.start = Math.Max(0, at);
            shot.duration = Math.Max(0.1, length);
            shot.displayName = camGo.name;
            var sa = (CinemachineShot)shot.asset;
            sa.VirtualCamera.exposedName = GUID.Generate().ToString();
            pd.SetReferenceValue(sa.VirtualCamera.exposedName, vcam);

            var move = tl.CreateTrack<AnimationTrack>(null, camGo.name + " Move");
            pd.SetGenericBinding(move, anim);

            EditorUtility.SetDirty(tl);
            EditorUtility.SetDirty(pd);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(cd.gameObject.scene);
            UnityEditor.Timeline.TimelineEditor.Refresh(UnityEditor.Timeline.RefreshReason.ContentsAddedOrRemoved);
            return camGo;
        }

        // ------------------------------------------------------------------ actions (the game's cutscene signals)

        public class CutsceneAction
        {
            public string label, method;
            public char arg;          // v: none, e: the enemy's number, b / f: the value below
            public object value;
            public bool PerEnemy => arg == 'e';
            public CutsceneAction(string label, string method, char arg, object value = null) { this.label = label; this.method = method; this.arg = arg; this.value = value; }
        }

        /// <summary>What a cutscene can make the game do at a moment, as the game's missions do with signals.</summary>
        public static readonly CutsceneAction[] Actions =
        {
            new CutsceneAction("Enemy shoots", "signal_EnemyShoot", 'e'),
            new CutsceneAction("Enemy dies", "signal_EnemyDead", 'e'),
            new CutsceneAction("Enemy is badly hurt", "signal_EnemySetLowHealth", 'e'),
            new CutsceneAction("Enemy blood splat", "signal_EnemyBloodSplat", 'e'),
            new CutsceneAction("Player shoots", "signal_PlayerShoot", 'v'),
            new CutsceneAction("Player takes cover", "signal_PlayerCover", 'v'),
            new CutsceneAction("Player hides the guns", "signal_WeaponHide", 'b', false),
            new CutsceneAction("Player shows the guns", "signal_WeaponUnHide", 'v'),
            new CutsceneAction("Camera over the right shoulder", "signal_ShoulderSwitch", 'b', true),
            new CutsceneAction("Camera over the left shoulder", "signal_ShoulderSwitch", 'b', false),
            new CutsceneAction("Player starts sprinting", "signal_ForceSprint", 'b', true),
            new CutsceneAction("Player stops sprinting", "signal_ForceSprint", 'b', false),
            new CutsceneAction("Player melee stance on", "signal_ForceMelee", 'v'),
            new CutsceneAction("Player melee stance off", "signal_ForceMeleeOff", 'v'),
            new CutsceneAction("Game sound fades out", "signal_FadeOutGameAudio", 'f', 1f),
            new CutsceneAction("Game sound fades in", "signal_FadeInGameAudio", 'f', 1f),
        };

        public static string ActionName(CutsceneAction a, int enemy) => a.PerEnemy ? a.label.Replace("Enemy", "Enemy " + enemy) : a.label;

        /// <summary>
        /// Puts <paramref name="a"/> on the Actions track at <paramref name="at"/> seconds: a signal marker, and the
        /// cutscene's Signal Receiver calling the game's method for it. <paramref name="enemy"/> is 1-based.
        /// </summary>
        public static string AddAction(Component cd, CutsceneAction a, int enemy, double at)
        {
            var pd = cd.GetComponent<PlayableDirector>();
            var tl = pd != null ? pd.playableAsset as TimelineAsset : null;
            if (tl == null) return "The cutscene has no timeline.";
            var mi = cd.GetType().GetMethod(a.method);
            if (mi == null) return $"This SDK's game scripts have no {a.method}. Update the SDK.";

            var name = ActionName(a, enemy);
            var folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(tl)).Replace('\\', '/') + "/Actions";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Path.GetDirectoryName(folder).Replace('\\', '/'), "Actions");
            var sig = SignalAt(folder, name);

            Undo.RecordObject(tl, "Add action");
            var track = ActionTrack(cd, pd, tl);
            var receiver = cd.GetComponent<SignalReceiver>();
            Undo.RecordObject(receiver, "Add action");
            if (!receiver.GetRegisteredSignals().Contains(sig))
            {
                var ev = new UnityEvent();
                switch (a.arg)
                {
                    case 'e': UnityEventTools.AddIntPersistentListener(ev, (UnityAction<int>)Delegate.CreateDelegate(typeof(UnityAction<int>), cd, a.method), enemy - 1); break;
                    case 'b': UnityEventTools.AddBoolPersistentListener(ev, (UnityAction<bool>)Delegate.CreateDelegate(typeof(UnityAction<bool>), cd, a.method), (bool)a.value); break;
                    case 'f': UnityEventTools.AddFloatPersistentListener(ev, (UnityAction<float>)Delegate.CreateDelegate(typeof(UnityAction<float>), cd, a.method), (float)a.value); break;
                    default: UnityEventTools.AddVoidPersistentListener(ev, WaveKit.VoidAction(cd, a.method)); break;
                }
                receiver.AddReaction(sig, ev);
            }
            var m = track.CreateMarker<SignalEmitter>(Math.Max(0, at));
            m.asset = sig;
            m.retroactive = true;   // still fires when a skip jumps past it
            m.emitOnce = true;

            EditorUtility.SetDirty(receiver);
            EditorUtility.SetDirty(tl);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(cd.gameObject.scene);
            UnityEditor.Timeline.TimelineEditor.Refresh(UnityEditor.Timeline.RefreshReason.ContentsAddedOrRemoved);
            return null;
        }

        /// <summary>
        /// One line per clip on the player's or an enemy's track that isn't humanoid. Unity imports a model as Generic
        /// by default; a Generic clip (a Mixamo download, say) looks for its own bone names and moves nothing on the
        /// player or the enemies.
        /// </summary>
        public static IEnumerable<string> NotHumanoid(Component cd, TimelineAsset tl)
        {
            if (cd == null || tl == null) yield break;
            foreach (var t in tl.GetOutputTracks())
            {
                if (!(t is AnimationTrack) || !(t.name == "AttackerTrack" || t.name.StartsWith("_GetXEnemy") || t.name.StartsWith("_GetYEnemy"))) continue;
                foreach (var c in t.GetClips())
                {
                    var clip = c.animationClip;
                    if (clip == null || clip.humanMotion) continue;
                    var file = AssetDatabase.GetAssetPath(clip);
                    yield return $"Cutscene '{cd.name}': the clip '{c.displayName}' on {t.name} at {c.start:0.0} s isn't humanoid, so the {(t.name == "AttackerTrack" ? "player" : "enemy")} doesn't move during it. " +
                        $"Select {(string.IsNullOrEmpty(file) ? "its model" : "'" + Path.GetFileName(file) + "'")}, set Rig > Animation Type to Humanoid, press Apply, then put the clip on the track again.";
                }
            }
        }

        // the objects the kit's timeline switches on and fades while it plays: off and clear until then
        static readonly string[] RestOff = { "Fade", "Title", "Camera Hand-over" };

        /// <summary>
        /// Puts the kit's fade, title and camera hand-over back the way they rest before the cutscene plays (off, clear).
        /// A scripted Evaluate leaves them as they were at that moment, and at 0 s the fade is black: saved like that,
        /// the black fade covers the screen in the game from the moment the map loads. True when something changed.
        /// </summary>
        public static bool Rest(Component cd)
        {
            if (cd == null || !cd.TryGetComponent<PlayableDirector>(out var pd) || !(pd.playableAsset is TimelineAsset tl)) return false;
            // only what the cutscene's own activation tracks switch on (a creator's object of the same name is left alone)
            var driven = tl.GetOutputTracks().OfType<ActivationTrack>().Select(x => pd.GetGenericBinding(x) as GameObject).Where(g => g != null).ToList();
            bool changed = false;
            foreach (var name in RestOff)
            {
                var t = cd.transform.Find(name);
                if (t == null || !driven.Contains(t.gameObject)) continue;
                if (t.TryGetComponent<CanvasGroup>(out var g) && g.alpha != 0) { g.alpha = 0; EditorUtility.SetDirty(g); changed = true; }
                if (t.gameObject.activeSelf) { t.gameObject.SetActive(false); changed = true; }
            }
            if (changed && !EditorApplication.isPlaying) EditorSceneManager.MarkSceneDirty(cd.gameObject.scene);
            return changed;
        }

        /// <summary>Rest for every cutscene in the scene; the names of the ones that changed.</summary>
        public static List<string> RestAll(UnityEngine.SceneManagement.Scene scene) => InScene(scene).Where(Rest).Select(c => c.name).ToList();

        /// <summary>Where the Timeline window's playhead is on this cutscene (0 when it shows another one).</summary>
        public static double Playhead(Component cd)
        {
            var pd = cd != null ? cd.GetComponent<PlayableDirector>() : null;
            if (pd == null) return 0;
            return UnityEditor.Timeline.TimelineEditor.inspectedDirector == pd ? pd.time : 0;
        }

        // ------------------------------------------------------------------ after the last wave

        // the last wave's completion plays the cutscene instead of ending the mission; the cutscene's end ends it
        static void WireOutro(Component cd, bool on, Result r)
        {
            var mission = FindMission(cd.gameObject.scene);
            int count = mission != null ? StageCount(mission) : 0;
            var lastGo = count > 0 ? WaveAt(mission, count - 1) : null;
            var last = lastGo != null ? lastGo.GetComponent(T("bw_Encounter_Coordinator")) : null;
            var done = last != null ? WaveKit.GetEvent(last, "onCompletion") : null;
            var cdDone = WaveKit.GetEvent(cd, "onCompletion");
            bool playsIt = false;
            if (done != null)
                for (int i = 0; i < done.GetPersistentEventCount(); i++)
                    if (ReferenceEquals(done.GetPersistentTarget(i), cd) && done.GetPersistentMethodName(i) == "PlayCinematicSequence") playsIt = true;

            if (!on)
            {
                if (!playsIt) return;
                // back to the wave ending the mission itself
                Undo.RecordObject(last, "Unwire outro");
                RemoveCalls(done, (t, m) => ReferenceEquals(t, cd));
                bool ends = false;
                for (int i = 0; i < done.GetPersistentEventCount(); i++) if (done.GetPersistentMethodName(i) == "Call_OnMissionEnd") ends = true;
                if (!ends) UnityEventTools.AddVoidPersistentListener(done, WaveKit.VoidAction(mission, "Call_OnMissionEnd"));
                if (cdDone != null) RemoveCalls(cdDone, (t, m) => m == "Call_OnMissionEnd");
                EditorUtility.SetDirty(last);
                return;
            }

            if (mission == null || count == 0) { r.errors.Add("No waves in the scene: there's no last wave to play the cutscene after. Generate them with the Wave Kit first."); return; }
            if (last == null || done == null) { r.errors.Add("The last wave's stage doesn't switch a wave on. Regenerate the waves with the Wave Kit."); return; }
            if (Repeats(last)) { r.errors.Add("The last wave is endless: it never ends, so a cutscene after it never plays. Turn off the endless last wave, or pick another start."); return; }
            for (int i = 0; i < done.GetPersistentEventCount(); i++)
                if (done.GetPersistentTarget(i) is Component other && other != null && other != cd && other.GetType() == cd.GetType() && done.GetPersistentMethodName(i) == "PlayCinematicSequence")
                { r.errors.Add($"Cutscene '{other.name}' already plays after the last wave: give one of them another start."); return; }

            Undo.RecordObject(last, "Wire outro");
            RemoveCalls(done, (t, m) => m == "Call_OnMissionEnd" || ((t == null || ReferenceEquals(t, cd)) && m == "PlayCinematicSequence"));
            UnityEventTools.AddVoidPersistentListener(done, WaveKit.VoidAction(cd, "PlayCinematicSequence"));
            RemoveCalls(cdDone, (t, m) => m == "Call_OnMissionEnd");
            UnityEventTools.AddVoidPersistentListener(cdDone, WaveKit.VoidAction(mission, "Call_OnMissionEnd"));
            EditorUtility.SetDirty(last);
            EditorUtility.SetDirty(cd);
            r.notes.Add($"Plays when the last wave (wave {count}) is cleared; the mission ends when it's over.");
        }

        // ------------------------------------------------------------------ when the player walks in

        // a trigger box under the cutscene (the game's bw_onTriggerAction, player only, once) that plays it
        static void WireArea(Component cd, bool on, Result r)
        {
            var old = cd.transform.Find(AreaName);
            if (!on)
            {
                if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
                return;
            }
            var trigType = T("bw_onTriggerAction");
            if (trigType == null) { r.errors.Add("This SDK's game scripts have no bw_onTriggerAction: a trigger area can't play the cutscene. Update the SDK."); return; }
            var area = old != null ? old.gameObject : NewChild(cd.transform, AreaName);
            if (old == null)
            {
                area.transform.localPosition = new Vector3(0, 0, 0);
                var box = area.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.center = new Vector3(0, 1.5f, 0);
                box.size = new Vector3(4, 3, 4);
                r.notes.Add("Added the Trigger Area box under the cutscene: move and size it in the Scene view where the player should set it off.");
            }
            var col = area.GetComponent<BoxCollider>() ?? area.AddComponent<BoxCollider>();
            col.isTrigger = true;
            var trig = area.GetComponent(trigType) ?? Undo.AddComponent(area, trigType);
            WaveKit.Set(trig, "_playerOnly", p => p.boolValue = true);
            WaveKit.Set(trig, "_triggerOnce", p => p.boolValue = true);
            WaveKit.Set(trig, "_skipIfCutscene", p => p.boolValue = true);
            var enter = WaveKit.GetEvent(trig, "onEnter");
            if (enter != null)
            {
                RemoveCalls(enter, (t, m) => m == "PlayCinematicSequence");
                UnityEventTools.AddVoidPersistentListener(enter, WaveKit.VoidAction(cd, "PlayCinematicSequence"));
            }
            EditorUtility.SetDirty(trig);
            r.notes.Add("Plays once, when the player walks into its Trigger Area.");
        }
    }
}
