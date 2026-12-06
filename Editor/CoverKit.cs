using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Player cover, parkour and level borders, set up the way the game's own levels do it:
    ///  * cover/parkour volume = invisible box on CoverParkourOnly, tagged GTag_Cover, with JW_ParkourableEntity
    ///    (vault/climb picked by the player from the box height: up to 1.2 m vault, up to 1.9 m climb) and bw_CoverEntity.
    ///    CoverParkourOnly doesn't stop bullets or enemy sight, so a volume goes OVER a solid prop on the Level layer.
    ///  * border = invisible solid box on Ignore Raycast: blocks movement, not bullets, sight or the camera.
    /// </summary>
    public static class CoverKit
    {
        public const string CoverRootName = "Cover Volumes";
        public const string BorderRootName = "Borders";
        public const string CoverTag = "GTag_Cover";
        public const string CoverLayerName = "CoverParkourOnly";
        public const string LevelLayerName = "Level";
        public const float StepHeight = 0.19f, VaultHeight = 1.2f, ClimbHeight = 1.9f;

        public enum Kind { Vault, SlideVault, Climb, CoverOnly }

        static Type T(string name) => Type.GetType(name + ", Assembly-CSharp");

        public static int Layer(string name)
        {
            var layers = SdkInfo.Load().layers;
            int i = layers != null ? Array.IndexOf(layers, name) : -1;
            return i >= 0 ? i : LayerMask.NameToLayer(name);
        }

        // the volumes need the game's tag + layer to exist in this project
        static bool EnsureProject()
        {
            if (!UnityEditorInternal.InternalEditorUtility.tags.Contains(CoverTag) || LayerMask.LayerToName(Layer(CoverLayerName)) != CoverLayerName)
                ProjectSetup.ApplyLayersAndTags();
            if (UnityEditorInternal.InternalEditorUtility.tags.Contains(CoverTag) && Layer(CoverLayerName) >= 0) return true;
            EditorUtility.DisplayDialog("Mod SDK", $"The '{CoverTag}' tag or '{CoverLayerName}' layer is missing and couldn't be added. Run {ProjectSetup.MenuPath.Replace("/", " > ")}.", "OK");
            return false;
        }

        static GameObject Root(string name)
        {
            var go = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(r => r.name == name);
            if (go != null) return go;
            go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            return go;
        }

        public static Kind KindForHeight(float h) => h <= VaultHeight ? Kind.Vault : h <= ClimbHeight ? Kind.Climb : Kind.CoverOnly;

        /// <summary>One volume, world-space box (centre, rotation, size).</summary>
        public static GameObject CreateVolume(Kind kind, Vector3 centre, Quaternion rotation, Vector3 size, Transform parent = null)
        {
            if (!EnsureProject()) return null;
            var go = new GameObject($"Cover Volume ({kind})");
            Undo.RegisterCreatedObjectUndo(go, "Create cover volume");
            go.transform.SetParent(parent != null ? parent : Root(CoverRootName).transform, false);
            go.transform.SetPositionAndRotation(centre, rotation);
            go.transform.localScale = size;   // unit box scaled, like the game's NavPreset volumes
            go.layer = Layer(CoverLayerName);
            go.tag = CoverTag;
            var box = Undo.AddComponent<BoxCollider>(go);
            NavKit.Block(box);   // enemies collide with it: the NavMesh mustn't run over a low one

            var cover = T("bw_CoverEntity");
            if (cover != null) Undo.AddComponent(go, cover);
            if (kind != Kind.CoverOnly)
            {
                var pk = T("JW_ParkourableEntity");
                if (pk != null)
                {
                    var c = Undo.AddComponent(go, pk);
                    if (kind == Kind.SlideVault)
                    {
                        var so = new SerializedObject(c);
                        so.FindProperty("slidable").boolValue = true;
                        so.FindProperty("xOffset").floatValue = 0.226f;   // the game's SlideVault preset
                        so.FindProperty("yOffset").floatValue = 0.226f;
                        so.ApplyModifiedPropertiesWithoutUndo();
                    }
                }
            }
            return go;
        }

        // ---------------------------------------------------------------- menus: single volumes

        static void Place(Kind kind, Vector3 size)
        {
            var sv = SceneView.lastActiveSceneView;
            var at = sv != null ? sv.pivot : Vector3.zero;
            var go = CreateVolume(kind, at + Vector3.up * size.y * 0.5f, Quaternion.identity, size);
            if (go != null) Selection.activeGameObject = go;
        }

        [MenuItem("GameObject/Blackwood Mod SDK/Cover/Low Cover - Vault", false, 20)]
        static void MenuVault() => Place(Kind.Vault, new Vector3(2f, 1f, 0.8f));
        [MenuItem("GameObject/Blackwood Mod SDK/Cover/Low Cover - Slide Vault", false, 21)]
        static void MenuSlide() => Place(Kind.SlideVault, new Vector3(2f, 1f, 0.8f));
        [MenuItem("GameObject/Blackwood Mod SDK/Cover/High Cover - Climb", false, 22)]
        static void MenuClimb() => Place(Kind.Climb, new Vector3(2f, 1.6f, 0.8f));
        [MenuItem("GameObject/Blackwood Mod SDK/Cover/Tall Cover - No Parkour", false, 23)]
        static void MenuCoverOnly() => Place(Kind.CoverOnly, new Vector3(2f, 2.4f, 0.8f));

        // ---------------------------------------------------------------- fit to props

        public const string FitMenu = "GameObject/Blackwood Mod SDK/Cover/Fit Cover To Selected Props (Player + Enemies)";
        const string FitPlayerOnlyMenu = "GameObject/Blackwood Mod SDK/Cover/Fit Player Volumes Only";

        [MenuItem(FitMenu, false, 10)]
        [MenuItem("Blackwood Mod SDK/Create/Cover From Selected Props", priority = 21)]
        static void MenuFit()
        {
            var r = FitToProps(Selection.gameObjects, enemyPosts: true);
            if (r != null) EditorUtility.DisplayDialog("Mod SDK", r, "OK");
        }

        [MenuItem(FitPlayerOnlyMenu, false, 11)]
        static void MenuFitPlayer()
        {
            var r = FitToProps(Selection.gameObjects, enemyPosts: false);
            if (r != null) EditorUtility.DisplayDialog("Mod SDK", r, "OK");
        }

        [MenuItem(FitMenu, true)]
        [MenuItem(FitPlayerOnlyMenu, true)]
        [MenuItem("Blackwood Mod SDK/Create/Cover From Selected Props", true)]
        static bool MenuFitValid() => Selection.gameObjects.Length > 0;

        /// <summary>
        /// Per selected prop: a player cover/parkour volume fitted to its meshes in the prop's own orientation (type
        /// from the height) and, with enemyPosts, enemy cover posts around it. Run again after moving props: volumes
        /// already in place and posts closer than 1.04 m to an existing one are skipped. Null when nothing selected.
        /// </summary>
        public static string FitToProps(IEnumerable<GameObject> props, bool enemyPosts = true)
        {
            var list = props?.Where(p => p != null).Distinct().ToList() ?? new List<GameObject>();
            if (list.Count == 0) return null;
            if (!EnsureProject()) return "Project not set up.";

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Cover Kit: fit volumes");

            int levelLayer = Layer(LevelLayerName);
            var made = new Dictionary<Kind, int>();
            var skipped = new List<string>();
            var noSolid = new List<string>();
            var postReport = new PostReport();
            var existingVolumes = Root(CoverRootName).GetComponentsInChildren<BoxCollider>(true).Select(c => c.transform).ToList();
            var fitted = new List<(GameObject prop, Vector3 centre, Quaternion rot, Vector3 size)>();
            foreach (var prop in list)
            {
                if (!LocalBounds(prop.transform, out var local)) { skipped.Add(prop.name + " (no mesh)"); continue; }
                var s = prop.transform.lossyScale;
                var exact = Vector3.Scale(local.size, new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)));
                // a little wider than the prop so the player's cover ray hits the volume first; height stays exact,
                // it's what the game reads to pick vault vs climb
                var size = exact + new Vector3(0.04f, 0f, 0.04f);
                if (size.y <= StepHeight) { skipped.Add(prop.name + $" ({size.y:F2} m, a step)"); continue; }
                var centre = prop.transform.TransformPoint(local.center);
                fitted.Add((prop, centre, prop.transform.rotation, exact));
                if (existingVolumes.Any(v => Vector3.Distance(v.position, centre) < 0.05f && Vector3.Distance(v.localScale, size) < 0.05f))
                    { skipped.Add(prop.name + " (already has a volume)"); }
                else
                {
                    var kind = KindForHeight(size.y);
                    CreateVolume(kind, centre, prop.transform.rotation, size);
                    made[kind] = made.TryGetValue(kind, out var n) ? n + 1 : 1;
                }
                if (!prop.GetComponentsInChildren<Collider>(true).Any(c => !c.isTrigger && c.gameObject.layer == levelLayer))
                    noSolid.Add(prop.name);
            }

            if (enemyPosts && fitted.Count > 0)
            {
                Physics.SyncTransforms();
                foreach (var f in fitted) PlacePosts(f.prop.name, f.centre, f.rot, f.size, postReport);
                WaveKit.SyncPostsAndZone();
            }
            Undo.CollapseUndoOperations(group);

            var msg = made.Count == 0 ? "No new volumes." : "Player volumes: " + string.Join(", ", made.Select(kv => $"{kv.Value} {kv.Key}"));
            if (enemyPosts) msg += "\n" + postReport;
            if (skipped.Count > 0) msg += "\nSkipped: " + string.Join(", ", skipped.Take(8)) + (skipped.Count > 8 ? " ..." : "");
            if (noSolid.Count > 0)
                msg += $"\n\n{noSolid.Count} prop(s) have no solid collider on the Level layer ({string.Join(", ", noSolid.Take(5))}). " +
                       "Cover volumes don't stop bullets or enemy sight; give the prop a collider on Level.";
            return msg;
        }

        // ---------------------------------------------------------------- enemy posts

        // From the enemy AI: a cover post is picked when its forward (blue axis) points toward the player, enemies
        // enter cover within 1 m of it with a clear chest-height line, low cover pops "up", high cover leans out the
        // side the post's end is on (right = Vector3.Cross(up, forward)). Posts stay >= 1.04 m apart.
        public const float PostStandOff = 0.55f, PostSpacing = 1.04f, HighCoverHeight = 1.4f, PostEndInset = 0.35f;

        public sealed class PostReport
        {
            public int low, high;
            public readonly List<string> skipped = new List<string>();
            public bool noNavMesh;
            public override string ToString()
            {
                var s = $"Enemy cover posts: {low} low (pop up), {high} high (lean out)";
                if (noNavMesh) s += "\nNo NavMesh under some posts: bake it, then run this again (posts already placed are kept).";
                if (skipped.Count > 0) s += $"\nPosts skipped: {skipped.Count} ({string.Join("; ", skipped.Take(5))}{(skipped.Count > 5 ? " ..." : "")})";
                return s;
            }
        }

        static void PlacePosts(string propName, Vector3 centre, Quaternion rot, Vector3 size, PostReport report)
        {
            var postType = T("bw_PostComponent");
            var lib = WaveKit.EnsurePostLibrary();
            if (postType == null || lib == null) { report.skipped.Add("no post library type in the SDK stub"); return; }

            // horizontal box axes
            Vector3 ax = Flat(rot * Vector3.right), az = Flat(rot * Vector3.forward);
            float bottom = centre.y - size.y * 0.5f;
            bool high = size.y > HighCoverHeight;

            // faces: the two long sides; all four when the prop is about square
            var faces = new List<(Vector3 normal, Vector3 along, float halfDepth, float length)>();
            bool xLong = size.x >= size.z;
            Vector3 longAxis = xLong ? ax : az, shortAxis = xLong ? az : ax;
            float longLen = xLong ? size.x : size.z, shortLen = xLong ? size.z : size.x;
            faces.Add((shortAxis, longAxis, shortLen * 0.5f, longLen));
            faces.Add((-shortAxis, longAxis, shortLen * 0.5f, longLen));
            if (longLen < shortLen * 1.3f)
            {
                faces.Add((longAxis, shortAxis, longLen * 0.5f, shortLen));
                faces.Add((-longAxis, shortAxis, longLen * 0.5f, shortLen));
            }

            var existing = lib.GetComponentsInChildren(postType, true).Select(p => p.transform.position).ToList();
            int levelMask = 1 << Layer(LevelLayerName);
            foreach (var face in faces)
            {
                var fwd = -face.normal;   // the post looks at the cover
                var faceCentre = new Vector3(centre.x, bottom, centre.z) + face.normal * face.halfDepth;
                var offsets = new List<float>();
                if (!high)
                {
                    int count = Mathf.Max(1, Mathf.FloorToInt(face.length / 1.3f));
                    float step = face.length / count;
                    for (int i = 0; i < count; i++) offsets.Add((i + 0.5f) * step - face.length * 0.5f);
                }
                else
                {
                    float end = face.length * 0.5f - PostEndInset;
                    if (end * 2f >= PostSpacing) { offsets.Add(-end); offsets.Add(end); }
                    else offsets.Add(0f);   // narrow pillar: one post, leans out its right
                }

                foreach (var off in offsets)
                {
                    var p = faceCentre + face.along * off + face.normal * PostStandOff;
                    var where = $"{propName}";
                    if (!Ground(p, out var ground, report)) { report.skipped.Add(where + ": no ground"); continue; }
                    if (existing.Any(e => Vector3.Distance(e, ground) < PostSpacing)) { report.skipped.Add(where + ": too close to another post"); continue; }
                    // the cover has to be right in front of the post at chest height, or the enemy hides behind nothing
                    float chest = Mathf.Min(0.5f, size.y * 0.5f);
                    if (!Physics.Raycast(ground + Vector3.up * chest, fwd, PostStandOff + 1f, levelMask, QueryTriggerInteraction.Ignore))
                    { report.skipped.Add(where + ": no solid Level collider in front"); continue; }

                    var go = new GameObject($"Cover Post ({propName})");
                    Undo.RegisterCreatedObjectUndo(go, "Create cover post");
                    go.transform.SetParent(lib.transform, false);
                    go.transform.SetPositionAndRotation(ground, Quaternion.LookRotation(fwd, Vector3.up));
                    var post = Undo.AddComponent(go, postType);
                    var so = new SerializedObject(post);
                    so.FindProperty("postType").intValue = 0;
                    so.FindProperty("postModifier").intValue = high ? 1 : 0;
                    so.FindProperty("isHighCover").boolValue = high;
                    // enum order in the game: none, up, left, right, leftUp
                    int open = 1;
                    if (high) open = Vector3.Dot(face.along * off, Vector3.Cross(Vector3.up, fwd)) >= 0f ? 3 : 2;
                    so.FindProperty("openType").enumValueIndex = open;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    existing.Add(ground);
                    if (high) report.high++; else report.low++;
                }
            }
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward; }

        // on the NavMesh when there is one (enemies have to reach the post), else on the ground below
        static bool Ground(Vector3 p, out Vector3 ground, PostReport report)
        {
            if (UnityEngine.AI.NavMesh.SamplePosition(p + Vector3.up * 0.2f, out var hit, 0.6f, UnityEngine.AI.NavMesh.AllAreas)
                && new Vector2(hit.position.x - p.x, hit.position.z - p.z).magnitude < 0.35f)
            { ground = hit.position; return true; }
            report.noNavMesh = true;
            if (Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out var rh, 3f, ~0, QueryTriggerInteraction.Ignore)) { ground = rh.point; return true; }
            ground = p;
            return false;
        }

        // bounds of every mesh under t, in t's local space (unscaled)
        static bool LocalBounds(Transform t, out Bounds b)
        {
            b = default;
            bool any = false;
            var inv = t.worldToLocalMatrix;
            foreach (var mf in t.GetComponentsInChildren<MeshFilter>(false))
            {
                var mr = mf.GetComponent<MeshRenderer>();
                if (mf.sharedMesh == null || mr == null || !mr.enabled) continue;
                var mb = mf.sharedMesh.bounds;
                var m = inv * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = m.MultiplyPoint3x4(corner);
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
            }
            // worldToLocal undoes t's scale, so b is in t's unscaled local units; the caller multiplies by lossyScale
            return any;
        }

        // ---------------------------------------------------------------- borders

        [MenuItem("GameObject/Blackwood Mod SDK/Border Wall", false, 16)]
        static void MenuBorder()
        {
            var sv = SceneView.lastActiveSceneView;
            var at = sv != null ? sv.pivot : Vector3.zero;
            var go = CreateBorder(at + Vector3.up * 3f, Quaternion.identity, new Vector3(10f, 6f, 0.5f));
            Selection.activeGameObject = go;
        }

        /// <summary>Invisible wall that keeps the player in: Ignore Raycast, solid, like the game's "Border" objects.</summary>
        public static GameObject CreateBorder(Vector3 centre, Quaternion rotation, Vector3 size)
        {
            var go = new GameObject("Border Wall");
            Undo.RegisterCreatedObjectUndo(go, "Create border wall");
            go.transform.SetParent(Root(BorderRootName).transform, false);
            go.transform.SetPositionAndRotation(centre, rotation);
            go.transform.localScale = size;
            go.layer = 2; // Ignore Raycast (built-in)
            Undo.AddComponent<BoxCollider>(go);
            return go;
        }
    }
}
