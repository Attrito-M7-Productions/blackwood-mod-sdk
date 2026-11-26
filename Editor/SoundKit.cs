using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Mod sounds go through the game's mixer (Global.mixer), like every sound in the game: that's what the player's
    /// Master / Effects / Music / Dialogue sliders control. The SDK ships a copy with the game's GUID to route to; in the
    /// game, ModHost re-routes each AudioSource to the real mixer group with the same name.
    /// </summary>
    public static class SoundKit
    {
        public const string Folder = ProjectSetup.SdkAssetsFolder + "/Audio";
        public const string MixerFile = "Global.mixer";
        public const string SoundsRootName = "Sounds";

        // above the slider groups: routed here, a sound skips the Effects/Music/Dialogue sliders
        public static readonly string[] TopGroups = { "Master", "Global Multiplier" };

        public static List<string> Apply()
        {
            var changes = new List<string>();
            var root = SdkInfo.PackageRoot;
            var src = root == null ? null : Path.Combine(root, "Audio~");
            if (src == null || !Directory.Exists(src)) return changes;
            changes.AddRange(GameAssetCopy.Copy(src, Folder, "audio"));
            if (changes.Count > 0) AssetDatabase.Refresh();

            // Steam Audio's code is behind STEAMAUDIO_ENABLED (its Build.cs adds it on editor load; make sure for desktop)
            var target = UnityEditor.Build.NamedBuildTarget.Standalone;
            var defines = PlayerSettings.GetScriptingDefineSymbols(target);
            if (!defines.Split(';').Contains("STEAMAUDIO_ENABLED"))
            {
                PlayerSettings.SetScriptingDefineSymbols(target, string.IsNullOrEmpty(defines) ? "STEAMAUDIO_ENABLED" : defines + ";STEAMAUDIO_ENABLED");
                changes.Add("define STEAMAUDIO_ENABLED (Standalone)");
            }

            // the game's audio settings: Steam Audio spatializer + ambisonic decoder (Project Settings > Audio)
            var audio = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/AudioManager.asset").FirstOrDefault();
            if (audio != null)
            {
                var so = new SerializedObject(audio);
                foreach (var (prop, value) in new[] { ("m_SpatializerPlugin", "Steam Audio Spatializer"), ("m_AmbisonicDecoderPlugin", "Steam Audio Ambisonic Decoder") })
                {
                    var p = so.FindProperty(prop);
                    if (p != null && p.stringValue != value) { p.stringValue = value; changes.Add($"audio: {prop} -> {value}"); }
                }
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            return changes;
        }

        public static AudioMixer GameMixer() => AssetDatabase.LoadAssetAtPath<AudioMixer>($"{Folder}/{MixerFile}");

        public static AudioMixerGroup Group(string name)
        {
            var m = GameMixer();
            return m == null ? null : m.FindMatchingGroups("").FirstOrDefault(g => g.name == name);
        }

        public static bool IsGameGroup(AudioMixerGroup g) => g != null && g.audioMixer != null && g.audioMixer == GameMixer();

        // ---------------------------------------------------------------- presets (the game's own conventions)

        static AudioSource Create(string name, string group, bool loop, float spatial, float volume, float min, float max)
        {
            if (GameMixer() == null) { ProjectSetup.Apply(); }
            var g = Group(group);
            if (g == null) { EditorUtility.DisplayDialog("Mod SDK", $"The game's mixer isn't set up. Run {ProjectSetup.MenuPath.Replace("/", " > ")}.", "OK"); return null; }
            var scene = SceneManager.GetActiveScene();
            var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == SoundsRootName);
            if (root == null) { root = new GameObject(SoundsRootName); Undo.RegisterCreatedObjectUndo(root, "Create Sounds"); }
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            go.transform.SetParent(root.transform, false);
            var sv = SceneView.lastActiveSceneView;
            if (sv != null) go.transform.position = sv.pivot;
            var src = Undo.AddComponent<AudioSource>(go);
            src.outputAudioMixerGroup = g;
            src.loop = loop;
            src.playOnAwake = true;
            src.spatialBlend = spatial;
            src.volume = volume;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = min;
            src.maxDistance = max;
            Selection.activeGameObject = go;
            EditorSceneManager.MarkSceneDirty(scene);
            return src;
        }

        // values from the game's levels: ambient loops on "AMB Environmental Loop" (3D, 12-60 m), radios/ambient music on
        // "AmbientMusic" (3D, quiet, ~12 m)
        [MenuItem("GameObject/Blackwood Mod SDK/Sound/Ambient Loop (3D)", false, 30)]
        static void MenuAmbient() => Create("Ambient Loop", "AMB Environmental Loop", true, 1f, 1f, 1f, 30f);

        [MenuItem("GameObject/Blackwood Mod SDK/Sound/Radio or Ambient Music (3D)", false, 31)]
        static void MenuRadio() => Create("Ambient Music", "AmbientMusic", true, 1f, 0.24f, 0.66f, 12.3f);

        [MenuItem("GameObject/Blackwood Mod SDK/Sound/Sound Effect (3D)", false, 32)]
        static void MenuSfx() => Create("Sound Effect", "Effects", false, 1f, 1f, 1f, 25f);

        // ---------------------------------------------------------------- routing existing sources

        [MenuItem("Blackwood Mod SDK/Sound/Route Selected Sounds To...", priority = 50)]
        static void MenuRoute()
        {
            var sources = Selection.gameObjects.SelectMany(g => g.GetComponentsInChildren<AudioSource>(true)).Distinct().ToList();
            if (sources.Count == 0) { EditorUtility.DisplayDialog("Mod SDK", "Select objects with AudioSources first.", "OK"); return; }
            var m = GameMixer();
            if (m == null) { EditorUtility.DisplayDialog("Mod SDK", $"The game's mixer isn't set up. Run {ProjectSetup.MenuPath.Replace("/", " > ")}.", "OK"); return; }
            var menu = new GenericMenu();
            foreach (var g in m.FindMatchingGroups("").Where(g => !TopGroups.Contains(g.name)).OrderBy(g => g.name))
            {
                var group = g;
                menu.AddItem(new GUIContent(group.name), false, () =>
                {
                    foreach (var s in sources) { Undo.RecordObject(s, "Route sound"); s.outputAudioMixerGroup = group; }
                    EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
                });
            }
            menu.ShowAsContext();
        }
    }
}
