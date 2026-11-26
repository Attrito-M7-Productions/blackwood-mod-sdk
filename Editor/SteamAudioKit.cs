using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Blackwood.ModSdk.Editor
{
#if STEAMAUDIO_ENABLED
    /// <summary>
    /// Steam Audio set up like the game's levels: acoustic geometry on the level (realtime reflections + transmission
    /// for every game sound), an exported static mesh, and a probe batch with baked reverb (the game's listener uses
    /// baked reverb from every loaded probe batch). The SDK carries the game's Steam Audio version, settings and
    /// materials, so the mod's components load straight into the game's Steam Audio.
    /// </summary>
    public static class SteamAudioKit
    {
        public const string RootName = "Steam Audio";
        public const string DefaultMaterial = "Concrete";

        static string DataFolder(Scene scene) => Path.GetDirectoryName(scene.path).Replace('\\', '/') + "/" + scene.name;

        static T EnsureDataAsset<T>(string folder, string file) where T : ScriptableObject
        {
            if (!AssetDatabase.IsValidFolder(folder))
            {
                var parent = Path.GetDirectoryName(folder).Replace('\\', '/');
                AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
            }
            var path = folder + "/" + file;
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (a == null) { a = ScriptableObject.CreateInstance<T>(); AssetDatabase.CreateAsset(a, path); }
            return a;
        }

        public static SteamAudio.SteamAudioMaterial Material(string name)
        {
            foreach (var guid in AssetDatabase.FindAssets("t:SteamAudioMaterial " + name))
            {
                var m = AssetDatabase.LoadAssetAtPath<SteamAudio.SteamAudioMaterial>(AssetDatabase.GUIDToAssetPath(guid));
                if (m != null && m.name == name) return m;
            }
            return null;
        }

        // ---------------------------------------------------------------- setup

        [MenuItem("Blackwood Mod SDK/Sound/Add Steam Audio to Scene", priority = 60)]
        static void MenuSetup() => EditorUtility.DisplayDialog("Mod SDK", Setup(), "OK");

        /// <summary>
        /// Acoustic geometry (Concrete, the game's material) on each level root, a static mesh and a probe batch over the
        /// level (the game's spacing: uniform floor, 5 m, 1.5 m up), with their data assets next to the scene. Re-runnable.
        /// </summary>
        public static string Setup()
        {
            var scene = SceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(scene.path)) return "Save the scene first.";
            var report = new List<string>();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Steam Audio: setup");

            var kitRoots = new HashSet<string> { RootName, LightingKit.RootName, SoundKit.SoundsRootName, CoverKit.CoverRootName, CoverKit.BorderRootName, PrefabKit.RootName,
                                                 WaveKit.WavesRootName, WaveKit.SpawnPointsName, WaveKit.PlayerStartName, WaveKit.GlobalSetupName, WaveKit.MissionName };
            var levelRoots = scene.GetRootGameObjects().Where(r => !kitRoots.Contains(r.name) && r.GetComponentsInChildren<MeshRenderer>(true).Any()).ToList();
            if (levelRoots.Count == 0) return "No level geometry (MeshRenderers) in the scene yet.";

            var mat = Material(DefaultMaterial);
            if (mat == null) return "The game's Steam Audio materials are missing from the SDK. Reinstall the Blackwood Mod SDK.";
            int added = 0;
            foreach (var r in levelRoots)
            {
                var geo = r.GetComponent<SteamAudio.SteamAudioGeometry>();
                if (geo != null) continue;
                geo = Undo.AddComponent<SteamAudio.SteamAudioGeometry>(r);
                geo.material = mat;
                geo.exportAllChildren = true;
                added++;
            }
            report.Add(added > 0 ? $"acoustic geometry ({DefaultMaterial}) on {added} level root(s): {string.Join(", ", levelRoots.Select(r => r.name))}. " +
                                   "Give areas their own material by adding Steam Audio Geometry to them (the game's: Brick, Carpet, Glass, Metal, Wood...)."
                                 : "acoustic geometry already on the level");

            var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == RootName);
            if (root == null) { root = new GameObject(RootName); Undo.RegisterCreatedObjectUndo(root, "Create Steam Audio"); }
            var folder = DataFolder(scene);

            var sm = root.GetComponentInChildren<SteamAudio.SteamAudioStaticMesh>(true);
            if (sm == null)
            {
                var go = new GameObject("Static Mesh");
                Undo.RegisterCreatedObjectUndo(go, "Create static mesh");
                go.transform.SetParent(root.transform, false);
                sm = Undo.AddComponent<SteamAudio.SteamAudioStaticMesh>(go);
            }
            if (sm.asset == null) sm.asset = EnsureDataAsset<SteamAudio.SerializedData>(folder, "SteamAudio_StaticMesh.asset");

            var renderers = levelRoots.SelectMany(r => r.GetComponentsInChildren<MeshRenderer>(true)).Where(r => r.enabled).ToList();
            var bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);

            var pb = root.GetComponentInChildren<SteamAudio.SteamAudioProbeBatch>(true);
            if (pb == null)
            {
                var go = new GameObject("Probe Batch");
                Undo.RegisterCreatedObjectUndo(go, "Create probe batch");
                go.transform.SetParent(root.transform, false);
                pb = Undo.AddComponent<SteamAudio.SteamAudioProbeBatch>(go);
                pb.placementStrategy = SteamAudio.ProbeGenerationType.UniformFloor;   // the game's levels: uniform floor, 5 m, 1.5 m
                pb.horizontalSpacing = 5f;
                pb.heightAboveFloor = 1.5f;
            }
            Undo.RecordObject(pb.transform, "Fit probe batch");
            pb.transform.SetPositionAndRotation(bounds.center, Quaternion.identity);
            pb.transform.localScale = bounds.size + new Vector3(2f, 2f, 2f);
            if (pb.asset == null) pb.asset = EnsureDataAsset<SteamAudio.SerializedData>(folder, "SteamAudio_ProbeBatch.asset");
            report.Add($"static mesh + probe batch ({pb.transform.localScale.x:F0} x {pb.transform.localScale.y:F0} x {pb.transform.localScale.z:F0} m), data in {folder}");

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            return string.Join("\n", report) + "\n\nThen: Blackwood Mod SDK > Sound > Bake Steam Audio.";
        }

        // ---------------------------------------------------------------- bake

        public static bool IsBaking => SteamAudio.Baker.IsBakeActive();

        [MenuItem("Blackwood Mod SDK/Sound/Bake Steam Audio", priority = 61)]
        static void MenuBake()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.isDirty && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var err = Bake(r => EditorUtility.DisplayDialog("Mod SDK", r, "OK"));
            if (err != null) EditorUtility.DisplayDialog("Mod SDK", err, "OK");
        }

        /// <summary>
        /// Export the acoustic geometry, place probes, bake reverb (with a temporary listener set up like the game's:
        /// baked reverb from all probe batches). The reverb bake runs in the background; <paramref name="done"/> gets a
        /// summary when it's finished. Returns an error, or null when the bake started.
        /// </summary>
        public static string Bake(Action<string> done = null)
        {
            var scene = SceneManager.GetActiveScene();
            var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == RootName);
            var sm = root != null ? root.GetComponentInChildren<SteamAudio.SteamAudioStaticMesh>(true) : null;
            var pb = root != null ? root.GetComponentInChildren<SteamAudio.SteamAudioProbeBatch>(true) : null;
            if (sm == null || pb == null || sm.asset == null || pb.asset == null) return "Run Blackwood Mod SDK > Sound > Add Steam Audio to Scene first.";
            if (IsBaking) return "A Steam Audio bake is already running.";

            SteamAudio.SteamAudioManager.ExportScene(scene, false);
            pb.GenerateProbes();
            if (pb.GetNumProbes() == 0) return "No probes could be placed (is there floor under the probe batch box?).";

            // removed again when the bake ends; the game's own listener (on its global object) does the listening in play
            var listenerGo = new GameObject("Steam Audio Reverb Bake (temporary)");
            SceneManager.MoveGameObjectToScene(listenerGo, scene);
            var listener = listenerGo.AddComponent<SteamAudio.SteamAudioListener>();
            listener.applyReverb = true;
            listener.reverbType = SteamAudio.ReverbType.Baked;
            listener.useAllProbeBatches = true;
            listener.BeginBake();

            int probes = pb.GetNumProbes();
            EditorApplication.CallbackFunction poll = null;
            poll = () =>
            {
                if (IsBaking) return;
                EditorApplication.update -= poll;
                if (listenerGo != null) UnityEngine.Object.DestroyImmediate(listenerGo);
                EditorUtility.SetDirty(pb);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                AssetDatabase.SaveAssets();
                done?.Invoke($"Steam Audio baked: geometry exported, {probes} probes, reverb {(HasBakedReverb(pb) ? "baked" : "NOT baked (see Console)")}.");
            };
            EditorApplication.update += poll;
            return null;
        }

        /// <summary>The probe batch carries baked reverb (what the game's listener uses).</summary>
        public static bool HasBakedReverb(Component probeBatch)
        {
            var so = new UnityEditor.SerializedObject(probeBatch);
            var layers = so.FindProperty("mBakedDataLayerInfo");
            if (layers == null) return false;
            for (int i = 0; i < layers.arraySize; i++)
            {
                var id = layers.GetArrayElementAtIndex(i).FindPropertyRelative("identifier");
                var type = id?.FindPropertyRelative("type");
                var variation = id?.FindPropertyRelative("variation");
                if (type != null && variation != null && type.enumValueIndex == (int)SteamAudio.BakedDataType.Reflections &&
                    variation.enumValueIndex == (int)SteamAudio.BakedDataVariation.Reverb) return true;
            }
            return false;
        }
    }
#else
    // Steam Audio's code only compiles with STEAMAUDIO_ENABLED (its Build.cs adds it when the editor loads; project setup
    // makes sure). Until then the menu explains instead of failing the whole SDK compile.
    public static class SteamAudioKit
    {
        public const string RootName = "Steam Audio";
        public static bool HasBakedReverb(UnityEngine.Component probeBatch) => false;

        [UnityEditor.MenuItem("Blackwood Mod SDK/Sound/Add Steam Audio to Scene", priority = 60)]
        [UnityEditor.MenuItem("Blackwood Mod SDK/Sound/Bake Steam Audio", priority = 61)]
        static void NotYet() => UnityEditor.EditorUtility.DisplayDialog("Mod SDK",
            "Steam Audio isn't enabled in this project yet. Run " + ProjectSetup.MenuPath.Replace("/", " > ") + ", then try again.", "OK");
    }
#endif
}
