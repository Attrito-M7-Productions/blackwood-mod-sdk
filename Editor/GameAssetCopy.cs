using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Copies the game's assets that the SDK ships (looks, mixer, lighting presets) into the project, keeping the game's
    /// GUIDs where it can so the example and other projects' scenes point at them.
    ///
    /// A GUID can already be taken: the game started from Unity's HDRP template, so its default volume profile and its sky
    /// and fog profile share GUIDs with the template's own files. Then Unity gives our copy a new GUID. Two rules keep that
    /// stable: a copy's .meta is written once and never again (re-copying it made Unity pick yet another GUID on every
    /// Set Up Project, leaving HDRP's default profile pointing at nothing), and <see cref="RemapToCopies"/> points the
    /// SDK's own files and the samples at whatever GUID each copy ended up with.
    /// </summary>
    public static class GameAssetCopy
    {
        static readonly Regex GuidRx = new Regex(@"guid:\s*([0-9a-f]{32})", RegexOptions.Compiled);

        public static string MetaGuid(string metaPath)
        {
            if (!File.Exists(metaPath)) return null;
            var m = GuidRx.Match(File.ReadAllText(metaPath));
            return m.Success ? m.Groups[1].Value : null;
        }

        static string ProjectPath(string full) => full.Replace('\\', '/');

        /// <summary>
        /// Copies each file of <paramref name="srcDir"/> (or only <paramref name="only"/>) into <paramref name="dstFolder"/>.
        /// Content is refreshed when the SDK ships a different one; the .meta only on the first copy, and only when its GUID
        /// isn't used by another asset. Returns what changed.
        /// </summary>
        public static List<string> Copy(string srcDir, string dstFolder, string label, IEnumerable<string> only = null)
        {
            var changes = new List<string>();
            if (srcDir == null || !Directory.Exists(srcDir)) return changes;
            Directory.CreateDirectory(dstFolder);
            // copies that already got their own GUID: write the content pointed at them, so it matches next time
            var map = CurrentMap();
            var names = only != null ? only.ToList()
                : Directory.GetFiles(srcDir).Select(Path.GetFileName).Where(n => !n.EndsWith(".meta", StringComparison.Ordinal)).ToList();
            foreach (var name in names)
            {
                var from = Path.Combine(srcDir, name);
                var to = ProjectPath(Path.Combine(dstFolder, name));
                if (!File.Exists(from)) continue;

                bool exists = File.Exists(to);
                if (!File.Exists(to + ".meta"))
                {
                    var guid = MetaGuid(from + ".meta");
                    var taken = guid == null ? "" : AssetDatabase.GUIDToAssetPath(guid);
                    if (guid != null && (string.IsNullOrEmpty(taken) || taken == to || !File.Exists(taken)))
                        File.Copy(from + ".meta", to + ".meta", true);
                    else if (guid != null)
                        Debug.Log($"[Mod SDK] '{taken}' already uses the GUID of the game's {name} (it comes from Unity's HDRP template, " +
                                  "like the game's). The SDK's copy gets its own GUID and the SDK's files are pointed at it.");
                }
                var want = Content(from, map);
                if (exists && File.ReadAllBytes(to).SequenceEqual(want)) continue;
                File.WriteAllBytes(to, want);
                changes.Add(label + ": " + name);
            }
            return changes;
        }

        // the file as shipped, with references to moved game GUIDs pointed at the copies (text assets only)
        public static byte[] ShippedContent(string from) => Content(from, CurrentMap());

        static byte[] Content(string from, Dictionary<string, string> map)
        {
            var bytes = File.ReadAllBytes(from);
            if (map.Count == 0 || !TextAssets.Contains(Path.GetExtension(from))) return bytes;
            var text = Encoding.UTF8.GetString(bytes);
            if (!text.StartsWith("%YAML", StringComparison.Ordinal)) return bytes;
            var rx = new Regex(@"guid: (" + string.Join("|", map.Keys) + ")");
            return rx.IsMatch(text) ? new UTF8Encoding(false).GetBytes(rx.Replace(text, m => "guid: " + map[m.Groups[1].Value])) : bytes;
        }

        public static Dictionary<string, string> CurrentMap()
        {
            var map = new Dictionary<string, string>();
            foreach (var (src, dst) in Sources())
                foreach (var kv in Moved(src, dst)) map[kv.Key] = kv.Value;
            return map;
        }

        /// <summary>game GUID -> the GUID its copy has in this project, for every copy whose GUID differs.</summary>
        public static Dictionary<string, string> Moved(string srcDir, string dstFolder)
        {
            var map = new Dictionary<string, string>();
            if (srcDir == null || !Directory.Exists(srcDir)) return map;
            foreach (var meta in Directory.GetFiles(srcDir, "*.meta"))
            {
                var name = Path.GetFileName(meta).Substring(0, Path.GetFileName(meta).Length - 5);
                var game = MetaGuid(meta);
                var copy = AssetDatabase.AssetPathToGUID(ProjectPath(Path.Combine(dstFolder, name)));
                if (!string.IsNullOrEmpty(game) && !string.IsNullOrEmpty(copy) && game != copy) map[game] = copy;
            }
            return map;
        }

        static readonly string[] TextAssets = { ".asset", ".unity", ".prefab", ".mat", ".playable", ".lighting", ".mixer", ".controller", ".overrideController", ".signal" };

        /// <summary>
        /// Rewrites references to the game's GUIDs (<paramref name="map"/>) inside text assets under <paramref name="folders"/>
        /// (the SDK's folder, the samples): only content that came with the SDK, so a template scene keeps its own profile.
        /// </summary>
        public static List<string> RemapToCopies(Dictionary<string, string> map, params string[] folders)
        {
            var changed = new List<string>();
            if (map == null || map.Count == 0) return changed;
            var rx = new Regex(@"guid: (" + string.Join("|", map.Keys) + ")", RegexOptions.Compiled);
            foreach (var folder in folders)
            {
                if (!Directory.Exists(folder)) continue;
                foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                {
                    if (!TextAssets.Contains(Path.GetExtension(file))) continue;
                    var text = File.ReadAllText(file);
                    if (!text.StartsWith("%YAML", StringComparison.Ordinal) || !rx.IsMatch(text)) continue;
                    File.WriteAllText(file, rx.Replace(text, m => "guid: " + map[m.Groups[1].Value]), new UTF8Encoding(false));
                    changed.Add(ProjectPath(file));
                }
            }
            foreach (var f in changed) AssetDatabase.ImportAsset(f, ImportAssetOptions.ForceUpdate);
            if (changed.Count > 0)
                Debug.Log($"[Mod SDK] Pointed {changed.Count} SDK/sample file(s) at the SDK's copies of the game's assets: " + string.Join(", ", changed.Select(Path.GetFileName)));
            return changed;
        }

        /// <summary>All the game copies the SDK makes: (source folder in the package, folder in the project).</summary>
        public static IEnumerable<(string src, string dst)> Sources()
        {
            var root = SdkInfo.PackageRoot;
            if (root == null) yield break;
            yield return (Path.Combine(root, "Look~"), LookKit.Folder);
            yield return (Path.Combine(root, "Audio~"), SoundKit.Folder);
            yield return (Path.Combine(root, "Lighting~"), LightingKit.Folder);
            yield return (Path.Combine(root, "Interior~"), InteriorKit.Folder);
            yield return (Path.Combine(root, "Interior~", "Rooms"), InteriorKit.Folder + "/Rooms");
        }

        /// <summary>Points the SDK folder and the samples at the copies (run after copying and after importing a sample).</summary>
        public static List<string> FixReferences() => RemapToCopies(CurrentMap(), ProjectSetup.SdkAssetsFolder, "Assets/Samples");
    }
}
