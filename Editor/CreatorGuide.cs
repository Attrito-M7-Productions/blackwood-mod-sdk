using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Opens the Creator Guide in the browser. It ships in the package's Documentation~ folder, which Unity hides, so this
    /// is how creators find it. The SDK build writes an HTML copy next to the Markdown (Windows rarely opens .md files).
    /// </summary>
    public static class CreatorGuide
    {
        public const string MenuPath = "Blackwood Mod SDK/Creator Guide";

        [MenuItem(MenuPath, priority = 0)]
        static void Menu() => Open();

        /// <summary>Opens the guide; with a validator code, at its explanation in the validator tables.</summary>
        public static void Open(string anchor = null)
        {
            var root = SdkInfo.PackageRoot;
            var dir = root == null ? null : Path.Combine(root, "Documentation~");
            var page = dir == null ? null : Path.Combine(dir, "creator-guide.html");
            if (page == null || !File.Exists(page)) page = dir == null ? null : Path.Combine(dir, "creator-guide.md");
            if (page == null || !File.Exists(page))
            {
                EditorUtility.DisplayDialog("Mod SDK", "This SDK build has no Creator Guide. Reinstall the Blackwood Mod SDK package.", "OK");
                return;
            }
            var url = new Uri(Path.GetFullPath(page)).AbsoluteUri;
            if (string.IsNullOrEmpty(anchor) || !page.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            {
                Application.OpenURL(url);
                return;
            }
            // Windows drops the #anchor when it opens a local file: go through a one-line redirect page instead
            var hop = Path.Combine(Application.temporaryCachePath, "blackwood-guide.html");
            File.WriteAllText(hop, "<!doctype html><meta charset=\"utf-8\"><meta http-equiv=\"refresh\" content=\"0;url=" + url + "#" + anchor + "\">");
            Application.OpenURL(new Uri(hop).AbsoluteUri);
        }
    }
}
