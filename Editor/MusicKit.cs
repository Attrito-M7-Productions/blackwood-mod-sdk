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
    /// Level music the way the game's missions do it: one BW_MusicChoreographer in the scene playing a
    /// BW_MusicStageProperties asset (named stages: clip, loop, fade, auto-advance), switched from events with
    /// PlayStage("stage name"), usually on a mission stage's On Enter Stage. In the game, ModHost makes it the level's
    /// music player and routes it through the Music slider.
    /// </summary>
    public static class MusicKit
    {
        public const string ObjectName = "Level Music";
        public const string MenuPath = "Blackwood Mod SDK/Sound/Add Level Music";
        public const string FixImportMenu = "Blackwood Mod SDK/Sound/Use Game Music Import Settings";
        public static readonly string[] TemplateStages = { "Calm", "Combat" };

        static Type T(string name) => Type.GetType(name + ", Assembly-CSharp");
        public static Type ChoreographerType => T("BW_MusicChoreographer");
        public static Type StagesType => T("BW_MusicStageProperties");

        public static Component Find(Scene scene)
        {
            var t = ChoreographerType;
            if (t == null || !scene.IsValid()) return null;
            foreach (var r in scene.GetRootGameObjects())
            {
                var c = r.GetComponentInChildren(t, true);
                if (c != null) return c;
            }
            return null;
        }

        public static Component Find() => Find(SceneManager.GetActiveScene());

        /// <summary>Stage names of a choreographer's OST (empty if none assigned).</summary>
        public static List<string> StageNames(Component choreographer)
        {
            var names = new List<string>();
            if (choreographer == null) return names;
            var ost = new SerializedObject(choreographer).FindProperty("_assignedOST")?.objectReferenceValue;
            if (ost == null) return names;
            var stages = new SerializedObject(ost).FindProperty("stages");
            if (stages == null) return names;
            for (int i = 0; i < stages.arraySize; i++)
            {
                var n = stages.GetArrayElementAtIndex(i).FindPropertyRelative("name")?.stringValue;
                if (!string.IsNullOrEmpty(n) && !names.Contains(n)) names.Add(n);
            }
            return names;
        }

        public static List<AudioClip> Clips(UnityEngine.Object ost)
        {
            var clips = new List<AudioClip>();
            if (ost == null) return clips;
            var stages = new SerializedObject(ost).FindProperty("stages");
            if (stages == null) return clips;
            for (int i = 0; i < stages.arraySize; i++)
                if (stages.GetArrayElementAtIndex(i).FindPropertyRelative("clip")?.objectReferenceValue is AudioClip c && !clips.Contains(c)) clips.Add(c);
            return clips;
        }

        // ------------------------------------------------------------------ create

        [MenuItem("GameObject/Blackwood Mod SDK/Sound/Level Music (Mission Style)", false, 29)]
        [MenuItem(MenuPath, priority = 45)]
        static void Menu() => Create();

        public static Component Create()
        {
            if (ChoreographerType == null || StagesType == null)
            { EditorUtility.DisplayDialog("Mod SDK", "The SDK's stub is missing BW_MusicChoreographer. Update the Blackwood Mod SDK.", "OK"); return null; }

            var existing = Find();
            if (existing != null)
            {
                Selection.activeObject = existing.gameObject;
                EditorGUIUtility.PingObject(existing.gameObject);
                EditorUtility.DisplayDialog("Mod SDK", $"This scene already has level music ('{existing.name}'). A level has one music player; add stages to its asset instead.", "OK");
                return existing;
            }

            if (SoundKit.GameMixer() == null) ProjectSetup.Apply();
            var group = SoundKit.Group("Music");
            if (group == null) { EditorUtility.DisplayDialog("Mod SDK", $"The game's mixer isn't set up. Run {ProjectSetup.MenuPath.Replace("/", " > ")}.", "OK"); return null; }

            var scene = SceneManager.GetActiveScene();
            var def = WaveKitWindow.ModForActiveScene();
            string folder = def != null ? def.RootFolder + "/Data/Music" : "Assets/Music";
            EnsureFolder(folder);
            string assetName = (string.IsNullOrEmpty(scene.name) ? "Level" : scene.name) + " Music";
            string assetPath = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{assetName}.asset");

            var ost = ScriptableObject.CreateInstance(StagesType);
            AssetDatabase.CreateAsset(ost, assetPath);
            var so = new SerializedObject(ost);
            var stages = so.FindProperty("stages");
            stages.arraySize = TemplateStages.Length;
            for (int i = 0; i < TemplateStages.Length; i++)
            {
                var st = stages.GetArrayElementAtIndex(i);
                st.FindPropertyRelative("name").stringValue = TemplateStages[i];
                st.FindPropertyRelative("clip").objectReferenceValue = null;
                st.FindPropertyRelative("loops").boolValue = true;
                st.FindPropertyRelative("autoAdvanceTo").stringValue = "";
                st.FindPropertyRelative("fadeInDuration").floatValue = 1f;
                st.FindPropertyRelative("volume").floatValue = 1f;
                st.FindPropertyRelative("useSpatialSource").boolValue = false;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();

            // same as the game's BW_MusicChoreographer prefab: a 2D source on Music, not playing on awake
            var go = new GameObject(ObjectName);
            Undo.RegisterCreatedObjectUndo(go, "Create Level Music");
            SceneManager.MoveGameObjectToScene(go, scene);
            var src = Undo.AddComponent<AudioSource>(go);
            src.outputAudioMixerGroup = group;
            src.playOnAwake = false;
            src.loop = false;
            src.volume = 1f;
            src.spatialBlend = 0f;
            src.dopplerLevel = 0f;
            src.minDistance = 1f;
            src.maxDistance = 500f;
            var c = Undo.AddComponent(go, ChoreographerType);
            var cso = new SerializedObject(c);
            cso.FindProperty("_assignedOST").objectReferenceValue = ost;
            cso.FindProperty("defaultCrossfadeDuration").floatValue = 1f;
            cso.FindProperty("fadeOutDuration").floatValue = 1f;
            cso.ApplyModifiedPropertiesWithoutUndo();

            Selection.activeObject = ost;
            EditorGUIUtility.PingObject(ost);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log($"[Mod SDK] Added '{ObjectName}' with {assetPath} (stages {string.Join(", ", TemplateStages)}). Put a clip on each stage, " +
                      "then pick a stage per wave in the Wave Kit, or call PlayStage from any event.");
            return c;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int cut = path.LastIndexOf('/');
            EnsureFolder(path.Substring(0, cut));
            AssetDatabase.CreateFolder(path.Substring(0, cut), path.Substring(cut + 1));
        }

        // ------------------------------------------------------------------ clip import settings

        /// <summary>The game's music import: streamed from disk, Vorbis, no preload (a few MB per track otherwise sit in memory).</summary>
        public static bool HasGameImport(AudioClip clip)
        {
            var imp = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(clip)) as AudioImporter;
            return imp == null || imp.defaultSampleSettings.loadType == AudioClipLoadType.Streaming;
        }

        public static int UseGameImport(IEnumerable<AudioClip> clips)
        {
            int changed = 0;
            foreach (var clip in clips.Where(c => c != null).Distinct())
            {
                var imp = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(clip)) as AudioImporter;
                if (imp == null) continue;
                var ss = imp.defaultSampleSettings;
                if (ss.loadType == AudioClipLoadType.Streaming && !ss.preloadAudioData) continue;
                ss.loadType = AudioClipLoadType.Streaming;
                ss.compressionFormat = AudioCompressionFormat.Vorbis;
                ss.quality = 1f;
                ss.preloadAudioData = false;
                imp.defaultSampleSettings = ss;
                imp.SaveAndReimport();
                changed++;
            }
            return changed;
        }

        [MenuItem(FixImportMenu, priority = 46)]
        static void MenuFixImport()
        {
            var clips = new List<AudioClip>();
            var c = Find();
            if (c != null) clips.AddRange(Clips(new SerializedObject(c).FindProperty("_assignedOST")?.objectReferenceValue));
            clips.AddRange(Selection.objects.OfType<AudioClip>());
            if (clips.Count == 0) { EditorUtility.DisplayDialog("Mod SDK", "No level music in this scene and no audio clips selected.", "OK"); return; }
            int n = UseGameImport(clips);
            EditorUtility.DisplayDialog("Mod SDK", n == 0 ? "Every music clip already streams like the game's." : $"{n} clip(s) now stream like the game's music.", "OK");
        }
    }
}
