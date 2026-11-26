using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// The game's look, exactly: the HDRP default volume profile the game renders everything with (Blackwood LUT,
    /// tonemapping, exposure, sky, fog, skin diffusion profiles), the stage looks its levels use (bw_* volume profiles)
    /// and its Sun/Moon light rig. The SDK ships copies with the game's GUIDs so previews and bakes in the modder's
    /// project match the game; in the game, ModHost swaps a mod's stage look for the game's own profile by name.
    /// </summary>
    public static class LookKit
    {
        public const string Folder = ProjectSetup.SdkAssetsFolder + "/Look";
        public const string StageLookName = "Stage Look";
        // the game camera only reads volumes on this layer (every level's looks are on it)
        public const string VolumeLayerName = "PostProcess";
        public static int VolumeLayer => LayerMask.NameToLayer(VolumeLayerName);

        [Serializable] class LookInfo { public string @default; public string[] looks = new string[0]; }

        static LookInfo Info(out string src)
        {
            var root = SdkInfo.PackageRoot;
            src = root == null ? null : Path.Combine(root, "Look~");
            var json = src == null ? null : Path.Combine(src, "look.json");
            return json != null && File.Exists(json) ? JsonUtility.FromJson<LookInfo>(File.ReadAllText(json)) : null;
        }

        public static string[] LookNames() => Info(out _)?.looks ?? new string[0];

        public static bool IsGameLook(VolumeProfile p) =>
            p != null && AssetDatabase.GetAssetPath(p).StartsWith(Folder + "/", StringComparison.Ordinal) && LookNames().Contains(p.name);

        public static VolumeProfile LoadLook(string name) => AssetDatabase.LoadAssetAtPath<VolumeProfile>($"{Folder}/{name}.asset");

        /// <summary>Copies the game's look assets (with their GUIDs) and makes the game's default profile HDRP's default here.</summary>
        public static List<string> Apply()
        {
            var changes = new List<string>();
            var info = Info(out var src);
            if (info == null) return changes;
            var names = Directory.GetFiles(src).Select(Path.GetFileName)
                .Where(n => n != "look.json" && !n.EndsWith(".meta", StringComparison.Ordinal));
            changes.AddRange(GameAssetCopy.Copy(src, Folder, "look", names));
            if (changes.Count > 0) AssetDatabase.Refresh();

            var def = AssetDatabase.LoadAssetAtPath<VolumeProfile>($"{Folder}/{info.@default}");
            if (def == null) { Debug.LogError("[Mod SDK] The game's default volume profile didn't import from " + Folder + "."); return changes; }
            if (GraphicsSettings.TryGetRenderPipelineSettings<HDRPDefaultVolumeProfileSettings>(out var settings) && settings.volumeProfile != def)
            {
                settings.volumeProfile = def;
                var global = GraphicsSettings.GetSettingsForRenderPipeline<HDRenderPipeline>();
                if (global != null) EditorUtility.SetDirty(global);
                AssetDatabase.SaveAssets();
                changes.Add("HDRP default volume profile -> the game's " + def.name);
            }
            return changes;
        }

        /// <summary>null when the project renders with the game's default profile.</summary>
        public static string DefaultProfileProblem()
        {
            var info = Info(out _);
            if (info == null) return null;
            if (!GraphicsSettings.TryGetRenderPipelineSettings<HDRPDefaultVolumeProfileSettings>(out var s)) return null;
            var path = s.volumeProfile != null ? AssetDatabase.GetAssetPath(s.volumeProfile) : "";
            return path == $"{Folder}/{info.@default}" ? null
                : $"HDRP's default volume profile is '{(s.volumeProfile != null ? s.volumeProfile.name : "none")}', not the game's {Path.GetFileNameWithoutExtension(info.@default)}.";
        }

        // ---------------------------------------------------------------- stage look

        /// <summary>The scene's stage look: one global volume with a game look, like the game's visual stages have.</summary>
        public static Volume SetStageLook(string lookName)
        {
            var profile = LoadLook(lookName);
            if (profile == null) { Debug.LogError($"[Mod SDK] No game look '{lookName}'. Run {ProjectSetup.MenuPath.Replace("/", " > ")}."); return null; }
            var scene = SceneManager.GetActiveScene();
            var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == LightingKit.RootName);
            if (root == null) { root = new GameObject(LightingKit.RootName); Undo.RegisterCreatedObjectUndo(root, "Create Lighting"); }
            var vol = root.GetComponentsInChildren<Volume>(true).FirstOrDefault(v => v.name == StageLookName);
            if (vol == null)
            {
                var go = new GameObject(StageLookName);
                Undo.RegisterCreatedObjectUndo(go, "Create Stage Look");
                go.transform.SetParent(root.transform, false);
                vol = Undo.AddComponent<Volume>(go);
            }
            Undo.RecordObject(vol, "Set stage look");
            if (VolumeLayer >= 0 && vol.gameObject.layer != VolumeLayer)
            {
                Undo.RecordObject(vol.gameObject, "Set stage look layer");
                vol.gameObject.layer = VolumeLayer;
            }
            vol.isGlobal = true;
            vol.priority = 0;
            vol.weight = 1f;
            vol.sharedProfile = profile;
            EditorSceneManager.MarkSceneDirty(scene);
            return vol;
        }

        [MenuItem("Blackwood Mod SDK/Lighting/Stage Look...", priority = 10)]
        static void MenuLook()
        {
            var menu = new GenericMenu();
            var current = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Volume>(true))
                .FirstOrDefault(v => v.name == StageLookName)?.sharedProfile;
            foreach (var n in LookNames())
                menu.AddItem(new GUIContent(n), current != null && current.name == n, () => { var v = SetStageLook(n); if (v != null) Selection.activeGameObject = v.gameObject; });
            if (LookNames().Length == 0) menu.AddDisabledItem(new GUIContent("No game looks: run Set Up Project"));
            menu.ShowAsContext();
        }

        // ---------------------------------------------------------------- light rig

        public enum Rig { Day, Night }

        // From the game's levels: every level has a "Sun" and a "Moon", both realtime. Day: sun 130000 lux with soft
        // shadows (FightClub, Brooklyn Garage, Prologue stage 2, DVD store). Night: sun dimmed to ~4.5 lux, no shadows
        // (Motel). Moon 0.5 lux, tinted (0.64, 0.85, 1).
        public static void AddLightRig(Rig rig)
        {
            var scene = SceneManager.GetActiveScene();
            var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == LightingKit.RootName);
            if (root == null) { root = new GameObject(LightingKit.RootName); Undo.RegisterCreatedObjectUndo(root, "Create Lighting"); }
            Directional(root.transform, "Sun", rig == Rig.Day ? 130000f : 4.4828f, Color.white, rig == Rig.Day ? LightShadows.Soft : LightShadows.None, Quaternion.Euler(50f, -30f, 0f));
            Directional(root.transform, "Moon", 0.5f, new Color(0.64f, 0.85f, 1f), LightShadows.None, Quaternion.Euler(60f, 150f, 0f));
            EditorSceneManager.MarkSceneDirty(scene);
        }

        static void Directional(Transform parent, string name, float lux, Color color, LightShadows shadows, Quaternion rot)
        {
            var t = parent.Cast<Transform>().FirstOrDefault(c => c.name == name);
            GameObject go;
            if (t != null) go = t.gameObject;
            else { go = new GameObject(name); Undo.RegisterCreatedObjectUndo(go, "Create " + name); go.transform.SetParent(parent, false); go.transform.rotation = rot; }
            var l = go.GetComponent<Light>();   // not ??: a missing component is Unity's fake null, which ?? doesn't see
            if (l == null) l = Undo.AddComponent<Light>(go);
            if (go.GetComponent<HDAdditionalLightData>() == null) Undo.AddComponent<HDAdditionalLightData>(go);
            Undo.RecordObject(l, "Set " + name);
            l.type = LightType.Directional;
            l.lightmapBakeType = LightmapBakeType.Realtime;   // the game's suns and moons are realtime
            l.lightUnit = LightUnit.Lux;
            l.intensity = lux;
            l.useColorTemperature = true;
            l.colorTemperature = 6500f;
            l.color = color;
            l.shadows = shadows;
        }

        [MenuItem("GameObject/Blackwood Mod SDK/Lighting/Sun and Moon - Day", false, 18)]
        static void MenuDay() => AddLightRig(Rig.Day);

        [MenuItem("GameObject/Blackwood Mod SDK/Lighting/Sun and Moon - Night", false, 19)]
        static void MenuNight() => AddLightRig(Rig.Night);
    }
}
