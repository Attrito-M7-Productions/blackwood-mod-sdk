using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Creates the pieces of a combat encounter from the game's own components (the stub assembly), wired together
    /// the way the game's levels wire them: coordinator -> spawners, post library -> posts, hardpoint coordinator -> zones.
    /// Components are looked up by name so a game update that renames one degrades to a clear message, not a compile error.
    /// </summary>
    public static class EncounterKit
    {
        static Type T(string name) => Type.GetType(name + ", Assembly-CSharp");

        static bool Require(params string[] names)
        {
            var missing = new List<string>();
            foreach (var n in names) if (T(n) == null) missing.Add(n);
            if (missing.Count == 0) return true;
            EditorUtility.DisplayDialog("Mod SDK", "These game components are not in the SDK's stub assembly:\n" + string.Join("\n", missing) +
                                        "\n\nUpdate the Blackwood Mod SDK package.", "OK");
            return false;
        }

        static GameObject NewChild(string name, Transform parent, Type component = null)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            if (parent != null) go.transform.SetParent(parent, false);
            if (component != null) Undo.AddComponent(go, component);
            return go;
        }

        static void Set(UnityEngine.Object target, string property, Action<SerializedProperty> apply)
        {
            var so = new SerializedObject(target);
            var p = so.FindProperty(property);
            if (p == null) { Debug.LogWarning($"[Mod SDK] {target.GetType().Name} has no serialized field '{property}' (game changed?)."); return; }
            apply(p);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetRefs(UnityEngine.Object target, string property, IList<UnityEngine.Object> items)
        {
            Set(target, property, p =>
            {
                p.arraySize = items.Count;
                for (int i = 0; i < items.Count; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
            });
        }

        // ---------------------------------------------------------------- single pieces

        [MenuItem("GameObject/Blackwood Mod SDK/Cover Post", false, 10)]
        static void CoverPost(MenuCommand c) => Post(c, "Cover Post", 0);

        [MenuItem("GameObject/Blackwood Mod SDK/Open Post", false, 11)]
        static void OpenPost(MenuCommand c) => Post(c, "Open Post", 1);

        static void Post(MenuCommand c, string name, int type)
        {
            if (!Require("bw_PostComponent")) return;
            var parent = c.context is GameObject g ? g.transform : null;
            var go = NewChild(name, parent, T("bw_PostComponent"));
            Set(go.GetComponent(T("bw_PostComponent")), "postType", p => p.intValue = type);
            Selection.activeGameObject = go;
        }

        [MenuItem("GameObject/Blackwood Mod SDK/Enemy Spawner", false, 12)]
        static void Spawner(MenuCommand c)
        {
            if (!Require("BW_Spawner_PooledEnemy")) return;
            var go = NewChild("Enemy Spawner", c.context is GameObject g ? g.transform : null, T("BW_Spawner_PooledEnemy"));
            Selection.activeGameObject = go;
        }

        [MenuItem("GameObject/Blackwood Mod SDK/Hardpoint Zone", false, 13)]
        static void Zone(MenuCommand c)
        {
            if (!Require("bw_HardpointZone")) return;
            var go = NewChild("Hardpoint Zone", c.context is GameObject g ? g.transform : null, T("bw_HardpointZone"));
            Selection.activeGameObject = go;
        }

        // ---------------------------------------------------------------- whole encounter

        [MenuItem("GameObject/Blackwood Mod SDK/Encounter Kit", false, 0)]
        [MenuItem("Blackwood Mod SDK/Create/Encounter Kit", priority = 20)]
        static void KitMenu(MenuCommand c) => CreateEncounter(c.context is GameObject g ? g.transform : null);

        public static GameObject CreateEncounter(Transform parent = null)
        {
            if (!Require("bw_Encounter_Coordinator", "JW_PostSelectorComponent", "BW_Spawner_PooledEnemy", "bw_PostLibrary",
                         "bw_PostComponent", "bw_HardpointCoordinator", "bw_HardpointZone")) return null;

            var root = NewChild("Encounter", parent);

            // posts (cover / open positions enemies move between)
            var libGo = NewChild("Post Library", root.transform, T("bw_PostLibrary"));
            var posts = new List<UnityEngine.Object>();
            var postSpecs = new[] { ("Cover Post", 0), ("Cover Post (1)", 0), ("Open Post", 1), ("Open Post (1)", 1) };
            for (int i = 0; i < postSpecs.Length; i++)
            {
                var pg = NewChild(postSpecs[i].Item1, libGo.transform, T("bw_PostComponent"));
                pg.transform.localPosition = new Vector3(i * 3f, 0f, 0f);
                var comp = pg.GetComponent(T("bw_PostComponent"));
                Set(comp, "postType", p => p.intValue = postSpecs[i].Item2);
                posts.Add(comp);
            }
            SetRefs(libGo.GetComponent(T("bw_PostLibrary")), "_AllPosts", posts);

            // hardpoints
            var hcGo = NewChild("Hardpoint Coordinator", root.transform, T("bw_HardpointCoordinator"));
            var zoneGo = NewChild("Hardpoint Zone", hcGo.transform, T("bw_HardpointZone"));
            SetRefs(hcGo.GetComponent(T("bw_HardpointCoordinator")), "_Zones", new List<UnityEngine.Object> { zoneGo.GetComponent(T("bw_HardpointZone")) });

            // coordinator + spawners
            var coGo = NewChild("Encounter Coordinator", root.transform, T("bw_Encounter_Coordinator"));
            // the game's coordinator prefab carries this next to it and the coordinator reads it every frame
            // (GetComponent in Start), without it the encounter NREs as soon as an enemy asks for a post
            Undo.AddComponent(coGo, T("JW_PostSelectorComponent"));
            var spawners = new List<UnityEngine.Object>();
            for (int i = 0; i < 3; i++)
            {
                var sg = NewChild(i == 0 ? "Enemy Spawner" : $"Enemy Spawner ({i})", coGo.transform, T("BW_Spawner_PooledEnemy"));
                sg.transform.localPosition = new Vector3(i * 2f, 0f, 6f);
                spawners.Add(sg.GetComponent(T("BW_Spawner_PooledEnemy")));
            }
            var coord = coGo.GetComponent(T("bw_Encounter_Coordinator"));
            SetRefs(coord, "pooledEnemies", spawners);
            Set(coord, "_selectedPostLibrary", p => p.objectReferenceValue = libGo.GetComponent(T("bw_PostLibrary")));
            Set(coord, "_selectedHardpointCoordinator", p => p.objectReferenceValue = hcGo.GetComponent(T("bw_HardpointCoordinator")));

            Selection.activeGameObject = root;
            return root;
        }
    }
}
