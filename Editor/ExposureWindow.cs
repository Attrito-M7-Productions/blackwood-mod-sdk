using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Lighting > Exposure: the one adjustment a mod may make on top of the game's stage look. A fixed exposure and how
    /// strong the level's baked light is, for levels lit for another pipeline or at another brightness (an imported
    /// night city whose lightmaps are dim in HDRP's physical units). The look itself stays the game's.
    /// </summary>
    public class ExposureWindow : EditorWindow
    {
        float _ev = 5.5f, _baked = 1f;
        bool _loaded;

        [MenuItem("Blackwood Mod SDK/Lighting/Exposure...", priority = 11)]
        public static void Open() => GetWindow<ExposureWindow>("Exposure");

        void OnFocus() => _loaded = false;

        Volume Current()
        {
            var root = SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(r => r.name == LightingKit.RootName);
            return root != null ? root.GetComponentsInChildren<Volume>(true).FirstOrDefault(v => v.name == LookKit.ExposureName) : null;
        }

        void OnGUI()
        {
            var vol = Current();
            if (!_loaded && vol != null && vol.sharedProfile != null)
            {
                if (vol.sharedProfile.TryGet(out Exposure ex)) _ev = ex.fixedExposure.value;
                _baked = vol.sharedProfile.TryGet(out IndirectLightingController ilc) && ilc.indirectDiffuseLightingMultiplier.overrideState ? ilc.indirectDiffuseLightingMultiplier.value : 1f;
            }
            _loaded = true;

            EditorGUILayout.HelpBox("The game's stage look decides how the level looks. Use this only when the level's lighting doesn't fit it:\n" +
                                    $"- outdoors in full sun: the game's automatic exposure stops at EV {LookKit.GameAutoExposureCeiling:0}, a stop short of " +
                                    $"daylight, so sunlit streets burn out to white (about {LookKit.DaylightEv} fixes it; the Day sun adds that by itself);\n" +
                                    "- an imported city lit for another pipeline: the automatic exposure would brighten a dark night into day.\n" +
                                    "Fixed exposure: higher = darker (night streets about 5-6, daylight about 14-15).\n" +
                                    "Baked light: multiplies the lightmaps and probes, for baked lamps that come out too dim.", MessageType.None);
            _ev = EditorGUILayout.Slider(new GUIContent("Fixed exposure (EV)"), _ev, LookKit.MinEv, LookKit.MaxEv);
            _baked = EditorGUILayout.Slider(new GUIContent("Baked light", "1 = as baked."), _baked, 0f, LookKit.MaxBaked);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(vol == null ? "Add to the scene" : "Apply"))
                    Selection.activeGameObject = LookKit.SetExposure(_ev, _baked)?.gameObject;
                using (new EditorGUI.DisabledScope(vol == null))
                    if (GUILayout.Button("Remove (back to the game's exposure)")) LookKit.SetExposure(null);
            }
            if (vol == null) EditorGUILayout.HelpBox("Not used in this scene: the game's exposure applies.", MessageType.Info);
        }
    }
}
