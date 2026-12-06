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

        void OnEnable() { SceneView.duringSceneGui += OnSceneGUI; Selection.selectionChanged += PickFromSelection; PickFromSelection(); }
        void OnDisable() { SceneView.duringSceneGui -= OnSceneGUI; Selection.selectionChanged -= PickFromSelection; }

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

        static string[] ClipIds(string role, bool allowNone, out string[] labels)
        {
            var list = CutsceneKit.Animations(role);
            var ids = (allowNone ? new[] { "" } : new string[0]).Concat(list.Select(a => a.id)).ToArray();
            labels = (allowNone ? new[] { role == "player" ? "(gameplay pose, gun out)" : "(none)" } : new string[0]).Concat(list.Select(a => a.label)).ToArray();
            return ids;
        }

        static string ClipPopup(string label, string value, string role, bool allowNone)
        {
            var ids = ClipIds(role, allowNone, out var labels);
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
                if (GUILayout.Button("New", GUILayout.Width(50)))
                {
                    var start = WaveKit.PlayerStart();
                    bool intro = all.All(c => c.name != CutsceneKit.IntroName);
                    var cd = CutsceneKit.Create(scene, intro ? CutsceneKit.IntroName : "Cutscene " + (all.Count + 1),
                        start != null ? start.position : SceneView.lastActiveSceneView?.pivot ?? Vector3.zero, start != null ? start.rotation : Quaternion.identity, intro);
                    if (cd != null) { Select(cd); Selection.activeGameObject = cd.gameObject; }
                }
            }
            if (current == null) { EditorGUILayout.HelpBox("Make a cutscene with New, or select one in the Hierarchy. The first one is the intro: it plays before wave 1.", MessageType.Info); return; }
            if (spec == null)
            {
                EditorGUILayout.HelpBox("This cutscene has no plan the kit can read (made by hand, or with an older SDK). Edit it in the Timeline window, or start a new plan: Build then replaces its timeline.", MessageType.Info);
                if (GUILayout.Button("Start A New Plan")) { spec = CutsceneKit.NewSpec(current, current.name == CutsceneKit.IntroName); so = spec != null ? new SerializedObject(spec) : null; }
                return;
            }

            so.Update();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.PropertyField(so.FindProperty("intro"), new GUIContent("Intro (before wave 1)"));
            if (spec.intro) EditorGUILayout.PropertyField(so.FindProperty("enemiesFromWave1"), new GUIContent("Enemies From Wave 1"));
            EditorGUILayout.PropertyField(so.FindProperty("skippable"));
            EditorGUILayout.PropertyField(so.FindProperty("handOver"), new GUIContent("Camera Hand-over"));
            if (spec.handOver)
            {
                EditorGUILayout.PropertyField(so.FindProperty("turnPlayer"), new GUIContent("Turn The Player Too"));
                EditorGUILayout.PropertyField(so.FindProperty("endOnPlayerCamera"), new GUIContent("End On The Game Camera"));
            }
            EditorGUILayout.PropertyField(so.FindProperty("fadeIn"), new GUIContent("Fade In From Black"));
            EditorGUILayout.LabelField("Length", spec.Duration.ToString("0.0") + " s (the shots, one after another)");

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
                            bool locked = i == spec.shots.Count - 1 && spec.handOver && spec.endOnPlayerCamera;
                            using (new EditorGUI.DisabledScope(locked))
                                if (GUILayout.Button(new GUIContent("End = Scene View", locked ? "The last shot ends on the game camera (End On The Game Camera). Its end view is set when you build." : ""))) FromView(i, false);
                        }
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (GUILayout.Button("Look From Start")) LookThrough(s.fromPos, s.fromRot);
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

            // ---- player
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Player", EditorStyles.boldLabel);
            var pc = ClipPopup("Animation", spec.playerClip, "player", true);
            if (pc != spec.playerClip) { Undo.RecordObject(spec, "Player animation"); spec.playerClip = pc; EditorUtility.SetDirty(spec); so.Update(); }
            if (string.IsNullOrEmpty(spec.playerClip)) EditorGUILayout.PropertyField(so.FindProperty("playerCustomClip"), new GUIContent("Or Your Own Clip"));
            EditorGUILayout.HelpBox("The player stands at the cutscene's position (move the cutscene object; the Player Start is a good place) and can't be controlled while it plays.", MessageType.None);

            // ---- enemies
            showEnemies = EditorGUILayout.Foldout(showEnemies, $"Enemies ({spec.enemies.Count})", true, EditorStyles.foldoutHeader);
            if (showEnemies)
            {
                if (spec.intro && spec.enemiesFromWave1) EditorGUILayout.HelpBox("Wave 1's enemies (types and count come from the Wave Kit). Drag the red start and green end marks in the Scene view; Build to apply.", MessageType.None);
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
                        var w = ClipPopup("Walk", e.walk, "enemy", true);
                        var a = ClipPopup("Then", e.action, "enemy", true);
                        if (w != e.walk || a != e.action) { so.ApplyModifiedProperties(); Undo.RecordObject(spec, "Enemy animation"); e.walk = w; e.action = a; EditorUtility.SetDirty(spec); so.Update(); }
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
                    EditorGUILayout.HelpBox("Outside an intro, enemies need an encounter to go to when the cutscene ends: add a Cinematic To Encounter Trigger to the cutscene and call its Initiate Encounter from On Completion.", MessageType.Warning);
            }

            // ---- text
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
            so.ApplyModifiedProperties();

            EditorGUILayout.Space(6);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Build", GUILayout.Height(28)))
                {
                    var r = CutsceneKit.Build(current, spec);
                    lastLog = r.notes.Concat(r.errors.Select(x => "ERROR " + x)).Prepend($"Built: {r.shots} shots, {r.enemies} enemies, {r.duration:0.0} s.").ToList();
                    foreach (var l in lastLog) Debug.Log("[Mod SDK] " + current.name + ": " + l);
                }
                if (GUILayout.Button("Open Timeline", GUILayout.Height(28)))
                {
                    Selection.activeGameObject = current.gameObject;
                    EditorApplication.ExecuteMenuItem("Window/Sequencing/Timeline");
                }
            }
            foreach (var l in lastLog) EditorGUILayout.HelpBox(l, l.StartsWith("ERROR") ? MessageType.Error : MessageType.Info);
            EditorGUILayout.EndScrollView();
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
