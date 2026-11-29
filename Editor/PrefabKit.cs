using System;
using System.Collections.Generic;
using System.Linq;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// The game's own props (destructibles incl. explosives, kickable/throwable props, environmental takedowns), placed as
    /// BW_GamePrefabSlot placeholders: name + exact size. The game swaps each for the real prefab when the
    /// mod loads, so they look and behave exactly as in the game's levels.
    /// The placeholder shows a preview (tagged EditorOnly, so it never ships): the prop's look-alike model with small
    /// textures, outlined by its size box (a plain box where there's no model); solid props' previews count for the
    /// NavMesh bake so enemies path around them, the rest are kept out of it.
    /// </summary>
    public class PrefabKit : EditorWindow
    {
        public const string RootName = "Game Props";
        const string PreviewName = "Preview (editor only)";
        const string MaterialFolder = ProjectSetup.SdkAssetsFolder + "/Preview";
        const string PreviewFolder = "Previews";   // in the package: the props' look-alike models (made by the game's export)

        static Type T(string name) => Type.GetType(name + ", Assembly-CSharp");
        static Type SlotType => T("BW_GamePrefabSlot");

        public static SdkInfo.GamePrefab[] Catalog => SdkInfo.Load().gamePrefabs ?? new SdkInfo.GamePrefab[0];
        public static SdkInfo.GamePrefab Find(string id) => Catalog.FirstOrDefault(p => p.id == id);

        // ---------------------------------------------------------------- window

        string _search = "";
        int _tab;
        Vector2 _scroll;
        static readonly string[] Tabs = { "Destructibles", "Throwables", "Takedowns" };

        [MenuItem("Blackwood Mod SDK/Game Prefabs", priority = 3)]
        public static void Open() => GetWindow<PrefabKit>("Game Prefabs");

        void OnGUI()
        {
            if (Catalog.Length == 0) { EditorGUILayout.HelpBox("This SDK has no game prefab catalog. Update the Blackwood Mod SDK.", MessageType.Warning); return; }
            if (SlotType == null) { EditorGUILayout.HelpBox("BW_GamePrefabSlot is missing from the SDK's stub assembly. Update the Blackwood Mod SDK.", MessageType.Error); return; }
            EditorGUILayout.HelpBox("These are the game's own props. You place a placeholder with the real size; the game puts the real prop there " +
                                    "when your mod loads. Destructibles include explosives (gas cylinders, extinguishers).", MessageType.None);
            _tab = GUILayout.Toolbar(_tab, Tabs);
            _search = EditorGUILayout.TextField("Search", _search);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            string lastGroup = null;
            foreach (var p in Catalog.Where(p => p.category == Tabs[_tab])
                                     .Where(p => string.IsNullOrEmpty(_search) || p.name.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0 || (p.group ?? "").IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0)
                                     .OrderBy(p => p.group).ThenBy(p => p.name))
            {
                if (p.group != lastGroup) { EditorGUILayout.LabelField(string.IsNullOrEmpty(p.group) ? "-" : p.group, EditorStyles.boldLabel); lastGroup = p.group; }
                using (new EditorGUILayout.HorizontalScope())
                {
                    var label = $"{p.name}   ({p.boundsSize.x:F1} x {p.boundsSize.y:F1} x {p.boundsSize.z:F1} m)" + (p.missingScripts > 0 ? "   [has missing scripts in the game]" : "");
                    EditorGUILayout.LabelField(label);
                    if (GUILayout.Button("Place", GUILayout.Width(60))) { var go = Place(p, null); if (go != null) { Selection.activeGameObject = go; SceneView.lastActiveSceneView?.FrameSelected(); } }
                }
            }
            EditorGUILayout.EndScrollView();
            if (Tabs[_tab] == "Takedowns")
                EditorGUILayout.HelpBox("Takedowns attach to a wall: the wall must be 1.02 m behind the takedown's anchor (its local -Z). The validator checks it.", MessageType.Info);
        }

        // ---------------------------------------------------------------- placing

        /// <summary>A placeholder for <paramref name="p"/> at <paramref name="at"/> (default: Scene view pivot, dropped to the ground).</summary>
        public static GameObject Place(SdkInfo.GamePrefab p, Vector3? at, Quaternion? rot = null)
        {
            if (SlotType == null || p == null) return null;
            var scene = SceneManager.GetActiveScene();
            var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == RootName);
            if (root == null) { root = new GameObject(RootName); Undo.RegisterCreatedObjectUndo(root, "Create Game Props"); }

            var go = new GameObject(p.name);
            Undo.RegisterCreatedObjectUndo(go, "Place " + p.name);
            go.transform.SetParent(root.transform, false);
            go.transform.SetPositionAndRotation(at ?? Ground(SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero), rot ?? Quaternion.identity);
            var slot = Undo.AddComponent(go, SlotType);
            var so = new SerializedObject(slot);
            so.FindProperty("prefabId").stringValue = p.id;
            so.FindProperty("category").stringValue = p.category;
            so.FindProperty("boundsCenter").vector3Value = p.boundsCenter;
            so.FindProperty("boundsSize").vector3Value = p.boundsSize;
            so.ApplyModifiedPropertiesWithoutUndo();
            RebuildPreview(go, p);
            EditorSceneManager.MarkSceneDirty(scene);
            return go;
        }

        static Vector3 Ground(Vector3 p) =>
            Physics.Raycast(p + Vector3.up * 50f, Vector3.down, out var hit, 200f, ~0, QueryTriggerInteraction.Ignore) ? hit.point : p;

        /// <summary>
        /// (Re)creates the editor-only preview under a placeholder: the prop's look-alike model the SDK ships (its shape,
        /// colours and small textures), or a box of its size when there is none (takedown anchors, an older SDK).
        /// </summary>
        public static void RebuildPreview(GameObject slotGo, SdkInfo.GamePrefab p, bool undo = true)
        {
            foreach (Transform c in slotGo.transform.Cast<Transform>().ToList())
                if (c.name == PreviewName) { if (undo) Undo.DestroyObjectImmediate(c.gameObject); else UnityEngine.Object.DestroyImmediate(c.gameObject); }
            var go = MakeModel(p) ?? MakeBox(p);
            if (undo) Undo.RegisterCreatedObjectUndo(go, "Preview");
            go.name = PreviewName;
            go.tag = "EditorOnly";   // stripped from builds: never part of the mod
            go.transform.SetParent(slotGo.transform, false);
            go.layer = slotGo.layer;
            // only solid props block enemies: the rest stay out of the NavMesh bake
            if (!p.solid) { var mod = go.AddComponent<NavMeshModifier>(); mod.ignoreFromBuild = true; }
            else GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.NavigationStatic);
        }

        static GameObject MakeBox(SdkInfo.GamePrefab p)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            UnityEngine.Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.localPosition = p.boundsCenter;
            box.transform.localScale = new Vector3(Mathf.Max(0.05f, p.boundsSize.x), Mathf.Max(0.05f, p.boundsSize.y), Mathf.Max(0.05f, p.boundsSize.z));
            box.GetComponent<MeshRenderer>().sharedMaterial = PreviewMaterial(p.category);
            return box;
        }

        /// <summary>The look-alike mesh of <paramref name="p"/> in this SDK, or null.</summary>
        public static Mesh PreviewMesh(SdkInfo.GamePrefab p)
        {
            var root = SdkInfo.PackageAssetPath;
            if (p == null || string.IsNullOrEmpty(p.preview) || root == null) return null;
            return AssetDatabase.LoadAssetAtPath<Mesh>(root + "/" + PreviewFolder + "/" + p.preview);
        }

        static GameObject MakeModel(SdkInfo.GamePrefab p)
        {
            var mesh = PreviewMesh(p);
            if (mesh == null) return null;
            var root = SdkInfo.PackageAssetPath;
            var fallback = PreviewMaterial(p.category);
            var mats = (p.previewMaterials ?? new string[0])
                .Select(m => AssetDatabase.LoadAssetAtPath<Material>(root + "/" + PreviewFolder + "/" + m) ?? fallback).ToArray();
            if (mats.Length == 0) mats = new[] { fallback };
            // the mesh is in the prefab's own space around its root: no offset, the game spawns the prefab right here
            var go = new GameObject();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = mats;
            return go;
        }

        // placeholders made by an older SDK show a box: give them the model when this SDK has one. Only when the modder
        // opens a scene: the validator and builder open scenes additively and must not find them changed.
        [InitializeOnLoadMethod]
        static void HookUpgrade() => EditorSceneManager.sceneOpened += (scene, mode) => { if (mode == OpenSceneMode.Single) UpgradePreviews(scene); };

        /// <summary>Swaps box previews for the prop's model where this SDK ships one. Returns how many changed.</summary>
        public static int UpgradePreviews(Scene scene)
        {
            var type = SlotType;
            if (type == null || !scene.IsValid() || !scene.isLoaded) return 0;
            int n = 0;
            foreach (var r in scene.GetRootGameObjects())
                foreach (var c in r.GetComponentsInChildren(type, true))
                {
                    var comp = (Component)c;
                    var so = new SerializedObject(comp);
                    var p = Find(so.FindProperty("prefabId").stringValue);
                    if (p == null) continue;
                    // the size saved when it was placed (an older SDK measured some props wrong): take the catalog's,
                    // so the outline and label match the real prop. The game's swap doesn't use it.
                    bool resized = false;
                    var size = so.FindProperty("boundsSize"); var center = so.FindProperty("boundsCenter");
                    if (size != null && center != null && ((size.vector3Value - p.boundsSize).sqrMagnitude > 1e-4f || (center.vector3Value - p.boundsCenter).sqrMagnitude > 1e-4f))
                    {
                        size.vector3Value = p.boundsSize; center.vector3Value = p.boundsCenter;
                        so.ApplyModifiedPropertiesWithoutUndo();
                        resized = true;
                    }
                    var mesh = PreviewMesh(p);
                    var prev = comp.transform.Cast<Transform>().FirstOrDefault(t => t.name == PreviewName);
                    var mf = prev != null ? prev.GetComponent<MeshFilter>() : null;
                    bool upToDate = mesh != null ? mf != null && mf.sharedMesh == mesh : !resized;
                    if (upToDate && !resized) continue;
                    RebuildPreview(comp.gameObject, p, false);   // a box too, when there's no model: resized to match
                    n++;
                }
            if (n > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                Debug.Log($"[Blackwood Mod SDK] {scene.name}: {n} game prop placeholder(s) updated to the prop's model and size. Save the scene to keep it.");
            }
            return n;
        }

        /// <summary>
        /// The placeholder colours, made up front by project setup: an imported scene (the example) points at their fixed
        /// GUIDs, so they have to exist before anyone places a prop in this project.
        /// </summary>
        public static List<string> EnsurePreviewMaterials()
        {
            var made = new List<string>();
            foreach (var category in Catalog.Select(p => p.category).Where(c => !string.IsNullOrEmpty(c)).Distinct())
            {
                if (AssetDatabase.LoadAssetAtPath<Material>($"{MaterialFolder}/{category}.mat") != null) continue;
                PreviewMaterial(category);
                made.Add("placeholder material: " + category);
            }
            return made;
        }

        static Material PreviewMaterial(string category)
        {
            if (!AssetDatabase.IsValidFolder(MaterialFolder))
            {
                if (!AssetDatabase.IsValidFolder(ProjectSetup.SdkAssetsFolder)) AssetDatabase.CreateFolder("Assets", "BlackwoodModSdk");
                AssetDatabase.CreateFolder(ProjectSetup.SdkAssetsFolder, "Preview");
            }
            var path = $"{MaterialFolder}/{category}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            m = new Material(Shader.Find("HDRP/Lit"));
            m.SetColor("_BaseColor", category == "Destructibles" ? new Color(0.9f, 0.45f, 0.2f) : category == "Throwables" ? new Color(0.3f, 0.7f, 0.9f) : new Color(0.8f, 0.3f, 0.8f));
            // fixed GUID: placeholders in a scene from another project (the samples) find their colour here
            ProjectSetup.CreateAssetWithGuid(m, path, ProjectSetup.StableGuid("Preview/" + category + ".mat"), 2100000);
            return AssetDatabase.LoadAssetAtPath<Material>(path);
        }

        // ---------------------------------------------------------------- scene labels

        [InitializeOnLoadMethod]
        static void HookLabels() => SceneView.duringSceneGui += DrawLabels;

        static void DrawLabels(SceneView sv)
        {
            var type = SlotType;
            if (type == null || Event.current.type != EventType.Repaint) return;
            foreach (var c in UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Exclude))
            {
                var comp = (Component)c;
                var so = new SerializedObject(comp);
                var size = so.FindProperty("boundsSize").vector3Value;
                var center = so.FindProperty("boundsCenter").vector3Value;
                var top = comp.transform.TransformPoint(center + Vector3.up * size.y * 0.5f);
                if (Vector3.Distance(sv.camera.transform.position, top) > 60f) continue;
                Handles.Label(top + Vector3.up * 0.2f, comp.name + "  (game prop)", EditorStyles.whiteMiniLabel);
                // the space the real prop takes, around the model
                using (new Handles.DrawingScope(new Color(1f, 1f, 1f, 0.35f), comp.transform.localToWorldMatrix))
                    Handles.DrawWireCube(center, size);
            }
        }
    }
}
