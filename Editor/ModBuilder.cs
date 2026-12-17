using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>mod.json: what the game's mod loader reads. Format version 1, see Documentation~/mod-format.md.</summary>
    [Serializable]
    public class ModManifest
    {
        public int formatVersion = 1;
        public string id;
        public string name;
        public string version;
        public string author;
        public string description;
        public string minGameVersion;
        public string maxGameVersion;
        public string sdkVersion;
        public string unityVersion;
        public string builtUtc;
        /// <summary>The game's mod API level this SDK was made for, and the game version it came from.</summary>
        public int modApi;
        public string gameVersion;
        /// <summary>
        /// Game types the mod's data uses, plus "prefab:", "look:" and "mixer:" names. A newer game refuses the mod only
        /// if one of these changed since modApi.
        /// </summary>
        public List<string> uses = new List<string>();
        /// <summary>"missions", "waves", "maps" or "others": the list the game shows it under.</summary>
        public string category;
        /// <summary>Card image next to mod.json (preview.png / preview.jpg), empty = none.</summary>
        public string preview;
        /// <summary>Asset path of the scene to open (as authored); empty for content-only mods.</summary>
        public string entryScene;
        /// <summary>Game settings the mod changes for its run (loadout, difficulty).</summary>
        public ModRules rules = new ModRules();
        public string raceKey;      // time trials: the track layout's key; drift events: the event's key. Names the Steam leaderboard (same as the game's)
        public List<Dependency> dependencies = new List<Dependency>();
        public List<BundleEntry> bundles = new List<BundleEntry>();

        [Serializable] public class Dependency { public string id; public string minVersion; }

        [Serializable]
        public class BundleEntry
        {
            public string file;
            /// <summary>"scenes" or "assets" (Unity cannot mix scenes and other assets in one bundle).</summary>
            public string kind;
            public long size;
            public string sha256;
        }
    }

    public sealed class BuildResult
    {
        public bool success;
        public string outputFolder;
        public string zipPath;
        public ModManifest manifest;
        public List<Issue> issues = new List<Issue>();
        public string error;
    }

    public static class ModBuilder
    {
        public const string DefaultOutputRoot = "BuiltMods";
        const string GameModsPrefKey = "Blackwood.ModSdk.GameModsFolder";

        public static string GameModsFolder
        {
            get => EditorPrefs.GetString(GameModsPrefKey, "");
            set => EditorPrefs.SetString(GameModsPrefKey, value ?? "");
        }

        public static BuildResult Build(ModDefinition def, string outputRoot = null)
        {
            var result = new BuildResult();
            result.issues = ModValidator.Validate(def);
            if (ModValidator.HasErrors(result.issues)) { result.error = "Validation failed."; return result; }

            outputRoot = string.IsNullOrEmpty(outputRoot) ? DefaultOutputRoot : outputRoot;
            var root = def.RootFolder;
            var defPath = AssetDatabase.GetAssetPath(def);

            var all = AssetDatabase.FindAssets("", new[] { root })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !AssetDatabase.IsValidFolder(p) && p != defPath)
                // the SDK's own editor data (cutscene plans): the game has no type to load it into
                .Where(p => AssetDatabase.GetMainAssetTypeAtPath(p)?.Assembly != typeof(ModBuilder).Assembly)
                .Distinct().OrderBy(p => p, StringComparer.Ordinal).ToList();

            var scenes = all.Where(p => p.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)).ToArray();
            var assets = all.Where(p => !p.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)).ToArray();

            var builds = new List<AssetBundleBuild>();
            var kinds = new Dictionary<string, string>();
            if (scenes.Length > 0) { builds.Add(new AssetBundleBuild { assetBundleName = def.modId + ".scenes", assetNames = scenes }); kinds[def.modId + ".scenes"] = "scenes"; }
            if (assets.Length > 0) { builds.Add(new AssetBundleBuild { assetBundleName = def.modId + ".assets", assetNames = assets }); kinds[def.modId + ".assets"] = "assets"; }
            if (builds.Count == 0) { result.error = "Nothing to build."; return result; }

            RestCutscenes(scenes);

            var outDir = Path.Combine(outputRoot, def.modId).Replace('\\', '/');
            // the folder only ever holds our own build output: clear files, not unknown directories
            if (Directory.Exists(outDir)) foreach (var f in Directory.GetFiles(outDir)) File.Delete(f);
            Directory.CreateDirectory(outDir);

            var m = BuildPipeline.BuildAssetBundles(outDir, builds.ToArray(), BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
            if (m == null) { result.error = "Unity's bundle build failed. See the Console."; return result; }

            // keep only the bundles (drop Unity's .manifest side files and the folder-named master bundle)
            foreach (var f in Directory.GetFiles(outDir))
            {
                var name = Path.GetFileName(f);
                if (name.EndsWith(".manifest", StringComparison.Ordinal) || name == def.modId) File.Delete(f);
            }

            var info = SdkInfo.Load();
            var manifest = new ModManifest
            {
                id = def.modId,
                name = string.IsNullOrWhiteSpace(def.displayName) ? def.modId : def.displayName,
                version = def.version,
                author = def.author,
                description = def.description,
                minGameVersion = def.minGameVersion,
                maxGameVersion = def.maxGameVersion,
                sdkVersion = info.sdkVersion,
                unityVersion = Application.unityVersion,
                builtUtc = DateTime.UtcNow.ToString("o"),
                entryScene = def.entryScene != null ? AssetDatabase.GetAssetPath(def.entryScene) : "",
                modApi = info.modApi,
                gameVersion = info.gameVersion,
                uses = CollectUses(scenes, assets),
                rules = def.rules ?? new ModRules(),
            };
            foreach (var d in def.dependencies) manifest.dependencies.Add(new ModManifest.Dependency { id = d.modId, minVersion = d.minVersion });
            foreach (var kv in kinds.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                var path = Path.Combine(outDir, kv.Key);
                if (!File.Exists(path)) continue;
                manifest.bundles.Add(new ModManifest.BundleEntry { file = kv.Key, kind = kv.Value, size = new FileInfo(path).Length, sha256 = Sha256(path) });
            }
            bool track = manifest.uses.Contains("BW_RaceTrack"), drift = !track && manifest.uses.Contains("BW_DriftEvent");
            manifest.category = def.CategoryId(manifest.uses.Contains("BW_MissionCoordinator"), track, drift);
            manifest.preview = CopyPreview(def, outDir);
            if (track && def.entryScene != null)
                manifest.raceKey = RaceKit.TrackKeyOfScene(AssetDatabase.GetAssetPath(def.entryScene));
            else if (drift && def.entryScene != null)
                manifest.raceKey = RaceKit.DriftKeyOfScene(AssetDatabase.GetAssetPath(def.entryScene));
            File.WriteAllText(Path.Combine(outDir, "mod.json"), JsonUtility.ToJson(manifest, true));

            var zip = Path.Combine(outputRoot, $"{def.modId}-{def.version}.zip").Replace('\\', '/');
            if (File.Exists(zip)) File.Delete(zip);
            ZipFile.CreateFromDirectory(outDir, zip);

            result.success = true;
            result.outputFolder = outDir;
            result.zipPath = zip;
            result.manifest = manifest;
            return result;
        }

        // the preview's own file (png/jpg as made), so the game can load it without Unity's importer
        static string CopyPreview(ModDefinition def, string outDir)
        {
            if (def.previewImage == null) return "";
            var src = AssetDatabase.GetAssetPath(def.previewImage);
            var ext = Path.GetExtension(src).ToLowerInvariant();
            if (ext == ".jpeg") ext = ".jpg";
            if (ext != ".png" && ext != ".jpg")
            {
                Debug.LogWarning($"[Mod SDK] Preview '{src}' isn't a PNG or JPG file, the mod gets no card image.");
                return "";
            }
            var name = "preview" + ext;
            File.Copy(src, Path.Combine(outDir, name), true);
            return name;
        }

        // what the game has to still have for this mod to load: game (stub) types on its objects and assets, the game
        // props its placeholders ask for, the stage looks and mixer groups it points at
        static List<string> CollectUses(string[] scenes, string[] assets)
        {
            var uses = new HashSet<string>(StringComparer.Ordinal);
            void Obj(UnityEngine.Object o)
            {
                if (o == null) return;
                var t = o.GetType();
                if (t.Assembly.GetName().Name == "Assembly-CSharp") uses.Add(t.FullName);
                if (t.Name == "BW_GamePrefabSlot")
                {
                    var id = new SerializedObject(o).FindProperty("prefabId");
                    if (id != null && !string.IsNullOrEmpty(id.stringValue)) uses.Add("prefab:" + id.stringValue);
                }
                if (o is UnityEngine.Rendering.Volume v && v.sharedProfile != null) uses.Add("look:" + v.sharedProfile.name);
                if (o is AudioSource a && a.outputAudioMixerGroup != null) uses.Add("mixer:" + a.outputAudioMixerGroup.name);
            }
            void Go(GameObject go)
            {
                foreach (var c in go.GetComponentsInChildren<Component>(true)) Obj(c);
            }

            foreach (var p in assets)
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(p))
                {
                    if (o is GameObject g) Go(g); else Obj(o);
                }
            foreach (var sp in scenes)
            {
                var already = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(sp);
                bool open = already.IsValid() && already.isLoaded;
                var scene = open ? already : UnityEditor.SceneManagement.EditorSceneManager.OpenScene(sp, UnityEditor.SceneManagement.OpenSceneMode.Additive);
                try { foreach (var r in scene.GetRootGameObjects()) Go(r); }
                finally { if (!open) UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true); }
            }
            return uses.OrderBy(u => u, StringComparer.Ordinal).ToList();
        }

        // scenes are packed as saved: a cutscene saved mid-preview keeps its black fade on and covers the game's screen.
        // Put the kit's fade, title and hand-over back to rest and save the scenes that needed it.
        static void RestCutscenes(string[] scenes)
        {
            foreach (var sp in scenes)
            {
                var already = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(sp);
                bool open = already.IsValid() && already.isLoaded;
                UnityEngine.SceneManagement.Scene scene = default;
                try
                {
                    scene = open ? already : UnityEditor.SceneManagement.EditorSceneManager.OpenScene(sp, UnityEditor.SceneManagement.OpenSceneMode.Additive);
                    var fixedOnes = CutsceneKit.RestAll(scene);
                    if (fixedOnes.Count == 0) continue;
                    UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
                    Debug.Log($"[Mod SDK] {Path.GetFileNameWithoutExtension(sp)}: turned off the fade or title left on by a preview in {string.Join(", ", fixedOnes)} (it would cover the screen in the game), and saved the scene.");
                }
                catch (Exception e) { Debug.LogWarning($"[Mod SDK] Couldn't check the cutscenes in {sp}: {e.Message}"); }
                finally { if (!open && scene.IsValid()) UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true); }
            }
        }

        /// <summary>Copies a built mod into the game's mods folder (set in the Mod Manager).</summary>
        public static string Install(BuildResult built)
        {
            var dest = GameModsFolder;
            if (!built.success) return "Build the mod first.";
            if (string.IsNullOrEmpty(dest) || !Directory.Exists(dest)) return "Set the game's Mods folder first.";
            var target = Path.Combine(dest, built.manifest.id).Replace('\\', '/');
            try
            {
                Directory.CreateDirectory(target);
                foreach (var f in Directory.GetFiles(target)) File.Delete(f);
                foreach (var f in Directory.GetFiles(built.outputFolder)) File.Copy(f, Path.Combine(target, Path.GetFileName(f)), true);
            }
            catch (Exception e)
            {
                // most often the game is running and holds the old files: say so instead of failing silently
                var why = e is IOException || e is UnauthorizedAccessException ? " Close the game if it's running, then install again." : "";
                Debug.LogError($"[Mod SDK] Couldn't install {built.manifest.id} into {target}: {e.Message.TrimEnd('.')}.{why}");
                return $"Couldn't copy the files into {target}: {e.Message.TrimEnd('.')}.{why}";
            }
            // check every file arrived whole
            foreach (var f in Directory.GetFiles(built.outputFolder))
            {
                var copy = Path.Combine(target, Path.GetFileName(f));
                if (!File.Exists(copy) || new FileInfo(copy).Length != new FileInfo(f).Length)
                {
                    Debug.LogError($"[Mod SDK] {built.manifest.id}: {Path.GetFileName(f)} didn't arrive in {target}.");
                    return $"{Path.GetFileName(f)} didn't arrive in {target}. Install again.";
                }
            }
            Debug.Log($"[Mod SDK] Installed {built.manifest.name} ({built.manifest.id} {built.manifest.version}) into {target}");
            return null;
        }

        static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }
    }
}
