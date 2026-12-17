using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Blackwood Mod SDK > Cutscene Kit: pick or make a cutscene, frame shots from the Scene view, place enemies by
    /// dragging their start and end marks in the Scene view, pick game animations, add a title and subtitle lines, Build.
    /// </summary>
    public class CutsceneKitWindow : EditorWindow
    {
        Component current;
        CutsceneSpec spec;
        SerializedObject so;
        Vector2 scroll;
        List<string> lastLog = new List<string>();
        bool showShots = true, showEnemies = true, showText = true;

        [MenuItem(CutsceneKit.WindowMenu, priority = 12)]
        public static void Open() => GetWindow<CutsceneKitWindow>("Cutscene Kit").Show();

        void OnEnable()
        {
            SceneView.duringSceneGui += OnSceneGUI; Selection.selectionChanged += PickFromSelection;
            EditorApplication.hierarchyChanged += RepairDeleted;
            PickFromSelection(); RepairDeleted();
        }
        void OnDisable() { SceneView.duringSceneGui -= OnSceneGUI; Selection.selectionChanged -= PickFromSelection; EditorApplication.hierarchyChanged -= RepairDeleted; }

        // a cutscene deleted straight from the Hierarchy leaves its wave with nothing to start it: put the wave's start back
        void RepairDeleted()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || CutsceneKit.FindMission(scene) == null) return;
            int n = CutsceneKit.RepairDeletedCutscenes(scene);
            if (n > 0) Debug.Log($"[Mod SDK] A deleted cutscene left {n} wave(s) with nothing to start them: the wave's own start is back. Save the scene.");
            if (current == null) { spec = null; so = null; }
        }

        void PickFromSelection()
        {
            var go = Selection.activeGameObject;
            var cd = go != null ? go.GetComponentInParent(System.Type.GetType("CinematicDirector, Assembly-CSharp") ?? typeof(PlayableDirector), true) : null;
            if (cd != null && cd.GetType().Name == "CinematicDirector") Select(cd);
            Repaint();
        }

        void Select(Component cd)
        {
            current = cd;
            spec = CutsceneKit.SpecOf(cd);
            so = spec != null ? new SerializedObject(spec) : null;
        }

        static bool GameClipOrCustom(CutsceneSpec spec) => !string.IsNullOrEmpty(spec.playerClip) || spec.playerCustomClip != null;

        static string[] ClipIds(string role, bool allowNone, out string[] labels, string noneLabel = null)
        {
            var list = CutsceneKit.Animations(role);
            var ids = (allowNone ? new[] { "" } : new string[0]).Concat(list.Select(a => a.id)).ToArray();
            labels = (allowNone ? new[] { noneLabel ?? (role == "player" ? "(gameplay pose, gun out)" : "(none)") } : new string[0]).Concat(list.Select(a => a.label)).ToArray();
            return ids;
        }

        static string ClipPopup(string label, string value, string role, bool allowNone, string noneLabel = null)
        {
            var ids = ClipIds(role, allowNone, out var labels, noneLabel);
            int i = System.Array.IndexOf(ids, value ?? "");
            if (i < 0) { ids = ids.Append(value).ToArray(); labels = labels.Append(value + " (not in this SDK)").ToArray(); i = ids.Length - 1; }
            int n = EditorGUILayout.Popup(label, i, labels);
            return ids[n];
        }

        void OnGUI()
        {
            var scene = SceneManager.GetActiveScene();
            var all = CutsceneKit.InScene(scene);
            EditorGUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                var names = all.Select(c => c.name).ToArray();
                int idx = current != null ? all.IndexOf(current) : -1;
                int pick = EditorGUILayout.Popup("Cutscene", idx, names);
                if (pick != idx && pick >= 0) { Select(all[pick]); Selection.activeGameObject = all[pick].gameObject; }
                bool raceScene = CutsceneKit.FindRaceTrack(scene) != null;
                if (raceScene && GUILayout.Button(new GUIContent("New Race Intro", "Plays once the player is in the car, before the countdown: a flight along the track, ending behind the car."), GUILayout.Width(110)))
                {
                    var cd = CutsceneKit.CreateRace(scene, CutsceneSpec.RaceMoment.BeforeTheRace);
                    if (cd != null) { Select(cd); Selection.activeGameObject = cd.gameObject; }
                }
                if (raceScene && GUILayout.Button(new GUIContent("New Finish", "Plays when the car crosses the finish line, before the results: shots around the car."), GUILayout.Width(80)))
                {
                    var cd = CutsceneKit.CreateRace(scene, CutsceneSpec.RaceMoment.AtTheFinish);
                    if (cd != null) { Select(cd); Selection.activeGameObject = cd.gameObject; }
                }
                if (current != null && GUILayout.Button(new GUIContent("Delete", "Deletes this cutscene: the wave it played before starts on its own again, and its timeline and plan go to the Recycle Bin."), GUILayout.Width(55)))
                {
                    if (EditorUtility.DisplayDialog("Delete cutscene", $"Delete '{current.name}'?\n\nThe wave it plays before starts on its own again. Its timeline and plan files go to the Recycle Bin.", "Delete", "Cancel"))
                    {
                        CutsceneKit.Delete(current);
                        current = null; spec = null; so = null; lastLog.Clear();
                        GUIUtility.ExitGUI();
                    }
                }
                if (!raceScene && GUILayout.Button("New", GUILayout.Width(50)))
                {
                    var start = WaveKit.PlayerStart();
                    bool intro = all.All(c => c.name != CutsceneKit.IntroName);
                    var cd = CutsceneKit.Create(scene, intro ? CutsceneKit.IntroName : "Cutscene " + (all.Count + 1),
                        start != null ? start.position : SceneView.lastActiveSceneView?.pivot ?? Vector3.zero, start != null ? start.rotation : Quaternion.identity, intro);
                    if (cd != null) { Select(cd); Selection.activeGameObject = cd.gameObject; }
                }
            }
            if (current == null) { EditorGUILayout.HelpBox("Make a cutscene with New, or select one in the Hierarchy. The first one is the intro: it plays before wave 1. Later ones can play before any other wave.", MessageType.Info); return; }
            if (spec == null)
            {
                EditorGUILayout.HelpBox("This cutscene has no plan the kit can read (made by hand, or with an older SDK). Edit it in the Timeline window, or start a new plan: Build then replaces its timeline.", MessageType.Info);
                if (GUILayout.Button("Start A New Plan")) { spec = CutsceneKit.NewSpec(current, current.name == CutsceneKit.IntroName); so = spec != null ? new SerializedObject(spec) : null; }
                return;
            }

            so.Update();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            bool hasTrack = CutsceneKit.FindRaceTrack(scene) != null;
            if (hasTrack || spec.race != CutsceneSpec.RaceMoment.None)
                EditorGUILayout.PropertyField(so.FindProperty("race"), new GUIContent("Race", "Before The Race: once the player is in the car, before the countdown. At The Finish: when the car crosses the line, before the results (moved onto the car)."));
            bool racing = spec.race != CutsceneSpec.RaceMoment.None;
            if (racing)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (spec.race == CutsceneSpec.RaceMoment.BeforeTheRace && GUILayout.Button(new GUIContent("Shots: Fly Over The Track", "Replaces the shots: a flight along a few checkpoints, then onto the car on the start line.")))
                    { so.ApplyModifiedProperties(); Undo.RecordObject(spec, "Track flyover"); CutsceneKit.TrackFlyover(spec, scene); EditorUtility.SetDirty(spec); so.Update(); }
                    if (spec.race == CutsceneSpec.RaceMoment.AtTheFinish && GUILayout.Button(new GUIContent("Shots: Around The Car", "Replaces the shots: around the cutscene's spot, which the game moves onto the car when it finishes.")))
                    { so.ApplyModifiedProperties(); Undo.RecordObject(spec, "Around the car"); CutsceneKit.AroundTheCar(spec, current.transform); EditorUtility.SetDirty(spec); so.Update(); }
                }
                EditorGUILayout.HelpBox(spec.race == CutsceneSpec.RaceMoment.BeforeTheRace
                    ? "The player sits in the car and can't drive while it plays; the countdown starts when it ends. With End On The Car Camera the last shot ends right where the driving camera is."
                    : "The cutscene object is moved onto the car where it stops (its forward = the car's forward), so frame the shots around the cutscene object here, which stands on the finish line. The results come when it ends.", MessageType.None);
                EditorGUILayout.PropertyField(so.FindProperty("endOnPlayerCamera"), new GUIContent("End On The Car Camera"));
            }
            if (!racing) StartPopup();
            if (spec.intro && !racing)
            {
                EditorGUILayout.PropertyField(so.FindProperty("wave"), new GUIContent("Before Wave", "1 = the mission intro. Any other: plays when the wave before it is cleared."));
                EditorGUILayout.PropertyField(so.FindProperty("enemiesFromWave1"), new GUIContent("Enemies From The Wave"));
                if (spec.BeforeWave > 1 && GameClipOrCustom(spec) == false && !spec.PlayerActs)
                    EditorGUILayout.HelpBox("Later in the mission the player stays where they are when the wave before is cleared, unless the cutscene gives them an animation (then they're moved to the cutscene's spot). Frame shots that don't need the player, or pick a player animation below.", MessageType.None);
            }
            EditorGUILayout.PropertyField(so.FindProperty("skippable"));
            if (spec.handMade) { HandMade(racing); goto Bottom; }
            if (!racing) EditorGUILayout.PropertyField(so.FindProperty("handOver"), new GUIContent("Camera Hand-over"));
            if (spec.handOver && !racing)
            {
                EditorGUILayout.PropertyField(so.FindProperty("turnPlayer"), new GUIContent("Turn The Player Too"));
                EditorGUILayout.PropertyField(so.FindProperty("endOnPlayerCamera"), new GUIContent("End On The Game Camera"));
            }
            EditorGUILayout.PropertyField(so.FindProperty("fadeIn"), new GUIContent("Fade In From Black"));
            EditorGUILayout.LabelField("Length", spec.Duration.ToString("0.0") + " s (the shots, one after another)");
            if (!racing)
            {
                float missing = CutsceneKit.MissingLength(spec, current.transform);
                if (missing > 0.05f)
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.HelpBox($"The cutscene is only as long as its shots. The player steps, enemies, title or subtitles need {missing:0.0} s more: they get cut off.", MessageType.Warning);
                        if (spec.shots.Count > 0 && GUILayout.Button(new GUIContent("Make The Last\nShot Longer", $"Adds {missing:0.0} s to the last shot."), GUILayout.Width(100), GUILayout.Height(38)))
                        {
                            so.ApplyModifiedProperties();
                            Undo.RecordObject(spec, "Longer shot");
                            spec.shots[spec.shots.Count - 1].duration += Mathf.Ceil(missing * 10f) / 10f;
                            EditorUtility.SetDirty(spec);
                            so.Update();
                        }
                    }
            }

            // ---- shots
            showShots = EditorGUILayout.Foldout(showShots, $"Shots ({spec.shots.Count})", true, EditorStyles.foldoutHeader);
            if (showShots)
            {
                var shots = so.FindProperty("shots");
                for (int i = 0; i < spec.shots.Count; i++)
                {
                    var s = spec.shots[i];
                    var p = shots.GetArrayElementAtIndex(i);
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            EditorGUILayout.PropertyField(p.FindPropertyRelative("name"), GUIContent.none);
                            if (GUILayout.Button("x", GUILayout.Width(22))) { so.ApplyModifiedProperties(); Undo.RecordObject(spec, "Remove shot"); spec.shots.RemoveAt(i); so.Update(); break; }
                        }
                        EditorGUILayout.PropertyField(p.FindPropertyRelative("duration"));
                        if (i > 0)
                        {
                            using (new EditorGUILayout.HorizontalScope())
                            {
                                EditorGUILayout.PropertyField(p.FindPropertyRelative("transition"), new GUIContent("From The Shot Before"));
                                var used = CutsceneKit.TransitionOf(spec.shots[i - 1], s);
                                if (s.transition == CutsceneSpec.Transition.Auto) GUILayout.Label("(" + used + ")", GUILayout.Width(52));
                            }
                            var tr = CutsceneKit.TransitionOf(spec.shots[i - 1], s);
                            if (tr != CutsceneSpec.Transition.Cut) EditorGUILayout.PropertyField(p.FindPropertyRelative("blend"), new GUIContent(tr == CutsceneSpec.Transition.Fade ? "Fade Seconds" : "Blend Seconds"));
                        }
                        EditorGUILayout.PropertyField(p.FindPropertyRelative("fov"), new GUIContent("Field Of View"));
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (GUILayout.Button("Start = Scene View")) FromView(i, true);
                            bool locked = i == spec.shots.Count - 1 && spec.endOnPlayerCamera && (racing ? spec.race == CutsceneSpec.RaceMoment.BeforeTheRace : spec.handOver);
                            // the last shot's end is the game camera: say so in place of a greyed-out button
                            if (locked) GUILayout.Label(new GUIContent(racing ? "End: the car camera (automatic)" : "End: the game camera (automatic)",
                                "The last shot always ends on the camera gameplay uses, so the cutscene hands over without a jump. Untick End On The Game Camera to set this end yourself."), EditorStyles.miniLabel);
                            else if (GUILayout.Button("End = Scene View")) FromView(i, false);
                        }
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (GUILayout.Button("Look From Start")) LookThrough(s.fromPos, s.fromRot);
                            if (i != spec.shots.Count - 1 || !spec.endOnPlayerCamera || !(racing ? spec.race == CutsceneSpec.RaceMoment.BeforeTheRace : spec.handOver))
                                if (GUILayout.Button("Look From End")) LookThrough(s.toPos, s.toRot);
                        }
                    }
                }
                if (GUILayout.Button("Add Shot From Scene View"))
                {
                    so.ApplyModifiedProperties();
                    Undo.RecordObject(spec, "Add shot");
                    var cam = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.camera.transform : null;
                    var pos = cam != null ? cam.position : current.transform.position + Vector3.up * 2;
                    var rot = cam != null ? cam.rotation : current.transform.rotation;
                    spec.shots.Add(new CutsceneSpec.Shot { name = "Shot " + (spec.shots.Count + 1), fromPos = pos, fromRot = rot, toPos = pos, toRot = rot });
                    EditorUtility.SetDirty(spec);
                    so.Update();
                }
                EditorGUILayout.HelpBox("A shot moves from its start to its end view. Frame the Scene view and press Start / End. The last shot should end near the player's own camera (behind the Player Start) for a smooth hand-over.", MessageType.None);
            }

            if (racing) goto Text;
            // ---- player
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Player", EditorStyles.boldLabel);
            if (!spec.PlayerActs)
            {
                var pc = ClipPopup("Animation", spec.playerClip, "player", true);
                if (pc != spec.playerClip) { Undo.RecordObject(spec, "Player animation"); spec.playerClip = pc; EditorUtility.SetDirty(spec); so.Update(); }
                if (string.IsNullOrEmpty(spec.playerClip)) EditorGUILayout.PropertyField(so.FindProperty("playerCustomClip"), new GUIContent("Or Your Own Clip"));
            }
            PlayerSteps();
            if (!spec.PlayerActs) EditorGUILayout.HelpBox(spec.BeforeWave > 1
                ? "With an animation the player is moved to the cutscene's position (move the cutscene object) and plays it; without one they stay where they are. Either way they can't be controlled while it plays."
                : "The player stands at the cutscene's position (move the cutscene object; the Player Start is a good place) and can't be controlled while it plays.", MessageType.None);

            // ---- enemies
            showEnemies = EditorGUILayout.Foldout(showEnemies, $"Enemies ({spec.enemies.Count})", true, EditorStyles.foldoutHeader);
            if (showEnemies)
            {
                if (spec.intro && spec.enemiesFromWave1) EditorGUILayout.HelpBox($"Wave {spec.BeforeWave}'s enemies (types and count come from the Wave Kit). Drag the red start and green end marks in the Scene view; Build to apply.", MessageType.None);
                var enemies = so.FindProperty("enemies");
                for (int i = 0; i < spec.enemies.Count; i++)
                {
                    var e = spec.enemies[i];
                    var p = enemies.GetArrayElementAtIndex(i);
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            EditorGUILayout.LabelField("Enemy " + (i + 1) + (e.enemy != null ? ": " + e.enemy.name : ""), EditorStyles.miniBoldLabel);
                            if (!(spec.intro && spec.enemiesFromWave1) && GUILayout.Button("x", GUILayout.Width(22))) { so.ApplyModifiedProperties(); Undo.RecordObject(spec, "Remove enemy"); spec.enemies.RemoveAt(i); so.Update(); break; }
                        }
                        if (!(spec.intro && spec.enemiesFromWave1)) EditorGUILayout.PropertyField(p.FindPropertyRelative("enemy"));
                        EditorGUILayout.PropertyField(p.FindPropertyRelative("start"), new GUIContent("Starts At (s)"));
                        var w = ClipPopup("Walk", e.walk, "enemy", true, "(your own clip)");
                        if (w != e.walk) { so.ApplyModifiedProperties(); Undo.RecordObject(spec, "Enemy animation"); e.walk = w; EditorUtility.SetDirty(spec); so.Update(); }
                        if (string.IsNullOrEmpty(e.walk)) EditorGUILayout.PropertyField(p.FindPropertyRelative("customWalk"), new GUIContent("Or Your Own Walk"));
                        var a = ClipPopup("Then", e.action, "enemy", true, "(your own clip)");
                        if (a != e.action) { so.ApplyModifiedProperties(); Undo.RecordObject(spec, "Enemy animation"); e.action = a; EditorUtility.SetDirty(spec); so.Update(); }
                        if (string.IsNullOrEmpty(e.action)) EditorGUILayout.PropertyField(p.FindPropertyRelative("customAction"), new GUIContent("Or Your Own Clip"));
                        EditorGUILayout.PropertyField(p.FindPropertyRelative("facePlayer"));
                    }
                }
                if (!(spec.intro && spec.enemiesFromWave1) && GUILayout.Button("Add Enemy"))
                {
                    so.ApplyModifiedProperties();
                    Undo.RecordObject(spec, "Add enemy");
                    var c = current.transform.position + current.transform.forward * 10;
                    spec.enemies.Add(new CutsceneSpec.Enemy { from = c + current.transform.forward * 4, to = c });
                    EditorUtility.SetDirty(spec);
                    so.Update();
                }
                if (!(spec.intro && spec.enemiesFromWave1) && spec.enemies.Count > 0)
                    EditorGUILayout.HelpBox("Outside a before-wave cutscene, enemies need an encounter to go to when the cutscene ends: add a Cinematic To Encounter Trigger to the cutscene and call its Initiate Encounter from On Completion.", MessageType.Warning);
            }

            // ---- text
            Text:
            showText = EditorGUILayout.Foldout(showText, "Title and subtitles", true, EditorStyles.foldoutHeader);
            if (showText)
            {
                EditorGUILayout.PropertyField(so.FindProperty("title"));
                EditorGUILayout.PropertyField(so.FindProperty("subtitleUnderTitle"), new GUIContent("Under The Title"));
                EditorGUILayout.PropertyField(so.FindProperty("titleStart"));
                EditorGUILayout.PropertyField(so.FindProperty("titleDuration"));
                EditorGUILayout.PropertyField(so.FindProperty("titleSize"));
                EditorGUILayout.PropertyField(so.FindProperty("titleHeight"));
                EditorGUILayout.PropertyField(so.FindProperty("subtitles"), true);
            }
            Bottom:
            so.ApplyModifiedProperties();

            EditorGUILayout.Space(6);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(spec.handMade ? new GUIContent("Set Up And Wire", "Adds the tracks the game needs if they're missing, sets the cutscene up and wires it into the mission. Your tracks and clips are left as they are.") : new GUIContent("Build"), GUILayout.Height(28)))
                {
                    var r = CutsceneKit.Build(current, spec);
                    lastLog = r.notes.Concat(r.errors.Select(x => "ERROR " + x)).Prepend($"Built: {r.shots} shots, {r.enemies} enemies, {r.duration:0.0} s.").ToList();
                    if (r.errors.Count == 0) lastLog.Add("This updates the scene only. To see it in the game, press Build Mod And Install Into Game below (it saves the scene first), then start the mod again.");
                    foreach (var l in lastLog) Debug.Log("[Mod SDK] " + current.name + ": " + l);
                }
                if (GUILayout.Button("Open Timeline", GUILayout.Height(28)))
                {
                    Selection.activeGameObject = current.gameObject;
                    // an open Timeline window doesn't always follow the selection (it kept showing the last cutscene): point it here
                    var tw = UnityEditor.Timeline.TimelineEditor.GetOrCreateWindow();
                    if (current.TryGetComponent<PlayableDirector>(out var tpd)) tw.SetTimeline(tpd);
                    tw.Show();
                    tw.Focus();
                }
            }
            if (!spec.handMade && GUILayout.Button(new GUIContent("Make It By Hand In The Timeline", "From now on you edit this cutscene in the Timeline window, like the game's own missions. What the kit built so far stays as your starting point; Build only sets it up and wires it, and never changes its tracks again."), GUILayout.Height(22)))
            {
                if (EditorUtility.DisplayDialog("Make it by hand", $"Edit '{current.name}' by hand in the Timeline window from now on?\n\nThe tracks, cameras and clips the kit built stay as they are, as your starting point. The kit stops rebuilding them: shots, player steps, enemy marks, title and subtitles above are no longer used.", "Make It By Hand", "Cancel"))
                {
                    CutsceneKit.MakeHandMade(current, spec);
                    so.Update();
                    lastLog = new List<string> { "Made by hand now. Open the Timeline and edit it there; use Add Camera and Add Action at the playhead, and Set Up And Wire after changing the enemies or when it plays." };
                    GUIUtility.ExitGUI();
                }
            }
            using (new EditorGUI.DisabledScope(!CutsceneStandIns.Available || EditorApplication.isPlaying))   // they're scene objects: not while playing
            {
                bool showing = CutsceneStandIns.IsShowing(current);
                bool want = GUILayout.Toggle(showing, new GUIContent("Preview With Stand-ins",
                    "White stand-ins of the player and the enemies, so you can press Play or scrub in the Timeline window and see " +
                    "them move with your shots. Editor only: they're saved with the scene but never put into the mod; the game uses the real ones."), "Button", GUILayout.Height(24));
                if (want != showing)
                {
                    if (want)
                    {
                        int n = CutsceneStandIns.Show(current);
                        if (n == 0) lastLog = new List<string> { "No player or enemy tracks to put stand-ins on yet. Add a player step or enemies and press Build." };
                    }
                    else CutsceneStandIns.Hide(current);
                }
            }
            using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
            {
                bool showing = CutscenePreviewCamera.IsShowing(current);
                bool want = GUILayout.Toggle(showing, new GUIContent("Preview Through The Cameras",
                    "Adds a preview camera on the cutscene's camera track, so the Game view shows your shots while you scrub or " +
                    "press Play in the Timeline window. Editor only: it isn't put into the mod; the game uses its own camera."), "Button", GUILayout.Height(24));
                if (want != showing)
                {
                    if (want)
                    {
                        var why = CutscenePreviewCamera.Show(current);
                        if (why != null) lastLog = new List<string> { why };
                        else CutscenePreviewCamera.FocusGameView();
                    }
                    else CutscenePreviewCamera.Hide(current);
                }
            }
            if (GUILayout.Button(new GUIContent("Build Mod And Install Into Game", "Saves the scene, builds the whole mod and copies it into the game's Mods folder, like the Mod Manager's button."), GUILayout.Height(24)))
                InstallMod(scene);
            foreach (var l in lastLog) EditorGUILayout.HelpBox(l, l.StartsWith("ERROR") ? MessageType.Error : Warns(l) ? MessageType.Warning : MessageType.Info);
            EditorGUILayout.EndScrollView();
        }

        static readonly GUIContent[] StartLabels =
        {
            new GUIContent("Before A Wave", "When that wave's stage starts (wave 1 = the mission intro); the wave starts when it ends."),
            new GUIContent("When The Last Wave Is Cleared", "The mission's outro: the mission ends when it's over."),
            new GUIContent("When The Player Enters An Area", "Once, when the player walks into the Trigger Area box under the cutscene."),
            new GUIContent("Nothing (I Call It Myself)", "Nothing in the mission plays it: call its Play Cinematic Sequence from your own event."),
        };

        void StartPopup()
        {
            int cur = (int)spec.StartsWhen;
            int n = EditorGUILayout.Popup(new GUIContent("Plays", "What starts this cutscene in the mission."), cur, StartLabels);
            if (n == cur) return;
            so.ApplyModifiedProperties();
            Undo.RecordObject(spec, "Cutscene start");
            spec.StartsWhen = (CutsceneSpec.Start)n;
            EditorUtility.SetDirty(spec);
            so.Update();
        }

        int actionPick, actionEnemy = 1;

        // made by hand: the creator works in the Timeline window; here only who's in it, and quick adds at the playhead
        void HandMade(bool racing)
        {
            EditorGUILayout.HelpBox("Made by hand in the Timeline window, like the game's own missions. Drag animation clips onto AttackerTrack (the player) and _GetXEnemy tracks (the enemies, in the order below): the game's are in Packages > Blackwood Mod SDK > Animations, or bring your own humanoid ones. Record camera moves on each camera's Move track. Set Up And Wire never changes your tracks.", MessageType.Info);

            if (!racing)
            {
                showEnemies = EditorGUILayout.Foldout(showEnemies, $"Enemies ({spec.enemies.Count})", true, EditorStyles.foldoutHeader);
                if (showEnemies)
                {
                    bool fromWave = spec.intro && spec.enemiesFromWave1;
                    if (fromWave) EditorGUILayout.HelpBox($"Wave {spec.BeforeWave}'s enemies, in order: enemy 1 plays on _GetXEnemy0, enemy 2 on _GetXEnemy1 and so on. They fight as the wave when the cutscene ends.", MessageType.None);
                    var enemies = so.FindProperty("enemies");
                    for (int i = 0; i < spec.enemies.Count; i++)
                    {
                        var e = spec.enemies[i];
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            GUILayout.Label($"Enemy {i + 1} (_GetXEnemy{i})", GUILayout.Width(150));
                            if (fromWave) GUILayout.Label(e.enemy != null ? e.enemy.name : "(no type)");
                            else EditorGUILayout.PropertyField(enemies.GetArrayElementAtIndex(i).FindPropertyRelative("enemy"), GUIContent.none);
                            if (!fromWave && GUILayout.Button("x", GUILayout.Width(22))) { so.ApplyModifiedProperties(); Undo.RecordObject(spec, "Remove enemy"); spec.enemies.RemoveAt(i); so.Update(); break; }
                        }
                    }
                    if (!fromWave && GUILayout.Button("Add Enemy"))
                    {
                        so.ApplyModifiedProperties();
                        Undo.RecordObject(spec, "Add enemy");
                        spec.enemies.Add(new CutsceneSpec.Enemy());
                        EditorUtility.SetDirty(spec);
                        so.Update();
                    }
                    if (spec.intro) EditorGUILayout.PropertyField(so.FindProperty("enemiesFromWave1"), new GUIContent("Enemies From The Wave"));
                    if (!fromWave && spec.enemies.Count > 0 && !spec.AfterLastWave)
                        EditorGUILayout.HelpBox("These enemies need an encounter to go to when the cutscene ends: add a Cinematic To Encounter Trigger to the cutscene and call its Initiate Encounter from On Completion (or play it before a wave, with Enemies From The Wave).", MessageType.Warning);
                }
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("At The Playhead", EditorStyles.boldLabel);
            bool open = UnityEditor.Timeline.TimelineEditor.inspectedDirector == current.GetComponent<PlayableDirector>();
            double at = CutsceneKit.Playhead(current);
            EditorGUILayout.LabelField("Playhead", open ? at.ToString("0.00") + " s" : "(open this cutscene in the Timeline window)");
            if (GUILayout.Button(new GUIContent("Add Camera From Scene View", "A camera where the Scene view looks, as a 3 s shot at the playhead on cameraTrack, with its own Move track: select it, press record in the Timeline and move it to key a camera move.")))
            {
                var cam = CutsceneKit.AddCamera(current, at);
                if (cam != null) lastLog = new List<string> { $"Added {cam.name} at {at:0.00} s. Drag its shot's ends to change how long it's on screen; record its Move track to animate it." };
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                actionPick = EditorGUILayout.Popup(actionPick, CutsceneKit.Actions.Select(a => a.label).ToArray());
                var act = CutsceneKit.Actions[Mathf.Clamp(actionPick, 0, CutsceneKit.Actions.Length - 1)];
                if (act.PerEnemy) { GUILayout.Label("Enemy", GUILayout.Width(42)); actionEnemy = Mathf.Clamp(EditorGUILayout.IntField(actionEnemy, GUILayout.Width(30)), 1, 32); }
                if (GUILayout.Button(new GUIContent("Add Action", "Puts it on the Actions track at the playhead: the game does it at that moment (as the game's missions do with signals)."), GUILayout.Width(80)))
                {
                    var err = CutsceneKit.AddAction(current, act, actionEnemy, at);
                    lastLog = new List<string> { err != null ? "ERROR " + err : $"Added '{CutsceneKit.ActionName(act, actionEnemy)}' at {at:0.00} s." };
                    if (err == null && act.PerEnemy && actionEnemy > spec.enemies.Count) lastLog.Add($"There's no enemy {actionEnemy} in the list: the game skips it.");
                }
            }

            EditorGUILayout.Space(4);
            if (GUILayout.Button(new GUIContent("Back To The Kit's Plan", "The kit builds the timeline from its plan again. Your hand-made tracks are replaced on the next Build.")))
            {
                if (EditorUtility.DisplayDialog("Back to the kit's plan", $"Let the kit build '{current.name}' from its plan again?\n\nThe next Build REPLACES the timeline: every track, clip, key and camera you made by hand is lost.", "Back To The Plan", "Cancel"))
                {
                    so.ApplyModifiedProperties();
                    Undo.RecordObject(spec, "Back to the plan");
                    spec.handMade = false;
                    EditorUtility.SetDirty(spec);
                    so.Update();
                    GUIUtility.ExitGUI();
                }
            }
        }

        static bool Warns(string note) =>
            note.Contains("cut off") || note.Contains("still walking") || note.Contains("after the cutscene ends") || note.Contains("walks into") || note.StartsWith("Install") || note.StartsWith("Build failed");

        void InstallMod(Scene scene)
        {
            ModDefinition def = null;
            foreach (var g in AssetDatabase.FindAssets("t:ModDefinition"))
            {
                var d = AssetDatabase.LoadAssetAtPath<ModDefinition>(AssetDatabase.GUIDToAssetPath(g));
                if (d != null && scene.path.StartsWith(d.RootFolder + "/")) { def = d; break; }
            }
            if (def == null) { lastLog.Add("Build failed: this scene isn't inside a mod's folder (no Mod Definition next to it)."); return; }
            if (string.IsNullOrEmpty(ModBuilder.GameModsFolder)) { lastLog.Add("Install failed: set the game's Mods folder in the Mod Manager first."); return; }
            if (scene.isDirty && !EditorSceneManager.SaveScene(scene)) { lastLog.Add("Build failed: couldn't save the scene."); return; }
            AssetDatabase.SaveAssets();
            var r = ModBuilder.Build(def);
            if (!r.success)
            {
                lastLog.Add("Build failed: " + r.error + (r.issues != null && r.issues.Count > 0 ? " See the Mod Manager for the list." : ""));
                return;
            }
            var err = ModBuilder.Install(r);
            lastLog.Add(err == null ? $"Built {r.manifest.id} {r.manifest.version} and installed it into the game. Start the mod again (or restart the game if it was running) to see the change." : "Install failed: " + err);
        }

        // the player as an actor: steps one after another, each with a mark (walk to it, or face it)
        void PlayerSteps()
        {
            var steps = so.FindProperty("playerSteps");
            var plan = spec.PlayerActs ? CutsceneKit.PlanPlayer(spec, current.transform, spec.Duration, null) : null;
            for (int i = 0; i < spec.playerSteps.Count; i++)
            {
                var st = spec.playerSteps[i];
                var p = steps.GetArrayElementAtIndex(i);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    var part = plan != null && plan.parts.Count == spec.playerSteps.Count ? plan.parts[i] : null;   // (a step without an animation is left out of the plan)
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField($"Step {i + 1}" + (part != null ? $"  ({part.start:0.0}-{part.start + part.duration:0.0} s, {(part.walks ? "walks" : "stands")})" : ""), EditorStyles.miniBoldLabel);
                        using (new EditorGUI.DisabledScope(i == 0))
                            if (GUILayout.Button("^", GUILayout.Width(22))) { so.ApplyModifiedProperties(); Undo.RecordObject(spec, "Move step"); var x = spec.playerSteps[i]; spec.playerSteps.RemoveAt(i); spec.playerSteps.Insert(i - 1, x); EditorUtility.SetDirty(spec); so.Update(); break; }
                        if (GUILayout.Button("x", GUILayout.Width(22))) { so.ApplyModifiedProperties(); Undo.RecordObject(spec, "Remove step"); spec.playerSteps.RemoveAt(i); EditorUtility.SetDirty(spec); so.Update(); break; }
                    }
                    var c = ClipPopup("Animation", st.clip, "player", true, "(your own clip)");
                    if (c != st.clip) { so.ApplyModifiedProperties(); Undo.RecordObject(spec, "Step animation"); st.clip = c; EditorUtility.SetDirty(spec); so.Update(); }
                    if (string.IsNullOrEmpty(st.clip)) EditorGUILayout.PropertyField(p.FindPropertyRelative("customClip"), new GUIContent("Or Your Own Clip"));
                    if (part == null || !part.walks) EditorGUILayout.PropertyField(p.FindPropertyRelative("duration"), new GUIContent("Seconds"));
                    EditorGUILayout.PropertyField(p.FindPropertyRelative("hideGun"), new GUIContent("Hide The Gun"));
                }
            }
            if (!spec.PlayerActs) EditorGUILayout.HelpBox("To make the player walk or stand somewhere during the cutscene, press Add Player Step. Each step is one walk (to its blue mark) or one standing animation. After the last step the player stands on its mark until gameplay starts.", MessageType.None);
            if (GUILayout.Button("Add Player Step"))
            {
                so.ApplyModifiedProperties();
                Undo.RecordObject(spec, "Add step");
                var from = plan != null ? plan.endPos : current.transform.position;
                var fwd = plan != null ? plan.endRot * Vector3.forward : current.transform.forward;
                // the first step: the single animation picked so far, if any
                string clip = spec.PlayerActs ? "player_walk" : (string.IsNullOrEmpty(spec.playerClip) ? "player_idle" : spec.playerClip);
                spec.playerSteps.Add(new CutsceneSpec.PlayerStep { clip = clip, to = from + fwd * 3 });
                EditorUtility.SetDirty(spec);
                so.Update();
            }
            if (spec.PlayerActs)
                EditorGUILayout.HelpBox("The player starts at the cutscene's position, facing its forward. A walk or sprint goes to the step's blue mark; idle and other standing animations play in place, turned to face it. Drag the marks in the Scene view. Gameplay picks up where the last step ends.", MessageType.None);
        }

        void FromView(int i, bool start)
        {
            var view = SceneView.lastActiveSceneView;
            if (view == null) return;
            so.ApplyModifiedProperties();
            Undo.RecordObject(spec, "Shot from view");
            var t = view.camera.transform;
            if (start) { spec.shots[i].fromPos = t.position; spec.shots[i].fromRot = t.rotation; }
            else { spec.shots[i].toPos = t.position; spec.shots[i].toRot = t.rotation; }
            EditorUtility.SetDirty(spec);
            so.Update();
        }

        static void LookThrough(Vector3 pos, Quaternion rot)
        {
            var view = SceneView.lastActiveSceneView;
            if (view == null) return;
            const float d = 5f;   // the Scene view camera sits this far behind its pivot
            view.LookAtDirect(pos + rot * Vector3.forward * d, rot, d);
        }

        void OnSceneGUI(SceneView view)
        {
            if (spec == null || current == null) return;
            for (int i = 0; i < spec.enemies.Count; i++)
            {
                var e = spec.enemies[i];
                Handles.color = new Color(1, 0.3f, 0.3f);
                Handles.DrawWireDisc(e.from, Vector3.up, 0.35f);
                Handles.color = new Color(0.3f, 1, 0.4f);
                Handles.DrawWireDisc(e.to, Vector3.up, 0.35f);
                Handles.color = Color.white;
                Handles.DrawDottedLine(e.from, e.to, 4);
                Handles.Label(e.to + Vector3.up * 2f, "Enemy " + (i + 1));
                EditorGUI.BeginChangeCheck();
                var f = Handles.PositionHandle(e.from, Quaternion.identity);
                var t = Handles.PositionHandle(e.to, Quaternion.identity);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(spec, "Move enemy mark");
                    e.from = Ground(f); e.to = Ground(t);
                    EditorUtility.SetDirty(spec);
                }
            }
            if (spec.PlayerActs)
            {
                var plan = CutsceneKit.PlanPlayer(spec, current.transform, spec.Duration, null);
                Handles.color = new Color(0.35f, 0.6f, 1f);
                for (int i = 0; i < plan.parts.Count; i++)
                {
                    var part = plan.parts[i];
                    var next = i + 1 < plan.parts.Count ? plan.parts[i + 1].pos : plan.endPos;
                    if (part.walks) Handles.DrawLine(part.pos, next, 3);
                    Handles.ArrowHandleCap(0, part.pos + Vector3.up * 0.05f, part.rot, 0.7f, EventType.Repaint);
                }
                Handles.DrawWireDisc(plan.endPos, Vector3.up, 0.45f);
                Handles.Label(plan.endPos + Vector3.up * 2.2f, "Player ends here");
                for (int i = 0; i < spec.playerSteps.Count; i++)
                {
                    var st = spec.playerSteps[i];
                    Handles.color = new Color(0.35f, 0.6f, 1f);
                    Handles.DrawWireDisc(st.to, Vector3.up, 0.3f);
                    Handles.Label(st.to + Vector3.up * 1.6f, "Player " + (i + 1));
                    EditorGUI.BeginChangeCheck();
                    var t = Handles.PositionHandle(st.to, Quaternion.identity);
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(spec, "Move player mark");
                        st.to = Ground(t);
                        EditorUtility.SetDirty(spec);
                    }
                }
            }
            for (int i = 0; i < spec.shots.Count; i++)
            {
                var s = spec.shots[i];
                Handles.color = new Color(0.4f, 0.8f, 1f);
                Handles.DrawLine(s.fromPos, s.toPos);
                Handles.ArrowHandleCap(0, s.fromPos, s.fromRot, 0.8f, EventType.Repaint);
                Handles.Label(s.fromPos, s.name);
            }
        }

        static Vector3 Ground(Vector3 p) =>
            Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out var hit, 5f, ~0, QueryTriggerInteraction.Ignore) ? hit.point : p;
    }
}
