using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>Creates Assets/Mods/&lt;id&gt;/ with the standard folders, a ModDefinition and an empty entry scene.</summary>
    public sealed class NewModWizard : EditorWindow
    {
        string id = "", displayName = "", author = "";
        bool createScene = true;

        [MenuItem("Blackwood Mod SDK/New Mod...", priority = 0)]
        static void Open()
        {
            var w = GetWindow<NewModWizard>(true, "New Mod", true);
            w.minSize = new Vector2(380, 170);
            w.maxSize = new Vector2(380, 170);
        }

        void OnGUI()
        {
            EditorGUILayout.Space();
            id = EditorGUILayout.TextField(new GUIContent("Mod id", "lowercase letters, digits, - and _ (3-32). Cannot change later."), id);
            displayName = EditorGUILayout.TextField("Display name", displayName);
            author = EditorGUILayout.TextField("Author", author);
            createScene = EditorGUILayout.Toggle("Create entry scene", createScene);
            EditorGUILayout.Space();

            bool valid = ModValidator.IsValidId(id);
            if (!valid && id.Length > 0) EditorGUILayout.HelpBox("Id must be 3-32 chars: a-z, 0-9, - or _.", MessageType.Warning);
            using (new EditorGUI.DisabledScope(!valid))
                if (GUILayout.Button("Create"))
                {
                    try
                    {
                        var def = Create(id, displayName, author, createScene);
                        Selection.activeObject = def;
                        EditorGUIUtility.PingObject(def);
                        Close();
                    }
                    catch (Exception e) { EditorUtility.DisplayDialog("Could not create mod", e.Message, "OK"); }
                }
        }

        public static ModDefinition Create(string id, string displayName, string author, bool createScene = true)
        {
            if (!ModValidator.IsValidId(id)) throw new ArgumentException("Invalid mod id: " + id);

            // first mod in a fresh project: game's layers/tags/HDRP before anything is placed or a material made
            var setup = ProjectSetup.Apply();
            if (setup.Count > 0) Debug.Log("[Mod SDK] Project set to the game's layers, tags and HDRP settings:\n" + string.Join("\n", setup));
            var root = "Assets/Mods/" + id;
            if (AssetDatabase.IsValidFolder(root)) throw new InvalidOperationException($"{root} already exists.");

            if (!AssetDatabase.IsValidFolder("Assets/Mods")) AssetDatabase.CreateFolder("Assets", "Mods");
            AssetDatabase.CreateFolder("Assets/Mods", id);
            foreach (var sub in new[] { "Scenes", "Prefabs", "Data", "Art", "Audio" })
                AssetDatabase.CreateFolder(root, sub);

            // The new scene replaces the open one (Unity cannot add a scene next to an unsaved/untitled one),
            // so the modder lands in it. Pending changes in the current scenes are offered for saving first.
            // Done BEFORE creating the definition: switching scenes unloads unreferenced objects.
            string scenePath = null;
            if (createScene && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                foreach (var n in new[] { "Level", "Encounters" }) new GameObject(n);
                // bake with the game's draft preset from the start (Lighting > Use Final Settings before release)
                var draft = LightingKit.Preset(false);
                if (draft != null) Lightmapping.lightingSettings = draft;
                scenePath = $"{root}/Scenes/{id}_main.unity";
                EditorSceneManager.SaveScene(scene, scenePath);
            }

            var def = ScriptableObject.CreateInstance<ModDefinition>();
            def.modId = id;
            def.displayName = string.IsNullOrWhiteSpace(displayName) ? id : displayName;
            def.author = author;
            if (scenePath != null) def.entryScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath);
            AssetDatabase.CreateAsset(def, $"{root}/{id}.moddef.asset");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return def;
        }
    }
}
