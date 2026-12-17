using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// White stand-ins of the game's player and gang enemy, bound to a cutscene's "AttackerTrack" and "_GetXEnemy" tracks
    /// so it can be played and scrubbed in the Timeline window with people in it, the way the game's own missions keep a
    /// player model in the scene to animate against. Saved with the scene but tagged EditorOnly: the mod build strips
    /// them, and in the game the real player and enemies go on those tracks.
    /// The player sits under the cutscene (the game parents the player to it while it plays); the enemies under a
    /// "[Stand-ins] cutscene" object at the world origin (their clips are in world space).
    /// </summary>
    public static class CutsceneStandIns
    {
        public const string Folder = "Packages/com.blkwd.modsdk/StandIns/";
        public const string Prefix = "[Stand-in] ";
        const string HolderPrefix = "[Stand-ins] ";
        const string MaterialPath = ProjectSetup.SdkAssetsFolder + "/Preview/Stand-in White.mat";

        [Serializable] class Node { public string name; public int parent; public Vector3 pos; public Quaternion rot; public Vector3 scale; }
        [Serializable] class Figure { public string id; public string mesh; public string avatar; public int root; public int[] bones; public Node[] nodes; }
        [Serializable] class Catalog { public Figure[] figures; }

        static Catalog _catalog;

        /// <summary>Whether the SDK has the stand-in models (older SDK data: no).</summary>
        public static bool Available => Load() != null;

        static bool IsStandIn(UnityEngine.Object o) => o is Component c && c != null && c.gameObject.name.StartsWith(Prefix);

        public static bool IsShowing(Component cd)
        {
            if (cd == null || !cd.TryGetComponent<PlayableDirector>(out var pd) || !(pd.playableAsset is TimelineAsset tl)) return false;
            return tl.GetOutputTracks().Any(t => IsStandIn(pd.GetGenericBinding(t))) || Holder(cd) != null || PlayerOf(cd) != null;
        }

        /// <summary>Puts stand-ins on the cutscene's player and enemy tracks (again after its tracks changed).</summary>
        public static int Show(Component cd)
        {
            Hide(cd);
            if (cd == null || !cd.TryGetComponent<PlayableDirector>(out var pd) || !(pd.playableAsset is TimelineAsset tl)) return 0;
            int n = 0;
            Transform holder = null;
            foreach (var t in tl.GetOutputTracks())
            {
                if (!(t is AnimationTrack) || t.muted) continue;
                bool player = t.name == "AttackerTrack";
                bool enemy = t.name.StartsWith("_GetXEnemy") || t.name.StartsWith("_GetYEnemy");
                if (!player && !enemy) continue;
                // the creator's own model on the track (like the game's missions): leave it
                var bound = pd.GetGenericBinding(t);
                if (bound != null && !IsStandIn(bound)) continue;
                Transform parent;
                if (player) parent = cd.transform;
                else
                {
                    if (holder == null)
                    {
                        var h = new GameObject(HolderPrefix + cd.name) { tag = "EditorOnly" };
                        SceneManager.MoveGameObjectToScene(h, cd.gameObject.scene);
                        Undo.RegisterCreatedObjectUndo(h, "Stand-ins");
                        holder = h.transform;
                    }
                    parent = holder;
                }
                var fig = Make(player ? "player" : "enemy", parent, cd.gameObject.scene, Prefix + (player ? "Player" : "Enemy " + Tail(t.name)));
                if (fig == null) continue;
                Undo.RegisterCreatedObjectUndo(fig, "Stand-ins");
                pd.SetGenericBinding(t, fig.GetComponent<Animator>());
                n++;
            }
            pd.RebuildGraph();
            pd.Evaluate();
            CutsceneKit.Rest(cd);   // the evaluate turned the black fade on: never save it like that
            EditorUtility.SetDirty(pd);
            EditorSceneManager.MarkSceneDirty(cd.gameObject.scene);
            return n;
        }

        public static void Hide(Component cd)
        {
            if (cd == null || !cd.TryGetComponent<PlayableDirector>(out var pd)) return;
            bool any = false;
            if (pd.playableAsset is TimelineAsset tl)
                foreach (var t in tl.GetOutputTracks())
                    if (IsStandIn(pd.GetGenericBinding(t))) { pd.SetGenericBinding(t, null); any = true; }
            // by place too: a rebuild may have left them with no track
            var player = PlayerOf(cd);
            while (player != null) { Undo.DestroyObjectImmediate(player.gameObject); any = true; player = PlayerOf(cd); }
            var holder = Holder(cd);
            if (holder != null) { Undo.DestroyObjectImmediate(holder.gameObject); any = true; }
            if (!any) return;
            if (pd.playableAsset != null) { pd.RebuildGraph(); pd.Evaluate(); CutsceneKit.Rest(cd); }
            EditorUtility.SetDirty(pd);
            EditorSceneManager.MarkSceneDirty(cd.gameObject.scene);
        }

        static Transform PlayerOf(Component cd)
        {
            foreach (Transform c in cd.transform) if (c.name.StartsWith(Prefix)) return c;
            return null;
        }

        static Transform Holder(Component cd)
        {
            if (!cd.gameObject.scene.IsValid()) return null;
            var name = HolderPrefix + cd.name;
            return cd.gameObject.scene.GetRootGameObjects().FirstOrDefault(g => g.name == name)?.transform;
        }

        static string Tail(string track) { int i = track.Length; while (i > 0 && char.IsDigit(track[i - 1])) i--; return int.TryParse(track.Substring(i), out int n) ? (n + 1).ToString() : track; }

        // ---------------------------------------------------------------- the figure

        static Catalog Load()
        {
            if (_catalog != null) return _catalog;
            try
            {
                var path = Path.GetFullPath(Folder + "standins.json");
                if (!File.Exists(path)) return null;
                _catalog = JsonUtility.FromJson<Catalog>(File.ReadAllText(path));
            }
            catch (Exception e) { Debug.LogWarning("[Mod SDK] Couldn't read the cutscene stand-ins: " + e.Message); _catalog = null; }
            return _catalog;
        }

        // a saved material in the project (the scene keeps the stand-ins), stable GUID like the prop previews'
        static Material White()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (m != null) return m;
            var dir = Path.GetDirectoryName(MaterialPath).Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(ProjectSetup.SdkAssetsFolder)) AssetDatabase.CreateFolder("Assets", Path.GetFileName(ProjectSetup.SdkAssetsFolder));
            if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder(ProjectSetup.SdkAssetsFolder, Path.GetFileName(dir));
            var sh = Shader.Find("HDRP/Lit");
            m = new Material(sh != null ? sh : Shader.Find("Standard"));
            m.SetColor("_BaseColor", new Color(0.92f, 0.92f, 0.92f));
            m.SetFloat("_Smoothness", 0.25f);
            ProjectSetup.CreateAssetWithGuid(m, MaterialPath, ProjectSetup.StableGuid("Preview/Stand-in White.mat"), 2100000);
            return AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        }

        static GameObject Make(string id, Transform parent, Scene scene, string name)
        {
            var cat = Load();
            Figure f = null;
            if (cat != null && cat.figures != null) foreach (var x in cat.figures) if (x.id == id) f = x;
            if (f == null || f.nodes == null || f.nodes.Length == 0) return null;
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(Folder + f.mesh);
            var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(Folder + f.avatar);
            if (mesh == null || avatar == null) { Debug.LogWarning($"[Mod SDK] Stand-in '{id}' is missing its mesh or avatar in {Folder}."); return null; }
            if (mesh.bindposeCount != f.bones.Length)
            {
                // after an SDK update Unity can keep the old mesh loaded while the bone list is new: it then draws nothing
                AssetDatabase.ImportAsset(Folder + f.mesh, ImportAssetOptions.ForceUpdate);
                mesh = AssetDatabase.LoadAssetAtPath<Mesh>(Folder + f.mesh);
                if (mesh == null || mesh.bindposeCount != f.bones.Length) { Debug.LogWarning($"[Mod SDK] Stand-in '{id}': its mesh doesn't match its bones. Reimport the Blackwood Mod SDK package (right-click it in the Project window > Reimport)."); return null; }
            }

            var t = new Transform[f.nodes.Length];
            for (int i = 0; i < f.nodes.Length; i++)
            {
                var n = f.nodes[i];
                var go = new GameObject(i == 0 ? name : n.name);
                if (i == 0) SceneManager.MoveGameObjectToScene(go, scene);
                t[i] = go.transform;
                t[i].SetParent(n.parent >= 0 && n.parent < i ? t[n.parent] : parent, false);
                if (i > 0) { t[i].localPosition = n.pos; t[i].localRotation = n.rot; t[i].localScale = n.scale; }
            }
            var root = t[0].gameObject;
            var body = new GameObject("Body");
            body.transform.SetParent(t[0], false);
            var smr = body.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            var bones = new Transform[f.bones.Length];
            for (int i = 0; i < bones.Length; i++) bones[i] = f.bones[i] >= 0 && f.bones[i] < t.Length ? t[f.bones[i]] : t[0];
            smr.bones = bones;
            smr.rootBone = t[0];
            smr.sharedMaterial = White();
            smr.updateWhenOffscreen = true;
            var anim = root.AddComponent<Animator>();
            anim.avatar = avatar;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            anim.fireEvents = false;   // the game's clips carry footstep events: no receiver here, a console warning per step
            foreach (var x in root.GetComponentsInChildren<Transform>(true)) x.gameObject.tag = "EditorOnly";   // stripped from the mod build
            return root;
        }
    }
}
