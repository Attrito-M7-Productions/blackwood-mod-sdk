using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Fake interiors ("interior mapping", as in open-world city games): a plain box shows rooms behind every side face,
    /// with depth and parallax, for buildings the player never enters. Made for Hong Kong Holdout's blocked-off shop
    /// fronts. Each face is split into rooms (Room Size, metres); each room picks one of four room cubemaps, a random turn,
    /// mirror and light level. The cubemaps are renders of the game's own interiors (warehouse, motel, offices).
    /// One draw call per box, no lighting, cancels the camera exposure so it looks the same in the Scene view and the game.
    /// Two materials: Shops (warehouse, storeroom, laundry, workshop) and Homes (offices, bedroom).
    /// </summary>
    public static class InteriorKit
    {
        public const string Folder = ProjectSetup.SdkAssetsFolder + "/Interiors";
        public const string ShopsMaterial = "M_Interior_Shops";
        public const string HomesMaterial = "M_Interior_Homes";
        public const string ApplyMenu = "Blackwood Mod SDK/Create/Fake Interiors On Selected";
        const string BoxMenu = "GameObject/Blackwood Mod SDK/Fake Interior Box";

        /// <summary>Copies the shader, room cubemaps and materials into the project (first use, or when the SDK ships new ones).</summary>
        public static List<string> Ensure()
        {
            var changes = new List<string>();
            var root = SdkInfo.PackageRoot;
            if (root == null) return changes;
            // the rooms first: the materials are copied pointing at whatever GUIDs the rooms ended up with
            changes.AddRange(GameAssetCopy.Copy(Path.Combine(root, "Interior~", "Rooms"), Folder + "/Rooms", "interiors"));
            changes.AddRange(GameAssetCopy.Copy(Path.Combine(root, "Interior~"), Folder, "interiors"));
            if (changes.Count > 0) AssetDatabase.Refresh();
            return changes;
        }

        public static Material Load(string name) => AssetDatabase.LoadAssetAtPath<Material>($"{Folder}/{name}.mat");

        /// <summary>Gives each renderer one of the two interior materials, alternating so neighbours differ.</summary>
        public static int Apply(IEnumerable<Renderer> renderers)
        {
            Ensure();
            var mats = new[] { Load(ShopsMaterial), Load(HomesMaterial) };
            if (mats.Any(m => m == null)) { Debug.LogError($"[Mod SDK] The interior materials aren't in {Folder}. Update the SDK."); return 0; }
            int i = 0;
            foreach (var r in renderers.OrderBy(r => r.transform.position.x).ThenBy(r => r.transform.position.z))
            {
                Undo.RecordObject(r, "Fake interiors");
                r.sharedMaterials = Enumerable.Repeat(mats[i++ % 2], Mathf.Max(1, r.sharedMaterials.Length)).ToArray();
                r.shadowCastingMode = ShadowCastingMode.TwoSided;
            }
            return i;
        }

        [MenuItem(ApplyMenu, priority = 25)]
        static void MenuApply()
        {
            var rs = Selection.gameObjects.Select(g => g.GetComponent<MeshRenderer>()).Where(r => r != null).ToList();
            int n = Apply(rs);
            Debug.Log($"[Mod SDK] Fake interiors on {n} object(s). Room size and brightness are on the materials in {Folder}.");
        }

        [MenuItem(ApplyMenu, true)]
        static bool MenuApplyValid() => Selection.gameObjects.Any(g => g.GetComponent<MeshRenderer>() != null);

        [MenuItem(BoxMenu, false, 18)]
        static void MenuBox(MenuCommand cmd)
        {
            Ensure();
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "Fake Interior";
            Undo.RegisterCreatedObjectUndo(go, "Create fake interior");
            if (cmd.context is GameObject parent) go.transform.SetParent(parent.transform, false);
            var view = SceneView.lastActiveSceneView;
            var at = view != null ? view.pivot : Vector3.zero;
            go.transform.localScale = new Vector3(9f, 6.8f, 5f);   // two rooms wide, two floors high
            go.transform.position = at + Vector3.up * 3.4f;
            int level = LayerMask.NameToLayer("Level");
            if (level >= 0) go.layer = level;   // solid to bullets and sight like a wall
            Apply(new[] { go.GetComponent<MeshRenderer>() });
            Selection.activeGameObject = go;
        }
    }
}
