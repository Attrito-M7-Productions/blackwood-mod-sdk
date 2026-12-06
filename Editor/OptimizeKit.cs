using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Optimize Level: makes an imported environment cheap enough for the game. Every renderer and mesh collider costs
    /// CPU time each frame whatever its size, and city packs come as tens of thousands of small pieces (Hong Kong
    /// Holdout's first cut: 28000 renderers, unplayable). Two steps, each one undo:
    /// 1. Remove Hidden: deletes level pieces no player can see from where they can stand (sight lines from points on the
    ///    baked NavMesh that connect to the Player Start, to each piece, blocked by colliders on the Level layer).
    /// 2. Merge: combines the level's static meshes into one renderer per material per grid cell (LOD0 only) and its mesh
    ///    colliders into one collider per cell. Boxes, spheres and capsules are kept as they are.
    /// Leaves alone anything that isn't plain level geometry: game components, the kits' own objects, rigidbodies, triggers.
    /// Afterwards: bake the NavMesh, the lighting and Steam Audio again.
    /// </summary>
    public static class OptimizeKit
    {
        public const string MergedRootName = "Merged Level";
        const int LevelLayerMask = 1 << 7;   // "Level" (ProjectSetup's layer table)

        // roots the kits own: never optimized
        static readonly HashSet<string> KitRoots = new HashSet<string>
        {
            LightingKit.RootName, CoverKit.CoverRootName, CoverKit.BorderRootName, WaveKit.WavesRootName, WaveKit.SpawnPointsName,
            WaveKit.PlayerStartName, WaveKit.GlobalSetupName, WaveKit.MissionName, PrefabKit.RootName, SoundKit.SoundsRootName,
            SteamAudioKit.RootName, PickupKit.RootName, MergedRootName,
        };

        // components that may sit on or above level geometry without making it "special"
        static bool IsPlainComponent(Component c)
        {
            if (c == null || c is Transform || c is MeshFilter || c is MeshRenderer || c is Collider || c is LODGroup) return true;
            var ns = c.GetType().Namespace ?? "";
            return ns.StartsWith("Unity.AI.Navigation") || ns.StartsWith("SteamAudio");
        }

        /// <summary>Plain static level geometry: no game or kit component on it or above it, no rigidbody, no trigger.</summary>
        static bool IsPlain(GameObject go)
        {
            for (var t = go.transform; t != null; t = t.parent)
            {
                if (t.parent == null && KitRoots.Contains(t.name)) return false;
                foreach (var c in t.GetComponents<Component>())
                {
                    if (c == null) return false;   // missing script: leave it for the validator
                    if (c is Rigidbody) return false;
                    if (c is Collider col && col.isTrigger) return false;
                    if (!IsPlainComponent(c)) return false;
                }
            }
            return true;
        }

        public struct Counts { public int renderers, meshColliders; public long triangles; }

        public static Counts Count(Scene scene)
        {
            var c = new Counts();
            foreach (var r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>()))
            {
                if (!r.enabled) continue;
                c.renderers++;
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) for (int s = 0; s < mf.sharedMesh.subMeshCount; s++) c.triangles += mf.sharedMesh.GetIndexCount(s) / 3;
            }
            c.meshColliders = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshCollider>()).Count(m => m.enabled);
            return c;
        }

        // ------------------------------------------------------------------ 1. remove hidden

        /// <summary>Where players and enemies can be: points on the baked NavMesh, one per gridStep cell, at two eye heights.</summary>
        static List<Vector3> Viewpoints(float gridStep, int max)
        {
            var tri = NavMesh.CalculateTriangulation();
            var cells = new Dictionary<Vector3Int, Vector3>();
            for (int i = 0; i + 2 < tri.indices.Length; i += 3)
            {
                var c = (tri.vertices[tri.indices[i]] + tri.vertices[tri.indices[i + 1]] + tri.vertices[tri.indices[i + 2]]) / 3f;
                var key = new Vector3Int(Mathf.FloorToInt(c.x / gridStep), Mathf.FloorToInt(c.y / 2f), Mathf.FloorToInt(c.z / gridStep));
                if (!cells.ContainsKey(key)) cells[key] = c;
            }
            var points = cells.Values.ToList();
            // only where players can actually get to: NavMesh bakes also cover rooftops and closed-off yards, and from
            // up there nearly everything is in sight. Keep the points with a path from the player start.
            var start = WaveKit.PlayerStart();
            if (start != null && NavMesh.SamplePosition(start.position, out var from, 3f, NavMesh.AllAreas))
            {
                var path = new NavMeshPath();
                points = points.Where(p => NavMesh.CalculatePath(from.position, p, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete).ToList();
            }
            if (points.Count > max)
            {
                // spread evenly: every n-th
                float stride = points.Count / (float)max;
                points = Enumerable.Range(0, max).Select(i => points[(int)(i * stride)]).ToList();
            }
            var list = new List<Vector3>();
            foreach (var p in points) { list.Add(p + Vector3.up * 1.2f); list.Add(p + Vector3.up * 2.8f); }
            return list;
        }

        /// <summary>A removable piece: an LODGroup with its renderers, or a single renderer's object.</summary>
        static List<GameObject> Pieces(Scene scene)
        {
            var pieces = new HashSet<GameObject>();
            foreach (var r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(true)))
            {
                var lod = r.GetComponentInParent<LODGroup>(true);
                var go = lod != null ? lod.gameObject : r.gameObject;
                // part of a prefab instance: the whole instance is the piece (Unity can't delete inside one)
                if (PrefabUtility.IsPartOfPrefabInstance(go)) go = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
                // a piece goes as a whole, so everything under it has to be plain level geometry too
                if (!pieces.Contains(go) && IsPlain(go) && go.GetComponentsInChildren<Component>(true).All(IsPlainComponent)) pieces.Add(go);
            }
            return pieces.ToList();
        }

        /// <param name="smallSize">Also remove pieces whose biggest side is under this (m) when they are farther than
        /// <paramref name="farDistance"/> from where players can walk: pipes, AC units, cables and grilles on upper floors
        /// and distant buildings. 0 = off. Hong Kong Holdout: the backdrop's details were most of 10M triangles.</param>
        public static string RemoveHidden(float gridStep = 5f, int maxViewpoints = 200, float smallSize = 0f, float farDistance = 20f)
        {
            var scene = SceneManager.GetActiveScene();
            var eyes = Viewpoints(gridStep, maxViewpoints);
            if (eyes.Count == 0) return "No NavMesh baked: bake it first. Remove Hidden looks from where players and enemies can walk.";
            Physics.SyncTransforms();
            var pieces = Pieces(scene);
            var hidden = new List<GameObject>();
            int small = 0;
            // Sight lines are tested against what is DRAWN, not against colliders: a shopfront's collider is often one
            // slab across an opening the mesh leaves open, and testing against it deleted the walls behind (Hong Kong
            // Holdout 0.4.2: holes into the sky). Proxies of the opaque render meshes go into their own physics scene.
            var sight = EditorSceneManager.NewPreviewScene();
            var owner = new Dictionary<Collider, int>();
            bool hitBack = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = false;   // a single-sided surface seen from behind isn't drawn, so it hides nothing
            try
            {
                for (int i = 0; i < pieces.Count; i++)
                {
                    if (i % 500 == 0) EditorUtility.DisplayProgressBar("Optimize Level", $"Preparing sight lines: {i} / {pieces.Count}", i / (float)pieces.Count);
                    foreach (var r in pieces[i].GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (!r.enabled || !IsOpaque(r)) continue;
                        var lod = r.GetComponentInParent<LODGroup>();
                        if (lod != null && lod.GetLODs().Length > 0 && Array.IndexOf(lod.GetLODs()[0].renderers, r) < 0) continue;
                        var mf = r.GetComponent<MeshFilter>();
                        if (mf == null || mf.sharedMesh == null) continue;
                        var p = new GameObject("sight");
                        SceneManager.MoveGameObjectToScene(p, sight);
                        p.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                        p.transform.localScale = r.transform.lossyScale;
                        var c = p.AddComponent<MeshCollider>();
                        c.sharedMesh = mf.sharedMesh;
                        owner[c] = i;
                    }
                }
                var physics = sight.GetPhysicsScene();
                for (int i = 0; i < pieces.Count; i++)
                {
                    if (i % 200 == 0 && EditorUtility.DisplayCancelableProgressBar("Optimize Level", $"Checking what players can see: {i} / {pieces.Count}", i / (float)pieces.Count))
                        return "Cancelled: nothing removed.";
                    var go = pieces[i];
                    var rs = go.GetComponentsInChildren<Renderer>(true);
                    if (rs.Length == 0) continue;
                    var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                    if (smallSize > 0f && Mathf.Max(b.size.x, b.size.y, b.size.z) < smallSize && NearestEye(eyes, b) > farDistance)
                    { hidden.Add(go); small++; continue; }
                    if (!SeenFromAny(physics, owner, i, eyes, Targets(go, b))) hidden.Add(go);
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = hitBack;
                EditorSceneManager.ClosePreviewScene(sight);
                EditorUtility.ClearProgressBar();
            }

            if (hidden.Count == 0) return $"Every one of the {pieces.Count} level pieces can be seen from where players can be.";
            string undoNote = Destroy(scene, hidden, "Optimize Level: remove hidden");
            return $"Removed {hidden.Count} of {pieces.Count} level pieces: {hidden.Count - small} no player can see (checked from {eyes.Count} points on the NavMesh)" +
                   (small > 0 ? $", {small} small details more than {farDistance:0} m away" : "") + ". " + undoNote;
        }

        static float NearestEye(List<Vector3> eyes, Bounds b)
        {
            float best = float.MaxValue;
            foreach (var e in eyes) best = Mathf.Min(best, Mathf.Sqrt(b.SqrDistance(e)));
            return best;
        }

        // Unity's undo records every destroyed object; past a few thousand that takes longer than the work itself
        // (Hong Kong Holdout's merge: 40 minutes for 87000 objects). Big jobs back the scene file up instead.
        public const int UndoLimit = 3000;

        static string Destroy(Scene scene, List<GameObject> objects, string undoName)
        {
            if (objects.Count <= UndoLimit)
            {
                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName(undoName);
                foreach (var go in objects) if (go != null) Undo.DestroyObjectImmediate(go);
                Undo.CollapseUndoOperations(group);
                EditorSceneManager.MarkSceneDirty(scene);
                return "Undo brings them back.";
            }
            string backup = BackupScene(scene);
            foreach (var go in objects) if (go != null) UnityEngine.Object.DestroyImmediate(go);
            EditorSceneManager.MarkSceneDirty(scene);
            return $"Too many for undo: the scene as it was is saved as {backup}.";
        }

        /// <summary>Saves a copy of the scene file as it is on disk, next to it, before a big change.</summary>
        static string BackupScene(Scene scene)
        {
            if (scene.isDirty) EditorSceneManager.SaveScene(scene);
            string dir = Path.GetDirectoryName(scene.path).Replace('\\', '/');
            // outside the mod folder when possible: everything inside it ships with the mod
            string target = dir.StartsWith("Assets/Mods/") ? "Assets/_OptimizeBackups" : dir;
            if (!AssetDatabase.IsValidFolder(target)) AssetDatabase.CreateFolder("Assets", "_OptimizeBackups");
            string path = AssetDatabase.GenerateUniqueAssetPath($"{target}/{scene.name}_before_optimize.unity");
            AssetDatabase.CopyAsset(scene.path, path);
            return path;
        }

        /// <summary>Seen when, from some eye, a sight line to the piece reaches it before any other opaque surface.</summary>
        static bool SeenFromAny(PhysicsScene physics, Dictionary<Collider, int> owner, int piece, List<Vector3> eyes, List<Vector3> targets)
        {
            foreach (var eye in eyes)
                foreach (var t in targets)
                {
                    var d = t - eye; float dist = d.magnitude;
                    if (dist < 0.1f) return true;
                    if (!physics.Raycast(eye, d / dist, out var hit, dist + 0.05f, ~0, QueryTriggerInteraction.Ignore)) return true;
                    if (owner.TryGetValue(hit.collider, out int who) && who == piece) return true;
                }
            return false;
        }

        /// <summary>Points to look at on a piece: up to 24 vertices spread over its meshes, plus its centre.</summary>
        static List<Vector3> Targets(GameObject piece, Bounds b)
        {
            var list = new List<Vector3> { b.center };
            foreach (var mf in piece.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Vector3[] v;
                try { v = mf.sharedMesh.vertices; } catch { v = null; }
                if (v == null || v.Length == 0) continue;
                int step = Mathf.Max(1, v.Length / 24);
                var m = mf.transform.localToWorldMatrix;
                for (int i = 0; i < v.Length && list.Count < 25; i += step) list.Add(m.MultiplyPoint3x4(v[i]));
                if (list.Count >= 25) break;
            }
            if (list.Count == 1)   // no mesh data: the box corners
            {
                var e = b.extents * 0.85f;
                for (int k = 0; k < 8; k++) list.Add(b.center + new Vector3((k & 1) == 0 ? -e.x : e.x, (k & 2) == 0 ? -e.y : e.y, (k & 4) == 0 ? -e.z : e.z));
            }
            return list;
        }

        /// <summary>Hides what's behind it: opaque and not cut out (fabric, cables, posters with holes are see-through).</summary>
        static bool IsOpaque(Renderer r)
        {
            foreach (var m in r.sharedMaterials)
            {
                if (m == null) return false;
                if (m.HasProperty("_SurfaceType") && m.GetFloat("_SurfaceType") > 0.5f) return false;
                if (m.HasProperty("_AlphaCutoffEnable") && m.GetFloat("_AlphaCutoffEnable") > 0.5f) return false;
            }
            return true;
        }

        // ------------------------------------------------------------------ 2. merge

        /// <summary>Model files whose meshes the merge would read but can't (Read/Write off).</summary>
        public static List<string> UnreadableModels(Scene scene)
        {
            var paths = new HashSet<string>();
            foreach (var go in scene.GetRootGameObjects())
            {
                foreach (var mf in go.GetComponentsInChildren<MeshFilter>()) if (mf.sharedMesh != null && !mf.sharedMesh.isReadable) paths.Add(AssetDatabase.GetAssetPath(mf.sharedMesh));
                foreach (var mc in go.GetComponentsInChildren<MeshCollider>()) if (mc.sharedMesh != null && !mc.sharedMesh.isReadable) paths.Add(AssetDatabase.GetAssetPath(mc.sharedMesh));
            }
            return paths.Where(p => AssetImporter.GetAtPath(p) is ModelImporter).ToList();
        }

        public static void MakeReadable(IEnumerable<string> modelPaths)
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var p in modelPaths)
                    if (AssetImporter.GetAtPath(p) is ModelImporter mi && !mi.isReadable) { mi.isReadable = true; mi.SaveAndReimport(); }
            }
            finally { AssetDatabase.StopAssetEditing(); }
        }

        public static string Merge(float cellSize = 12f)
        {
            var scene = SceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(scene.path)) return "Save the scene first (the merged meshes are stored next to it).";
            var before = Count(scene);

            var vis = new Dictionary<string, List<CombineInstance>>();
            var visSource = new Dictionary<string, MeshRenderer>();
            var col = new Dictionary<string, List<CombineInstance>>();
            var colLayer = new Dictionary<string, int>();
            var usedRenderers = new List<MeshRenderer>();
            var usedColliders = new List<MeshCollider>();
            int skippedUnreadable = 0;
            // cells on the ground plan: a tall building stays one renderer per material per cell
            string Cell(Vector3 p) => $"{Mathf.FloorToInt(p.x / cellSize)}_{Mathf.FloorToInt(p.z / cellSize)}";

            foreach (var r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>()))
            {
                if (!r.enabled || !IsPlain(r.gameObject)) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                if (!mf.sharedMesh.isReadable) { skippedUnreadable++; continue; }
                var lod = r.GetComponentInParent<LODGroup>();
                if (lod != null)
                {
                    var lods = lod.GetLODs();
                    if (lods.Length > 0 && Array.IndexOf(lods[0].renderers, r) < 0) { usedRenderers.Add(r); continue; }   // lower LODs: dropped
                }
                var mats = r.sharedMaterials;
                string cell = Cell(r.bounds.center);
                for (int s = 0; s < mf.sharedMesh.subMeshCount && s < mats.Length; s++)
                {
                    if (mats[s] == null) continue;
                    string key = $"{cell}|{AssetDatabase.GetAssetPath(mats[s])}:{mats[s].name}|{r.gameObject.layer}|{r.shadowCastingMode}";
                    if (!vis.TryGetValue(key, out var list)) { vis[key] = list = new List<CombineInstance>(); visSource[key] = r; }
                    list.Add(new CombineInstance { mesh = mf.sharedMesh, subMeshIndex = s, transform = r.localToWorldMatrix });
                }
                usedRenderers.Add(r);
            }
            foreach (var c in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshCollider>()))
            {
                if (!c.enabled || c.convex || c.sharedMesh == null || !IsPlain(c.gameObject)) continue;
                if (!c.sharedMesh.isReadable) { skippedUnreadable++; continue; }
                string key = $"{Cell(c.bounds.center)}|{c.gameObject.layer}|{(c.sharedMaterial != null ? AssetDatabase.GetAssetPath(c.sharedMaterial) + ":" + c.sharedMaterial.name : "")}";
                if (!col.TryGetValue(key, out var list)) { col[key] = list = new List<CombineInstance>(); colLayer[key] = c.gameObject.layer; }
                for (int s = 0; s < c.sharedMesh.subMeshCount; s++)
                    list.Add(new CombineInstance { mesh = c.sharedMesh, subMeshIndex = s, transform = c.transform.localToWorldMatrix });
                usedColliders.Add(c);
            }
            if (vis.Count == 0 && col.Count == 0)
                return skippedUnreadable > 0 ? $"Nothing merged: {skippedUnreadable} meshes have Read/Write off. Make them readable first." : "Nothing to merge.";

            // big merges skip undo (see UndoLimit) and back the scene file up instead
            _useUndo = usedRenderers.Count + usedColliders.Count <= UndoLimit;
            string undoNote = _useUndo ? "Undo brings the level back as it was." : $"Too many objects for undo: the scene as it was is saved as {BackupScene(scene)}.";
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Optimize Level: merge");

            // Unity can't remove components inside a prefab instance: unpack the instances that hold merged parts
            var instances = usedRenderers.Select(r => r.gameObject).Concat(usedColliders.Select(c => c.gameObject))
                .Where(PrefabUtility.IsPartOfPrefabInstance).Select(PrefabUtility.GetOutermostPrefabInstanceRoot).Distinct().ToList();
            foreach (var inst in instances)
                if (inst != null) PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, _useUndo ? InteractionMode.UserAction : InteractionMode.AutomatedAction);

            string dir = Path.GetDirectoryName(scene.path).Replace('\\', '/');
            string assetPath = AssetDatabase.GenerateUniqueAssetPath($"{dir}/{scene.name}_merged.asset");
            bool first = true;
            Mesh Make(string name, List<CombineInstance> list, bool collision)
            {
                var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                m.CombineMeshes(list.ToArray(), true, true, false);
                m = collision ? PositionsOnly(m) : Compact(m);
                m.RecalculateBounds();
                m.Optimize();
                if (first) { AssetDatabase.CreateAsset(m, assetPath); first = false; } else AssetDatabase.AddObjectToAsset(m, assetPath);
                return m;
            }

            var root = new GameObject(MergedRootName);
            Undo.RegisterCreatedObjectUndo(root, "Create merged level");
            var visRoot = new GameObject("Visual"); visRoot.transform.SetParent(root.transform, false);
            var colRoot = new GameObject("Collision"); colRoot.transform.SetParent(root.transform, false);
            int n = 0;
            foreach (var kv in vis)
            {
                var src = visSource[kv.Key];
                var mesh = Make($"V{n++}_{src.sharedMaterials[0]?.name}", kv.Value, false);
                var go = new GameObject(mesh.name);
                go.transform.SetParent(visRoot.transform, false);
                go.layer = src.gameObject.layer;
                GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(src.gameObject));
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                var srcMats = src.sharedMaterials;
                mr.sharedMaterial = kv.Value.Count > 0 && kv.Value[0].subMeshIndex < srcMats.Length ? srcMats[kv.Value[0].subMeshIndex] : srcMats[0];
                mr.shadowCastingMode = src.shadowCastingMode;
                mr.receiveGI = src.receiveGI;
                mr.renderingLayerMask = src.renderingLayerMask;
            }
            n = 0;
            foreach (var kv in col)
            {
                var mesh = Make($"C{n++}", kv.Value, true);
                var go = new GameObject(mesh.name);
                go.transform.SetParent(colRoot.transform, false);
                go.layer = colLayer[kv.Key];
                go.isStatic = true;
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
            }
            AssetDatabase.SaveAssets();

            // take the merged parts off the originals, then drop objects that are left empty
            var touched = new HashSet<GameObject>();
            foreach (var r in usedRenderers)
            {
                if (r == null) continue;
                touched.Add(r.gameObject);
                var mf = r.GetComponent<MeshFilter>();
                Kill(r);
                if (mf != null) Kill(mf);
            }
            foreach (var c in usedColliders) { if (c == null) continue; touched.Add(c.gameObject); Kill(c); }
            foreach (var lod in touched.Where(g => g != null).Select(g => g.GetComponentInParent<LODGroup>()).Where(l => l != null).Distinct().ToList())
                Kill(lod);
            int removed = 0;
            foreach (var go in touched.Where(g => g != null).ToList()) removed += DropIfEmpty(go);

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            var after = Count(scene);
            return $"Renderers {before.renderers} -> {after.renderers}, mesh colliders {before.meshColliders} -> {after.meshColliders} " +
                   $"(meshes in {assetPath}; {removed} empty objects removed)." +
                   (skippedUnreadable > 0 ? $"\n{skippedUnreadable} meshes with Read/Write off were left as they were." : "") +
                   "\n" + undoNote + "\nNow bake the NavMesh, the lighting and Steam Audio again.";
        }

        static bool _useUndo = true;

        static void Kill(UnityEngine.Object o) { if (_useUndo) Undo.DestroyObjectImmediate(o); else UnityEngine.Object.DestroyImmediate(o); }

        /// <summary>A collider only needs positions and triangles.</summary>
        static Mesh PositionsOnly(Mesh src)
        {
            // merged pieces repeat their vertices once per normal/UV seam: weld them by position (1 mm), which also
            // drops the ones no triangle uses (Hong Kong Holdout: 11M collision vertices -> 1.2M)
            var v = src.vertices; var idx = src.triangles;
            var map = new Dictionary<Vector3Int, int>(); var welded = new List<Vector3>(); var outIdx = new List<int>(idx.Length);
            foreach (var i in idx)
            {
                var p = v[i];
                var key = new Vector3Int(Mathf.RoundToInt(p.x * 1000f), Mathf.RoundToInt(p.y * 1000f), Mathf.RoundToInt(p.z * 1000f));
                if (!map.TryGetValue(key, out int w)) { w = welded.Count; welded.Add(p); map[key] = w; }
                outIdx.Add(w);
            }
            var clean = new List<int>(outIdx.Count);
            for (int i = 0; i + 2 < outIdx.Count; i += 3)
                if (outIdx[i] != outIdx[i + 1] && outIdx[i + 1] != outIdx[i + 2] && outIdx[i] != outIdx[i + 2])
                { clean.Add(outIdx[i]); clean.Add(outIdx[i + 1]); clean.Add(outIdx[i + 2]); }
            var m = new Mesh { name = src.name, indexFormat = IndexFormat.UInt32 };
            m.SetVertices(welded);
            m.SetIndices(clean, MeshTopology.Triangles, 0);
            UnityEngine.Object.DestroyImmediate(src);
            return m;
        }

        /// <summary>
        /// Same mesh in a smaller vertex layout (what Unity's own mesh compression does): positions and the texture UVs
        /// stay full precision, normals and tangents go to 8 bits a channel, the lightmap UV to 16. About 40% less data
        /// in the mod and in memory, no visible difference.
        /// </summary>
        static Mesh Compact(Mesh m)
        {
            var pos = m.vertices; var nrm = m.normals; var tan = m.tangents;
            var uv0 = new List<Vector2>(); m.GetUVs(0, uv0);
            var uv1 = new List<Vector2>(); m.GetUVs(1, uv1);
            var col = m.colors32;
            var subs = Enumerable.Range(0, m.subMeshCount).Select(s => m.GetIndices(s)).ToArray();
            var layout = new List<VertexAttributeDescriptor> { new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3) };
            if (nrm.Length == pos.Length) layout.Add(new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4));
            if (tan.Length == pos.Length) layout.Add(new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.SNorm8, 4));
            if (col.Length == pos.Length) layout.Add(new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4));
            if (uv0.Count == pos.Length) layout.Add(new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2));
            if (uv1.Count == pos.Length) layout.Add(new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float16, 2));

            var c = new Mesh { name = m.name, indexFormat = IndexFormat.UInt32 };
            c.SetVertexBufferParams(pos.Length, layout.ToArray());
            c.SetVertices(pos);
            if (nrm.Length == pos.Length) c.SetNormals(nrm);
            if (tan.Length == pos.Length) c.SetTangents(tan);
            if (col.Length == pos.Length) c.SetColors(col);
            if (uv0.Count == pos.Length) c.SetUVs(0, uv0);
            if (uv1.Count == pos.Length) c.SetUVs(1, uv1);
            c.subMeshCount = subs.Length;
            for (int s = 0; s < subs.Length; s++) c.SetIndices(subs[s], MeshTopology.Triangles, s);
            UnityEngine.Object.DestroyImmediate(m);
            return c;
        }

        /// <summary>Removes the object and empty parents above it while they hold nothing but a transform.</summary>
        static int DropIfEmpty(GameObject go)
        {
            int n = 0;
            while (go != null && go.transform.childCount == 0 && go.GetComponents<Component>().Length == 1 && !KitRoots.Contains(go.name))
            {
                var parent = go.transform.parent;
                Kill(go);
                n++;
                go = parent != null ? parent.gameObject : null;
            }
            return n;
        }
    }

    public class OptimizeLevelWindow : EditorWindow
    {
        float _grid = 5f, _cell = 12f, _small = 1.5f, _far = 20f;
        string _last;

        [MenuItem("Blackwood Mod SDK/Optimize Level...", priority = 6)]
        public static void Open() => GetWindow<OptimizeLevelWindow>("Optimize Level");

        void OnGUI()
        {
            var scene = SceneManager.GetActiveScene();
            var c = OptimizeKit.Count(scene);
            EditorGUILayout.LabelField("This scene", $"{c.renderers} renderers, {c.meshColliders} mesh colliders, {c.triangles / 1000}k triangles");
            if (c.renderers > ModValidator.PerfMaxRenderers || c.meshColliders > ModValidator.PerfMaxMeshColliders)
                EditorGUILayout.HelpBox($"Over budget (about {ModValidator.PerfMaxRenderers} renderers and {ModValidator.PerfMaxMeshColliders} mesh colliders): the game will run slowly.", MessageType.Warning);
            EditorGUILayout.HelpBox("For imported environments made of many small pieces. Only plain level geometry is touched: game " +
                                    "components, the kits' objects, rigidbodies and triggers stay as they are. Each step is one undo " +
                                    $"(over {OptimizeKit.UndoLimit} objects: a copy of the scene is saved first instead).\n" +
                                    "Afterwards bake the NavMesh, the lighting and Steam Audio again.", MessageType.None);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("1. Remove hidden", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Deletes pieces that can't be seen from anywhere players can walk: the baked NavMesh, the parts a path " +
                                    "from the Player Start reaches (bake it first). Sight lines are blocked by colliders on the Level layer.", MessageType.None);
            _grid = EditorGUILayout.Slider(new GUIContent("Look from every (m)", "Spacing of the points on the NavMesh it looks from."), _grid, 2f, 10f);
            _small = EditorGUILayout.Slider(new GUIContent("Also small details under (m)", "Pipes, AC units, cables, grilles: pieces smaller than this go when they're " +
                                            "far from where players walk, even if they can be seen. 0 = off."), _small, 0f, 4f);
            using (new EditorGUI.DisabledScope(_small <= 0f))
                _far = EditorGUILayout.Slider(new GUIContent("  farther than (m)"), _far, 5f, 60f);
            if (GUILayout.Button("Remove Hidden")) _last = OptimizeKit.RemoveHidden(_grid, 200, _small, _far);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("2. Merge", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("One renderer per material per grid cell (best level of detail only), one collider per cell. " +
                                    "The merged meshes are saved next to the scene.", MessageType.None);
            _cell = EditorGUILayout.Slider(new GUIContent("Cell size (m)", "Smaller cells cull better, bigger cells mean fewer renderers."), _cell, 4f, 40f);
            if (GUILayout.Button("Merge"))
            {
                var unreadable = OptimizeKit.UnreadableModels(scene);
                if (unreadable.Count > 0 && EditorUtility.DisplayDialog("Optimize Level",
                        $"{unreadable.Count} model file(s) have Read/Write off, so their meshes can't be merged. Turn it on for them? (They reimport.)", "Turn on and merge", "Merge the rest"))
                    OptimizeKit.MakeReadable(unreadable);
                _last = OptimizeKit.Merge(_cell);
            }

            if (!string.IsNullOrEmpty(_last)) { EditorGUILayout.Space(); EditorGUILayout.HelpBox(_last, MessageType.Info); }
        }
    }
}
