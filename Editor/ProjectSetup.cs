using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Makes this project match the game where it changes what goes into a mod:
    /// layers and tags (a level put on "Level" at the wrong number is not ground/cover to the game) and the render
    /// pipeline (mod shaders are compiled for THIS project's pipeline; on the built-in one HDRP/Lit ships with
    /// 1 of its 13 passes and draws pink in the game).
    /// </summary>
    public static class ProjectSetup
    {
        public const string MenuPath = "Blackwood Mod SDK/Set Up Project (Layers, Tags, HDRP)";
        public const string SdkAssetsFolder = "Assets/BlackwoodModSdk";
        public const string HdrpFolder = SdkAssetsFolder + "/HDRP";

        // Unity's own layers, never renamed
        static readonly int[] Builtin = { 0, 1, 2, 4, 5 };

        [MenuItem(MenuPath, priority = 40)]
        static void Menu()
        {
            var changes = Apply();
            EditorUtility.DisplayDialog("Mod SDK", changes.Count == 0
                ? "Layers, tags and HDRP settings already match the game."
                : "Updated to match the game:\n" + string.Join("\n", changes.Take(20)) + (changes.Count > 20 ? $"\n... {changes.Count - 20} more" : ""), "OK");
        }

        /// <summary>Layers whose name differs from the game's ("7: '' -> 'Level'"). Empty = matches.</summary>
        public static List<string> LayerMismatches()
        {
            var list = new List<string>();
            var game = SdkInfo.Load().layers;
            if (game == null || game.Length == 0) return list;
            for (int i = 0; i < game.Length && i < 32; i++)
            {
                if (Builtin.Contains(i)) continue;
                var have = LayerMask.LayerToName(i);
                if (have != (game[i] ?? "")) list.Add($"{i}: '{have}' -> '{game[i]}'");
            }
            return list;
        }

        public static List<string> MissingTags()
        {
            var game = SdkInfo.Load().tags ?? new string[0];
            var have = new HashSet<string>(UnityEditorInternal.InternalEditorUtility.tags);
            return game.Where(t => !string.IsNullOrEmpty(t) && !have.Contains(t)).ToList();
        }

        /// <summary>Layers, tags and HDRP settings to the game's. Returns what changed.</summary>
        public static List<string> Apply()
        {
            var changes = ApplyLayersAndTags();
            changes.AddRange(ApplyNavAgent());
            changes.AddRange(ApplyHdrp());
            changes.AddRange(LightingKit.CopyPresets());
            changes.AddRange(LookKit.Apply());
            changes.AddRange(SoundKit.Apply());
            changes.AddRange(PrefabKit.EnsurePreviewMaterials());
            // copies whose game GUID was taken (HDRP template files): point the SDK's files and the samples at them
            var fixedRefs = GameAssetCopy.FixReferences();
            if (fixedRefs.Count > 0) changes.Add($"pointed {fixedRefs.Count} SDK/sample file(s) at the SDK's copies");
            return changes;
        }

        // ------------------------------------------------------------------ render pipeline

        [Serializable] class HdrpInfo
        {
            public string @default;
            public QualityLevel[] quality = new QualityLevel[0];
            public int currentQuality;
        }
        [Serializable] class QualityLevel { public string name; public string file; }

        static HdrpInfo LoadHdrpInfo(out string sourceDir)
        {
            sourceDir = SdkInfo.PackageRoot == null ? null : Path.Combine(SdkInfo.PackageRoot, "HDRP~");
            var json = sourceDir == null ? null : Path.Combine(sourceDir, "hdrp.json");
            return json != null && File.Exists(json) ? JsonUtility.FromJson<HdrpInfo>(File.ReadAllText(json)) : null;
        }

        public static bool IsHdrp(RenderPipelineAsset a) => a != null && a.GetType().Name == "HDRenderPipelineAsset";

        /// <summary>null = the project renders like the game; otherwise what's off.</summary>
        public static string HdrpProblem(out bool isError)
        {
            isError = true;
            if (!IsHdrp(GraphicsSettings.defaultRenderPipeline))
                return "This project is not using HDRP (Project Settings > Graphics has " +
                       (GraphicsSettings.defaultRenderPipeline == null ? "no render pipeline asset" : GraphicsSettings.defaultRenderPipeline.GetType().Name) + ").";
            for (int i = 0; i < QualitySettings.count; i++)
            {
                var q = QualitySettings.GetRenderPipelineAssetAt(i);
                if (q != null && !IsHdrp(q)) return $"Quality level '{QualitySettings.names[i]}' uses {q.GetType().Name}, not HDRP.";
            }
            isError = false;
            if (LoadHdrpInfo(out _) == null) return null; // SDK without the game's settings: HDRP on is all we can check
            if (!AssetDatabase.GetAssetPath(GraphicsSettings.defaultRenderPipeline).StartsWith(HdrpFolder + "/", StringComparison.Ordinal))
                return "HDRP is on but not with the game's settings; mod materials may miss shader variants the game needs.";
            return null;
        }

        /// <summary>Copies the game's HDRP assets into the project and uses them: default pipeline + one per quality level.</summary>
        public static List<string> ApplyHdrp()
        {
            var changes = new List<string>();
            // before anything else: switching it reimports textures, and HDRP refuses to run in Gamma
            if (PlayerSettings.colorSpace != ColorSpace.Linear)
            {
                PlayerSettings.colorSpace = ColorSpace.Linear;
                changes.Add("color space -> Linear (like the game)");
            }
            if (LightmapEncoding() >= 0 && LightmapEncoding() != HighLightmapEncoding)
            {
                SetLightmapEncodingHigh();
                changes.Add("lightmap encoding -> High (like the game; HDRP needs it)");
            }
            var info = LoadHdrpInfo(out var src);
            if (info == null || string.IsNullOrEmpty(info.@default)) return changes;

            // copy (refresh when the SDK ships different settings)
            Directory.CreateDirectory(HdrpFolder);
            var files = new[] { info.@default }.Concat(info.quality.Select(q => q.file)).Distinct().ToList();
            foreach (var f in files)
            {
                var from = Path.Combine(src, f);
                var to = Path.Combine(HdrpFolder, f);
                if (!File.Exists(from)) continue;
                // as shipped, but pointed at the SDK's look copies if their game GUIDs were taken (see GameAssetCopy)
                var want = GameAssetCopy.ShippedContent(from);
                if (File.Exists(to) && File.ReadAllBytes(to).SequenceEqual(want)) continue;
                File.WriteAllBytes(to, want);
                changes.Add("HDRP settings: " + f);
            }
            AssetDatabase.Refresh();
            RenderPipelineAsset Load(string f) => AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(HdrpFolder + "/" + f);

            var def = Load(info.@default);
            if (def == null) { Debug.LogError("[Mod SDK] Couldn't load the game's HDRP settings from " + HdrpFolder + "."); return changes; }
            if (GraphicsSettings.defaultRenderPipeline != def)
            {
                GraphicsSettings.defaultRenderPipeline = def;
                changes.Add("default render pipeline -> " + def.name);
            }

            // quality levels: same names, same pipeline per level as the game
            var qs = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var levels = qs.FindProperty("m_QualitySettings");
            if (levels != null && info.quality.Length > 0)
            {
                if (levels.arraySize != info.quality.Length) { changes.Add($"quality levels {levels.arraySize} -> {info.quality.Length}"); levels.arraySize = info.quality.Length; }
                for (int i = 0; i < info.quality.Length; i++)
                {
                    var el = levels.GetArrayElementAtIndex(i);
                    var name = el.FindPropertyRelative("name");
                    var rp = el.FindPropertyRelative("customRenderPipeline");
                    var want = Load(info.quality[i].file);
                    if (name.stringValue != info.quality[i].name) { name.stringValue = info.quality[i].name; changes.Add("quality level " + i + " name -> " + info.quality[i].name); }
                    if (rp != null && rp.objectReferenceValue != want) { rp.objectReferenceValue = want; changes.Add($"quality '{info.quality[i].name}' pipeline -> {(want != null ? want.name : "none")}"); }
                }
                var cur = qs.FindProperty("m_CurrentQuality");
                int c = Mathf.Clamp(info.currentQuality, 0, info.quality.Length - 1);
                if (cur != null && cur.intValue != c) cur.intValue = c;
                // per-platform defaults point at level indices; a shorter list would leave them past the end
                var perPlatform = qs.FindProperty("m_PerPlatformDefaultQuality");
                if (perPlatform != null && perPlatform.isArray)
                    for (int i = 0; i < perPlatform.arraySize; i++)
                    {
                        var v = perPlatform.GetArrayElementAtIndex(i).FindPropertyRelative("second");
                        if (v != null && v.intValue != c) v.intValue = c;
                    }
                qs.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
            return changes;
        }

        // ------------------------------------------------------------------ lightmap encoding

        // Unity keeps the per-platform lightmap encoding setter internal; the HDRP wizard's Fix button calls it the same way.
        // 2 = High, what the game and HDRP use. Mods are built for StandaloneWindows64.
        public const int HighLightmapEncoding = 2;
        static readonly System.Reflection.MethodInfo GetEncoding = typeof(PlayerSettings).GetMethod("GetLightmapEncodingQualityForPlatform",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic, null, new[] { typeof(BuildTarget) }, null);
        static readonly System.Reflection.MethodInfo SetEncoding = typeof(PlayerSettings).GetMethod("SetLightmapEncodingQualityForPlatform",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);

        /// <summary>The Windows lightmap encoding (0 low, 1 normal, 2 high); -1 when this Unity hides it.</summary>
        public static int LightmapEncoding()
        {
            if (GetEncoding == null) return -1;
            try { return Convert.ToInt32(GetEncoding.Invoke(null, new object[] { BuildTarget.StandaloneWindows64 })); }
            catch (Exception) { return -1; }
        }

        static void SetLightmapEncodingHigh()
        {
            if (SetEncoding == null || SetEncoding.GetParameters().Length != 2) return;
            var type = SetEncoding.GetParameters()[1].ParameterType;
            SetEncoding.Invoke(null, new object[] { BuildTarget.StandaloneWindows64, Enum.ToObject(type, HighLightmapEncoding) });
        }

        // ------------------------------------------------------------------ assets the SDK makes in the project

        /// <summary>The same GUID in every modder's project for an SDK-made asset ("Preview/Throwables.mat"...).</summary>
        public static string StableGuid(string key)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
            {
                var h = md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes("com.blkwd.modsdk/project/" + key));
                return BitConverter.ToString(h).Replace("-", "").ToLowerInvariant();
            }
        }

        /// <summary>
        /// CreateAsset with a fixed GUID instead of a random one, so scenes that reference it (the samples, a mod
        /// shared between two people) still find it in another project. mainFileId: 2100000 for a material.
        /// </summary>
        public static void CreateAssetWithGuid(UnityEngine.Object asset, string path, string guid, long mainFileId)
        {
            var tmp = Path.GetDirectoryName(path).Replace('\\', '/') + "/__sdk_new" + Path.GetExtension(path);
            AssetDatabase.CreateAsset(asset, tmp);
            var bytes = File.ReadAllBytes(tmp);
            AssetDatabase.DeleteAsset(tmp);
            File.WriteAllBytes(path, bytes);
            File.WriteAllText(path + ".meta",
                "fileFormatVersion: 2\nguid: " + guid + "\nNativeFormatImporter:\n  externalObjects: {}\n  mainObjectFileID: " + mainFileId +
                "\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        }

        // ------------------------------------------------------------------ NavMesh agent

        static readonly (string prop, string label)[] AgentFields =
            { ("agentRadius", "radius"), ("agentHeight", "height"), ("agentSlope", "slope"), ("agentClimb", "step height") };

        static float GameAgentValue(SdkInfo.NavAgent a, string prop) =>
            prop == "agentRadius" ? a.radius : prop == "agentHeight" ? a.height : prop == "agentSlope" ? a.slope : a.climb;

        static SerializedProperty AgentZero(out SerializedObject so)
        {
            so = null;
            var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/NavMeshAreas.asset");
            if (assets.Length == 0) return null;
            so = new SerializedObject(assets[0]);
            var list = so.FindProperty("m_Settings");
            for (int i = 0; list != null && i < list.arraySize; i++)
            {
                var e = list.GetArrayElementAtIndex(i);
                if (e.FindPropertyRelative("agentTypeID").intValue == 0) return e;
            }
            return null;
        }

        /// <summary>Where the project's NavMesh agent (type 0) differs from the game's, e.g. "step height 0.75 (game 0.47)".</summary>
        public static List<string> NavAgentMismatches()
        {
            var diff = new List<string>();
            var game = SdkInfo.Load().navAgent;
            var e = game == null ? null : AgentZero(out _);
            if (e == null) return diff;
            foreach (var (prop, label) in AgentFields)
            {
                float have = e.FindPropertyRelative(prop).floatValue, want = GameAgentValue(game, prop);
                if (Mathf.Abs(have - want) > 0.001f) diff.Add($"{label} {have:0.##} (game {want:0.##})");
            }
            return diff;
        }

        // a mod's NavMesh is baked with this project's agent: with Unity's default (step 0.75) it climbs onto rubbish
        // and crates the game's enemies can't get over
        public static List<string> ApplyNavAgent()
        {
            var changes = new List<string>();
            var game = SdkInfo.Load().navAgent;
            var e = game == null ? null : AgentZero(out var so);
            if (e == null) return changes;
            foreach (var (prop, label) in AgentFields)
            {
                var p = e.FindPropertyRelative(prop);
                float want = GameAgentValue(game, prop);
                if (Mathf.Abs(p.floatValue - want) <= 0.001f) continue;
                changes.Add($"NavMesh agent {label}: {p.floatValue:0.##} -> {want:0.##}");
                p.floatValue = want;
            }
            if (changes.Count > 0) { e.serializedObject.ApplyModifiedPropertiesWithoutUndo(); AssetDatabase.SaveAssets(); }
            return changes;
        }

        // ------------------------------------------------------------------ layers and tags

        public static List<string> ApplyLayersAndTags()
        {
            var changes = new List<string>();
            var info = SdkInfo.Load();
            if (info.layers == null || info.layers.Length == 0) return changes;

            var tm = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tm.FindProperty("layers");
            for (int i = 0; i < info.layers.Length && i < layers.arraySize; i++)
            {
                if (Builtin.Contains(i)) continue;
                var p = layers.GetArrayElementAtIndex(i);
                var want = info.layers[i] ?? "";
                if (p.stringValue == want) continue;
                changes.Add($"layer {i}: '{p.stringValue}' -> '{want}'");
                p.stringValue = want;
            }

            var tags = tm.FindProperty("tags");
            var have = new HashSet<string>();
            for (int i = 0; i < tags.arraySize; i++) have.Add(tags.GetArrayElementAtIndex(i).stringValue);
            foreach (var t in info.tags ?? new string[0])
            {
                if (string.IsNullOrEmpty(t) || have.Contains(t)) continue;
                tags.arraySize++;
                tags.GetArrayElementAtIndex(tags.arraySize - 1).stringValue = t;
                have.Add(t);
                changes.Add("tag " + t);
            }

            tm.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
            return changes;
        }
    }
}
