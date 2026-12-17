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
    /// A before-wave cutscene (<see cref="CutsceneSpec.intro"/>, <see cref="CutsceneSpec.wave"/>; wave 1 = the intro) plays
    /// when that wave's stage starts, instead of the stage switching the wave on, and when it ends the wave starts. With
    /// enemies from the wave the cutscene spawns the wave's enemies and hands them to it when it ends
    /// (CinematicToEncounterTrigger, as the game's levels do), so they walk in during the cutscene and then fight. The Wave
    /// Kit calls <see cref="RebuildIntros"/> after it regenerates the waves.
    /// </summary>
    public static partial class CutsceneKit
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

        /// <summary>
        /// A new time-trial cutscene: before the race it sits on the car's start line with a flight along the track;
        /// at the finish it sits on the finish line, facing on, with shots around the car.
        /// </summary>
        public static Component CreateRace(Scene scene, CutsceneSpec.RaceMoment moment)
        {
            var track = FindRaceTrack(scene);
            if (track == null || moment == CutsceneSpec.RaceMoment.None) return null;
            var gates = Checkpoints(track);
            var start = FindCarStart(scene);
            bool intro = moment == CutsceneSpec.RaceMoment.BeforeTheRace;
            Transform at = intro ? start : gates.Count > 0 ? gates[gates.Count - 1] : start;
            var cd = Create(scene, intro ? "Race Intro" : "Race Finish", at != null ? at.position : Vector3.zero, at != null ? at.rotation : Quaternion.identity, false);
            if (cd == null) return null;
            var spec = SpecOf(cd);
            spec.race = moment;
            spec.intro = false;
            spec.handOver = false;
            spec.enemies.Clear();
            if (intro) TrackFlyover(spec, scene);
            else AroundTheCar(spec, cd.transform);

            EditorUtility.SetDirty(spec);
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

            // ---- a time trial's intro or finish: the player stays in the car, no enemies, wired into the race track
            var raceTrack = spec.race != CutsceneSpec.RaceMoment.None ? FindRaceTrack(go.scene) : null;
            bool racing = raceTrack != null;
            if (spec.race != CutsceneSpec.RaceMoment.None && !racing)
                r.errors.Add("The scene has no race track (Blackwood Mod SDK > Race Kit): a race cutscene has nothing to play it. Set Race to None, or add the track first.");
            if (racing && spec.enemies.Count > 0) r.notes.Add("A race cutscene has no enemies: the enemy list is left out.");
            if (racing && (spec.PlayerActs || !string.IsNullOrEmpty(spec.playerClip) || spec.playerCustomClip != null)) r.notes.Add("The player stays in the car in a race cutscene: the player animation is left out.");

            // ---- before a wave: that wave's enemies, before anything that uses spec.enemies
            int waveNo = spec.BeforeWave;
            Component wave1 = null;
            GameObject wave1Go = null;
            Component mission = null;
            if (waveNo > 0)
            {
                mission = FindMission(go.scene);
                int count = mission != null ? StageCount(mission) : 0;
                wave1Go = mission != null ? WaveAt(mission, waveNo - 1) : null;
                wave1 = wave1Go != null ? wave1Go.GetComponent(T("bw_Encounter_Coordinator")) : null;
                if (count == 0) r.errors.Add("No waves in the scene to play the cutscene before. Generate them with the Wave Kit first.");
                else if (waveNo > count) r.errors.Add($"The mission has {count} waves: there's no wave {waveNo} to play the cutscene before.");
                else if (wave1 == null) r.errors.Add($"Wave {waveNo}'s stage doesn't switch a wave on. Regenerate the waves with the Wave Kit.");
                else if (spec.enemiesFromWave1)
                {
                    if (Repeats(wave1)) { r.errors.Add($"Wave {waveNo} is the endless wave: it can't take the cutscene's enemies (it spawns a fresh wave on every repeat). Turn off Enemies From The Wave, or play it before an earlier wave."); spec.enemies.Clear(); }
                    else SyncEnemiesWithWave(spec, wave1, go.transform);
                }
            }

            // ---- made by hand in the Timeline: set up and wired, its tracks left alone
            if (spec.handMade) return BuildHandMade(cd, spec, pd, tl, waveNo, mission, wave1Go, wave1, racing, r, log);

            // the stand-ins sit on tracks about to be remade: off now, back on the new tracks at the end
            bool standIns = CutsceneStandIns.IsShowing(cd);
            if (standIns) CutsceneStandIns.Hide(cd);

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
            // (the player stands at the cutscene's spot only when the cutscene places them there: in an intro, which sits on
            // the Player Start, or with a player animation. Later in the mission, without one, they stay wherever they are.)
            var playerClip = racing || spec.PlayerActs ? null : GameClip(spec.playerClip) ?? spec.playerCustomClip;
            var acting = !racing && spec.PlayerActs ? PlanPlayer(spec, go.transform, total, r) : null;
            bool playerAtSpot = waveNo <= 1 || playerClip != null || acting != null;
            // in a race the last shot lands on the car camera instead (the game's on-foot hand-over isn't used)
            bool endOnGame = spec.endOnPlayerCamera && spec.shots.Count > 0 && (racing || (spec.handOver && playerAtSpot));
            if (!racing && spec.handOver && spec.endOnPlayerCamera && !playerAtSpot)
                r.notes.Add("The player isn't moved to the cutscene (no player animation), so the last shot can't end on the game camera: gameplay cuts back from it.");
            // where the player is when gameplay comes back: the cutscene's spot, or where their last step ends
            Vector3 playerEnd = acting != null ? acting.endPos : go.transform.position;
            // the shots as built: a copy, so the game-camera end below stays out of the plan (a shot added later would
            // otherwise keep that end as its own, gliding to behind the player)
            var shots = spec.shots.Select(CopyShot).ToList();
            if (endOnGame && racing)
            {
                var last = shots[shots.Count - 1];
                var (carPos, carYaw) = RaceCarPose(spec, go.transform);
                last.toPos = CarCameraPosition(carPos, carYaw);
                last.toRot = Quaternion.Euler(CarCameraPitch, carYaw, 0);
            }
            else if (endOnGame)
            {
                var last = shots[shots.Count - 1];
                // an acting player ends facing their own way: the game camera sits behind them, so the shot ends there
                float yaw = acting != null ? acting.endRot.eulerAngles.y : last.toRot.eulerAngles.y;
                last.toPos = playerEnd + Quaternion.Euler(0, yaw, 0) * GameCameraOffset;
                last.toRot = Quaternion.Euler(GameCameraPitch, yaw, 0);
            }

            // ---- camera shots
            var camRoot = NewChild(go.transform, "Cameras").transform;
            var camTrack = tl.CreateTrack<CinemachineTrack>(null, "cameraTrack");
            // each fade (the fade-in, each cut through black) is its own envelope; where they overlap the darker wins
            var fades = new List<(float time, float alpha)[]>();
            if (spec.fadeIn) fades.Add(new (float, float)[] { (0, 1), (0.25f, 1), (1.2f, 0) });
            float t0 = 0;
            for (int i = 0; i < shots.Count; i++)
            {
                var s = shots[i];
                float dur = Mathf.Max(0.1f, s.duration);
                float blend = 0;
                if (i > 0)
                {
                    var prev = shots[i - 1];
                    float room = Mathf.Min(dur, Mathf.Max(0.1f, prev.duration));
                    switch (TransitionOf(prev, s))
                    {
                        case CutsceneSpec.Transition.Blend:
                            blend = Mathf.Min(s.blend > 0 ? s.blend : 1f, room * 0.9f);
                            break;
                        case CutsceneSpec.Transition.Fade:
                            // a cut hidden in a dip to black: down before it, up after it
                            float half = Mathf.Min(s.blend > 0 ? s.blend : 0.8f, room) / 2;
                            fades.Add(new (float, float)[] { (t0 - half, 0), (t0 - 0.04f, 1), (t0 + 0.04f, 1), (t0 + half, 0) });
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
                bool lastShot = i == shots.Count - 1;
                var clip = CameraMove(camRoot, s, shot.duration, i == 0, lastShot,
                    Mathf.Clamp(s.fov, 5, 120), lastShot && endOnGame ? (racing ? CarCameraFov : GameCameraFov) : Mathf.Clamp(s.fov, 5, 120));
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
            if (fades.Count > 0) Fade(go, tl, pd, fades, total);

            // ---- camera hand-over (the game's BW_CameraRotationUpdateEntity, as in its cutscene template): the player's
            // camera, and the player if wanted, turn to the last shot's view, at the start (the player faces that way during
            // the cutscene, unseen behind the first shots) and again at the end, so gameplay picks up where the last shot looks
            if (spec.handOver && spec.shots.Count > 0 && !racing)
            {
                var hoType = T("BW_CameraRotationUpdateEntity");
                if (hoType == null) r.notes.Add("This SDK's game scripts have no BW_CameraRotationUpdateEntity: the player's camera isn't turned at the end. Update the SDK.");
                else
                {
                    var last = shots[shots.Count - 1];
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

            // ---- player: the game's AttackerTrack (one animation, or the player's steps), or no track (gameplay pose, gun out)
            if (acting != null) PlayerTracks(go, tl, pd, acting, total, r);
            else if (playerClip != null)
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
            Vector3 face = playerEnd;
            var enemyList = racing ? new List<CutsceneSpec.Enemy>() : spec.enemies;
            for (int i = 0; i < enemyList.Count; i++)
            {
                var e = enemyList[i];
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

            var res = Finish(cd, spec, pd, tl, props, poolType, total, waveNo, mission, wave1Go, wave1, racing, r, log);
            if (standIns) CutsceneStandIns.Show(cd);
            if (CutscenePreviewCamera.IsShowing(cd)) CutscenePreviewCamera.Show(cd);   // the camera track was remade
            return res;
        }

        // the game component's settings and the wiring into the mission or race: the same for a kit-built and a hand-made cutscene
        static Result Finish(Component cd, CutsceneSpec spec, PlayableDirector pd, TimelineAsset tl, List<UnityEngine.Object> props, int poolType, float total,
                             int waveNo, Component mission, GameObject wave1Go, Component wave1, bool racing, Result r, List<string> log)
        {
            var go = cd.gameObject;
            // ---- the game component
            int n = props.Count;
            int pt = poolType;
            float skipTo = spec.skippable ? Mathf.Max(0.1f, total - 0.25f) : -1f;
            WaveKit.Set(cd, "_directorScript", p => p.objectReferenceValue = pd);
            // a race cutscene runs without the player (the game's race player keeps them seated in the car), and the
            // finish is moved onto the car where it stopped
            bool withPlayer = !racing, ontoCar = racing && spec.race == CutsceneSpec.RaceMoment.AtTheFinish;
            WaveKit.Set(cd, "includesPlayer", p => p.boolValue = withPlayer);
            WaveKit.Set(cd, "repositionToPlayer", p => p.boolValue = ontoCar);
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

            // ---- wiring into the wave's stage (and out of any other stage it played in before)
            if (waveNo > 0 && wave1 != null && mission != null) { UnwireIntro(cd, waveNo - 1); WireIntro(cd, spec, mission, waveNo - 1, wave1Go, wave1, n > 0, r); }
            else if (waveNo == 0) UnwireIntro(cd);
            else
            {
                // its wave is gone (fewer waves after a regenerate): drop the calls to the deleted wave objects
                var doneEv = WaveKit.GetEvent(cd, "onCompletion");
                if (doneEv != null) RemoveCalls(doneEv, (t, m) => t == null);
            }
            // ---- into the race track's intro or finish slot (and out of it when it's no longer a race cutscene)
            WireRace(cd, racing ? spec.race : CutsceneSpec.RaceMoment.None, r);
            // ---- after the last wave, or when the player walks into its area
            WireOutro(cd, spec.AfterLastWave, r);
            WireArea(cd, spec.OnArea, r);

            pd.playableAsset = tl;
            pd.RebuildGraph();
            // Build remade the tracks: an open Timeline window still holds the old ones and throws every frame until told
            UnityEditor.Timeline.TimelineEditor.Refresh(UnityEditor.Timeline.RefreshReason.ContentsAddedOrRemoved);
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

        /// <summary>After the Wave Kit regenerated the waves: rebuild every before-wave cutscene, so it plays before the new wave.</summary>
        public static List<string> RebuildIntros(Scene scene)
        {
            var log = new List<string>();
            foreach (var cd in InScene(scene))
            {
                var spec = SpecOf(cd);
                if (spec == null || !(spec.intro || spec.outro)) continue;
                var r = Build(cd, spec);
                log.Add($"{cd.name}: rebuilt for the new waves" + (r.errors.Count > 0 ? " (" + string.Join(" ", r.errors) + ")" : ""));
            }
            return log;
        }

        // ------------------------------------------------------------------ pieces

        static CutsceneSpec.Shot CopyShot(CutsceneSpec.Shot s) => new CutsceneSpec.Shot
        {
            name = s.name, fromPos = s.fromPos, fromRot = s.fromRot, toPos = s.toPos, toRot = s.toRot,
            fov = s.fov, duration = s.duration, transition = s.transition, blend = s.blend,
        };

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
        static void Fade(GameObject go, TimelineAsset tl, PlayableDirector pd, List<(float time, float alpha)[]> fades, float total)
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
            // one envelope's black at a moment: straight lines between its keys, clear outside them
            float At((float time, float alpha)[] f, float t)
            {
                if (t < f[0].time || t > f[f.Length - 1].time) return 0;
                for (int k = 1; k < f.Length; k++)
                    if (t <= f[k].time) return f[k].time - f[k - 1].time < 1e-4f ? Mathf.Max(f[k].alpha, f[k - 1].alpha) : Mathf.Lerp(f[k - 1].alpha, f[k].alpha, (t - f[k - 1].time) / (f[k].time - f[k - 1].time));
                return f[f.Length - 1].alpha;
            }
            // keys at every envelope's corners, and closely spaced where two envelopes overlap: the darkest there
            var times = fades.SelectMany(f => f.Select(k => k.time)).ToList();
            for (int a = 0; a < fades.Count; a++)
                for (int b = a + 1; b < fades.Count; b++)
                {
                    float lo = Mathf.Max(fades[a][0].time, fades[b][0].time), hi = Mathf.Min(fades[a][fades[a].Length - 1].time, fades[b][fades[b].Length - 1].time);
                    for (float t = lo; t < hi; t += 0.05f) times.Add(t);
                }
            foreach (var t in times.Select(t => Mathf.Round(Mathf.Clamp(t, 0, total) * 1000f) / 1000f).Distinct().OrderBy(t => t))
                curve.AddKey(t, fades.Max(f => At(f, t)));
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
            var walk = GameClip(e.walk) ?? (string.IsNullOrEmpty(e.walk) ? e.customWalk : null);
            var action = GameClip(e.action) ?? (string.IsNullOrEmpty(e.action) ? e.customAction : null);
            if (walk != null && walk == e.customWalk && !walk.humanMotion) r.errors.Add($"Enemy {i + 1}: '{walk.name}' isn't a humanoid clip (set its model's Rig to Humanoid).");
            if (action != null && action == e.customAction && !action.humanMotion) r.errors.Add($"Enemy {i + 1}: '{action.name}' isn't a humanoid clip (set its model's Rig to Humanoid).");
            Vector3 flat = e.to - e.from; flat.y = 0;
            float dist = flat.magnitude;
            float start = Mathf.Clamp(e.start, 0, total);
            Vector3 endPos = e.from;
            Quaternion heading = dist > 0.05f ? Quaternion.LookRotation(flat) : Quaternion.LookRotation(Flat(face - e.from));
            TimelineClip first = null, last = null;

            if (walk != null && dist > 0.2f && walk == e.customWalk && new Vector2(walk.averageSpeed.x, walk.averageSpeed.z).magnitude < 0.1f)
                r.notes.Add($"Enemy {i + 1}: your walk '{walk.name}' doesn't move (no root motion, or Bake Into Pose on): the enemy walks on the spot and stays at its start mark.");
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
            else if (last != null && last.end < total - 0.05)
            {
                // no action after the walk: stand on the mark (held, the walk would freeze mid-stride)
                var idle = GameClip("enemy_rifle_idle") ?? GameClip("enemy_combat_idle");
                if (idle != null)
                {
                    var c = track.CreateClip(idle);
                    c.start = last.end; c.duration = total - last.end;
                    var a = (AnimationPlayableAsset)c.asset;
                    a.position = endPos;
                    a.rotation = e.faceCamera || e.facePlayer ? Quaternion.LookRotation(Flat(face - endPos)) : heading;
                    last = c;
                }
            }

            if (first != null) SetExtrapolation(first, TimelineClip.ClipExtrapolation.Hold, first == last ? TimelineClip.ClipExtrapolation.Hold : TimelineClip.ClipExtrapolation.None);
            if (last != null && last != first) SetExtrapolation(last, TimelineClip.ClipExtrapolation.None, TimelineClip.ClipExtrapolation.Hold);
            if (first == null) r.errors.Add($"Enemy {i + 1} has no animation: pick a walk or an action.");
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v.sqrMagnitude < 1e-4f ? Vector3.forward : v; }

        // ------------------------------------------------------------------ the player as an actor

        public class PlayerPart
        {
            public AnimationClip clip;
            public double start, duration;
            public Vector3 pos;          // world
            public Quaternion rot;       // world
            public bool hideGun, walks;
        }

        public class PlayerPlan
        {
            public List<PlayerPart> parts = new List<PlayerPart>();
            public Vector3 endPos;
            public Quaternion endRot;
        }

        /// <summary>The player's steps laid out one after another from the cutscene's spot: where each starts, which way it
        /// faces, how long it plays, and where the player ends up (they stay there when gameplay comes back).</summary>
        public static PlayerPlan PlanPlayer(CutsceneSpec spec, Transform root, float total, Result r)
        {
            var plan = new PlayerPlan();
            Vector3 pos = root.position;
            Quaternion rot = Quaternion.Euler(0, root.eulerAngles.y, 0);
            double t = 0;
            for (int i = 0; i < spec.playerSteps.Count; i++)
            {
                var s = spec.playerSteps[i];
                var clip = GameClip(s.clip) ?? s.customClip;
                if (clip == null)
                {
                    if (!string.IsNullOrEmpty(s.clip)) r?.errors.Add($"Player step {i + 1}: no game animation '{s.clip}' in this SDK.");
                    else r?.errors.Add($"Player step {i + 1} has no animation.");
                    continue;
                }
                if (t >= total - 0.05) { r?.notes.Add($"Player step {i + 1} starts after the cutscene ends ({t:0.0} s of {total:0.0} s): make the shots longer or the steps shorter."); break; }
                Vector3 flat = s.to - pos; flat.y = 0;
                float dist = flat.magnitude;
                var speed = new Vector2(clip.averageSpeed.x, clip.averageSpeed.z).magnitude;
                var part = new PlayerPart { clip = clip, start = t, hideGun = s.hideGun, pos = pos };
                if (speed > 0.3f && dist > 0.2f)
                {
                    // a moving animation: straight to the mark at the clip's own speed (the timeline doesn't steer)
                    part.walks = true;
                    part.rot = Quaternion.LookRotation(flat);
                    part.duration = dist / speed;
                    var up = Vector3.up;
                    if (Physics.CapsuleCast(pos + up * 0.5f, pos + up * 1.5f, 0.3f, flat.normalized, out var hit, dist, ~0, QueryTriggerInteraction.Ignore))
                        r?.notes.Add($"Player step {i + 1} walks into '{hit.collider.name}' {hit.distance:0.0} m along: move its mark so the line is clear.");
                    pos = pos + part.rot * (clip.averageSpeed * (float)part.duration);
                    pos.y = s.to.y;
                    rot = part.rot;
                }
                else
                {
                    if (dist > 0.2f) rot = Quaternion.LookRotation(flat);
                    part.rot = rot;
                    part.duration = Mathf.Max(0.1f, s.duration);
                    // a standing clip's own drift (an idle sways a little) is where it leaves the player
                    pos = pos + rot * (clip.averageSpeed * (float)part.duration);
                }
                if (part.start + part.duration > total + 0.01)
                {
                    r?.notes.Add($"Player step {i + 1} is cut off when the cutscene ends ({part.start + part.duration:0.0} s of {total:0.0} s).");
                    part.duration = total - part.start;
                    // gameplay picks up where the cut-off step leaves the player, not where it would have ended
                    pos = part.pos + part.rot * (clip.averageSpeed * (float)part.duration);
                    if (part.walks) pos.y = s.to.y;
                }
                plan.parts.Add(part);
                t = part.start + part.duration;
            }
            plan.endPos = pos;
            plan.endRot = rot;
            return plan;
        }

        public const string GunHideSignal = "Player Gun Hide", GunShowSignal = "Player Gun Show";

        // AttackerTrack clips in the cutscene's space (the player is parented to it while it plays), and the guns hidden or
        // shown by the game's own signals (CinematicDirector.signal_WeaponHide / signal_WeaponUnHide through a SignalReceiver)
        static void PlayerTracks(GameObject go, TimelineAsset tl, PlayableDirector pd, PlayerPlan plan, float total, Result r)
        {
            if (plan.parts.Count == 0) return;
            var root = go.transform;
            var at = tl.CreateTrack<AnimationTrack>(null, "AttackerTrack");
            at.trackOffset = TrackOffset.ApplyTransformOffsets;
            // the last step holds to the end of the cutscene; a walk held on would keep walking past its mark, so a walk
            // that arrives early is followed by the player standing (idle) on the mark until gameplay comes back
            var parts = new List<PlayerPart>(plan.parts);
            var final = parts[parts.Count - 1];
            var idle = GameClip("player_idle");
            if (final.walks && idle != null && final.start + final.duration < total - 0.05)
                parts.Add(new PlayerPart { clip = idle, start = final.start + final.duration, duration = total - (final.start + final.duration), pos = plan.endPos, rot = plan.endRot, hideGun = final.hideGun });
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                var c = at.CreateClip(part.clip);
                c.start = part.start;
                bool last = i == parts.Count - 1;
                c.duration = last ? Math.Max(0.1, total - part.start) : part.duration;   // the last step holds to the end
                c.displayName = part.clip.name;
                var a = (AnimationPlayableAsset)c.asset;
                a.position = root.InverseTransformPoint(part.pos);
                a.rotation = Quaternion.Inverse(root.rotation) * part.rot;
                // a short crossfade into the next step, so the body doesn't pop from one pose to the next: this clip runs
                // on under the next one's start (the next one still starts where the plan puts it)
                double blend = last ? 0 : Math.Min(0.25, Math.Min(part.duration, parts[i + 1].duration) / 2);
                c.duration += blend;
                if (blend > 0) c.blendOutDuration = blend;
                SetExtrapolation(c, i == 0 ? TimelineClip.ClipExtrapolation.Hold : TimelineClip.ClipExtrapolation.None,
                    last ? TimelineClip.ClipExtrapolation.Hold : TimelineClip.ClipExtrapolation.None);
            }
            var clips = at.GetClips().OrderBy(c => c.start).ToList();
            for (int i = 1; i < clips.Count; i++) clips[i].blendInDuration = Math.Max(0, clips[i - 1].end - clips[i].start);

            // ---- guns
            if (!plan.parts.Any(p => p.hideGun)) return;
            var folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(tl)).Replace('\\', '/');
            var hide = SignalAt(folder, GunHideSignal);
            var show = SignalAt(folder, GunShowSignal);
            var receiver = go.GetComponent<SignalReceiver>() ?? Undo.AddComponent<SignalReceiver>(go);
            var cd = Director(go);
            foreach (var sig in new[] { hide, show })
            {
                int k = receiver.GetRegisteredSignals().ToList().IndexOf(sig);
                if (k >= 0) receiver.RemoveAtIndex(k);
            }
            var onHide = new UnityEvent();
            UnityEventTools.AddBoolPersistentListener(onHide, (UnityAction<bool>)Delegate.CreateDelegate(typeof(UnityAction<bool>), cd, "signal_WeaponHide"), false);
            receiver.AddReaction(hide, onHide);
            var onShow = new UnityEvent();
            UnityEventTools.AddVoidPersistentListener(onShow, WaveKit.VoidAction(cd, "signal_WeaponUnHide"));
            receiver.AddReaction(show, onShow);
            EditorUtility.SetDirty(receiver);

            var track = tl.CreateTrack<SignalTrack>(null, "Player Gun");
            pd.SetGenericBinding(track, receiver);
            void Emit(double time, SignalAsset sig)
            {
                var m = track.CreateMarker<SignalEmitter>(time);
                m.asset = sig; m.retroactive = true; m.emitOnce = true;   // fires even when a skip jumps past it
            }
            bool hidden = false;
            foreach (var part in plan.parts)
            {
                if (part.hideGun != hidden) Emit(Math.Max(0.02, part.start), part.hideGun ? hide : show);
                hidden = part.hideGun;
            }
            // always back for gameplay: after the skip point (the skip lands 0.25 s before the end)
            if (hidden) Emit(Math.Max(0.05, total - 0.12), show);
            r.notes.Add("The player's guns are hidden for some steps and come back at the end.");
        }

        static SignalAsset SignalAt(string folder, string name)
        {
            var path = $"{folder}/{name}.signal";
            var sig = AssetDatabase.LoadAssetAtPath<SignalAsset>(path);
            if (sig != null) return sig;
            sig = ScriptableObject.CreateInstance<SignalAsset>();
            AssetDatabase.CreateAsset(sig, path);
            return sig;
        }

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

        // ------------------------------------------------------------------ time trials

        // the game's car camera at rest (BW_CarCamera_script on the player car: distance, pitch, field of view, and the
        // car's CameraTarget it looks from), so a race intro's last shot ends where driving picks up
        public const float CarCameraDistance = 6.14f, CarCameraPitch = 5.59f, CarCameraFov = 55.6f, CarCameraAnchor = 1.5f;

        public static Vector3 CarCameraPosition(Vector3 car, float yaw) =>
            car + Vector3.up * CarCameraAnchor + Quaternion.Euler(CarCameraPitch, yaw, 0) * Vector3.back * CarCameraDistance;

        public static Component FindRaceTrack(Scene scene)
        {
            var t = T("BW_RaceTrack");
            if (t == null || !scene.IsValid()) return null;
            return scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren(t, true)).FirstOrDefault();
        }

        public static Transform FindCarStart(Scene scene)
        {
            var t = T("BW_RaceCarStart");
            if (t == null || !scene.IsValid()) return null;
            return scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren(t, true)).FirstOrDefault()?.transform;
        }

        /// <summary>The checkpoints of a race track in driving order (the last is the finish).</summary>
        public static List<Transform> Checkpoints(Component track)
        {
            var list = track != null ? track.GetType().GetField("checkpoints")?.GetValue(track) as System.Collections.IList : null;
            var r = new List<Transform>();
            if (list != null) foreach (var c in list) if (c is Component comp && comp != null) r.Add(comp.transform);
            return r;
        }

        // where the car is when the cutscene ends: on the start line (intro; the game puts the wheels on the road under
        // the marker), or the cutscene's own spot (the finish is moved onto the car at run time)
        static (Vector3 pos, float yaw) RaceCarPose(CutsceneSpec spec, Transform cutscene)
        {
            if (spec.race == CutsceneSpec.RaceMoment.BeforeTheRace)
            {
                var start = FindCarStart(cutscene.gameObject.scene);
                if (start != null)
                {
                    var p = start.position;
                    if (Physics.Raycast(p + Vector3.up * 2, Vector3.down, out var hit, 10, ~0, QueryTriggerInteraction.Ignore)) p = hit.point;
                    return (p, start.eulerAngles.y);
                }
            }
            return (cutscene.position, cutscene.eulerAngles.y);
        }

        static void WireRace(Component cd, CutsceneSpec.RaceMoment moment, Result r)
        {
            var track = FindRaceTrack(cd.gameObject.scene);
            if (track == null) return;
            var so = new SerializedObject(track);
            var intro = so.FindProperty("introCutscene");
            var finish = so.FindProperty("finishCutscene");
            if (intro == null || finish == null)
            {
                if (moment != CutsceneSpec.RaceMoment.None) r.errors.Add("This SDK's game scripts have no race cutscenes (BW_RaceTrack.introCutscene). Update the SDK.");
                return;
            }
            var want = moment == CutsceneSpec.RaceMoment.BeforeTheRace ? intro : moment == CutsceneSpec.RaceMoment.AtTheFinish ? finish : null;
            foreach (var slot in new[] { intro, finish })
            {
                if (slot == want) continue;
                if (slot.objectReferenceValue == cd) slot.objectReferenceValue = null;   // moved, or no longer a race cutscene
            }
            if (want != null)
            {
                var other = want.objectReferenceValue as Component;
                if (other != null && other != cd)
                {
                    r.errors.Add($"Cutscene '{other.name}' already plays {(want == intro ? "before the race" : "at the finish")}: pick the other moment for this one, or set that one's Race to None and build it first.");
                    so.ApplyModifiedProperties();
                    return;
                }
                want.objectReferenceValue = cd;
                r.notes.Add(want == intro ? "Plays once the player is in the car; the countdown starts when it ends." : "Plays when the car crosses the finish line, moved onto the car; the results come when it ends.");
            }
            so.ApplyModifiedProperties();
        }

        /// <summary>
        /// Shots for a race intro: a flight along the track (a few checkpoints, high up, looking down the road) and a
        /// last shot onto the car on the start line that ends on the car camera.
        /// </summary>
        public static void TrackFlyover(CutsceneSpec spec, Scene scene, int stops = 4)
        {
            var track = FindRaceTrack(scene);
            var start = FindCarStart(scene);
            var gates = Checkpoints(track);
            var points = new List<Transform>();
            if (start != null) points.Add(start);
            points.AddRange(gates);
            spec.shots.Clear();
            if (points.Count >= 2)
            {
                int n = Mathf.Clamp(stops, 1, points.Count - 1);
                for (int k = 0; k < n; k++)
                {
                    int i = Mathf.Clamp(Mathf.RoundToInt((k + 0.5f) * (points.Count - 1) / n), 0, points.Count - 2);
                    var a = points[i].position;
                    var b = points[i + 1].position;
                    var dir = Flat(b - a).normalized;
                    float len = Mathf.Min(Vector3.Distance(a, b), 120f);
                    spec.shots.Add(new CutsceneSpec.Shot
                    {
                        name = "Track " + (k + 1),
                        fromPos = a - dir * 25 + Vector3.up * 22, fromRot = Quaternion.LookRotation(a + dir * 45 - (a - dir * 25 + Vector3.up * 22)),
                        toPos = a + dir * (len * 0.35f) + Vector3.up * 16, toRot = Quaternion.LookRotation(a + dir * (len * 0.35f + 70) - (a + dir * (len * 0.35f) + Vector3.up * 16)),
                        duration = 3.5f, fov = 50,
                    });
                }
            }
            if (start != null)
            {
                // round the front of the car to behind it; the build sets where it ends (the car camera)
                var p = start.position;
                var rot = Quaternion.Euler(0, start.eulerAngles.y, 0);
                var from = p + rot * new Vector3(4.5f, 1.6f, 7.5f);
                spec.shots.Add(new CutsceneSpec.Shot
                {
                    name = "Start Line", fromPos = from, fromRot = Quaternion.LookRotation(p + Vector3.up * 0.8f - from),
                    toPos = CarCameraPosition(p, start.eulerAngles.y), toRot = Quaternion.Euler(CarCameraPitch, start.eulerAngles.y, 0),
                    duration = 4f, fov = 45, transition = CutsceneSpec.Transition.Fade,
                });
            }
            spec.endOnPlayerCamera = true;
        }

        /// <summary>
        /// Shots for a race finish, around the cutscene's spot (the game moves it onto the car where it stopped, facing
        /// the way the car faces): front three-quarter, low side, and a slow pull up and away.
        /// </summary>
        public static void AroundTheCar(CutsceneSpec spec, Transform cutscene)
        {
            var p = cutscene.position;
            var rot = Quaternion.Euler(0, cutscene.eulerAngles.y, 0);
            Vector3 W(float x, float y, float z) => p + rot * new Vector3(x, y, z);
            CutsceneSpec.Shot S(string name, Vector3 a, Vector3 la, Vector3 b, Vector3 lb, float d, float fov) =>
                new CutsceneSpec.Shot { name = name, fromPos = a, fromRot = Quaternion.LookRotation(la - a), toPos = b, toRot = Quaternion.LookRotation(lb - b), duration = d, fov = fov };
            spec.shots.Clear();
            spec.shots.Add(S("Front", W(3.2f, 1.0f, 5.5f), W(0, 0.8f, 0), W(1.2f, 0.9f, 6.0f), W(0, 0.8f, 0), 3f, 40));
            spec.shots.Add(S("Side", W(-4.5f, 0.5f, 1.5f), W(0, 0.7f, 0.5f), W(-4.5f, 0.5f, -1.5f), W(0, 0.7f, -0.5f), 2.5f, 38));
            spec.shots.Add(S("Pull Away", W(-2.0f, 2.0f, -5.0f), W(0, 0.8f, 0), W(-4.0f, 9.0f, -12.0f), W(0, 0.5f, 2), 3.5f, 45));
            spec.endOnPlayerCamera = false;   // the results come next, not driving
        }

        // ------------------------------------------------------------------ intro wiring

        public static Component FindMission(Scene scene)
        {
            var t = T("BW_MissionCoordinator");
            if (t == null || !scene.IsValid()) return null;
            return scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren(t, true)).FirstOrDefault();
        }

        static UnityEvent StageEvent(Component mission, int index, string field)
        {
            var stages = mission.GetType().GetField("_stages", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(mission) as System.Collections.IList;
            if (stages == null || stages.Count <= index) return null;
            var stage = stages[index];
            return stage.GetType().GetField(field)?.GetValue(stage) as UnityEvent;
        }

        public static int StageCount(Component mission) =>
            (mission.GetType().GetField("_stages", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(mission) as System.Collections.IList)?.Count ?? 0;

        /// <summary>Wave 1: the encounter object the first stage switches on (or the intro switches on at its end).</summary>
        public static GameObject FirstWave(Component mission) => WaveAt(mission, 0);

        /// <summary>The encounter object stage <paramref name="stage"/> (0-based) switches on, or its cutscene does at its end.</summary>
        public static GameObject WaveAt(Component mission, int stage)
        {
            var coordType = T("bw_Encounter_Coordinator");
            var exit = StageEvent(mission, stage, "OnExitStage");
            // the Wave Kit switches the wave off on its stage's exit, whatever plays it
            if (exit != null)
                for (int i = 0; i < exit.GetPersistentEventCount(); i++)
                    if (exit.GetPersistentTarget(i) is GameObject g && exit.GetPersistentMethodName(i) == "SetActive" && g.GetComponent(coordType) != null) return g;
            var enter = StageEvent(mission, stage, "OnEnterStage");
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

        static void WireIntro(Component cd, CutsceneSpec spec, Component mission, int stage, GameObject wave1Go, Component wave1, bool handOff, Result r)
        {
            var cdType = cd.GetType();
            int waveNo = stage + 1;
            var enter = StageEvent(mission, stage, "OnEnterStage");
            if (enter == null) { r.errors.Add($"The mission has no stage for wave {waveNo}."); return; }
            // one cutscene per wave: never take the stage from another one
            for (int i = 0; i < enter.GetPersistentEventCount(); i++)
                if (enter.GetPersistentTarget(i) is Component other && other != null && other != cd && other.GetType() == cdType && enter.GetPersistentMethodName(i) == "PlayCinematicSequence")
                {
                    r.errors.Add($"Cutscene '{other.name}' already plays before wave {waveNo}: pick another wave for this one, or untick Plays Before A Wave on that one and build it first.");
                    return;
                }
            Undo.RecordObject(mission, "Wire cutscene");
            // the wave's stage plays the cutscene instead of switching the wave on
            RemoveCalls(enter, (t, m) => (ReferenceEquals(t, wave1Go) && m == "SetActive") || ((t == null || ReferenceEquals(t, cd)) && m == "PlayCinematicSequence"));   // null: a deleted cutscene's call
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
                if (trigType == null) { r.errors.Add($"This SDK's game scripts have no CinematicToEncounterTrigger: the cutscene's enemies can't join wave {waveNo}. Update the SDK."); return; }
                if (trig == null) trig = Undo.AddComponent(cd.gameObject, trigType);
                WaveKit.Set(trig, "_cinematicScript", p => p.objectReferenceValue = cd);
                WaveKit.Set(trig, "_coordinator", p => p.objectReferenceValue = wave1);
                UnityEventTools.AddVoidPersistentListener(done, WaveKit.VoidAction(trig, "InitiateEncounter"));
                // the wave takes the cutscene's enemies instead of spawning its own
                WaveKit.Set(wave1, "playOnAWake", p => p.boolValue = false);
                r.notes.Add($"Wave {waveNo}'s {spec.enemies.Count} enemies walk in during the cutscene and fight when it ends.");
            }
            else
            {
                if (trig != null) Undo.DestroyObjectImmediate(trig);
                WaveKit.Set(wave1, "playOnAWake", p => p.boolValue = true);
            }
            EditorUtility.SetDirty(wave1);
            r.notes.Add(waveNo == 1 ? "Plays when the mission starts, before wave 1." : $"Plays when wave {waveNo - 1} is cleared, before wave {waveNo}.");
        }

        /// <summary>Takes the cutscene out of every wave stage that plays it (but <paramref name="keepStage"/>), putting
        /// back the stage's own switch-on of its wave.</summary>
        static void UnwireIntro(Component cd, int keepStage = -1)
        {
            var mission = FindMission(cd.gameObject.scene);
            if (mission == null) return;
            bool any = false;
            for (int s = 0, count = StageCount(mission); s < count; s++)
            {
                if (s == keepStage) continue;
                var enter = StageEvent(mission, s, "OnEnterStage");
                if (enter == null) continue;
                bool wired = false;
                for (int i = 0; i < enter.GetPersistentEventCount(); i++) if (ReferenceEquals(enter.GetPersistentTarget(i), cd)) wired = true;
                if (!wired) continue;
                if (!any) Undo.RecordObject(mission, "Unwire cutscene");
                any = true;
                var waveGo = WaveAt(mission, s);   // before the call goes: it may be the only pointer to the wave
                RemoveCalls(enter, (t, m) => ReferenceEquals(t, cd));
                if (waveGo != null)
                {
                    UnityAction<bool> setActive = waveGo.SetActive;
                    UnityEventTools.AddBoolPersistentListener(enter, setActive, true);
                    var coord = waveGo.GetComponent(T("bw_Encounter_Coordinator"));
                    if (coord != null) WaveKit.Set(coord, "playOnAWake", p => p.boolValue = true);
                }
            }
            if (!any) return;
            var done = WaveKit.GetEvent(cd, "onCompletion");
            if (done != null) RemoveCalls(done, (t, m) => t is GameObject || (t != null && t.GetType().Name == "CinematicToEncounterTrigger"));
            EditorUtility.SetDirty(mission);
        }

        /// <summary>Stages whose cutscene was deleted from the Hierarchy: they still call it (a missing object), and
        /// the wave it used to start never switches on.</summary>
        public static List<int> StagesWithDeletedCutscene(Scene scene)
        {
            var list = new List<int>();
            var mission = FindMission(scene);
            if (mission == null) return list;
            for (int s = 0, count = StageCount(mission); s < count; s++)
            {
                var enter = StageEvent(mission, s, "OnEnterStage");
                if (enter == null) continue;
                for (int i = 0; i < enter.GetPersistentEventCount(); i++)
                    if (enter.GetPersistentMethodName(i) == "PlayCinematicSequence" && enter.GetPersistentTarget(i) == null) { list.Add(s); break; }
            }
            return list;
        }

        /// <summary>Puts back the wave switch-on for every stage whose cutscene was deleted. Returns how many it fixed.</summary>
        public static int RepairDeletedCutscenes(Scene scene)
        {
            var stages = StagesWithDeletedCutscene(scene);
            if (stages.Count == 0) return 0;
            var mission = FindMission(scene);
            Undo.RecordObject(mission, "Repair deleted cutscene");
            foreach (var s in stages)
            {
                var enter = StageEvent(mission, s, "OnEnterStage");
                var waveGo = WaveAt(mission, s);
                RemoveCalls(enter, (t, m) => t == null && m == "PlayCinematicSequence");
                if (waveGo == null) continue;
                bool on = false;
                for (int i = 0; i < enter.GetPersistentEventCount(); i++)
                    if (ReferenceEquals(enter.GetPersistentTarget(i), waveGo) && enter.GetPersistentMethodName(i) == "SetActive") on = true;
                if (!on) { UnityAction<bool> setActive = waveGo.SetActive; UnityEventTools.AddBoolPersistentListener(enter, setActive, true); }
                var coord = waveGo.GetComponent(T("bw_Encounter_Coordinator"));
                if (coord != null) { WaveKit.Set(coord, "playOnAWake", p => p.boolValue = true); EditorUtility.SetDirty(coord); }
            }
            EditorUtility.SetDirty(mission);
            EditorSceneManager.MarkSceneDirty(scene);
            return stages.Count;
        }

        /// <summary>
        /// Deletes a cutscene properly: the wave it played before gets its own start back, the Timeline window lets go of
        /// it (it throws errors every frame on a deleted one), and its timeline and plan go to the Recycle Bin.
        /// </summary>
        public static void Delete(Component cd)
        {
            if (cd == null) return;
            var scene = cd.gameObject.scene;
            var pd = cd.GetComponent<PlayableDirector>();
            var tl = pd != null ? pd.playableAsset as TimelineAsset : null;
            var tlPath = tl != null ? AssetDatabase.GetAssetPath(tl) : null;
            var specPath = tl != null ? SpecPathFor(tl) : null;

            if (Selection.activeGameObject != null && Selection.activeGameObject.transform.IsChildOf(cd.transform)) Selection.activeGameObject = null;
            var tw = UnityEditor.Timeline.TimelineEditor.GetWindow();
            if (tw != null && (UnityEditor.Timeline.TimelineEditor.inspectedAsset == tl || UnityEditor.Timeline.TimelineEditor.inspectedDirector == pd)) tw.ClearTimeline();

            UnwireIntro(cd);
            var track = FindRaceTrack(scene);
            if (track != null)
            {
                var tso = new SerializedObject(track);
                foreach (var slot in new[] { "introCutscene", "finishCutscene" })
                {
                    var p = tso.FindProperty(slot);
                    if (p != null && p.objectReferenceValue == cd) p.objectReferenceValue = null;
                }
                tso.ApplyModifiedProperties();
            }
            Undo.DestroyObjectImmediate(cd.gameObject);
            RepairDeletedCutscenes(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            // only if no other cutscene uses them (a duplicated object shares its timeline)
            bool shared = tl != null && InScene(scene).Any(o => o.GetComponent<PlayableDirector>()?.playableAsset == tl);
            if (!shared)
            {
                if (!string.IsNullOrEmpty(specPath) && AssetDatabase.LoadMainAssetAtPath(specPath) != null) AssetDatabase.MoveAssetToTrash(specPath);
                if (!string.IsNullOrEmpty(tlPath)) AssetDatabase.MoveAssetToTrash(tlPath);
            }
        }

        /// <summary>How long the shots must run for everything in the plan to finish: the player's steps and the
        /// enemies' start times. 0 when the shots are long enough already.</summary>
        public static float MissingLength(CutsceneSpec spec, Transform root)
        {
            float need = 0;
            if (spec.PlayerActs)
            {
                var plan = PlanPlayer(spec, root, 9999f, null);
                if (plan.parts.Count > 0) { var last = plan.parts[plan.parts.Count - 1]; need = Mathf.Max(need, (float)(last.start + last.duration)); }
            }
            foreach (var e in spec.enemies) need = Mathf.Max(need, e.start + 1.5f);   // a moment to be seen after it appears
            if (!string.IsNullOrEmpty(spec.title)) need = Mathf.Max(need, spec.titleStart + spec.titleDuration);
            foreach (var l in spec.subtitles) if (!string.IsNullOrEmpty(l.text)) need = Mathf.Max(need, l.start + l.duration);
            return Mathf.Max(0, need - spec.Duration);
        }

        // ------------------------------------------------------------------ checks (validator)

        static bool OnlyInEditor(Transform t)
        {
            for (; t != null; t = t.parent) if (t.CompareTag("EditorOnly")) return true;
            return false;
        }

        public static IEnumerable<(string code, string message, UnityEngine.Object ctx)> Check(Scene scene)
        {
            var mission = FindMission(scene);
            foreach (var s in StagesWithDeletedCutscene(scene))
                yield return ("CUTSCENE_DELETED", $"The mission's stage {s + 1} plays a cutscene that was deleted, so wave {s + 1} never starts. Open the Cutscene Kit: it puts the wave's own start back.", mission);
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
                // a model the creator put on the player or an enemy track to animate against (like the game's missions do)
                // ships in the mod unless it's EditorOnly: it would stand in the level as a statue
                foreach (var t in tracks)
                {
                    if (!(t is AnimationTrack) || !(t.name == "AttackerTrack" || t.name.StartsWith("_GetXEnemy") || t.name.StartsWith("_GetYEnemy"))) continue;
                    if (pd.GetGenericBinding(t) is Component b && b != null && !OnlyInEditor(b.transform))
                        yield return ("CUTSCENE_PREVIEW_MODEL", $"Cutscene '{cd.name}': '{b.name}' is on its {t.name} track but isn't tagged EditorOnly, so it goes into the mod and stands in the level. Tag it EditorOnly (the game puts the real {(t.name == "AttackerTrack" ? "player" : "enemy")} on the track), or use Preview With Stand-ins.", cd);
                }
                foreach (var m in NotHumanoid(cd, tl)) yield return ("CUTSCENE_ANIM_NOT_HUMANOID", m, cd);
                var camTrack = tracks.FirstOrDefault(t => t is CinemachineTrack && t.name == "cameraTrack");
                if (camTrack != null && pd.GetGenericBinding(camTrack) is Component cb && cb != null && !OnlyInEditor(cb.transform))
                    yield return ("CUTSCENE_PREVIEW_CAMERA", $"Cutscene '{cd.name}': the camera '{cb.name}' is on its cameraTrack but isn't tagged EditorOnly, so it goes into the mod and renders in the level. Tag it EditorOnly (the game puts its own camera on the track), or use Preview Through The Cameras.", cd);
                if (spec != null && spec.AfterLastWave)
                {
                    int count = mission != null ? StageCount(mission) : 0;
                    var lastGo = count > 0 ? WaveAt(mission, count - 1) : null;
                    var done = lastGo != null ? WaveKit.GetEvent(lastGo.GetComponent(T("bw_Encounter_Coordinator")), "onCompletion") : null;
                    bool wired = false;
                    if (done != null)
                        for (int i = 0; i < done.GetPersistentEventCount(); i++)
                            if (ReferenceEquals(done.GetPersistentTarget(i), cd) && done.GetPersistentMethodName(i) == "PlayCinematicSequence") wired = true;
                    if (!wired) yield return ("CUTSCENE_OUTRO", $"Cutscene '{cd.name}' should play after the last wave, but the last wave doesn't play it (the waves were regenerated, or the last wave is endless). Press Build in the Cutscene Kit.", cd);
                }
                if (spec != null && spec.OnArea && cd.transform.Find(AreaName) == null)
                    yield return ("CUTSCENE_AREA", $"Cutscene '{cd.name}' should play when the player walks in, but it has no Trigger Area. Press Build in the Cutscene Kit.", cd);
                if (spec != null && spec.race != CutsceneSpec.RaceMoment.None)
                {
                    var track = FindRaceTrack(scene);
                    var slot = track != null ? new SerializedObject(track).FindProperty(spec.race == CutsceneSpec.RaceMoment.BeforeTheRace ? "introCutscene" : "finishCutscene") : null;
                    string when = spec.race == CutsceneSpec.RaceMoment.BeforeTheRace ? "before the race" : "at the finish";
                    if (track == null) yield return ("CUTSCENE_RACE", $"Cutscene '{cd.name}' plays {when}, but the scene has no race track.", cd);
                    else if (slot != null && slot.objectReferenceValue != cd)
                        yield return ("CUTSCENE_RACE", $"Cutscene '{cd.name}' plays {when}, but the race track doesn't point at it. Press Build in the Cutscene Kit.", cd);
                }
                else if (spec != null && spec.BeforeWave > 0)
                {
                    int w = spec.BeforeWave;
                    var enter = mission != null ? StageEvent(mission, w - 1, "OnEnterStage") : null;
                    bool wired = false;
                    if (enter != null)
                        for (int i = 0; i < enter.GetPersistentEventCount(); i++)
                            if (ReferenceEquals(enter.GetPersistentTarget(i), cd) && enter.GetPersistentMethodName(i) == "PlayCinematicSequence") wired = true;
                    int waves = mission != null ? StageCount(mission) : 0;
                    if (!wired) yield return ("CUTSCENE_INTRO", w > waves
                        ? $"Cutscene '{cd.name}' plays before wave {w}, but the mission has {waves} wave{(waves == 1 ? "" : "s")} now. In the Cutscene Kit set Before Wave to a wave from 1 to {waves} (or untick Plays Before A Wave), then press Build."
                        : w == 1
                        ? $"Intro '{cd.name}' isn't played by the mission's first stage (the waves were regenerated?). Press Build in the Cutscene Kit."
                        : $"Cutscene '{cd.name}' isn't played before wave {w} (the waves were regenerated?). Press Build in the Cutscene Kit.", cd);
                    if (bind > 0 && cd.GetComponent(T("CinematicToEncounterTrigger") ?? typeof(Transform)) == null)
                        yield return ("CUTSCENE_ENEMIES_STUCK", $"Cutscene '{cd.name}' spawns enemies but doesn't hand them to wave {w}: they'd stand frozen after it. Press Build in the Cutscene Kit.", cd);
                }
                else if (bind > 0 && !(spec != null && spec.AfterLastWave))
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
