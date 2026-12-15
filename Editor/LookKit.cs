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

        // ---------------------------------------------------------------- exposure

        public const string ExposureName = "Exposure";
        public const float MinEv = -2f, MaxEv = 16f, MaxBaked = 32f;

        // The game's automatic exposure (its default profile) stops at EV 14: right for its levels, which are mostly
        // indoors or in shade. A street in full sun (the Day rig's 130000 lux) needs about EV 15, so out there the game
        // stays a stop or more too bright: whites burn out, colours wash out, skin clips to orange. A fixed exposure
        // fixes it (Hong Kong Holdout, 2026-12-02: EV 14.5 looked right in the game).
        public const float DaylightEv = 14.5f;
        public const float DaylightLux = 20000f;   // a sun this strong counts as daylight
        public const float GameAutoExposureCeiling = 14f;

        /// <summary>The scene's exposure adjustment volume (Lighting > Exposure), or null.</summary>
        public static Volume FindExposure(Scene scene)
        {
            var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == LightingKit.RootName);
            return root != null ? root.GetComponentsInChildren<Volume>(true).FirstOrDefault(v => v.name == ExposureName) : null;
        }

        /// <summary>True when the profile carries an exposure the game would use instead of its automatic one.</summary>
        public static bool HasActiveFixedExposure(VolumeProfile p) =>
            p != null && p.TryGet(out Exposure ex) && ex.active && ex.mode.overrideState && ex.mode.value == ExposureMode.Fixed;

        /// <summary>
        /// The one thing a mod may set on top of the game's look: a fixed exposure and how strong its baked light is
        /// (lightmaps and probes). Everything else (tonemapping, colour, fog, sky) stays the game's. For levels whose
        /// lighting was made for another pipeline or at another scale (an imported night city). True when the profile
        /// overrides nothing but those.
        /// </summary>
        public static bool IsExposureAdjust(VolumeProfile p)
        {
            if (p == null || p.components.Count == 0) return false;
            foreach (var c in p.components)
            {
                if (c is Exposure ex)
                {
                    foreach (var param in ex.parameters)
                        if (param.overrideState && param != ex.mode && param != ex.fixedExposure) return false;
                    if (ex.mode.overrideState && ex.mode.value != ExposureMode.Fixed) return false;
                }
                else if (c is IndirectLightingController ilc)
                {
                    foreach (var param in ilc.parameters)
                        if (param.overrideState && param != ilc.indirectDiffuseLightingMultiplier) return false;
                }
                else return false;
            }
            return true;
        }

        /// <summary>Sets (or with null removes) the scene's exposure adjustment: fixed EV and baked light strength.</summary>
        public static Volume SetExposure(float? fixedEv, float bakedLight = 1f)
        {
            var scene = SceneManager.GetActiveScene();
            var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == LightingKit.RootName);
            var existing = root != null ? root.GetComponentsInChildren<Volume>(true).FirstOrDefault(v => v.name == ExposureName) : null;
            if (fixedEv == null)
            {
                if (existing != null) Undo.DestroyObjectImmediate(existing.gameObject);
                EditorSceneManager.MarkSceneDirty(scene);
                return null;
            }
            if (root == null) { root = new GameObject(LightingKit.RootName); Undo.RegisterCreatedObjectUndo(root, "Create Lighting"); }

            // the profile lives next to the scene (in the mod folder, so it ships with the mod)
            string dir = Path.GetDirectoryName(scene.path).Replace('\\', '/');
            string path = $"{dir}/{Path.GetFileNameWithoutExtension(scene.path)}_exposure.asset";
            var profile = existing != null && existing.sharedProfile != null && !IsGameLook(existing.sharedProfile) ? existing.sharedProfile : AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile == null) { profile = ScriptableObject.CreateInstance<VolumeProfile>(); AssetDatabase.CreateAsset(profile, path); }
            if (!profile.TryGet(out Exposure ex)) { ex = profile.Add<Exposure>(); AssetDatabase.AddObjectToAsset(ex, profile); }
            ex.mode.overrideState = true; ex.mode.value = ExposureMode.Fixed;
            ex.fixedExposure.overrideState = true; ex.fixedExposure.value = Mathf.Clamp(fixedEv.Value, MinEv, MaxEv);
            if (!profile.TryGet(out IndirectLightingController ilc)) { ilc = profile.Add<IndirectLightingController>(); AssetDatabase.AddObjectToAsset(ilc, profile); }
            ilc.indirectDiffuseLightingMultiplier.overrideState = !Mathf.Approximately(bakedLight, 1f);
            ilc.indirectDiffuseLightingMultiplier.value = Mathf.Clamp(bakedLight, 0f, MaxBaked);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            var vol = existing;
            if (vol == null)
            {
                var go = new GameObject(ExposureName);
                Undo.RegisterCreatedObjectUndo(go, "Create Exposure");
                go.transform.SetParent(root.transform, false);
                vol = Undo.AddComponent<Volume>(go);
            }
            Undo.RecordObject(vol, "Set exposure");
            if (VolumeLayer >= 0) vol.gameObject.layer = VolumeLayer;
            vol.isGlobal = true;
            vol.priority = 1;   // over the stage look (0)
            vol.weight = 1f;
            vol.sharedProfile = profile;
            EditorSceneManager.MarkSceneDirty(scene);
            return vol;
        }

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
            SyncStaticSky(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            return vol;
        }

        // ---------------------------------------------------------------- static lighting sky

        /// <summary>
        /// Points the scene's static lighting sky (what bakes light the probes and lightmaps with) at the stage look's
        /// sky. Without it HDRP bakes with no sky at all: the probe volume holds almost no sky light and the shade comes
        /// out black in the game (Hong Kong Holdout, 2026-12-02). Called by
        /// Stage Look, Lighting Setup and Bake Lighting. Returns what it did, or null when there's no look to use.
        /// </summary>
        public static string SyncStaticSky(Scene scene)
        {
            var look = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Volume>(true))
                .FirstOrDefault(v => v.name == StageLookName && v.sharedProfile != null)?.sharedProfile;
            var fallback = GraphicsSettings.GetRenderPipelineSettings<HDRPDefaultVolumeProfileSettings>()?.volumeProfile;
            // the look's own sky if it picks one, else the game's default profile (what the game renders with)
            VolumeProfile profile = null; int skyId = 0, cloudId = 0;
            foreach (var p in new[] { look, fallback })
            {
                if (p == null || !p.TryGet(out VisualEnvironment ve) || !ve.skyType.overrideState || ve.skyType.value == 0) continue;
                profile = p; skyId = ve.skyType.value; cloudId = ve.cloudType.overrideState ? ve.cloudType.value : 0;
                break;
            }
            if (profile == null) return null;

            var sky = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<StaticLightingSky>(true)).FirstOrDefault();
            if (sky == null)
            {
                var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == LightingKit.RootName);
                if (root == null) { root = new GameObject(LightingKit.RootName); Undo.RegisterCreatedObjectUndo(root, "Create Lighting"); }
                var go = new GameObject("Static Lighting Sky");
                Undo.RegisterCreatedObjectUndo(go, "Create Static Lighting Sky");
                go.transform.SetParent(root.transform, false);
                sky = Undo.AddComponent<StaticLightingSky>(go);
            }
            if (sky.profile == profile && sky.staticLightingSkyUniqueID == skyId && sky.staticLightingCloudsUniqueID == cloudId) return null;
            // written through the serialized fields: HDRP's property setters rebuild the sky through the volume system,
            // which throws when it hasn't started yet (a project just opened, batch builds)
            var so = new SerializedObject(sky);
            so.FindProperty("m_Profile").objectReferenceValue = profile;
            so.FindProperty("m_StaticLightingSkyUniqueID").intValue = skyId;
            so.FindProperty("m_StaticLightingCloudsUniqueID").intValue = cloudId;
            so.ApplyModifiedProperties();
            EditorSceneManager.MarkSceneDirty(scene);
            return $"bakes light with the sky of {profile.name}";
        }

        /// <summary>True when bakes in this scene would get sky light (see <see cref="SyncStaticSky"/>).</summary>
        public static bool HasStaticSky(Scene scene)
        {
            var sky = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<StaticLightingSky>(true)).FirstOrDefault();
            return sky != null && sky.enabled && sky.profile != null && sky.staticLightingSkyUniqueID != 0;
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
            // full sun is past the game's automatic exposure (see DaylightEv): give the level a daylight exposure,
            // unless it already has one or its look brings its own
            if (rig == Rig.Day && !string.IsNullOrEmpty(scene.path) && FindExposure(scene) == null && !StageLookHasFixedExposure(scene))
                SetExposure(DaylightEv);
            EditorSceneManager.MarkSceneDirty(scene);
        }

        static bool StageLookHasFixedExposure(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Volume>(true))
                .Any(v => v.name == StageLookName && HasActiveFixedExposure(v.sharedProfile));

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
