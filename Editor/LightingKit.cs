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
    /// Lighting the way the game's levels do it: baked lightmaps (shadowmask, directional, GPU lightmapper), an Adaptive
    /// Probe Volume, baked reflection probes. All of it bakes into the scene's folder inside the mod, so the builder packs
    /// it and the game loads it with the mod scene.
    /// Occlusion culling works too: the game makes the mod scene active once it's loaded, so its occlusion data is used.
    /// </summary>
    public static class LightingKit
    {
        public const string Folder = "Assets/BlackwoodModSdk/Lighting";
        public const string DraftFile = "Blackwood Draft.lighting";   // the game's LightSettings_ForPreview
        public const string FinalFile = "Blackwood Final.lighting";   // the game's LightSettings_ForFinishedLevel
        public const string RootName = "Lighting";
        public const string DefaultLook = "bw_WarehouseSidemission";   // FightClub_2 / Motel1

        // ---------------------------------------------------------------- presets

        /// <summary>Copies the game's lighting presets from the package into the project (refreshes changed ones).</summary>
        public static List<string> CopyPresets()
        {
            var changes = new List<string>();
            var root = SdkInfo.PackageRoot;
            var src = root == null ? null : Path.Combine(root, "Lighting~");
            if (src == null || !Directory.Exists(src)) return changes;
            // first copy brings the game's .meta (its GUID) so scenes from another project, like the samples, keep
            // pointing at the preset; an existing copy keeps its own GUID (see GameAssetCopy)
            changes.AddRange(GameAssetCopy.Copy(src, Folder, "lighting preset", new[] { DraftFile, FinalFile }));
            if (changes.Count > 0) AssetDatabase.Refresh();
            return changes;
        }

        public static LightingSettings Preset(bool final)
        {
            var s = AssetDatabase.LoadAssetAtPath<LightingSettings>(Folder + "/" + (final ? FinalFile : DraftFile));
            if (s == null) { CopyPresets(); s = AssetDatabase.LoadAssetAtPath<LightingSettings>(Folder + "/" + (final ? FinalFile : DraftFile)); }
            return s;
        }

        static bool IsPreset(LightingSettings s) => s != null && AssetDatabase.GetAssetPath(s).StartsWith(Folder + "/", System.StringComparison.Ordinal);

        /// <summary>Points the active scene at a game preset. Draft bakes in seconds, final is what finished levels ship with.</summary>
        public static void UsePreset(bool final)
        {
            var s = Preset(final);
            if (s == null) { EditorUtility.DisplayDialog("Mod SDK", "The SDK's lighting presets are missing. Reinstall the Blackwood Mod SDK.", "OK"); return; }
            Lightmapping.lightingSettings = s;
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Debug.Log($"[Mod SDK] '{SceneManager.GetActiveScene().name}' now bakes with {s.name}.");
        }

        [MenuItem("Blackwood Mod SDK/Lighting/Use Draft Settings (fast bake)", priority = 30)]
        static void MenuDraft() => UsePreset(false);

        [MenuItem("Blackwood Mod SDK/Lighting/Use Final Settings (release quality)", priority = 31)]
        static void MenuFinal() => UsePreset(true);

        // ---------------------------------------------------------------- scene setup

        [MenuItem("GameObject/Blackwood Mod SDK/Lighting Setup", false, 17)]
        [MenuItem("Blackwood Mod SDK/Lighting/Add Lighting Setup to Scene", priority = 20)]
        static void MenuSetup()
        {
            var r = CreateSetup();
            EditorUtility.DisplayDialog("Mod SDK", r, "OK");
        }

        /// <summary>
        /// Marks the level static for baking, adds a probe volume and a baked reflection probe sized to the level, the game's
        /// Sun/Moon rig if there's no directional light, a stage look if there's none, and the draft preset if none is set.
        /// Safe to run again: it reuses what it made and refits it.
        /// </summary>
        public static string CreateSetup()
        {
            var scene = SceneManager.GetActiveScene();
            var report = new List<string>();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Lighting Kit: setup");

            // level geometry = renderers outside the kit's own roots
            var kitRoots = new HashSet<string> { RootName, CoverKit.CoverRootName, CoverKit.BorderRootName, WaveKit.WavesRootName, WaveKit.SpawnPointsName, WaveKit.PlayerStartName, PrefabKit.RootName, SoundKit.SoundsRootName };
            var renderers = scene.GetRootGameObjects().Where(r => !kitRoots.Contains(r.name))
                .SelectMany(r => r.GetComponentsInChildren<MeshRenderer>(true)).Where(r => r.enabled).ToList();
            if (renderers.Count == 0) return "No level geometry (MeshRenderers) in the scene yet.";

            const StaticEditorFlags bakeFlags = StaticEditorFlags.ContributeGI | StaticEditorFlags.ReflectionProbeStatic |
                                                StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.BatchingStatic;
            int marked = 0;
            foreach (var r in renderers)
            {
                var go = r.gameObject;
                // things that move (rigidbodies, game components that animate) stay dynamic; they get light from the probes
                if (go.GetComponentInParent<Rigidbody>() != null) continue;
                var f = GameObjectUtility.GetStaticEditorFlags(go);
                if ((f & bakeFlags) == bakeFlags) continue;
                Undo.RecordObject(go, "Mark static");
                GameObjectUtility.SetStaticEditorFlags(go, f | bakeFlags);
                marked++;
            }
            report.Add($"{marked} renderer(s) marked static for baking ({renderers.Count} in the level)");

            var bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);

            var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == RootName);
            if (root == null) { root = new GameObject(RootName); Undo.RegisterCreatedObjectUndo(root, "Create Lighting"); }

            // the game's Sun/Moon rig (realtime, physical units) unless the modder lit it already
            if (!Object.FindObjectsByType<Light>(FindObjectsInactive.Include).Any(l => l.gameObject.scene == scene && l.type == LightType.Directional))
            {
                bool hadExposure = LookKit.FindExposure(scene) != null;
                LookKit.AddLightRig(LookKit.Rig.Day);
                report.Add("added the game's day Sun (130000 lux, soft shadows) and Moon (0.5 lux), both realtime like the game's levels");
                if (!hadExposure && LookKit.FindExposure(scene) != null)
                    report.Add($"daylight exposure EV {LookKit.DaylightEv} (Lighting > Exposure): the game's automatic exposure stops short of full sun");
            }

            // stage look, like the game's visual stages: one global volume with a game look
            var hasLook = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Volume>(true)).Any(v => LookKit.IsGameLook(v.sharedProfile));
            if (!hasLook && LookKit.LookNames().Contains(DefaultLook))
            {
                LookKit.SetStageLook(DefaultLook);
                report.Add($"stage look: {DefaultLook} (pick another in Blackwood Mod SDK > Lighting > Stage Look)");
            }

            // probe volume over the level (Local mode, sized like Level_Sidemission_Office's)
            var pv = root.GetComponentInChildren<ProbeVolume>(true);
            if (pv == null)
            {
                var go = new GameObject("Probe Volume");
                Undo.RegisterCreatedObjectUndo(go, "Create Probe Volume");
                go.transform.SetParent(root.transform, false);
                pv = Undo.AddComponent<ProbeVolume>(go);
            }
            Undo.RecordObject(pv.transform, "Fit probe volume"); Undo.RecordObject(pv, "Fit probe volume");
            pv.mode = ProbeVolume.Mode.Local;
            pv.transform.SetPositionAndRotation(bounds.center, Quaternion.identity);
            pv.size = bounds.size + new Vector3(2f, 2f, 2f);
            report.Add($"probe volume fitted to the level ({pv.size.x:F0} x {pv.size.y:F0} x {pv.size.z:F0} m)");

            // one baked reflection probe over the level; add more by hand in rooms that need their own reflections
            var rp = root.GetComponentInChildren<ReflectionProbe>(true);
            if (rp == null)
            {
                var go = new GameObject("Reflection Probe");
                Undo.RegisterCreatedObjectUndo(go, "Create Reflection Probe");
                go.transform.SetParent(root.transform, false);
                rp = Undo.AddComponent<ReflectionProbe>(go);
                if (go.GetComponent<HDAdditionalReflectionData>() == null) Undo.AddComponent<HDAdditionalReflectionData>(go);
            }
            Undo.RecordObject(rp.transform, "Fit reflection probe"); Undo.RecordObject(rp, "Fit reflection probe");
            rp.mode = ReflectionProbeMode.Baked;
            rp.transform.position = new Vector3(bounds.center.x, bounds.min.y + 1.6f, bounds.center.z);   // eye height
            rp.size = bounds.size + new Vector3(1f, 1f, 1f);
            rp.center = bounds.center - rp.transform.position;
            report.Add("baked reflection probe over the level (add more for rooms with their own look)");

            var skyNote = LookKit.SyncStaticSky(scene);
            if (skyNote != null) report.Add(skyNote);

            if (!Lightmapping.TryGetLightingSettings(out var current) || !IsPreset(current))
            {
                var draft = Preset(false);
                if (draft != null) { Lightmapping.lightingSettings = draft; report.Add("lighting settings: game draft preset (switch to Final before release)"); }
            }
            else report.Add("lighting settings: " + current.name);

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            return string.Join("\n", report) + "\n\nThen: Blackwood Mod SDK > Lighting > Bake Lighting.";
        }

        // ---------------------------------------------------------------- two-sided shadows

        public const string TwoSidedMenu = "Blackwood Mod SDK/Lighting/Two-Sided Shadows";

        /// <summary>
        /// Every renderer that casts shadows casts them from both sides. Asset-store buildings are often single-sided
        /// shells: where a wall's back faces the sun it isn't in the shadow map, and sunlight lands on the ground behind it.
        /// Costs a little shadow-map time, nothing else. Returns how many renderers changed.
        /// </summary>
        public static int MakeShadowsTwoSided(Scene scene)
        {
            int n = 0;
            foreach (var r in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(true)))
            {
                if (r.shadowCastingMode != ShadowCastingMode.On) continue;
                Undo.RecordObject(r, "Two-sided shadows");
                r.shadowCastingMode = ShadowCastingMode.TwoSided;
                n++;
            }
            if (n > 0) EditorSceneManager.MarkSceneDirty(scene);
            return n;
        }

        [MenuItem(TwoSidedMenu, priority = 35)]
        static void MenuTwoSided()
        {
            int n = MakeShadowsTwoSided(SceneManager.GetActiveScene());
            EditorUtility.DisplayDialog("Two-Sided Shadows", n == 0 ? "Every shadow caster is already two-sided (or casts no shadows)."
                : $"{n} renderer(s) now cast shadows from both sides. Rebake the lighting if the scene has baked shadows.", "OK");
        }

        // ---------------------------------------------------------------- bake

        [MenuItem("Blackwood Mod SDK/Lighting/Bake Lighting", priority = 40)]
        static void MenuBake()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.isDirty && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (!Lightmapping.TryGetLightingSettings(out var s) || !IsPreset(s))
            {
                if (!EditorUtility.DisplayDialog("Mod SDK", "This scene doesn't use one of the game's lighting presets. Use the draft preset and bake?", "Use draft and bake", "Cancel")) return;
                UsePreset(false);
                EditorSceneManager.SaveScene(scene);
            }
            // bakes take their sky light from the static lighting sky: without it the probes get none (black shade)
            if (LookKit.SyncStaticSky(scene) != null) EditorSceneManager.SaveScene(scene);
            // lightmaps, shadowmask, probe volume and reflection probes all bake here, into the scene's folder in the mod
            Lightmapping.BakeAsync();
        }
    }
}
