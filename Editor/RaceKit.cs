using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Time trial tracks: the car start (BW_RaceCarStart: the game puts its car there), the track (BW_RaceTrack: laps,
    /// countdown) and its checkpoint gates (BW_RaceCheckpoint) in driving order, the last one being the finish line.
    /// The game does the rest when the mod loads: car, countdown, timing, resets, results, best times and ghosts.
    /// The Scene view shows the route, the gates and the car start whenever the scene has a track.
    /// </summary>
    public class RaceKit : EditorWindow
    {
        public const string TrackName = "Race Track";
        public const string StartName = "Car Start";
        public const string FinishName = "Finish Line";
        public const string DefaultCar = "player_car";

        // the player's car, for drawing the start (the game's car is about this big)
        static readonly Vector3 CarSize = new Vector3(1.9f, 1.4f, 4.8f);

        static Type T(string name) => Type.GetType(name + ", Assembly-CSharp");
        public static Type TrackType => T("BW_RaceTrack");
        public static Type CheckpointType => T("BW_RaceCheckpoint");
        public static Type StartType => T("BW_RaceCarStart");
        public static Type DriftType => T("BW_DriftEvent");   // null with an older stub

        public static string[] Cars
        {
            get
            {
                var c = SdkInfo.Load().cars;
                return c != null && c.Length > 0 ? c : new[] { DefaultCar };
            }
        }

        // ---------------------------------------------------------------- window

        Vector2 _scroll;

        [MenuItem("Blackwood Mod SDK/Race Kit", priority = 5)]
        public static void Open() => GetWindow<RaceKit>("Race Kit");

        // checks and the list follow what the modder does in the scene
        void OnHierarchyChange() => Repaint();
        void OnSelectionChange() => Repaint();
        void OnFocus() => Repaint();

        void OnGUI()
        {
            if (TrackType == null || CheckpointType == null || StartType == null)
            {
                EditorGUILayout.HelpBox("This SDK's stub assembly has no race types (BW_RaceTrack). Update the Blackwood Mod SDK.", MessageType.Error);
                return;
            }
            var scene = SceneManager.GetActiveScene();
            var track = FindTrack(scene);
            var start = FindStart(scene);

            var drift = DriftType != null ? FindDrift(scene) : null;
            EditorGUILayout.HelpBox("Two kinds of car mod, both starting from the Car Start:\n" +
                                    "- A time trial: drive through your checkpoints in order. The last checkpoint is the finish line. On a circuit, " +
                                    "put it just in front of the car: a lap ends when the car has been through all the others and comes back through it.\n" +
                                    "- A drift event: score as many points as you can before the clock runs out (drifts, burnouts, speed, spins), " +
                                    "with bronze, silver and gold targets.\n" +
                                    "The game does the countdown, scoring or timing, resets, results, best scores and leaderboards.", MessageType.None);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            // ---- car start
            EditorGUILayout.LabelField("Car start", EditorStyles.boldLabel);
            if (start == null)
            {
                if (GUILayout.Button("Place Car Start at the Scene view centre")) Select(PlaceStart(null, null));
            }
            else
            {
                var so = new SerializedObject(start);
                var car = so.FindProperty("carId");
                var cars = Cars;
                int idx = Mathf.Max(0, Array.IndexOf(cars, car.stringValue));
                int pick = EditorGUILayout.Popup("Car", idx, cars);
                if (pick != idx || car.stringValue != cars[pick]) { car.stringValue = cars[pick]; so.ApplyModifiedProperties(); }
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Select")) Select(start.gameObject);
                    if (GUILayout.Button("Move to the Scene view centre")) { Undo.RecordObject(start.transform, "Move Car Start"); start.transform.position = Ground(Pivot()); Dirty(scene); }
                }
            }

            // ---- track
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Track", EditorStyles.boldLabel);
            if (track == null)
            {
                using (new EditorGUI.DisabledScope(start == null || drift != null))
                    if (GUILayout.Button("Create Track (finish line in front of the car)")) Select(CreateTrack(scene));
                if (start == null) EditorGUILayout.HelpBox("Place the Car Start first: the finish line goes in front of it.", MessageType.Info);
                else if (drift != null) EditorGUILayout.HelpBox("This scene is a drift event (below). A mod is one or the other.", MessageType.None);
            }
            else
            {
                var so = new SerializedObject(track);
                so.Update();
                EditorGUILayout.PropertyField(so.FindProperty("laps"), new GUIContent("Laps", "1 for a point-to-point (sprint) track."));
                EditorGUILayout.PropertyField(so.FindProperty("countdown"), new GUIContent("Countdown (s)"));
                EditorGUILayout.PropertyField(so.FindProperty("fallDistance"), new GUIContent("Reset below (m)", "The car is put back on its last checkpoint when it falls this far below the lowest checkpoint."));
                EditorGUILayout.PropertyField(so.FindProperty("flippedSeconds"), new GUIContent("Reset when flipped (s)"));
                var ghost = so.FindProperty("ghostSource");
                if (ghost != null)   // null with an older stub
                    EditorGUILayout.PropertyField(ghost, new GUIContent("Ghost to race",
                        "Your Best: the player's own best run. Player Ahead: the player one place above them on the track's Steam " +
                        "leaderboard (the number 1 while they have no time yet). Top Player: the leaderboard's number 1. Offline, or " +
                        "when that ghost can't be loaded, the player races their own best."));
                so.ApplyModifiedProperties();

                var gates = Checkpoints(track);
                EditorGUILayout.Space();
                EditorGUILayout.LabelField($"Checkpoints ({gates.Count}, in driving order)", EditorStyles.boldLabel);
                for (int i = 0; i < gates.Count; i++)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        var g = gates[i];
                        bool finish = i == gates.Count - 1;
                        EditorGUILayout.LabelField((finish ? "FINISH  " : (i + 1) + ".  ") + (g != null ? g.name : "(missing)"));
                        using (new EditorGUI.DisabledScope(g == null))
                            if (GUILayout.Button("Select", GUILayout.Width(55))) Select(g.gameObject);
                        using (new EditorGUI.DisabledScope(i == 0))
                            if (GUILayout.Button("Up", GUILayout.Width(35))) Move(track, i, i - 1);
                        using (new EditorGUI.DisabledScope(i == gates.Count - 1))
                            if (GUILayout.Button("Down", GUILayout.Width(45))) Move(track, i, i + 1);
                        if (GUILayout.Button("X", GUILayout.Width(22))) Remove(track, i);
                    }
                }
                if (GUILayout.Button("Add Checkpoint at the Scene view centre (before the finish)")) Select(AddCheckpoint(track, null));
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(new GUIContent("Aim gates along the route", "Turns every gate to face the way the car drives through it."))) AimAlongRoute(track);
                    if (GUILayout.Button(new GUIContent("Put gates on the ground", "Drops every gate and the car start onto the surface below."))) SnapToGround(track);
                }
            }

            // ---- drift event (instead of a track)
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Drift event", EditorStyles.boldLabel);
            if (DriftType == null)
                EditorGUILayout.HelpBox("This SDK's stub assembly has no drift event (BW_DriftEvent). Update the Blackwood Mod SDK.", MessageType.Warning);
            else if (drift == null)
            {
                using (new EditorGUI.DisabledScope(track != null))
                    if (GUILayout.Button("Create Drift Event")) Select(CreateDrift(scene));
                EditorGUILayout.HelpBox(track != null ? "The scene has a time trial track. A mod is one or the other: delete the track to make a drift event."
                                                      : "Instead of a track: a timed score attack anywhere the car can drive. Place the Car Start, then create the event.", MessageType.Info);
            }
            else
            {
                var so = new SerializedObject(drift);
                so.Update();
                EditorGUILayout.PropertyField(so.FindProperty("duration"), new GUIContent("Length (s)", "How long the event lasts. 180 = 3 minutes, like the game's Parking Lot challenge."));
                EditorGUILayout.PropertyField(so.FindProperty("bronze"), new GUIContent("Bronze score"));
                EditorGUILayout.PropertyField(so.FindProperty("silver"), new GUIContent("Silver score"));
                EditorGUILayout.PropertyField(so.FindProperty("gold"), new GUIContent("Gold score"));
                EditorGUILayout.PropertyField(so.FindProperty("maxCrashes"), new GUIContent("Crashes allowed", "Hard crashes before the run fails. 0 = no limit (a crash still loses the chain)."));
                EditorGUILayout.PropertyField(so.FindProperty("countdown"), new GUIContent("Countdown (s)"));
                EditorGUILayout.PropertyField(so.FindProperty("fallDistance"), new GUIContent("Reset below (m)", "The car is put back at the start when it falls this far below it."));
                EditorGUILayout.PropertyField(so.FindProperty("flippedSeconds"), new GUIContent("Reset when flipped (s)"));
                so.ApplyModifiedProperties();
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Select")) Select(drift.gameObject);
                    if (GUILayout.Button("Delete Drift Event")) { Undo.DestroyObjectImmediate(drift.gameObject); Dirty(scene); GUIUtility.ExitGUI(); }
                }
            }

            // ---- quick start
            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(track != null || drift != null))
                if (GUILayout.Button(new GUIContent("Demo Circuit (flat ground + 4 gates)", "A 2-lap test circuit on a 400 m flat pad at the Scene view centre, to try the race in the game before building your own.")))
                    Select(DemoCircuit(Ground(Pivot())));

            // ---- checks
            EditorGUILayout.Space();
            var issues = new List<Issue>();
            ModValidator.CheckRace(scene.GetRootGameObjects(), scene.path, SdkInfo.Load(), issues);
            if (issues.Count == 0 && (track != null || start != null || drift != null)) EditorGUILayout.HelpBox(drift != null ? "Drift event looks fine." : "Track looks fine.", MessageType.Info);
            foreach (var i in issues)
                EditorGUILayout.HelpBox(i.message, i.severity == Severity.Error ? MessageType.Error : i.severity == Severity.Warning ? MessageType.Warning : MessageType.Info);

            EditorGUILayout.EndScrollView();
        }

        static void Select(GameObject go)
        {
            if (go == null) return;
            Selection.activeGameObject = go;
            SceneView.lastActiveSceneView?.FrameSelected();
        }

        static void Select(Component c) { if (c != null) Select(c.gameObject); }

        static void Dirty(Scene scene) => EditorSceneManager.MarkSceneDirty(scene);

        // ---------------------------------------------------------------- finding

        public static Component FindTrack(Scene scene) => Find(scene, TrackType);
        public static Component FindStart(Scene scene) => Find(scene, StartType);
        public static Component FindDrift(Scene scene) => DriftType != null ? Find(scene, DriftType) : null;

        /// <summary>A drift event next to the Car Start (data only: it can sit anywhere).</summary>
        public static Component CreateDrift(Scene scene)
        {
            var go = new GameObject("Drift Event");
            SceneManager.MoveGameObjectToScene(go, scene);
            var start = FindStart(scene);
            go.transform.position = start != null ? start.transform.position + Vector3.up * 2f : Ground(Pivot());
            Undo.RegisterCreatedObjectUndo(go, "Create Drift Event");
            var c = Undo.AddComponent(go, DriftType);
            Dirty(scene);
            return c;
        }

        /// <summary>
        /// The drift event's key, exactly as the game computes it (BW_DriftRun.EventKey): the length (0.1 s), crashes
        /// allowed and the car, FNV-1a 64. Names the event's Steam leaderboard; changing one of them makes a new board
        /// (the medal targets don't).
        /// </summary>
        public static string DriftKey(Component drift, Component start)
        {
            if (drift == null) return null;
            var so = new SerializedObject(drift);
            string car = start != null ? new SerializedObject(start).FindProperty("carId").stringValue : "";
            string s = Mathf.RoundToInt(so.FindProperty("duration").floatValue * 10f) + "|" + so.FindProperty("maxCrashes").intValue + "|" + (car ?? "");
            ulong h = 14695981039346656037UL;
            foreach (char ch in s) { h ^= ch; h *= 1099511628211UL; }
            return h.ToString("x16");
        }

        /// <summary>The key of the first drift event in a scene (opened additively when it isn't), null without one.</summary>
        public static string DriftKeyOfScene(string scenePath)
        {
            var already = SceneManager.GetSceneByPath(scenePath);
            bool open = already.IsValid() && already.isLoaded;
            var scene = open ? already : EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            try { return DriftKey(FindDrift(scene), FindStart(scene)); }
            finally { if (!open) EditorSceneManager.CloseScene(scene, true); }
        }

        static Component Find(Scene scene, Type t)
        {
            if (t == null || !scene.IsValid() || !scene.isLoaded) return null;
            foreach (var r in scene.GetRootGameObjects())
            {
                var c = r.GetComponentInChildren(t, true);
                if (c != null) return c;
            }
            return null;
        }

        /// <summary>The track's checkpoints in driving order (nulls kept, so the list matches the component).</summary>
        public static List<Component> Checkpoints(Component track)
        {
            var list = new List<Component>();
            if (track == null) return list;
            var p = new SerializedObject(track).FindProperty("checkpoints");
            for (int i = 0; i < p.arraySize; i++) list.Add(p.GetArrayElementAtIndex(i).objectReferenceValue as Component);
            return list;
        }

        static void SetCheckpoints(Component track, List<Component> gates, string undo)
        {
            var so = new SerializedObject(track);
            var p = so.FindProperty("checkpoints");
            p.arraySize = gates.Count;
            for (int i = 0; i < gates.Count; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = gates[i];
            so.ApplyModifiedProperties();
            Undo.SetCurrentGroupName(undo);
            RenameGates(track);
            Dirty(track.gameObject.scene);
        }

        // ---------------------------------------------------------------- placing

        static Vector3 Pivot() => SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;

        /// <summary>p dropped onto the first surface below it (from 50 m above), or p when there's nothing.</summary>
        public static Vector3 Ground(Vector3 p) =>
            Physics.Raycast(p + Vector3.up * 50f, Vector3.down, out var hit, 200f, ~0, QueryTriggerInteraction.Ignore) ? hit.point : p;

        static Quaternion Flat(Vector3 dir)
        {
            dir.y = 0f;
            return dir.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(dir.normalized, Vector3.up) : Quaternion.identity;
        }

        public static Component PlaceStart(Vector3? at, Quaternion? rot)
        {
            var scene = SceneManager.GetActiveScene();
            var existing = FindStart(scene);
            if (existing != null) return existing;
            var go = new GameObject(StartName);
            Undo.RegisterCreatedObjectUndo(go, "Place Car Start");
            go.transform.SetPositionAndRotation(at ?? Ground(Pivot()), rot ?? Quaternion.identity);
            var c = Undo.AddComponent(go, StartType);
            var so = new SerializedObject(c);
            so.FindProperty("carId").stringValue = Cars[0];
            so.ApplyModifiedPropertiesWithoutUndo();
            Dirty(scene);
            return c;
        }

        /// <summary>The track root with its finish line 15 m in front of the car start.</summary>
        public static Component CreateTrack(Scene scene)
        {
            var existing = FindTrack(scene);
            if (existing != null) return existing;
            var go = new GameObject(TrackName);
            Undo.RegisterCreatedObjectUndo(go, "Create Track");
            var track = Undo.AddComponent(go, TrackType);
            var start = FindStart(scene);
            Vector3 at = start != null ? start.transform.position + Flat(start.transform.forward) * Vector3.forward * 15f : Ground(Pivot());
            Quaternion rot = start != null ? Flat(start.transform.forward) : Quaternion.identity;
            var finish = NewGate(track, FinishName, Ground(at), rot);
            SetCheckpoints(track, new List<Component> { finish }, "Create Track");
            return track;
        }

        static Component NewGate(Component track, string name, Vector3 at, Quaternion rot)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Add Checkpoint");
            go.transform.SetParent(track.transform, false);
            go.transform.SetPositionAndRotation(at, rot);
            return Undo.AddComponent(go, CheckpointType);
        }

        /// <summary>A checkpoint before the finish (the finish stays last), facing from the gate before it.</summary>
        public static Component AddCheckpoint(Component track, Vector3? at)
        {
            var gates = Checkpoints(track).Where(g => g != null).ToList();
            Vector3 pos = Ground(at ?? Pivot());
            int insert = gates.Count > 0 ? gates.Count - 1 : 0;
            Vector3 from = insert > 0 ? gates[insert - 1].transform.position : StartPos(track.gameObject.scene, pos);
            var gate = NewGate(track, "Checkpoint", pos, Flat(pos - from));
            gates.Insert(insert, gate);
            SetCheckpoints(track, gates, "Add Checkpoint");
            return gate;
        }

        static Vector3 StartPos(Scene scene, Vector3 fallback)
        {
            var s = FindStart(scene);
            return s != null ? s.transform.position : fallback;
        }

        static void Move(Component track, int from, int to)
        {
            var gates = Checkpoints(track);
            var g = gates[from];
            gates.RemoveAt(from);
            gates.Insert(to, g);
            SetCheckpoints(track, gates, "Reorder Checkpoints");
        }

        static void Remove(Component track, int i)
        {
            var gates = Checkpoints(track);
            var g = gates[i];
            gates.RemoveAt(i);
            SetCheckpoints(track, gates, "Remove Checkpoint");
            if (g != null) Undo.DestroyObjectImmediate(g.gameObject);
        }

        // names follow the order, so the hierarchy reads like the route
        static void RenameGates(Component track)
        {
            var gates = Checkpoints(track);
            for (int i = 0; i < gates.Count; i++)
            {
                if (gates[i] == null) continue;
                string n = i == gates.Count - 1 ? FinishName : "Checkpoint " + (i + 1);
                if (gates[i].name != n) { Undo.RecordObject(gates[i].gameObject, "Rename"); gates[i].name = n; }
                gates[i].transform.SetSiblingIndex(i);
            }
        }

        /// <summary>Turns every gate to face along the route: from the point before it towards the point after it.</summary>
        public static void AimAlongRoute(Component track)
        {
            var scene = track.gameObject.scene;
            var gates = Checkpoints(track).Where(g => g != null).ToList();
            if (gates.Count == 0) return;
            int laps = new SerializedObject(track).FindProperty("laps").intValue;
            Vector3 start = StartPos(scene, gates[0].transform.position);
            for (int i = 0; i < gates.Count; i++)
            {
                Vector3 prev = i > 0 ? gates[i - 1].transform.position : start;
                Vector3 next = i < gates.Count - 1 ? gates[i + 1].transform.position
                             : laps > 1 ? gates[0].transform.position : gates[i].transform.position + (gates[i].transform.position - prev);
                Vector3 here = gates[i].transform.position;
                Vector3 dir = (here - prev).normalized + (next - here).normalized;
                Undo.RecordObject(gates[i].transform, "Aim Gates");
                gates[i].transform.rotation = Flat(dir.sqrMagnitude > 1e-4f ? dir : here - prev);
            }
            Dirty(scene);
        }

        public static void SnapToGround(Component track)
        {
            var scene = track.gameObject.scene;
            foreach (var g in Checkpoints(track).Where(g => g != null))
            {
                Undo.RecordObject(g.transform, "Gates on Ground");
                g.transform.position = Ground(g.transform.position + Vector3.up * 2f);
            }
            var s = FindStart(scene);
            if (s != null) { Undo.RecordObject(s.transform, "Car Start on Ground"); s.transform.position = Ground(s.transform.position + Vector3.up * 2f); }
            Dirty(scene);
        }

        /// <summary>
        /// A test circuit: a 400 m pad (on the Level layer, so the game drives and shoots on it like level geometry), the
        /// car start and 2 laps of a 160 x 120 m rectangle with 3 checkpoints and the finish just in front of the car.
        /// </summary>
        public static Component DemoCircuit(Vector3 centre)
        {
            var scene = SceneManager.GetActiveScene();
            var pad = GameObject.CreatePrimitive(PrimitiveType.Plane);
            Undo.RegisterCreatedObjectUndo(pad, "Demo Circuit");
            pad.name = "Demo Pad";
            pad.transform.position = centre;
            pad.transform.localScale = new Vector3(40f, 1f, 40f);
            int level = LayerMask.NameToLayer("Level");
            if (level >= 0) pad.layer = level;
            GameObjectUtility.SetStaticEditorFlags(pad, StaticEditorFlags.ContributeGI | StaticEditorFlags.NavigationStatic | StaticEditorFlags.BatchingStatic);
            Physics.SyncTransforms();

            Vector3 C(float x, float z) => centre + new Vector3(x, 0f, z);
            PlaceStart(C(-70f, -60f), Quaternion.Euler(0f, 90f, 0f));
            var start = FindStart(scene);
            if (start != null && start.transform.position != C(-70f, -60f))
            {
                Undo.RecordObject(start.transform, "Demo Circuit");
                start.transform.SetPositionAndRotation(C(-70f, -60f), Quaternion.Euler(0f, 90f, 0f));
            }
            var track = CreateTrack(scene);
            var so = new SerializedObject(track);
            so.FindProperty("laps").intValue = 2;
            so.ApplyModifiedProperties();
            var finish = Checkpoints(track)[0];
            Undo.RecordObject(finish.transform, "Demo Circuit");
            finish.transform.SetPositionAndRotation(C(-50f, -60f), Quaternion.Euler(0f, 90f, 0f));
            AddCheckpoint(track, C(80f, 0f));
            AddCheckpoint(track, C(0f, 60f));
            AddCheckpoint(track, C(-80f, 0f));
            AimAlongRoute(track);
            foreach (var g in Checkpoints(track))
            {
                var gso = new SerializedObject(g);
                gso.FindProperty("size").vector3Value = new Vector3(30f, 6f, 4f);
                gso.ApplyModifiedProperties();
            }
            Dirty(scene);
            return track;
        }

        // ---------------------------------------------------------------- track key

        /// <summary>
        /// The track layout's key, exactly as the game computes it (BW_RaceRun.TrackKey): laps + every gate's position
        /// (10 cm), heading and width/depth, FNV-1a 64. Names the track's Steam leaderboard, so the game's Workshop list
        /// can show it before anyone has raced; moving a gate makes a new board.
        /// </summary>
        public static string TrackKey(Component track)
        {
            if (track == null) return null;
            var so = new SerializedObject(track);
            var sb = new System.Text.StringBuilder();
            sb.Append(Mathf.Max(1, so.FindProperty("laps").intValue)).Append('|');
            foreach (var c in Checkpoints(track))
            {
                if (c == null) continue;
                var p = c.transform.position;
                var size = new SerializedObject(c).FindProperty("size").vector3Value;
                sb.Append(Mathf.RoundToInt(p.x * 10)).Append(',').Append(Mathf.RoundToInt(p.y * 10)).Append(',').Append(Mathf.RoundToInt(p.z * 10)).Append(',')
                  .Append(Mathf.RoundToInt(c.transform.eulerAngles.y)).Append(',')
                  .Append(Mathf.RoundToInt(size.x * 10)).Append(',').Append(Mathf.RoundToInt(size.z * 10)).Append(';');
            }
            ulong h = 14695981039346656037UL;
            foreach (char ch in sb.ToString()) { h ^= ch; h *= 1099511628211UL; }
            return h.ToString("x16");
        }

        /// <summary>The key of the first track in a scene (opened additively when it isn't), null without one.</summary>
        public static string TrackKeyOfScene(string scenePath)
        {
            var already = SceneManager.GetSceneByPath(scenePath);
            bool open = already.IsValid() && already.isLoaded;
            var scene = open ? already : EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            try { return TrackKey(FindTrack(scene)); }
            finally { if (!open) EditorSceneManager.CloseScene(scene, true); }
        }

        // ---------------------------------------------------------------- scene view

        [InitializeOnLoadMethod]
        static void Hook() => SceneView.duringSceneGui += Draw;

        static readonly Color RouteColor = new Color(0.3f, 0.85f, 1f, 0.9f);
        static readonly Color GateColor = new Color(0.3f, 0.85f, 1f, 0.8f);
        static readonly Color FinishColor = new Color(1f, 0.82f, 0.25f, 0.95f);
        static readonly Color StartColor = new Color(0.45f, 1f, 0.45f, 0.9f);

        static void Draw(SceneView sv)
        {
            if (Event.current.type != EventType.Repaint || TrackType == null) return;
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                var scene = SceneManager.GetSceneAt(s);
                var start = FindStart(scene);
                var track = FindTrack(scene);
                if (start == null && track == null) continue;

                if (start != null)
                {
                    var t = start.transform;
                    using (new Handles.DrawingScope(StartColor, Matrix4x4.TRS(t.position, t.rotation, Vector3.one)))
                    {
                        Handles.DrawWireCube(new Vector3(0f, CarSize.y * 0.5f, 0f), CarSize);
                        Handles.DrawLine(new Vector3(0f, 0.05f, CarSize.z * 0.5f), new Vector3(0f, 0.05f, CarSize.z * 0.5f + 3f), 3f);
                        Handles.DrawLine(new Vector3(-0.7f, 0.05f, CarSize.z * 0.5f + 2f), new Vector3(0f, 0.05f, CarSize.z * 0.5f + 3f), 3f);
                        Handles.DrawLine(new Vector3(0.7f, 0.05f, CarSize.z * 0.5f + 2f), new Vector3(0f, 0.05f, CarSize.z * 0.5f + 3f), 3f);
                    }
                    Handles.Label(t.position + Vector3.up * 2f, "Car start", EditorStyles.whiteBoldLabel);
                }
                if (track == null) continue;

                var gates = Checkpoints(track).Where(g => g != null).ToList();
                int laps = new SerializedObject(track).FindProperty("laps").intValue;
                Vector3 prev = start != null ? start.transform.position : (gates.Count > 0 ? gates[0].transform.position : Vector3.zero);
                for (int i = 0; i < gates.Count; i++)
                {
                    var g = gates[i];
                    bool finish = i == gates.Count - 1;
                    var size = new SerializedObject(g).FindProperty("size").vector3Value;
                    var t = g.transform;
                    var col = finish ? FinishColor : GateColor;
                    using (new Handles.DrawingScope(col, Matrix4x4.TRS(t.position, t.rotation, Vector3.one)))
                    {
                        Handles.DrawWireCube(new Vector3(0f, size.y * 0.5f, 0f), size);
                        // driving direction through the gate
                        Handles.DrawLine(new Vector3(0f, 0.1f, -size.z * 0.5f), new Vector3(0f, 0.1f, size.z * 0.5f + 2f), 3f);
                        Handles.DrawLine(new Vector3(-1f, 0.1f, size.z * 0.5f + 0.8f), new Vector3(0f, 0.1f, size.z * 0.5f + 2f), 3f);
                        Handles.DrawLine(new Vector3(1f, 0.1f, size.z * 0.5f + 0.8f), new Vector3(0f, 0.1f, size.z * 0.5f + 2f), 3f);
                    }
                    Handles.Label(t.position + Vector3.up * (size.y + 0.6f), finish ? (laps > 1 ? "FINISH / START" : "FINISH") : (i + 1).ToString(), EditorStyles.whiteBoldLabel);
                    Handles.color = RouteColor;
                    Handles.DrawLine(prev + Vector3.up * 0.3f, t.position + Vector3.up * 0.3f, 2f);
                    prev = t.position;
                }
                if (laps > 1 && gates.Count > 1)
                {
                    Handles.color = new Color(RouteColor.r, RouteColor.g, RouteColor.b, 0.5f);
                    Handles.DrawDottedLine(prev + Vector3.up * 0.3f, gates[0].transform.position + Vector3.up * 0.3f, 6f);
                }
            }
        }
    }
}
