using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager.UI;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Imports the example mod (Wave Arena, the package's sample) into Assets/Samples and opens its level. Same as the
    /// Import button under Samples in the Package Manager, plus project setup first: the example's layers, tags and
    /// HDRP settings have to be the game's like any mod's.
    /// </summary>
    public static class ExampleMod
    {
        public const string MenuPath = "Blackwood Mod SDK/Import Example Mod (Wave Arena)";
        const string PackageName = "com.blkwd.modsdk";
        const string SceneName = "wavearena_main";

        [MenuItem(MenuPath, priority = 3)]
        static void Menu()
        {
            var sample = Sample.FindByPackage(PackageName, null).FirstOrDefault();
            if (string.IsNullOrEmpty(sample.resolvedPath))
            {
                EditorUtility.DisplayDialog("Mod SDK", "This SDK build has no example mod.", "OK");
                return;
            }
            if (sample.isImported && !EditorUtility.DisplayDialog("Mod SDK",
                    "The example mod is already in this project. Import it again? Your changes to it are replaced.", "Import again", "Just open it"))
            {
                OpenScene(sample);
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            ProjectSetup.Apply();
            bool imported = sample.Import(Sample.ImportOptions.OverridePreviousImports | Sample.ImportOptions.HideImportWindow);
            // the example points at the game's GUIDs; in a project where one was taken, point it at the SDK's copies
            if (imported) GameAssetCopy.FixReferences();
            if (!imported)
            {
                EditorUtility.DisplayDialog("Mod SDK", "Unity didn't import the example. Try Window > Package Manager > Blackwood Mod SDK > Samples.", "OK");
                return;
            }
            AssetDatabase.Refresh();
            OpenScene(sample);
            EditorApplication.ExecuteMenuItem("Blackwood Mod SDK/Mod Manager");
        }

        static void OpenScene(Sample sample)
        {
            var folder = ToAssetPath(sample.importPath);
            var guid = folder == null ? null : AssetDatabase.FindAssets(SceneName + " t:Scene", new[] { folder }).FirstOrDefault();
            if (guid == null) return;
            var scene = EditorSceneManager.OpenScene(AssetDatabase.GUIDToAssetPath(guid));
            // just opened from disk: the only change can be its prop placeholders getting their models (PrefabKit.UpgradePreviews).
            // Save that, or the validator skips the example as an unsaved scene on the modder's first try.
            if (scene.isDirty) EditorSceneManager.SaveScene(scene);
        }

        static string ToAssetPath(string full)
        {
            if (string.IsNullOrEmpty(full)) return null;
            var project = Path.GetFullPath(Path.Combine(Application.dataPath, "..")).Replace('\\', '/').TrimEnd('/') + "/";
            full = Path.GetFullPath(full).Replace('\\', '/');
            return full.StartsWith(project, System.StringComparison.OrdinalIgnoreCase) ? full.Substring(project.Length) : null;
        }
    }
}
