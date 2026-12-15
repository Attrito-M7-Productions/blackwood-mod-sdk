using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Blackwood.ModSdk.Editor
{
    public sealed class ModManagerWindow : EditorWindow
    {
        readonly List<ModDefinition> mods = new List<ModDefinition>();
        ModDefinition selected;
        List<Issue> issues = new List<Issue>();
        BuildResult lastBuild;
        Vector2 scroll, logScroll;
        string status = "";
        string changeNote = "";
        WorkshopPublisher.Stage shownState;

        [MenuItem("Blackwood Mod SDK/Mod Manager", priority = 1)]
        static void Open()
        {
            var w = GetWindow<ModManagerWindow>("Mod Manager");
            w.minSize = new Vector2(460, 420);
            w.Refresh();
        }

        void OnEnable() => Refresh();
        void OnProjectChange() => Refresh();

        void Refresh()
        {
            mods.Clear();
            foreach (var g in AssetDatabase.FindAssets("t:ModDefinition"))
            {
                var d = AssetDatabase.LoadAssetAtPath<ModDefinition>(AssetDatabase.GUIDToAssetPath(g));
                if (d != null) mods.Add(d);
            }
            mods.Sort((a, b) => string.CompareOrdinal(a.modId, b.modId));
            if (selected == null || !mods.Contains(selected)) selected = mods.FirstOrDefault();
            Repaint();
        }

        void OnGUI()
        {
            var info = SdkInfo.Load();
            EditorGUILayout.LabelField($"SDK {info.sdkVersion}   game {info.gameVersion} (mod API {info.modApi})   Unity {info.unityVersion}", EditorStyles.miniLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("New Mod...", GUILayout.Width(100))) EditorApplication.ExecuteMenuItem("Blackwood Mod SDK/New Mod...");
                if (GUILayout.Button("Refresh", GUILayout.Width(70))) Refresh();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Guide", GUILayout.Width(60))) CreatorGuide.Open();
            }

            if (mods.Count == 0)
            {
                EditorGUILayout.HelpBox("No mods in this project yet. Create one with New Mod...", MessageType.Info);
                return;
            }

            EditorGUILayout.LabelField("Mods", EditorStyles.boldLabel);
            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MaxHeight(110));
            foreach (var m in mods)
            {
                using (new EditorGUILayout.HorizontalScope(m == selected ? EditorStyles.helpBox : GUIStyle.none))
                    if (GUILayout.Button($"{(string.IsNullOrEmpty(m.displayName) ? m.modId : m.displayName)}   ({m.modId} {m.version})", EditorStyles.label))
                    {
                        selected = m; issues.Clear(); lastBuild = null; status = "";
                        EditorGUIUtility.PingObject(m);
                    }
            }
            EditorGUILayout.EndScrollView();
            if (selected == null) return;

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Edit definition")) Selection.activeObject = selected;
                if (GUILayout.Button(new GUIContent("Rules", "Starting loadout, ammo and difficulty for this mod's run"))) ModRulesWindow.Open(selected);
                if (GUILayout.Button("Validate")) { issues = ModValidator.Validate(selected); status = Summary(issues); }
                if (GUILayout.Button("Build")) DoBuild(false);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Game Mods folder", GUILayout.Width(110));
                var shown = ModBuilder.GameModsFolder;
                var edited = EditorGUILayout.TextField(shown);
                if (edited != shown) ModBuilder.GameModsFolder = edited;
                if (GUILayout.Button("...", GUILayout.Width(28)))
                {
                    var picked = EditorUtility.OpenFolderPanel("Game Mods folder", shown, "");
                    if (!string.IsNullOrEmpty(picked)) ModBuilder.GameModsFolder = picked;
                }
            }
            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(ModBuilder.GameModsFolder)))
                if (GUILayout.Button("Build and install into game")) DoBuild(true);

            if (lastBuild != null && lastBuild.success)
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Show built folder")) EditorUtility.RevealInFinder(Path.GetFullPath(lastBuild.outputFolder));
                    if (GUILayout.Button("Show zip")) EditorUtility.RevealInFinder(Path.GetFullPath(lastBuild.zipPath));
                }

            EditorGUILayout.Space();
            WorkshopGUI();

            EditorGUILayout.Space();
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, issues.Any(i => i.severity == Severity.Error) ? MessageType.Error : MessageType.Info);

            logScroll = EditorGUILayout.BeginScrollView(logScroll);
            foreach (var i in issues.OrderByDescending(i => i.severity))
            {
                var type = i.severity == Severity.Error ? MessageType.Error : i.severity == Severity.Warning ? MessageType.Warning : MessageType.Info;
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.HelpBox($"{i.code}: {i.message}", type);
                    if (!string.IsNullOrEmpty(i.assetPath))
                    {
                        var rect = GUILayoutUtility.GetLastRect();
                        if (Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition))
                        {
                            var o = AssetDatabase.LoadMainAssetAtPath(i.assetPath);
                            if (o != null) { Selection.activeObject = o; EditorGUIUtility.PingObject(o); }
                        }
                    }
                    // what it means and how to fix it, in the guide's validator tables
                    if (GUILayout.Button(new GUIContent("?", "What this means and how to fix it (Creator Guide)"), GUILayout.Width(22), GUILayout.Height(22)))
                        CreatorGuide.Open(i.code);
                }
            }
            EditorGUILayout.EndScrollView();
        }

        // ------------------------------------------------------------------ Steam Workshop

        void Update()
        {
            // progress comes from Steam callbacks, not GUI events
            var s = WorkshopPublisher.State;
            if (WorkshopPublisher.Busy || s != shownState) { shownState = s; Repaint(); }
        }

        void WorkshopGUI()
        {
            EditorGUILayout.LabelField("Steam Workshop", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(selected.workshopId == 0 ? "Not published yet" : "Workshop item " + selected.workshopId);
                if (selected.workshopId != 0 && GUILayout.Button("Open item page", GUILayout.Width(110)))
                    Application.OpenURL(WorkshopPublisher.ItemUrl(selected.workshopId));
            }
            if (selected.workshopId == 0)
                EditorGUILayout.LabelField($"First publish is {selected.workshopVisibility} (Workshop Visibility in the definition).", EditorStyles.miniLabel);
            changeNote = EditorGUILayout.TextField(new GUIContent("Change note", "Shown in the item's change notes. Empty = \"Version x.y.z\"."), changeNote);

            bool busy = WorkshopPublisher.Busy;
            using (new EditorGUI.DisabledScope(busy))
                if (GUILayout.Button(selected.workshopId == 0 ? "Publish to Workshop" : "Update on Workshop", GUILayout.Height(24)))
                    DoPublish();

            if (WorkshopPublisher.Current != selected || WorkshopPublisher.State == WorkshopPublisher.Stage.Idle) return;
            if (busy)
            {
                var r = GUILayoutUtility.GetRect(18f, 18f, GUILayout.ExpandWidth(true));
                EditorGUI.ProgressBar(r, WorkshopPublisher.Progress, WorkshopPublisher.Message);
            }
            else EditorGUILayout.HelpBox(WorkshopPublisher.Message, WorkshopPublisher.State == WorkshopPublisher.Stage.Done ? MessageType.Info : MessageType.Error);
            if (WorkshopPublisher.NeedsLegalAgreement && GUILayout.Button("Open the Steam Workshop agreement"))
                Application.OpenURL(WorkshopPublisher.LegalAgreementUrl);
        }

        void DoPublish()
        {
            var name = string.IsNullOrEmpty(selected.displayName) ? selected.modId : selected.displayName;
            if (selected.workshopId == 0 && !EditorUtility.DisplayDialog("Publish to Workshop",
                    $"Build '{name}' and upload it to the Steam Workshop as a new item ({selected.workshopVisibility})?\n\n" +
                    "Steam has to be running, logged in with the account that owns Blackwood.", "Publish", "Cancel"))
                return;
            var err = WorkshopPublisher.Publish(selected, changeNote, out var built);
            if (built != null) { lastBuild = built; issues = built.issues; }
            status = err ?? "";
            if (err == null) changeNote = "";
        }

        void DoBuild(bool install)
        {
            var name = string.IsNullOrEmpty(selected.displayName) ? selected.modId : selected.displayName;
            BuildResult r;
            try { r = ModBuilder.Build(selected); }
            catch (Exception e)
            {
                Debug.LogException(e);
                status = $"Build of {name} stopped with an error: {e.Message}. See the Console.";
                EditorUtility.DisplayDialog("Build failed", status, "OK");
                GUIUtility.ExitGUI();
                return;
            }
            lastBuild = r;
            issues = r.issues;
            if (!r.success)
            {
                status = $"Build of {name} failed: {r.error}";
                Debug.LogError("[Mod SDK] " + status);
                EditorUtility.DisplayDialog("Build failed", status, "OK");
                GUIUtility.ExitGUI();
                return;
            }
            status = $"Built {name} ({r.manifest.id} {r.manifest.version}): {r.manifest.bundles.Count} bundle(s) -> {r.outputFolder}";
            Debug.Log("[Mod SDK] " + status);
            if (install)
            {
                var err = ModBuilder.Install(r);
                status += err == null ? $"\nInstalled into {Path.Combine(ModBuilder.GameModsFolder, r.manifest.id).Replace('\\', '/')}. In the game it's listed as \"{r.manifest.name}\"." : "\nInstall failed: " + err;
                // a long build: say it plainly, so nobody has to find the line in the window
                EditorUtility.DisplayDialog(err == null ? "Installed" : "Install failed",
                    err == null ? $"{name} is installed. Restart the game if it's running, then look for \"{r.manifest.name}\" in its mod list." : err, "OK");
            }
            // the build ran inside this window's drawing: start the drawing fresh (else Unity reports a layout error)
            GUIUtility.ExitGUI();
        }

        static string Summary(List<Issue> list)
        {
            int e = list.Count(i => i.severity == Severity.Error), w = list.Count(i => i.severity == Severity.Warning);
            return e == 0 ? $"No errors ({w} warning(s)). Ready to build." : $"{e} error(s), {w} warning(s). Fix the errors before building.";
        }
    }
}
