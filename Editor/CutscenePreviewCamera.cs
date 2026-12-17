using System.Linq;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// A camera with a Cinemachine Brain on a cutscene's "cameraTrack", so the Game view shows the cutscene's own shots
    /// while it's scrubbed or played in the Timeline window. A mod scene has no camera of its own (the game brings it).
    /// Saved with the scene but tagged EditorOnly: the mod build strips it, and in the game the track goes to the game
    /// camera (the game binds it by name when the cutscene plays).
    /// </summary>
    public static class CutscenePreviewCamera
    {
        public const string Prefix = "[Preview Camera] ";
        const string Track = "cameraTrack";

        static GameObject Find(Component cd)
        {
            if (cd == null || !cd.gameObject.scene.IsValid()) return null;
            var name = Prefix + cd.name;
            return cd.gameObject.scene.GetRootGameObjects().FirstOrDefault(g => g.name == name);
        }

        static CinemachineTrack TrackOf(Component cd, out PlayableDirector pd)
        {
            pd = null;
            if (cd == null || !cd.TryGetComponent(out pd) || !(pd.playableAsset is TimelineAsset tl)) return null;
            return tl.GetOutputTracks().OfType<CinemachineTrack>().FirstOrDefault(t => t.name == Track);
        }

        public static bool IsShowing(Component cd) => Find(cd) != null;

        /// <summary>
        /// Puts the preview camera on the cutscene's camera track (again after its tracks changed). Null when that worked,
        /// otherwise why not.
        /// </summary>
        public static string Show(Component cd)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "Stop Play mode first: the preview camera is for the Timeline window.";
            var track = TrackOf(cd, out var pd);
            if (track == null) return "This cutscene has no cameraTrack yet. Press Build (or Set Up And Wire) first.";
            // the creator's own camera on the track: leave it
            var bound = pd.GetGenericBinding(track) as Component;
            if (bound != null && !bound.gameObject.name.StartsWith(Prefix))
                return $"'{bound.name}' is already on the cameraTrack. Take it off the track to use the preview camera.";

            var go = Find(cd);
            if (go == null)
            {
                go = new GameObject(Prefix + cd.name) { tag = "EditorOnly" };   // stripped from the mod build
                SceneManager.MoveGameObjectToScene(go, cd.gameObject.scene);
                var cam = go.AddComponent<Camera>();
                cam.depth = 100;   // over any other camera in the scene
                cam.nearClipPlane = 0.05f;
                go.AddComponent<CinemachineBrain>();
                Undo.RegisterCreatedObjectUndo(go, "Preview camera");
            }
            pd.SetGenericBinding(track, go.GetComponent<CinemachineBrain>());
            pd.RebuildGraph();
            pd.Evaluate();
            CutsceneKit.Rest(cd);   // the evaluate turned the black fade on: never save it like that
            EditorUtility.SetDirty(pd);
            EditorSceneManager.MarkSceneDirty(cd.gameObject.scene);
            return null;
        }

        public static void Hide(Component cd)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var track = TrackOf(cd, out var pd);
            if (track != null && pd.GetGenericBinding(track) is Component b && b != null && b.gameObject.name.StartsWith(Prefix))
                pd.SetGenericBinding(track, null);
            var go = Find(cd);
            if (go != null) Undo.DestroyObjectImmediate(go);
            if (pd == null) return;
            if (pd.playableAsset != null) { pd.RebuildGraph(); pd.Evaluate(); CutsceneKit.Rest(cd); }
            EditorUtility.SetDirty(pd);
            EditorSceneManager.MarkSceneDirty(cd.gameObject.scene);
        }

        /// <summary>Brings the Game view to the front, where the preview camera's picture is.</summary>
        public static void FocusGameView()
        {
            var t = System.Type.GetType("UnityEditor.GameView,UnityEditor");
            if (t != null) EditorWindow.GetWindow(t).Show();
        }
    }
}
