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
    /// Weapon pickups: the game's own BW_Spawner_PooledWeapon (what its PickupSpawner_Weapon prefab is). Once the level
    /// has loaded it takes that gun from the game's weapon pool and drops it on the spot, then turns itself off.
    /// Inside a wave's object it drops when that wave starts. Each pickup holds one of that gun's pool slots for the run.
    /// </summary>
    [InitializeOnLoad]
    public static class PickupKit
    {
        public const string TypeName = "BW_Spawner_PooledWeapon";
        public const string RootName = "Weapon Pickups";
        public const string CreateMenu = "GameObject/Blackwood Mod SDK/Weapon Pickup";
        public const string SetMenu = "Blackwood Mod SDK/Create/Set Weapon of Selected Pickups...";

        public static Type PickupType => Type.GetType(TypeName + ", Assembly-CSharp");

        static PickupKit() { SceneView.duringSceneGui += DrawPickups; }

        public static List<Component> All(Scene scene)
        {
            var t = PickupType;
            var list = new List<Component>();
            if (t == null || !scene.IsValid() || !scene.isLoaded) return list;
            foreach (var r in scene.GetRootGameObjects()) list.AddRange(r.GetComponentsInChildren(t, true));
            return list;
        }

        public static string Weapon(Component pickup) => new SerializedObject(pickup).FindProperty("PoolableWeapon")?.stringValue ?? "";

        // ------------------------------------------------------------------ create

        [MenuItem(CreateMenu, false, 25)]
        [MenuItem("Blackwood Mod SDK/Create/Weapon Pickup", priority = 22)]
        static void CreateMenuItem(MenuCommand c)
        {
            // GameObject menu with several objects selected calls this once per object
            if (c.context != null && Selection.objects.Length > 1 && c.context != Selection.objects[0]) return;
            var parent = c.context is GameObject g ? g.transform : null;
            PickWeapon(w => Create(w, parent));
        }

        static void PickWeapon(Action<string> picked)
        {
            if (PickupType == null) { EditorUtility.DisplayDialog("Mod SDK", $"The SDK's stub is missing {TypeName}. Update the Blackwood Mod SDK.", "OK"); return; }
            var names = SdkInfo.Load()?.weaponNames ?? new string[0];
            if (names.Length == 0) { picked("Pistol"); return; }
            var menu = new GenericMenu();
            foreach (var n in names) { var w = n; menu.AddItem(new GUIContent(w), false, () => picked(w)); }
            menu.ShowAsContext();
        }

        public static Component Create(string weapon, Transform parent = null)
        {
            var t = PickupType;
            if (t == null) return null;
            var scene = SceneManager.GetActiveScene();
            if (parent == null)
            {
                var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == RootName);
                if (root == null) { root = new GameObject(RootName); Undo.RegisterCreatedObjectUndo(root, "Create Weapon Pickups"); }
                parent = root.transform;
            }
            var go = new GameObject("Pickup " + weapon);
            Undo.RegisterCreatedObjectUndo(go, "Create Weapon Pickup");
            go.transform.SetParent(parent, false);
            var sv = SceneView.lastActiveSceneView;
            var p = sv != null ? sv.pivot : parent.position;
            // dropped from a little above the floor, it falls and settles like a dropped gun
            if (Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out var hit, 50f, ~0, QueryTriggerInteraction.Ignore)) p = hit.point;
            go.transform.position = p + Vector3.up * 0.3f;

            var c = Undo.AddComponent(go, t);
            var so = new SerializedObject(c);
            so.FindProperty("PoolableWeapon").stringValue = weapon;
            so.FindProperty("_hasAmmoInMagazine").boolValue = true;
            // keeps it out of the game's "put unused weapons back" sweeps (a wave with Reset Weapon Pool on, cutscenes)
            so.FindProperty("_doNotDestroy").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();

            Selection.activeGameObject = go;
            EditorSceneManager.MarkSceneDirty(scene);
            return c;
        }

        [MenuItem(SetMenu, priority = 23)]
        static void SetWeaponMenu()
        {
            var t = PickupType;
            var picks = t == null ? new List<Component>() : Selection.gameObjects.SelectMany(g => g.GetComponentsInChildren(t, true)).Distinct().ToList();
            if (picks.Count == 0) { EditorUtility.DisplayDialog("Mod SDK", "Select weapon pickups first.", "OK"); return; }
            PickWeapon(w =>
            {
                foreach (var p in picks)
                {
                    Undo.RecordObject(p, "Set pickup weapon");
                    var so = new SerializedObject(p);
                    so.FindProperty("PoolableWeapon").stringValue = w;
                    so.ApplyModifiedProperties();
                    if (p.gameObject.name.StartsWith("Pickup ", StringComparison.Ordinal)) { Undo.RecordObject(p.gameObject, "Rename pickup"); p.gameObject.name = "Pickup " + w; }
                }
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            });
        }

        // ------------------------------------------------------------------ scene view marker (the gun only exists in the game)

        static void DrawPickups(SceneView view)
        {
            if (Event.current.type != EventType.Repaint || PickupType == null) return;
            var known = SdkInfo.Load()?.weaponNames;
            foreach (var p in All(SceneManager.GetActiveScene()))
            {
                if (p == null) continue;
                string w = Weapon(p);
                bool ok = known == null || known.Length == 0 || known.Contains(w);
                var tr = p.transform;
                Handles.color = ok ? new Color(1f, 0.75f, 0.2f) : Color.red;
                Handles.matrix = Matrix4x4.TRS(tr.position, tr.rotation, Vector3.one);
                Handles.DrawWireCube(Vector3.zero, new Vector3(0.9f, 0.25f, 0.08f));
                Handles.matrix = Matrix4x4.identity;
                Handles.Label(tr.position + Vector3.up * 0.3f, string.IsNullOrEmpty(w) ? "(no weapon)" : w, EditorStyles.miniBoldLabel);
            }
        }
    }
}
