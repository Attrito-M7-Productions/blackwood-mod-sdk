using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Wave Kit window: enemy types x waves grid plus a few options, live checks against the game's pools,
    /// and Generate (see <see cref="WaveKit"/>).
    /// </summary>
    public sealed class WaveKitWindow : EditorWindow
    {
        ModDefinition mod;
        WaveKitSettings s;
        Vector2 scroll;
        WaveKit.Result last;
        string loadedFor;

        [MenuItem("Blackwood Mod SDK/Wave Kit", priority = 2)]
        public static void Open()
        {
            var w = GetWindow<WaveKitWindow>("Wave Kit");
            w.minSize = new Vector2(460, 420);
        }

        void OnEnable()
        {
            if (mod == null) mod = ModForActiveScene();
            Load();
        }

        void OnFocus()
        {
            if (mod == null) { mod = ModForActiveScene(); Load(); }
        }

        internal static ModDefinition ModForActiveScene()
        {
            var path = EditorSceneManager.GetActiveScene().path;
            foreach (var guid in AssetDatabase.FindAssets("t:ModDefinition"))
            {
                var def = AssetDatabase.LoadAssetAtPath<ModDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                if (def != null && !string.IsNullOrEmpty(path) && path.StartsWith(def.RootFolder + "/", StringComparison.Ordinal)) return def;
            }
            return null;
        }

        // the window edits a copy; Generate stores it on the definition
        void Load()
        {
            var info = SdkInfo.Load();
            s = mod != null && mod.waveKit != null && !mod.waveKit.IsEmpty
                ? JsonUtility.FromJson<WaveKitSettings>(JsonUtility.ToJson(mod.waveKit))
                : WaveKitSettings.Default(info);
            s.Normalize();
            loadedFor = mod != null ? AssetDatabase.GetAssetPath(mod) : null;
            last = null;
        }

        void OnGUI()
        {
            var info = SdkInfo.Load();
            var missing = WaveKit.MissingTypes();
            if (missing.Count > 0)
            {
                EditorGUILayout.HelpBox("The SDK's stub assembly is missing game components: " + string.Join(", ", missing) + ". Update the Blackwood Mod SDK.", MessageType.Error);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                var picked = (ModDefinition)EditorGUILayout.ObjectField("Mod", mod, typeof(ModDefinition), false);
                if (picked != mod) { mod = picked; Load(); }
                if (GUILayout.Button("Reset", GUILayout.Width(60)) &&
                    EditorUtility.DisplayDialog("Wave Kit", "Replace the settings in this window with the defaults?", "Reset", "Cancel"))
                { s = WaveKitSettings.Default(info); s.Normalize(); }
            }
            if (mod != null && loadedFor != AssetDatabase.GetAssetPath(mod)) Load();

            scroll = EditorGUILayout.BeginScrollView(scroll);
            DrawEnemyTypes(info);
            EditorGUILayout.Space();
            DrawWaves();
            EditorGUILayout.Space();
            DrawOptions();
            EditorGUILayout.Space();
            DrawScene();
            EditorGUILayout.Space();

            var checks = WaveKit.Preview(s, info);
            foreach (var c in checks) EditorGUILayout.HelpBox(c.text, c.type);
            bool blocked = checks.Any(c => c.type == MessageType.Error) || mod == null;
            if (mod == null) EditorGUILayout.HelpBox("Pick the mod this level belongs to (its scene must be open).", MessageType.Info);

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(blocked))
                if (GUILayout.Button(FindWaves() ? "Regenerate waves" : "Generate waves", GUILayout.Height(30)))
                {
                    last = WaveKit.Generate(mod, s);
                    if (!last.success) EditorUtility.DisplayDialog("Wave Kit", last.error, "OK");
                    GUIUtility.ExitGUI();
                }
            EditorGUILayout.LabelField("Rebuilds '" + WaveKit.WavesRootName + "' and the mission's stages. Posts, hardpoints, spawn points and the player start are kept; a single hardpoint zone is resized over all posts.",
                EditorStyles.wordWrappedMiniLabel);

            DrawResult();
            EditorGUILayout.EndScrollView();
        }

        static bool FindWaves() => WaveKit.FindRoot(WaveKit.WavesRootName) != null;

        void DrawEnemyTypes(SdkInfo info)
        {
            EditorGUILayout.LabelField("Enemy types", EditorStyles.boldLabel);
            var bodies = info.enemyPoolTypes ?? new string[0];
            var weapons = new[] { "(unarmed)" }.Concat(info.weaponNames ?? new string[0]).ToArray();
            var melee = new[] { "(none)" }.Concat(info.meleeItemNames ?? new string[0]).ToArray();

            int remove = -1;
            for (int i = 0; i < s.enemyTypes.Count; i++)
            {
                var e = s.enemyTypes[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    e.name = EditorGUILayout.TextField(e.name, GUILayout.MinWidth(70));
                    if (bodies.Length > 0) e.bodyType = EditorGUILayout.Popup(Mathf.Clamp(e.bodyType, 0, bodies.Length - 1), bodies, GUILayout.Width(110));
                    else e.bodyType = EditorGUILayout.IntField(e.bodyType, GUILayout.Width(40));

                    if (weapons.Length > 1)
                    {
                        int wi = string.IsNullOrEmpty(e.weapon) ? 0 : Array.IndexOf(weapons, e.weapon);
                        wi = EditorGUILayout.Popup(wi < 0 ? 0 : wi, weapons, GUILayout.Width(110));
                        e.weapon = wi <= 0 ? "" : weapons[wi];
                    }
                    else e.weapon = EditorGUILayout.TextField(e.weapon, GUILayout.Width(110));

                    if (melee.Length > 1)
                    {
                        int mi = string.IsNullOrEmpty(e.melee) ? 0 : Array.IndexOf(melee, e.melee);
                        mi = EditorGUILayout.Popup(mi < 0 ? 0 : mi, melee, GUILayout.Width(80));
                        e.melee = mi <= 0 ? "" : melee[mi];
                    }
                    else e.melee = EditorGUILayout.TextField(e.melee, GUILayout.Width(80));

                    if (GUILayout.Button("-", GUILayout.Width(22))) remove = i;
                }
            }
            if (remove >= 0)
            {
                s.enemyTypes.RemoveAt(remove);
                foreach (var w in s.waves) if (remove < w.counts.Count) w.counts.RemoveAt(remove);
            }
            if (GUILayout.Button("Add enemy type", GUILayout.Width(120)))
            {
                var src = s.enemyTypes.Count > 0 ? s.enemyTypes[s.enemyTypes.Count - 1] : new WaveKitSettings.EnemyType();
                s.enemyTypes.Add(new WaveKitSettings.EnemyType { name = src.name + " 2", bodyType = src.bodyType, weapon = src.weapon, melee = src.melee });
                s.Normalize();
            }
        }

        void DrawWaves()
        {
            EditorGUILayout.LabelField("Waves (enemies of each type)", EditorStyles.boldLabel);
            s.Normalize();
            // music column only once the scene has level music; "(keep)" = leave whatever's playing
            var music = MusicKit.Find();
            var stageNames = MusicKit.StageNames(music);
            var musicOptions = new[] { "(keep)" }.Concat(stageNames).ToArray();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("", GUILayout.Width(60));
                foreach (var e in s.enemyTypes) GUILayout.Label(e.name, EditorStyles.miniLabel, GUILayout.Width(60));
                GUILayout.Label("Total", EditorStyles.miniBoldLabel, GUILayout.Width(40));
                if (music != null) GUILayout.Label("Music", EditorStyles.miniBoldLabel, GUILayout.Width(90));
            }
            int remove = -1;
            var info = SdkInfo.Load();
            for (int w = 0; w < s.waves.Count; w++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool lastRow = w == s.waves.Count - 1;
                    GUILayout.Label("Wave " + (w + 1) + (lastRow && s.lastWaveRepeats ? " ∞" : ""), GUILayout.Width(60));
                    var c = s.waves[w].counts;
                    for (int i = 0; i < c.Count; i++) c[i] = Mathf.Max(0, EditorGUILayout.IntField(c[i], GUILayout.Width(60)));
                    GUILayout.Label(s.waves[w].Total.ToString(), EditorStyles.boldLabel, GUILayout.Width(40));
                    if (music != null)
                    {
                        var wave = s.waves[w];
                        int mi = string.IsNullOrEmpty(wave.music) ? 0 : Array.IndexOf(musicOptions, wave.music);
                        // a stage that's gone from the asset shows as-is so it isn't silently dropped
                        if (mi < 0) { musicOptions = musicOptions.Append(wave.music).ToArray(); mi = musicOptions.Length - 1; }
                        mi = EditorGUILayout.Popup(mi, musicOptions, GUILayout.Width(90));
                        wave.music = mi <= 0 ? "" : musicOptions[mi];
                    }
                    var wv = s.waves[w];
                    bool open = openActions.Contains(w);
                    if (GUILayout.Button(new GUIContent(wv.HasActions ? "Actions *" : "Actions", "What happens to the player when this wave starts"), open ? EditorStyles.miniButtonMid : EditorStyles.miniButton, GUILayout.Width(66)))
                    { if (open) openActions.Remove(w); else openActions.Add(w); }
                    if (GUILayout.Button("-", GUILayout.Width(22))) remove = w;
                }
                if (openActions.Contains(w)) DrawWaveActions(s.waves[w], info, w == s.waves.Count - 1);
            }
            if (remove >= 0) { s.waves.RemoveAt(remove); openActions.Clear(); }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Add wave", GUILayout.Width(90)))
                {
                    // next wave = the last one plus one enemy of the first type
                    var prev = s.waves.Count > 0 ? s.waves[s.waves.Count - 1].counts : new List<int>();
                    var next = new WaveKitSettings.Wave { counts = new List<int>(prev) };
                    s.Normalize();
                    while (next.counts.Count < s.enemyTypes.Count) next.counts.Add(0);
                    if (next.counts.Count > 0) next.counts[0]++;
                    s.waves.Add(next);
                }
                GUILayout.FlexibleSpace();
                GUILayout.Label($"{s.waves.Count} waves, {s.waves.Sum(w => w.Total)} enemies", EditorStyles.miniLabel);
            }
        }

        readonly HashSet<int> openActions = new HashSet<int>();

        // the player's side of a wave: weapon / melee handed out, ammo refill, heal, armor
        void DrawWaveActions(WaveKitSettings.Wave wv, SdkInfo info, bool last)
        {
            using (new EditorGUI.IndentLevelScope(2))
            {
                var weapons = new[] { "(none)" }.Concat(info.weaponNames ?? new string[0]).ToArray();
                int wi = Mathf.Max(0, Array.IndexOf(weapons, wv.giveWeapon));
                using (new EditorGUILayout.HorizontalScope())
                {
                    wi = EditorGUILayout.Popup(new GUIContent("Give weapon", "Handed to the player when the wave starts; it replaces the gun in that slot (rifles/shotguns primary, pistols secondary)."), wi, weapons);
                    using (new EditorGUI.DisabledScope(wi == 0))
                        wv.giveWeaponInHand = GUILayout.Toggle(wv.giveWeaponInHand, new GUIContent("in hand", "Switch to it (off = holstered)"), GUILayout.Width(70));
                }
                wv.giveWeapon = wi == 0 ? "" : weapons[wi];
                var melee = new[] { "(none)" }.Concat(info.meleeItemNames ?? new string[0]).ToArray();
                int mi = Mathf.Max(0, Array.IndexOf(melee, wv.giveMelee));
                mi = EditorGUILayout.Popup(new GUIContent("Give melee", "Replaces the melee item the player carries."), mi, melee);
                wv.giveMelee = mi == 0 ? "" : melee[mi];
                wv.refillAmmo = EditorGUILayout.Toggle(new GUIContent("Refill ammo", "Fills the reserve of the player's weapons up to what they can carry."), wv.refillAmmo);
                wv.healTo = OptionalSlider(new GUIContent("Heal to", "Raises health to at least this (out of 100). Off = the kit's health top-up."), wv.healTo, 1, 100, 100);
                wv.armor = OptionalSlider(new GUIContent("Set armor", "Full armor of this amount (also its cap). Off = leave it."), wv.armor, 0, 200, 50);
                if (last && s.lastWaveRepeats)
                    s.actionsOnRepeat = EditorGUILayout.Toggle(new GUIContent("Also on every repeat", "Run these again each time the endless wave repeats (off = only when it first starts)."), s.actionsOnRepeat);
            }
        }

        static int OptionalSlider(GUIContent label, int value, int min, int max, int first)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                bool on = EditorGUILayout.Toggle(label, value >= min, GUILayout.Width(EditorGUIUtility.labelWidth + 18));
                if (!on) { EditorGUILayout.LabelField("off", EditorStyles.miniLabel); return -1; }
                return EditorGUILayout.IntSlider(value >= min ? value : first, min, max);
            }
        }

        void DrawOptions()
        {
            EditorGUILayout.LabelField("Options", EditorStyles.boldLabel);
            // the default label width cuts these off ("Health top-up between wa...")
            float keepWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 200f;
            s.lastWaveRepeats =EditorGUILayout.Toggle(new GUIContent("Last wave repeats", "On: play until death. Off: clearing the last wave ends the run."), s.lastWaveRepeats);
            if (s.lastWaveRepeats)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    s.extraPerRepeat = EditorGUILayout.IntSlider(new GUIContent("Extra enemies per repeat", "Added each time the last wave starts again. 0 = the same wave every time."), s.extraPerRepeat, 0, 10);
                    using (new EditorGUI.DisabledScope(s.extraPerRepeat == 0))
                        s.maxEnemies = EditorGUILayout.IntSlider(new GUIContent("Grows up to (enemies)", "The most enemies the endless wave reaches."), s.maxEnemies, 1, 60);
                    float pct = EditorGUILayout.Slider(new GUIContent("Tougher per repeat (%)", "Each repeat, enemies take this much less damage. 0 = off."), s.toughnessPerRepeat * 100f, 0f, 50f);
                    s.toughnessPerRepeat = Mathf.Round(pct) / 100f;
                    using (new EditorGUI.DisabledScope(s.toughnessPerRepeat <= 0f))
                    {
                        float floor = EditorGUILayout.Slider(new GUIContent("Toughest (damage taken %)", "Enemies never get tougher than this: 50 = they take half damage at most."), s.minDamageTaken * 100f, 10f, 100f);
                        s.minDamageTaken = Mathf.Round(floor) / 100f;
                    }
                    s.rampPressure = EditorGUILayout.Toggle(new GUIContent("Enemies push harder each repeat", "Flanking turns on; every repeat flankers move in sooner and closer, and every 2 repeats one more enemy attacks and one fewer camps. Fine-tune on the wave's BW Wave Escalation component."), s.rampPressure);
                    if (s.waves.Count > 0 && s.extraPerRepeat > 0)
                    {
                        int first = s.waves[s.waves.Count - 1].Total;
                        int reach = s.EndlessMax;
                        int repeats = first >= reach ? 0 : Mathf.CeilToInt((reach - first) / (float)s.extraPerRepeat);
                        EditorGUILayout.LabelField(" ", repeats == 0 ? $"stays at {first} enemies" : $"{first} enemies, then +{s.extraPerRepeat} a round: {reach} by repeat {repeats}", EditorStyles.miniLabel);
                    }
                }
            }
            s.healthTopUp = EditorGUILayout.Slider(new GUIContent("Health top-up between waves", "0 = off. Applied when each wave after the first starts."), s.healthTopUp, 0f, 100f);
            s.staggerSpawns = EditorGUILayout.Toggle(new GUIContent("Hide spawns from the player", "Visible or close spawn points wait until the player can't see them; the enemy count is kept."), s.staggerSpawns);
            using (new EditorGUI.DisabledScope(!s.staggerSpawns))
                s.staggerCloseDistance = EditorGUILayout.Slider(new GUIContent("Too close distance (m)"), s.staggerCloseDistance, 2f, 40f);
            EditorGUIUtility.labelWidth = keepWidth;
        }

        void DrawScene()
        {
            EditorGUILayout.LabelField("Scene", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                var start = WaveKit.PlayerStart();
                EditorGUILayout.LabelField(WaveKit.PlayerStartName, start != null ? start.position.ToString("F1") : "not placed yet");
                if (GUILayout.Button(start != null ? "Select" : "Create", GUILayout.Width(70)))
                    EditorApplication.ExecuteMenuItem("GameObject/Blackwood Mod SDK/Player Start");
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                int n = WaveKit.SpawnPoints().Count;
                EditorGUILayout.LabelField("Spawn points", n == 0 ? "none yet" : n.ToString());
                if (GUILayout.Button("Add", GUILayout.Width(70))) EditorApplication.ExecuteMenuItem("GameObject/Blackwood Mod SDK/Wave Spawn Point");
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                var music = MusicKit.Find();
                int n = MusicKit.StageNames(music).Count;
                EditorGUILayout.LabelField("Level music", music == null ? "none (optional)" : $"{n} stage(s)");
                if (GUILayout.Button(music != null ? "Select" : "Add", GUILayout.Width(70)))
                {
                    if (music != null)
                    {
                        var ost = new SerializedObject(music).FindProperty("_assignedOST")?.objectReferenceValue;
                        Selection.activeObject = ost != null ? ost : music.gameObject;
                    }
                    else MusicKit.Create();
                }
            }
            EditorGUILayout.LabelField("Enemies are spread over the spawn points in turn. Put them where the player can't see them from the start.",
                EditorStyles.wordWrappedMiniLabel);
        }

        void DrawResult()
        {
            if (last == null || !last.success) return;
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox($"Generated {last.waves} waves, {last.spawners} spawners. Save the scene, then bake the NavMesh if you moved anything.", MessageType.Info);
            foreach (var m in last.musicWarnings) EditorGUILayout.HelpBox(m, MessageType.Warning);
            foreach (var i in last.issues.OrderByDescending(i => i.severity))
                EditorGUILayout.HelpBox($"{i.code}: {i.message}",
                    i.severity == Severity.Error ? MessageType.Error : i.severity == Severity.Warning ? MessageType.Warning : MessageType.Info);
        }
    }
}
