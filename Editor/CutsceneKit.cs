using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;
using UnityEngine.UI;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Cutscenes built the way the game's levels build theirs: a <c>CinematicDirector</c> with a Timeline whose tracks the
    /// game binds by name when it plays. "cameraTrack" (Cinemachine shots) goes to the game camera, "AttackerTrack" to the
    /// player, "_GetXEnemy0..n" to enemies it takes from the enemy pool (body and gun from <c>_BindEnemies</c>), the
    /// subtitle track to the game's subtitle line. Cameras are idle Cinemachine cameras (priority -1) moved by their own
    /// animation track, like the game's "CinematicCam" objects.
    ///
    /// Each cutscene has a plan (<see cref="CutsceneSpec"/>, a .cutscene.asset next to its timeline) and the kit rebuilds
    /// the timeline from it: shots, enemies walking from a start mark to an end mark and then playing an action, the
    /// player's animation (or none: the player stands in the gameplay pose with the gun out), a title and subtitles.
    /// The animations are the game's own (<see cref="AnimFolder"/>, from the game's Export Cutscene Animations), or any
    /// humanoid clip the creator brings (edit the timeline by hand after the build; a rebuild replaces it).
    ///
    /// An intro (<see cref="CutsceneSpec.intro"/>) plays before wave 1: the mission's first stage plays it instead of
    /// switching wave 1 on, and when it ends wave 1 starts. With enemies from wave 1 the cutscene spawns wave 1's enemies
    /// and hands them to the wave when it ends (CinematicToEncounterTrigger, as the game's levels do), so they walk in
    /// during the cutscene and then fight. The Wave Kit calls <see cref="RebuildIntros"/> after it regenerates the waves.
    /// </summary>
    public static class CutsceneKit
    {
        public const string WindowMenu = "Blackwood Mod SDK/Cutscene Kit";
        public const string AnimFolder = "Packages/com.blkwd.modsdk/Animations";
        public const string IntroName = "Intro Cutscene";
        const string CreateMenu = "GameObject/Blackwood Mod SDK/Cutscene";
        public const string SpecSuffix = ".cutscene.asset";

        static Type T(string name) => Type.GetType(name + ", Assembly-CSharp");

        // ------------------------------------------------------------------ game animations

        public static AnimationClip GameClip(string id) =>
            string.IsNullOrEmpty(id) ? null : AssetDatabase.LoadAssetAtPath<AnimationClip>($"{AnimFolder}/{id}.anim");

        /// <summary>The game animations this SDK ships for a role ("player", "enemy"; "any" ones are listed for both).</summary>
        public static List<SdkInfo.GameAnimation> Animations(string role) =>
            (SdkInfo.Load().animations ?? new SdkInfo.GameAnimation[0])
            .Where(a => role == null || a.role == role || a.role == "any").ToList();

        // ------------------------------------------------------------------ finding cutscenes

        public static Component Director(GameObject go) { var t = T("CinematicDirector"); return t != null && go != null ? go.GetComponent(t) : null; }

        public static List<Component> InScene(Scene scene)
        {
            var t = T("CinematicDirector");
            if (t == null || !scene.IsValid()) return new List<Component>();
            return scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren(t, true)).ToList();
        }

        /// <summary>The plan of a cutscene (found by its timeline), or null for one not made with the kit.</summary>
        public static CutsceneSpec SpecOf(Component director)
        {
            var pd = director != null ? director.GetComponent<PlayableDirector>() : null;
            var tl = pd != null ? pd.playableAsset as TimelineAsset : null;
            if (tl == null) return null;
            var path = SpecPathFor(tl);
            return AssetDatabase.LoadAssetAtPath<CutsceneSpec>(path);
        }

        /// <summary>A fresh plan for a cutscene that has none (or whose plan can't be read): one shot from the Scene view.</summary>
        public static CutsceneSpec NewSpec(Component director, bool intro)
        {
            var tl = director.GetComponent<PlayableDirector>()?.playableAsset as TimelineAsset;
            if (tl == null) return null;
            var path = SpecPathFor(tl);
            if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
            var spec = ScriptableObject.CreateInstance<CutsceneSpec>();
            spec.intro = intro;
            var view = SceneView.lastActiveSceneView;
            var cam = view != null ? view.camera.transform : null;
            var at = director.transform;
            var p = cam != null ? cam.position : at.position + at.rotation * new Vector3(0, 2, -6);
            var r = cam != null ? cam.rotation : Quaternion.LookRotation(at.position + Vector3.up * 1.5f - p);
            spec.shots.Add(new CutsceneSpec.Shot { name = "Shot 1", fromPos = p, fromRot = r, toPos = p, toRot = r, duration = 4 });
            AssetDatabase.CreateAsset(spec, path);
            AssetDatabase.SaveAssets();
            return spec;
        }

        static string SpecPathFor(TimelineAsset tl)
        {
            var p = AssetDatabase.GetAssetPath(tl);
            return Path.ChangeExtension(p, null) + SpecSuffix;
        }

        // ------------------------------------------------------------------ create

        /// <summary>
        /// A new cutscene in <paramref name="scene"/> at <paramref name="at"/> (usually the Player Start: the player stands
        /// there during it). Its timeline and plan go to a Cutscenes folder next to the scene. One shot from the Scene view.
        /// </summary>
        public static Component Create(Scene scene, string name, Vector3 position, Quaternion rotation, bool intro)
        {
            var cdType = T("CinematicDirector");
            if (cdType == null) { Debug.LogError("[Mod SDK] This SDK's game scripts have no CinematicDirector. Update the SDK."); return null; }
            var folder = Path.GetDirectoryName(scene.path).Replace('\\', '/') + "/Cutscenes";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Path.GetDirectoryName(folder).Replace('\\', '/'), "Cutscenes");

            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create cutscene");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0, rotation.eulerAngles.y, 0));

            var tl = ScriptableObject.CreateInstance<TimelineAsset>();
            var tlPath = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{name}.playable");
            AssetDatabase.CreateAsset(tl, tlPath);

            var pd = go.AddComponent<PlayableDirector>();
            pd.playOnAwake = false;
            pd.extrapolationMode = DirectorWrapMode.None;
            pd.playableAsset = tl;
            var cd = go.AddComponent(cdType);
            AssetDatabase.SaveAssets();
            var spec = NewSpec(cd, intro);
            Build(cd, spec, new List<string>());
            return cd;
        }

        [MenuItem(CreateMenu, false, 19)]
        static void MenuCreate(MenuCommand cmd)
        {
            var scene = SceneManager.GetActiveScene();
            var start = WaveKit.PlayerStart();
            bool intro = InScene(scene).All(c => c.name != IntroName);
            var cd = Create(scene, intro ? IntroName : "Cutscene", start != null ? start.position : SceneView.lastActiveSceneView?.pivot ?? Vector3.zero,
                            start != null ? start.rotation : Quaternion.identity, intro);
            if (cd == null) return;
            Selection.activeGameObject = cd.gameObject;
            CutsceneKitWindow.Open();
        }

        // ------------------------------------------------------------------ build

        public class Result
        {
            public List<string> notes = new List<string>();
            public List<string> errors = new List<string>();
            public float duration;
            public int shots, enemies;
        }

        /// <summary>Rebuilds the cutscene's timeline, cameras, title and wiring from its plan.</summary>
        public static Result Build(Component cd, CutsceneSpec spec, List<string> log = null)
        {
            var r = new Result();
            var go = cd.gameObject;
            var pd = go.GetComponent<PlayableDirector>() ?? Undo.AddComponent<PlayableDirector>(go);
            var tl = pd.playableAsset as TimelineAsset;
            if (tl == null) { r.errors.Add("The cutscene has no timeline."); return r; }
            Undo.RegisterFullObjectHierarchyUndo(go, "Build cutscene");

            // ---- intro: wave 1's enemies, before anything that uses spec.enemies
            Component wave1 = null;
            GameObject wave1Go = null;
            Component mission = null;
            if (spec.intro)
            {
                mission = FindMission(go.scene);
                wave1Go = mission != null ? FirstWave(mission) : null;
                wave1 = wave1Go != null ? wave1Go.GetComponent(T("bw_Encounter_Coordinator")) : null;
                if (wave1 == null) r.errors.Add("No waves in the scene to play the intro before. Generate them with the Wave Kit first.");
                else if (spec.enemiesFromWave1)
                {
                    if (Repeats(wave1)) { r.errors.Add("Wave 1 is the endless wave: it can't take the cutscene's enemies (it spawns a fresh wave on every repeat). Add a second wave, or turn off Enemies From Wave 1."); spec.enemies.Clear(); }
                    else SyncEnemiesWithWave(spec, wave1, go.transform);
                }
            }

            // ---- clear what the last build made
            foreach (var t in tl.GetRootTracks().ToList()) tl.DeleteTrack(t);
            foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(tl)).Where(a => a is AnimationClip).ToList())
                UnityEngine.Object.DestroyImmediate(sub, true);
            foreach (var name in new[] { "Cameras", "Title", "Camera Hand-over", "Fade" })
            {
                var old = go.transform.Find(name);
                if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            }

            float total = Mathf.Max(0.5f, spec.shots.Sum(s => Mathf.Max(0.1f, s.duration)));
            r.duration = total;

            // ---- the last shot lands on the game's camera, so going back to gameplay doesn't jump
            bool endOnGame = spec.handOver && spec.endOnPlayerCamera && spec.shots.Count > 0;
            if (endOnGame)
            {
                var last = spec.shots[spec.shots.Count - 1];
                float yaw = last.toRot.eulerAngles.y;
                last.toPos = go.transform.position + Quaternion.Euler(0, yaw, 0) * GameCameraOffset;
                last.toRot = Quaternion.Euler(GameCameraPitch, yaw, 0);
            }

            // ---- camera shots
            var camRoot = NewChild(go.transform, "Cameras").transform;
            var camTrack = tl.CreateTrack<CinemachineTrack>(null, "cameraTrack");
            var fadeKeys = new List<(float time, float alpha)>();
            if (spec.fadeIn) { fadeKeys.Add((0, 1)); fadeKeys.Add((0.25f, 1)); fadeKeys.Add((1.2f, 0)); }
            float t0 = 0;
            for (int i = 0; i < spec.shots.Count; i++)
            {
                var s = spec.shots[i];
                float dur = Mathf.Max(0.1f, s.duration);
                float blend = 0;
                if (i > 0)
                {
                    var prev = spec.shots[i - 1];
                    float room = Mathf.Min(dur, Mathf.Max(0.1f, prev.duration));
                    switch (TransitionOf(prev, s))
                    {
                        case CutsceneSpec.Transition.Blend:
                            blend = Mathf.Min(s.blend > 0 ? s.blend : 1f, room * 0.9f);
                            break;
                        case CutsceneSpec.Transition.Fade:
                            // a cut hidden in a dip to black: down before it, up after it
                            float half = Mathf.Min(s.blend > 0 ? s.blend : 0.8f, room) / 2;
                            fadeKeys.Add((t0 - half, 0)); fadeKeys.Add((t0 - 0.04f, 1)); fadeKeys.Add((t0 + 0.04f, 1)); fadeKeys.Add((t0 + half, 0));
                            break;
                    }
                }
                var camGo = NewChild(camRoot, string.IsNullOrEmpty(s.name) ? "Shot " + (i + 1) : s.name);
                camGo.transform.SetPositionAndRotation(s.fromPos, s.fromRot);
                var vcam = camGo.AddComponent<CinemachineCamera>();
                vcam.Priority = -1;   // never live on its own: only the timeline puts it on screen
                var lens = vcam.Lens; lens.FieldOfView = Mathf.Clamp(s.fov, 5, 120); vcam.Lens = lens;
                var anim = camGo.AddComponent<Animator>();

                var shot = camTrack.CreateClip<CinemachineShot>();
                shot.start = t0 - blend;
                shot.duration = dur + blend;
                shot.displayName = camGo.name;
                var sa = (CinemachineShot)shot.asset;
                sa.VirtualCamera.exposedName = GUID.Generate().ToString();
                pd.SetReferenceValue(sa.VirtualCamera.exposedName, vcam);

                var move = tl.CreateTrack<AnimationTrack>(null, camGo.name + " Move");
                move.trackOffset = TrackOffset.ApplyTransformOffsets;
                pd.SetGenericBinding(move, anim);
                // eased only where the cutscene starts and ends: in between the camera keeps moving through cuts and blends
                bool lastShot = i == spec.shots.Count - 1;
                var clip = CameraMove(camRoot, s, shot.duration, i == 0, lastShot,
                    Mathf.Clamp(s.fov, 5, 120), lastShot && endOnGame ? GameCameraFov : Mathf.Clamp(s.fov, 5, 120));
                clip.name = camGo.name + " Move";
                AssetDatabase.AddObjectToAsset(clip, tl);
                var mc = move.CreateClip(clip);
                mc.start = shot.start;
                mc.duration = shot.duration;
                // the clip holds the camera's real path (local to Cameras); left on, Timeline would move that path to start
                // at the track's zero offset and the camera would sit at the cutscene's feet
                ((AnimationPlayableAsset)mc.asset).removeStartOffset = false;
                SetExtrapolation(mc, TimelineClip.ClipExtrapolation.Hold, TimelineClip.ClipExtrapolation.Hold);
                t0 += dur;
                r.shots++;
            }
            if (fadeKeys.Count > 0) Fade(go, tl, pd, fadeKeys, total);

            // ---- camera hand-over (the game's BW_CameraRotationUpdateEntity, as in its cutscene template): the player's
            // camera, and the player if wanted, turn to the last shot's view, at the start (the player faces that way during
            // the cutscene, unseen behind the first shots) and again at the end, so gameplay picks up where the last shot looks
            if (spec.handOver && spec.shots.Count > 0)
            {
                var hoType = T("BW_CameraRotationUpdateEntity");
                if (hoType == null) r.notes.Add("This SDK's game scripts have no BW_CameraRotationUpdateEntity: the player's camera isn't turned at the end. Update the SDK.");
                else
                {
                    var last = spec.shots[spec.shots.Count - 1];
                    var ho = NewChild(go.transform, "Camera Hand-over");
                    ho.SetActive(false);
                    var e = last.toRot.eulerAngles;
                    ho.transform.rotation = Quaternion.Euler(e.x > 180 ? e.x - 360 : e.x, e.y, 0);
                    var comp = ho.AddComponent(hoType);
                    bool turn = spec.turnPlayer;
                    WaveKit.Set(comp, "playOnAwake", p => p.boolValue = true);
                    WaveKit.Set(comp, "includePlayer", p => p.boolValue = turn);
                    var act = tl.CreateTrack<ActivationTrack>(null, "Camera Hand-over");
                    pd.SetGenericBinding(act, ho);
                    var a0 = act.CreateDefaultClip(); a0.start = 0; a0.duration = 0.2;
                    var a1 = act.CreateDefaultClip(); a1.start = Mathf.Max(0.3f, total - 0.2f); a1.duration = 0.2;
                }
            }

            // ---- player: the game's AttackerTrack, or no track (gameplay pose, gun out)
            var playerClip = GameClip(spec.playerClip) ?? spec.playerCustomClip;
            if (playerClip != null)
            {
                var at = tl.CreateTrack<AnimationTrack>(null, "AttackerTrack");
                at.trackOffset = TrackOffset.ApplyTransformOffsets;
                var c = at.CreateClip(playerClip);
                c.start = 0; c.duration = total;
                var a = (AnimationPlayableAsset)c.asset;
                a.position = Vector3.zero; a.rotation = Quaternion.identity;   // the player is parented to the cutscene while it plays
                SetExtrapolation(c, TimelineClip.ClipExtrapolation.Hold, TimelineClip.ClipExtrapolation.Hold);
            }

            // ---- enemies from the pool
            var props = new List<UnityEngine.Object>();
            int poolType = 0;
            Vector3 face = go.transform.position;
            for (int i = 0; i < spec.enemies.Count; i++)
            {
                var e = spec.enemies[i];
                if (e.enemy == null) { r.errors.Add($"Enemy {i + 1} has no enemy type."); continue; }
                int index = props.Count;
                props.Add(e.enemy);
                poolType = e.poolType;
                var track = tl.CreateTrack<AnimationTrack>(null, "_GetXEnemy" + index);
                track.trackOffset = TrackOffset.ApplyTransformOffsets;
                EnemyMoves(track, e, face, total, r, i);
                r.enemies++;
            }

            // ---- subtitles (the game's own track: its subtitle line)
            var subType = T("BW_SubtitleTrack");
            var lines = spec.subtitles.Where(l => !string.IsNullOrEmpty(l.text)).ToList();
            if (lines.Count > 0 && subType == null) r.errors.Add("This SDK's game scripts have no subtitle track. Update the SDK.");
            else if (lines.Count > 0)
            {
                var st = tl.CreateTrack(subType, null, "Subtitles");
                foreach (var l in lines)
                {
                    var c = st.CreateDefaultClip();
                    c.start = Mathf.Max(0, l.start); c.duration = Mathf.Max(0.3f, l.duration);
                    c.displayName = l.text.Length > 24 ? l.text.Substring(0, 24) + "..." : l.text;
                    var so = new SerializedObject(c.asset);
                    so.FindProperty("subtitleText").stringValue = l.text;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            // ---- title card
            if (!string.IsNullOrEmpty(spec.title)) Title(go, tl, pd, spec);

            // ---- the game component
            int n = props.Count;
            int pt = poolType;
            float skipTo = spec.skippable ? Mathf.Max(0.1f, total - 0.25f) : -1f;
            WaveKit.Set(cd, "_directorScript", p => p.objectReferenceValue = pd);
            WaveKit.Set(cd, "includesPlayer", p => p.boolValue = true);
            WaveKit.Set(cd, "includedCinematicCamera", p => p.boolValue = true);
            WaveKit.Set(cd, "useCutsceneUI", p => p.boolValue = true);
            WaveKit.Set(cd, "playOnAwake", p => p.boolValue = false);
            WaveKit.Set(cd, "_skippable", p => p.floatValue = skipTo);
            WaveKit.Set(cd, "resetEnemyPool", p => p.boolValue = true);
            WaveKit.Set(cd, "_bindEnemyPoolType", p => p.intValue = pt);
            WaveKit.Set(cd, "_BindEnemies", p =>
            {
                p.arraySize = n;
                for (int i = 0; i < n; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = props[i];
            });

            // ---- intro wiring
            if (spec.intro && wave1 != null && mission != null) WireIntro(cd, spec, mission, wave1Go, wave1, n > 0, r);
            else if (!spec.intro) UnwireIntro(cd);

            pd.playableAsset = tl;
            pd.RebuildGraph();
            EditorUtility.SetDirty(tl);
            EditorUtility.SetDirty(spec);
            EditorUtility.SetDirty(pd);
            EditorUtility.SetDirty(cd);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(go.scene);
            log?.AddRange(r.notes);
            log?.AddRange(r.errors);
            return r;
        }

        /// <summary>After the Wave Kit regenerated the waves: rebuild every intro, so it plays before the new wave 1.</summary>
        public static List<string> RebuildIntros(Scene scene)
        {
            var log = new List<string>();
            foreach (var cd in InScene(scene))
            {
                var spec = SpecOf(cd);
                if (spec == null || !spec.intro) continue;
                var r = Build(cd, spec);
                log.Add($"{cd.name}: rebuilt for the new waves" + (r.errors.Count > 0 ? " (" + string.Join(" ", r.errors) + ")" : ""));
            }
            return log;
        }

        // ------------------------------------------------------------------ pieces

        static GameObject NewChild(Transform parent, string name)
        {
            var c = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(c, "Build cutscene");
            c.transform.SetParent(parent, false);
            return c;
        }

        // TimelineClip's extrapolation setters are internal; the fields are what the timeline saves
        static void SetExtrapolation(TimelineClip c, TimelineClip.ClipExtrapolation pre, TimelineClip.ClipExtrapolation post)
        {
            var f = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(TimelineClip).GetField("m_PreExtrapolationMode", f)?.SetValue(c, pre);
            typeof(TimelineClip).GetField("m_PostExtrapolationMode", f)?.SetValue(c, post);
        }

        // where the game's camera sits behind the player (right shoulder) once gameplay is back: measured in the game,
        // player space, metres; its field of view; the hand-over pitch
        public static readonly Vector3 GameCameraOffset = new Vector3(0.5f, 1.49f, -2.36f);
        public const float GameCameraFov = 55f;
        public const float GameCameraPitch = 0.5f;

        // Auto: blend between cameras close to each other, fade through black between far ones
        public static CutsceneSpec.Transition TransitionOf(CutsceneSpec.Shot prev, CutsceneSpec.Shot s)
        {
            if (s.transition != CutsceneSpec.Transition.Auto) return s.transition;
            bool close = Vector3.Distance(prev.toPos, s.fromPos) < 8f && Quaternion.Angle(prev.toRot, s.fromRot) < 60f;
            return close ? CutsceneSpec.Transition.Blend : CutsceneSpec.Transition.Fade;
        }

        // a black screen over everything, faded in and out by the timeline
        static void Fade(GameObject go, TimelineAsset tl, PlayableDirector pd, List<(float time, float alpha)> keys, float total)
        {
            var fade = NewChild(go.transform, "Fade");
            fade.SetActive(false);
            var canvas = fade.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 499;   // over the game's cutscene bars and subtitles, under the title
            var group = fade.AddComponent<CanvasGroup>();
            group.alpha = 0; group.interactable = false; group.blocksRaycasts = false;
            var anim = fade.AddComponent<Animator>();
            var imgGo = NewChild(fade.transform, "Black");
            var rt = imgGo.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.sizeDelta = Vector2.zero;
            var img = imgGo.AddComponent<Image>();
            img.color = Color.black; img.raycastTarget = false;

            var act = tl.CreateTrack<ActivationTrack>(null, "Fade On");
            pd.SetGenericBinding(act, fade);
            var ac = act.CreateDefaultClip(); ac.start = 0; ac.duration = total;

            var curve = new AnimationCurve();
            // keys at the same moment: the darker wins
            foreach (var g in keys.GroupBy(k => Mathf.Round(Mathf.Clamp(k.time, 0, total) * 1000f) / 1000f).OrderBy(g => g.Key))
                curve.AddKey(g.Key, g.Max(k => k.alpha));
            for (int k = 0; k < curve.length; k++)
            {
                AnimationUtility.SetKeyLeftTangentMode(curve, k, AnimationUtility.TangentMode.ClampedAuto);
                AnimationUtility.SetKeyRightTangentMode(curve, k, AnimationUtility.TangentMode.ClampedAuto);
            }
            var track = tl.CreateTrack<AnimationTrack>(null, "Fade");
            pd.SetGenericBinding(track, anim);
            var clip = new AnimationClip { name = "Fade", frameRate = 30 };
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(CanvasGroup), "m_Alpha"), curve);
            AssetDatabase.AddObjectToAsset(clip, tl);
            var fc = track.CreateClip(clip); fc.start = 0; fc.duration = total;
        }

        // a camera move from the shot's start to its end, in the Cameras object's space (the cutscene's). Speed is even,
        // except that it eases in at the very start of the cutscene and settles at the very end; a camera that stops at
        // every cut looks jerky. The field of view can change along the way (the last shot ends on the game's).
        static AnimationClip CameraMove(Transform space, CutsceneSpec.Shot s, double length, bool easeIn, bool easeOut, float fovFrom, float fovTo)
        {
            var clip = new AnimationClip { frameRate = 30 };
            Vector3 a = space.InverseTransformPoint(s.fromPos), b = space.InverseTransformPoint(s.toPos);
            Quaternion qa = Quaternion.Inverse(space.rotation) * s.fromRot, qb = Quaternion.Inverse(space.rotation) * s.toRot;
            if (Quaternion.Dot(qa, qb) < 0) qb = new Quaternion(-qb.x, -qb.y, -qb.z, -qb.w);   // the short way round
            float m0 = easeIn ? 0 : 1, m1 = easeOut ? 0 : 1;   // start and end speed (1 = even)
            float len = Mathf.Max(0.01f, (float)length);

            // 0..1 along the move at u (0..1 of the clip): a Hermite curve with the start and end speeds above
            float Ease(float u)
            {
                u = Mathf.Clamp01(u);
                float u2 = u * u, u3 = u2 * u;
                return (u3 - 2 * u2 + u) * m0 + (-2 * u3 + 3 * u2) + (u3 - u2) * m1;
            }
            float[] Sample(float u)
            {
                float e = Ease(u);
                var p = Vector3.Lerp(a, b, e);
                var q = Quaternion.Slerp(qa, qb, e);
                if (Quaternion.Dot(qa, q) < 0) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                return new[] { p.x, p.y, p.z, q.x, q.y, q.z, q.w, Mathf.Lerp(fovFrom, fovTo, e) };
            }

            const int Keys = 24;
            var curves = new AnimationCurve[8];
            for (int c = 0; c < 8; c++) curves[c] = new AnimationCurve();
            const float h = 0.002f;
            for (int k = 0; k <= Keys; k++)
            {
                float u = k / (float)Keys;
                var v = Sample(u);
                float lo = Mathf.Max(0, u - h), hi = Mathf.Min(1, u + h);
                var vl = Sample(lo); var vh = Sample(hi);
                for (int c = 0; c < 8; c++)
                {
                    float slope = (vh[c] - vl[c]) / ((hi - lo) * len);   // exact speed, so the curve has no wobble between keys
                    curves[c].AddKey(new Keyframe(len * u, v[c], slope, slope));
                }
            }
            string[] props = { "m_LocalPosition.x", "m_LocalPosition.y", "m_LocalPosition.z", "m_LocalRotation.x", "m_LocalRotation.y", "m_LocalRotation.z", "m_LocalRotation.w" };
            for (int c = 0; c < 7; c++)
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Transform), props[c]), curves[c]);
            if (!Mathf.Approximately(fovFrom, fovTo))
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(CinemachineCamera), "Lens.FieldOfView"), curves[7]);
            return clip;
        }

        // walk from the start mark to the end mark (from the spec's start time), then the action until the end.
        // Pooled enemies have no parent while they play, so the clip offsets are world positions.
        static void EnemyMoves(AnimationTrack track, CutsceneSpec.Enemy e, Vector3 face, float total, Result r, int i)
        {
            var walk = GameClip(e.walk);
            var action = GameClip(e.action);
            Vector3 flat = e.to - e.from; flat.y = 0;
            float dist = flat.magnitude;
            float start = Mathf.Clamp(e.start, 0, total);
            Vector3 endPos = e.from;
            Quaternion heading = dist > 0.05f ? Quaternion.LookRotation(flat) : Quaternion.LookRotation(Flat(face - e.from));
            TimelineClip first = null, last = null;

            if (walk != null && dist > 0.2f)
            {
                float speed = Mathf.Max(0.3f, new Vector2(walk.averageSpeed.x, walk.averageSpeed.z).magnitude);
                float dur = dist / speed;
                if (start + dur > total) r.notes.Add($"Enemy {i + 1} is still walking when the cutscene ends ({start + dur:0.0} s of {total:0.0} s): bring its marks closer or make the shots longer.");
                // a straight walk: the timeline doesn't steer round things like the NavMesh does
                var up = Vector3.up;
                if (Physics.CapsuleCast(e.from + up * 0.5f, e.from + up * 1.5f, 0.3f, flat.normalized, out var hit, dist, ~0, QueryTriggerInteraction.Ignore))
                    r.notes.Add($"Enemy {i + 1} walks into '{hit.collider.name}' {hit.distance:0.0} m from its start mark: move its marks so the line between them is clear.");
                var c = track.CreateClip(walk);
                c.start = start; c.duration = dur;
                var a = (AnimationPlayableAsset)c.asset;
                a.position = e.from; a.rotation = heading;
                endPos = e.from + heading * (walk.averageSpeed * dur);
                endPos.y = e.to.y;
                first = last = c;
            }
            else if (walk == null && !string.IsNullOrEmpty(e.walk)) r.errors.Add($"Enemy {i + 1}: no game animation '{e.walk}' in this SDK.");

            if (action != null)
            {
                double s = last != null ? last.end : start;
                if (s < total)
                {
                    var c = track.CreateClip(action);
                    c.start = s; c.duration = Mathf.Max(0.3f, total - (float)s);
                    var a = (AnimationPlayableAsset)c.asset;
                    a.position = last != null ? endPos : e.from;
                    a.rotation = e.faceCamera || e.facePlayer ? Quaternion.LookRotation(Flat(face - a.position)) : heading;
                    if (first == null) first = c;
                    last = c;
                }
            }
            else if (!string.IsNullOrEmpty(e.action)) r.errors.Add($"Enemy {i + 1}: no game animation '{e.action}' in this SDK.");

            if (first != null) SetExtrapolation(first, TimelineClip.ClipExtrapolation.Hold, first == last ? TimelineClip.ClipExtrapolation.Hold : TimelineClip.ClipExtrapolation.None);
            if (last != null && last != first) SetExtrapolation(last, TimelineClip.ClipExtrapolation.None, TimelineClip.ClipExtrapolation.Hold);
            if (first == null) r.errors.Add($"Enemy {i + 1} has no animation: pick a walk or an action.");
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v.sqrMagnitude < 1e-4f ? Vector3.forward : v; }

        // a big centred title over the shots, faded in and out (screen overlay canvas, the built-in font)
        static void Title(GameObject go, TimelineAsset tl, PlayableDirector pd, CutsceneSpec spec)
        {
            var title = NewChild(go.transform, "Title");
            title.SetActive(false);
            var canvas = title.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            var scaler = title.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            var group = title.AddComponent<CanvasGroup>();
            group.alpha = 0; group.interactable = false; group.blocksRaycasts = false;
            var anim = title.AddComponent<Animator>();

            var textGo = NewChild(title.transform, "Text");
            var rt = textGo.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 0.5f); rt.anchorMax = new Vector2(1, 0.5f);
            rt.sizeDelta = new Vector2(0, 220); rt.anchoredPosition = new Vector2(0, spec.titleHeight);
            var text = textGo.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.text = spec.title;
            text.fontSize = Mathf.Clamp(spec.titleSize, 24, 200);
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            var shadow = textGo.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, 0.8f);
            shadow.effectDistance = new Vector2(3, -3);
            if (!string.IsNullOrEmpty(spec.subtitleUnderTitle))
            {
                var subGo = NewChild(title.transform, "Small Text");
                var srt = subGo.AddComponent<RectTransform>();
                srt.anchorMin = new Vector2(0, 0.5f); srt.anchorMax = new Vector2(1, 0.5f);
                srt.sizeDelta = new Vector2(0, 80); srt.anchoredPosition = new Vector2(0, spec.titleHeight - text.fontSize * 0.75f - 20);
                var st = subGo.AddComponent<Text>();
                st.font = text.font; st.text = spec.subtitleUnderTitle; st.fontSize = Mathf.Max(18, text.fontSize / 3);
                st.alignment = TextAnchor.MiddleCenter; st.color = new Color(1, 1, 1, 0.85f);
                st.horizontalOverflow = HorizontalWrapMode.Overflow; st.raycastTarget = false;
            }

            float start = Mathf.Max(0, spec.titleStart), dur = Mathf.Max(0.5f, spec.titleDuration), fade = Mathf.Min(0.6f, dur / 3);
            var act = tl.CreateTrack<ActivationTrack>(null, "Title On");
            pd.SetGenericBinding(act, title);
            var ac = act.CreateDefaultClip(); ac.start = start; ac.duration = dur;

            var fadeTrack = tl.CreateTrack<AnimationTrack>(null, "Title Fade");
            pd.SetGenericBinding(fadeTrack, anim);
            var clip = new AnimationClip { name = "Title Fade", frameRate = 30 };
            var curve = new AnimationCurve(new Keyframe(0, 0), new Keyframe(fade, 1), new Keyframe(dur - fade, 1), new Keyframe(dur, 0));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(CanvasGroup), "m_Alpha"), curve);
            AssetDatabase.AddObjectToAsset(clip, tl);
            var fc = fadeTrack.CreateClip(clip); fc.start = start; fc.duration = dur;
        }

        // ------------------------------------------------------------------ intro wiring

        public static Component FindMission(Scene scene)
        {
            var t = T("BW_MissionCoordinator");
            if (t == null) return null;
            return scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren(t, true)).FirstOrDefault();
        }

        static UnityEvent StageEvent(Component mission, int index, string field)
        {
            var stages = mission.GetType().GetField("_stages", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(mission) as System.Collections.IList;
            if (stages == null || stages.Count <= index) return null;
            var stage = stages[index];
            return stage.GetType().GetField(field)?.GetValue(stage) as UnityEvent;
        }

        /// <summary>Wave 1: the encounter object the first stage switches on (or the intro switches on at its end).</summary>
        public static GameObject FirstWave(Component mission)
        {
            var coordType = T("bw_Encounter_Coordinator");
            var exit = StageEvent(mission, 0, "OnExitStage");
            // the Wave Kit switches wave 1 off on the first stage's exit, whatever plays it
            if (exit != null)
                for (int i = 0; i < exit.GetPersistentEventCount(); i++)
                    if (exit.GetPersistentTarget(i) is GameObject g && exit.GetPersistentMethodName(i) == "SetActive" && g.GetComponent(coordType) != null) return g;
            var enter = StageEvent(mission, 0, "OnEnterStage");
            if (enter != null)
                for (int i = 0; i < enter.GetPersistentEventCount(); i++)
                    if (enter.GetPersistentTarget(i) is GameObject g && enter.GetPersistentMethodName(i) == "SetActive" && g.GetComponent(coordType) != null) return g;
            return null;
        }

        // the last wave repeating: its own onCompletion switches it off and on again
        static bool Repeats(Component coord)
        {
            var done = WaveKit.GetEvent(coord, "onCompletion");
            if (done == null) return false;
            int n = 0;
            for (int i = 0; i < done.GetPersistentEventCount(); i++)
                if (ReferenceEquals(done.GetPersistentTarget(i), coord.gameObject) && done.GetPersistentMethodName(i) == "SetActive") n++;
            return n >= 2;
        }

        // the cutscene spawns wave 1's enemies: same types, in the same order. Marks the creator moved are kept; new
        // enemies start at their wave spawn point and walk a few metres towards the player.
        static void SyncEnemiesWithWave(CutsceneSpec spec, Component wave1, Transform cutscene)
        {
            var spawnerType = T("BW_Spawner_PooledEnemy");
            var arr = wave1.GetType().GetField("pooledEnemies")?.GetValue(wave1) as Array;
            var spawners = arr == null ? new List<Component>() : arr.Cast<Component>().Where(c => c != null).ToList();
            for (int i = 0; i < spawners.Count; i++)
            {
                var sp = spawners[i];
                var so = new SerializedObject(sp);
                var props = so.FindProperty("_SpawnEnemyProperty")?.objectReferenceValue;
                int pool = so.FindProperty("_bindEnemyPoolType")?.intValue ?? 0;
                if (i >= spec.enemies.Count)
                {
                    var from = sp.transform.position;
                    var toward = Flat(cutscene.position - from).normalized;
                    spec.enemies.Add(new CutsceneSpec.Enemy
                    {
                        from = from, to = from + toward * Mathf.Min(4f, Vector3.Distance(from, cutscene.position) * 0.5f),
                        start = 0.3f * i, walk = "enemy_walk_armed", action = i % 3 == 1 ? "enemy_taunt_rifle_1" : "enemy_rifle_aim", facePlayer = true,
                    });
                }
                spec.enemies[i].enemy = props as ScriptableObject;
                spec.enemies[i].poolType = pool;
                spec.enemies[i].fromWave = true;
            }
            if (spec.enemies.Count > spawners.Count) spec.enemies.RemoveRange(spawners.Count, spec.enemies.Count - spawners.Count);
        }

        static void RemoveCalls(UnityEventBase ev, Func<UnityEngine.Object, string, bool> match)
        {
            for (int i = ev.GetPersistentEventCount() - 1; i >= 0; i--)
                if (match(ev.GetPersistentTarget(i), ev.GetPersistentMethodName(i))) UnityEventTools.RemovePersistentListener(ev, i);
        }

        static void WireIntro(Component cd, CutsceneSpec spec, Component mission, GameObject wave1Go, Component wave1, bool handOff, Result r)
        {
            var cdType = cd.GetType();
            var enter = StageEvent(mission, 0, "OnEnterStage");
            if (enter == null) { r.errors.Add("The mission has no first stage."); return; }
            Undo.RecordObject(mission, "Wire intro");
            // the first stage plays the cutscene instead of switching wave 1 on
            RemoveCalls(enter, (t, m) => (ReferenceEquals(t, wave1Go) && m == "SetActive") || ((t == null || t.GetType() == cdType) && m == "PlayCinematicSequence"));   // null: a deleted cutscene's call
            UnityEventTools.AddVoidPersistentListener(enter, WaveKit.VoidAction(cd, "PlayCinematicSequence"));
            EditorUtility.SetDirty(mission);

            // ... and wave 1 starts when it ends
            var done = WaveKit.GetEvent(cd, "onCompletion");
            var trigType = T("CinematicToEncounterTrigger");
            var trig = trigType != null ? cd.GetComponent(trigType) : null;
            RemoveCalls(done, (t, m) => t == null || t is GameObject g && g.GetComponent(wave1.GetType()) != null || (trigType != null && t.GetType() == trigType));
            UnityAction<bool> setActive = wave1Go.SetActive;
            UnityEventTools.AddBoolPersistentListener(done, setActive, true);
            if (handOff)
            {
                if (trigType == null) { r.errors.Add("This SDK's game scripts have no CinematicToEncounterTrigger: the cutscene's enemies can't join wave 1. Update the SDK."); return; }
                if (trig == null) trig = Undo.AddComponent(cd.gameObject, trigType);
                WaveKit.Set(trig, "_cinematicScript", p => p.objectReferenceValue = cd);
                WaveKit.Set(trig, "_coordinator", p => p.objectReferenceValue = wave1);
                UnityEventTools.AddVoidPersistentListener(done, WaveKit.VoidAction(trig, "InitiateEncounter"));
                // wave 1 takes the cutscene's enemies instead of spawning its own
                WaveKit.Set(wave1, "playOnAWake", p => p.boolValue = false);
                r.notes.Add($"Wave 1's {spec.enemies.Count} enemies walk in during the cutscene and fight when it ends.");
            }
            else
            {
                if (trig != null) Undo.DestroyObjectImmediate(trig);
                WaveKit.Set(wave1, "playOnAWake", p => p.boolValue = true);
            }
            EditorUtility.SetDirty(wave1);
            r.notes.Add("Plays when the mission starts, before wave 1.");
        }

        static void UnwireIntro(Component cd)
        {
            var mission = FindMission(cd.gameObject.scene);
            if (mission == null) return;
            var enter = StageEvent(mission, 0, "OnEnterStage");
            if (enter == null) return;
            bool wired = false;
            for (int i = 0; i < enter.GetPersistentEventCount(); i++) if (ReferenceEquals(enter.GetPersistentTarget(i), cd)) wired = true;
            if (!wired) return;
            Undo.RecordObject(mission, "Unwire intro");
            RemoveCalls(enter, (t, m) => ReferenceEquals(t, cd));
            var wave1Go = FirstWave(mission);
            if (wave1Go != null)
            {
                UnityAction<bool> setActive = wave1Go.SetActive;
                UnityEventTools.AddBoolPersistentListener(enter, setActive, true);
                var coord = wave1Go.GetComponent(T("bw_Encounter_Coordinator"));
                if (coord != null) WaveKit.Set(coord, "playOnAWake", p => p.boolValue = true);
            }
            var done = WaveKit.GetEvent(cd, "onCompletion");
            if (done != null) RemoveCalls(done, (t, m) => t is GameObject || (t != null && t.GetType().Name == "CinematicToEncounterTrigger"));
            EditorUtility.SetDirty(mission);
        }

        // ------------------------------------------------------------------ checks (validator)

        public static IEnumerable<(string code, string message, UnityEngine.Object ctx)> Check(Scene scene)
        {
            var mission = FindMission(scene);
            var enter = mission != null ? StageEvent(mission, 0, "OnEnterStage") : null;
            foreach (var cd in InScene(scene))
            {
                var pd = cd.GetComponent<PlayableDirector>();
                var tl = pd != null ? pd.playableAsset as TimelineAsset : null;
                if (tl == null) { yield return ("CUTSCENE_NO_TIMELINE", $"Cutscene '{cd.name}' has no timeline.", cd); continue; }
                var so = new SerializedObject(cd);
                if (so.FindProperty("_directorScript")?.objectReferenceValue == null)
                    yield return ("CUTSCENE_NO_TIMELINE", $"Cutscene '{cd.name}': its Director Script isn't set, so it can't play.", cd);
                var tracks = tl.GetOutputTracks().ToList();
                if (so.FindProperty("includedCinematicCamera")?.boolValue == true && !tracks.Any(t => t is CinemachineTrack && t.name == "cameraTrack"))
                    yield return ("CUTSCENE_CAMERA", $"Cutscene '{cd.name}' has no Cinemachine track named 'cameraTrack': the game only puts that one on screen.", cd);
                int bind = so.FindProperty("_BindEnemies")?.arraySize ?? 0;
                for (int i = 0; i < bind; i++)
                    if (!tracks.Any(t => t.name == "_GetXEnemy" + i || t.name == "_GetYEnemy" + i))
                        yield return ("CUTSCENE_ENEMY_TRACK", $"Cutscene '{cd.name}' spawns enemy {i} but has no '_GetXEnemy{i}' track: it stands where it spawned.", cd);
                foreach (var cam in cd.GetComponentsInChildren<CinemachineCamera>(true))
                    if (cam.Priority.Value >= 0)
                        yield return ("CUTSCENE_CAMERA_PRIORITY", $"Camera '{cam.name}' in cutscene '{cd.name}' has priority {cam.Priority.Value}: it can take over the game camera outside the cutscene. Set it to -1.", cam);
                var spec = SpecOf(cd);
                if (spec != null && spec.intro)
                {
                    bool wired = false;
                    if (enter != null)
                        for (int i = 0; i < enter.GetPersistentEventCount(); i++)
                            if (ReferenceEquals(enter.GetPersistentTarget(i), cd) && enter.GetPersistentMethodName(i) == "PlayCinematicSequence") wired = true;
                    if (!wired) yield return ("CUTSCENE_INTRO", $"Intro '{cd.name}' isn't played by the mission's first stage (the waves were regenerated?). Press Build in the Cutscene Kit.", cd);
                    if (bind > 0 && cd.GetComponent(T("CinematicToEncounterTrigger") ?? typeof(Transform)) == null)
                        yield return ("CUTSCENE_ENEMIES_STUCK", $"Intro '{cd.name}' spawns enemies but doesn't hand them to wave 1: they'd stand frozen after it. Press Build in the Cutscene Kit.", cd);
                }
                else if (bind > 0)
                {
                    var trigType = T("CinematicToEncounterTrigger");
                    var trig = trigType != null ? cd.GetComponent(trigType) : null;
                    var done = WaveKit.GetEvent(cd, "onCompletion");
                    bool handed = false;
                    if (trig != null && done != null)
                        for (int i = 0; i < done.GetPersistentEventCount(); i++)
                            if (ReferenceEquals(done.GetPersistentTarget(i), trig)) handed = true;
                    if (!handed) yield return ("CUTSCENE_ENEMIES_STUCK", $"Cutscene '{cd.name}' spawns enemies but never hands them to an encounter (Cinematic To Encounter Trigger on its On Completion): they'd stand frozen after it.", cd);
                }
            }
        }
    }
}
