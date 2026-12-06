using System;
using System.Collections.Generic;
using System.Linq;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// The NavMesh the game's enemies walk on. Three things go wrong with a plain bake (all found on Hong Kong Holdout):
    ///  * enemies collide with more than the Level layer (Default, Ignore Raycast, CoverParkourOnly...), so a bake of Level
    ///    alone runs through boxes and cover volumes and enemies get stuck pushing into them;
    ///  * low cover volumes (rubbish piles, crates) are short enough to step onto, so the NavMesh goes over them while the
    ///    enemy's capsule can't: each cover volume gets a Not Walkable NavMeshModifierVolume a little bigger than it;
    ///  * posts that end up off the new NavMesh are never reached: they're moved onto it or removed, then the post
    ///    library is refreshed (an emptied entry makes the encounter coordinator throw and enemies stay at their spawns).
    /// </summary>
    public static class NavKit
    {
        public const string BakeMenu = "Blackwood Mod SDK/NavMesh/Set Up and Bake";
        public const string BlockCoverMenu = "Blackwood Mod SDK/NavMesh/Block Cover Volumes";
        public const string SurfaceName = "NavMesh";

        // the layers the game's Enemy layer collides with that hold level geometry (Physics settings); characters,
        // triggers, water and UI are left out
        public static readonly string[] BakeLayerNames = { "Default", "Ignore Raycast", "Level", "CoverParkourOnly", "StairCollider" };

        // how far past a cover volume the NavMesh stops: an enemy's capsule is 0.32 m, the NavMesh edge is its centre
        public const float CoverMargin = 0.2f;

        public static int BakeMask
        {
            get
            {
                int m = 0;
                foreach (var n in BakeLayerNames)
                {
                    int l = LayerMask.NameToLayer(n);
                    if (l >= 0) m |= 1 << l;
                }
                return m;
            }
        }

        public static int NotWalkable => NavMesh.GetAreaFromName("Not Walkable");

        static Type T(string name) => Type.GetType(name + ", Assembly-CSharp");

        // ---------------------------------------------------------------- cover volumes

        public static bool IsCoverVolume(BoxCollider b) =>
            b != null && !b.isTrigger && b.gameObject.layer == CoverKit.Layer(CoverKit.CoverLayerName);

        public static List<BoxCollider> CoverVolumes(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<BoxCollider>(true)).Where(IsCoverVolume).ToList();

        /// <summary>True when the volume has a Not Walkable modifier that covers it.</summary>
        public static bool IsBlocked(BoxCollider b)
        {
            var m = b.GetComponent<NavMeshModifierVolume>();
            return m != null && m.area == NotWalkable && m.size.x >= b.size.x && m.size.y >= b.size.y && m.size.z >= b.size.z;
        }

        /// <summary>Adds (or fits) the Not Walkable modifier of one cover volume. True when something changed.</summary>
        public static bool Block(BoxCollider b)
        {
            var s = b.transform.lossyScale;
            float Pad(float scale) => 2f * CoverMargin / Mathf.Max(0.01f, Mathf.Abs(scale));
            var size = b.size + new Vector3(Pad(s.x), Pad(s.y), Pad(s.z));
            var m = b.GetComponent<NavMeshModifierVolume>();
            if (m != null && m.area == NotWalkable && m.center == b.center && m.size == size) return false;
            if (m == null) m = Undo.AddComponent<NavMeshModifierVolume>(b.gameObject);
            else Undo.RecordObject(m, "Block cover volume");
            m.center = b.center;
            m.size = size;
            m.area = NotWalkable;
            return true;
        }

        public static int BlockAll(Scene scene)
        {
            int n = 0;
            foreach (var b in CoverVolumes(scene)) if (Block(b)) n++;
            if (n > 0) EditorSceneManager.MarkSceneDirty(scene);
            return n;
        }

        [MenuItem(BlockCoverMenu, priority = 51)]
        static void MenuBlockCover()
        {
            int n = BlockAll(SceneManager.GetActiveScene());
            EditorUtility.DisplayDialog("Block Cover Volumes", n == 0 ? "Every cover volume already keeps the NavMesh off it."
                : $"{n} cover volume(s) now keep the NavMesh off them. Bake the NavMesh again ({BakeMenu.Replace("/", " > ")}).", "OK");
        }

        // ---------------------------------------------------------------- surface

        public static List<NavMeshSurface> Surfaces(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<NavMeshSurface>(true)).ToList();

        /// <summary>What's wrong with how a surface collects geometry for the game's enemies, or null.</summary>
        public static string SurfaceProblem(NavMeshSurface s)
        {
            if (s.useGeometry != NavMeshCollectGeometry.PhysicsColliders)
                return "bakes render meshes instead of colliders (enemies walk on and bump into colliders)";
            int missing = BakeMask & ~s.layerMask;
            if (missing != 0)
                return "leaves out " + string.Join(", ", Enumerable.Range(0, 32).Where(i => (missing & (1 << i)) != 0).Select(LayerMask.LayerToName));
            if (s.collectObjects == CollectObjects.Children)
                return "only collects its own children";
            return null;
        }

        static NavMeshSurface SetUpSurface(Scene scene, List<string> report)
        {
            var surfaces = Surfaces(scene);
            NavMeshSurface s;
            if (surfaces.Count == 0)
            {
                var go = new GameObject(SurfaceName);
                Undo.RegisterCreatedObjectUndo(go, "Create NavMesh");
                SceneManager.MoveGameObjectToScene(go, scene);
                s = Undo.AddComponent<NavMeshSurface>(go);
                s.collectObjects = CollectObjects.All;
                report.Add($"added a NavMesh Surface ('{SurfaceName}', collects the whole scene)");
            }
            else
            {
                s = surfaces[0];
                if (surfaces.Count > 1) report.Add($"{surfaces.Count} NavMesh Surfaces in the scene: only '{s.name}' was set up and baked");
                Undo.RecordObject(s, "Set up NavMesh");
                if (s.collectObjects == CollectObjects.Children) { s.collectObjects = CollectObjects.All; report.Add("collects the whole scene (was: its children only)"); }
            }
            if (s.useGeometry != NavMeshCollectGeometry.PhysicsColliders) { s.useGeometry = NavMeshCollectGeometry.PhysicsColliders; report.Add("bakes colliders (was: render meshes)"); }
            int want = BakeMask;
            if ((s.layerMask & want) != want || (s.layerMask & ~want) != 0)
            {
                s.layerMask = want;
                report.Add("bakes the layers enemies collide with: " + string.Join(", ", BakeLayerNames.Where(n => LayerMask.NameToLayer(n) >= 0)));
            }
            s.agentTypeID = 0;
            return s;
        }

        /// <summary>Bakes and keeps the result in an asset (BuildNavMesh alone only bakes in memory).</summary>
        static void BakeAndSave(NavMeshSurface s, Scene scene)
        {
            var oldPath = s.navMeshData != null ? AssetDatabase.GetAssetPath(s.navMeshData) : null;
            Physics.SyncTransforms();
            s.BuildNavMesh();
            var built = s.navMeshData;
            NavMeshData asset;
            if (!string.IsNullOrEmpty(oldPath) && oldPath.EndsWith(".asset", StringComparison.Ordinal))
            {
                asset = AssetDatabase.LoadAssetAtPath<NavMeshData>(oldPath);
                EditorUtility.CopySerialized(built, asset);
            }
            else
            {
                // next to the scene, where Unity's own Bake button puts it
                var dir = System.IO.Path.ChangeExtension(scene.path, null).Replace('\\', '/');
                if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder(System.IO.Path.GetDirectoryName(dir).Replace('\\', '/'), System.IO.Path.GetFileName(dir));
                var path = AssetDatabase.GenerateUniqueAssetPath($"{dir}/NavMesh-{s.name}.asset");
                asset = built;
                AssetDatabase.CreateAsset(asset, path);
            }
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            s.navMeshData = asset;
            s.RemoveData();
            s.AddData();
            EditorUtility.SetDirty(s);
        }

        // ---------------------------------------------------------------- the whole job

        public class Result
        {
            public List<string> lines = new List<string>();
            public int triangles, postsMoved, postsRemoved, spawnsOff;
        }

        public static Result SetUpAndBake(Scene scene)
        {
            var r = new Result();
            var s = SetUpSurface(scene, r.lines);
            int blocked = BlockAll(scene);
            if (blocked > 0) r.lines.Add($"{blocked} cover volume(s) now keep the NavMesh off them");
            BakeAndSave(s, scene);
            r.triangles = NavMesh.CalculateTriangulation().indices.Length / 3;
            r.lines.Add($"baked: {r.triangles} triangles");

            // everything is measured from the player start: a spot enemies can't path to from there is as good as off the mesh
            var start = scene.GetRootGameObjects().Select(g => g.transform).FirstOrDefault(t => t.name == WaveKit.PlayerStartName);
            var h0 = default(NavMeshHit);
            bool haveStart = start != null && NavMesh.SamplePosition(start.position, out h0, 2f, NavMesh.AllAreas);
            var path = new NavMeshPath();
            bool Reaches(Vector3 p) => !haveStart || (NavMesh.CalculatePath(p, h0.position, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete);
            if (start == null) r.lines.Add($"no '{WaveKit.PlayerStartName}': posts and spawns were only checked for being on the NavMesh");
            else if (!haveStart) r.lines.Add($"'{WaveKit.PlayerStartName}' isn't on the NavMesh: move it onto walkable ground and bake again");

            var postType = T("bw_PostComponent");
            if (postType != null)
            {
                var posts = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren(postType, true)).ToList();
                foreach (var post in posts)
                {
                    var p = post.transform.position;
                    if (NavMesh.SamplePosition(p, out var near, 1f, NavMesh.AllAreas) && Reaches(near.position)) continue;
                    if (NavMesh.SamplePosition(p, out var snap, 1.6f, NavMesh.AllAreas) && Mathf.Abs(snap.position.y - p.y) < 0.8f && Reaches(snap.position))
                    {
                        Undo.RecordObject(post.transform, "Move post onto NavMesh");
                        post.transform.position = snap.position;
                        r.postsMoved++;
                    }
                    else
                    {
                        Undo.DestroyObjectImmediate(post.gameObject);
                        r.postsRemoved++;
                    }
                }
                if (r.postsMoved > 0) r.lines.Add($"{r.postsMoved} post(s) moved onto the NavMesh (up to 1.6 m)");
                if (r.postsRemoved > 0) r.lines.Add($"{r.postsRemoved} post(s) removed: no NavMesh enemies can reach near them");
                if (r.postsMoved + r.postsRemoved > 0) WaveKit.SyncPostsAndZone();
            }

            var spawns = new List<Transform>(WaveKit.SpawnPoints());
            var spawner = T("BW_Spawner_PooledEnemy");
            if (spawner != null) spawns.AddRange(scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren(spawner, true)).Select(c => c.transform));
            var off = spawns.Where(t => !(NavMesh.SamplePosition(t.position, out var hs, 2f, NavMesh.AllAreas) && Reaches(hs.position))).ToList();
            r.spawnsOff = off.Count;
            if (off.Count > 0)
                r.lines.Add($"{off.Count} of {spawns.Count} spawn point(s)/spawner(s) can't reach the player start (first: '{off[0].name}' at {off[0].position:F1}). Move them onto walkable ground.");
            else if (spawns.Count > 0)
                r.lines.Add($"all {spawns.Count} spawn points/spawners can reach the player start");

            EditorSceneManager.MarkSceneDirty(scene);
            return r;
        }

        [MenuItem(BakeMenu, priority = 50)]
        static void MenuBake()
        {
            var scene = SceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(scene.path)) { EditorUtility.DisplayDialog("NavMesh", "Save the scene first: the NavMesh is stored next to it.", "OK"); return; }
            Result r;
            try { EditorUtility.DisplayProgressBar("NavMesh", "Baking...", 0.5f); r = SetUpAndBake(scene); }
            finally { EditorUtility.ClearProgressBar(); }
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[Mod SDK] NavMesh: " + string.Join("; ", r.lines));
            EditorUtility.DisplayDialog("NavMesh", "- " + string.Join("\n- ", r.lines), "OK");
        }
    }
}
