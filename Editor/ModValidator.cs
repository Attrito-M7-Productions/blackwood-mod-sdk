using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Blackwood.ModSdk.Editor
{
    public enum Severity { Info, Warning, Error }

    public readonly struct Issue
    {
        public readonly Severity severity;
        public readonly string code;
        public readonly string message;
        public readonly string assetPath;

        public Issue(Severity s, string code, string message, string assetPath = null)
        {
            severity = s; this.code = code; this.message = message; this.assetPath = assetPath;
        }

        public override string ToString() =>
            $"[{severity}] {code}: {message}" + (string.IsNullOrEmpty(assetPath) ? "" : $"  ({assetPath})");
    }

    public static class ModValidator
    {
        static readonly Regex IdRx = new Regex(@"^[a-z0-9][a-z0-9_-]{2,31}$", RegexOptions.Compiled);
        static readonly Regex VerRx = new Regex(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", RegexOptions.Compiled);
        static readonly string[] CodeExtensions = { ".cs", ".dll", ".asmdef", ".asmref" };

        public static List<Issue> Validate(ModDefinition def, bool openScenes = true)
        {
            var issues = new List<Issue>();
            void Add(Severity s, string code, string msg, string path = null) => issues.Add(new Issue(s, code, msg, path));

            if (def == null) { Add(Severity.Error, "MOD_NULL", "No mod definition."); return issues; }
            var defPath = AssetDatabase.GetAssetPath(def);
            var root = def.RootFolder;

            // ---- identity ------------------------------------------------------------------
            if (!IdRx.IsMatch(def.modId ?? ""))
                Add(Severity.Error, "MOD_ID", "Mod id must be 3-32 chars: lowercase letters, digits, '-' or '_' (starts with a letter/digit).", defPath);
            if (!VerRx.IsMatch(def.version ?? ""))
                Add(Severity.Error, "MOD_VERSION", "Version must look like 1.2.3 (optionally 1.2.3-beta.1).", defPath);
            if (string.IsNullOrWhiteSpace(def.displayName))
                Add(Severity.Warning, "MOD_NAME", "Display name is empty.", defPath);
            if (string.IsNullOrWhiteSpace(def.author))
                Add(Severity.Warning, "MOD_AUTHOR", "Author is empty.", defPath);
            if (!string.IsNullOrEmpty(def.minGameVersion) && !VerRx.IsMatch(def.minGameVersion))
                Add(Severity.Error, "MOD_GAMEVER", "Min game version is not a valid version.", defPath);
            if (!string.IsNullOrEmpty(def.maxGameVersion) && !VerRx.IsMatch(def.maxGameVersion))
                Add(Severity.Error, "MOD_GAMEVER", "Max game version is not a valid version.", defPath);
            CheckPreview(def, root, defPath, issues);

            foreach (var guid in AssetDatabase.FindAssets("t:ModDefinition"))
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                if (p == defPath) continue;
                var other = AssetDatabase.LoadAssetAtPath<ModDefinition>(p);
                if (other != null && other.modId == def.modId && !string.IsNullOrEmpty(def.modId))
                    Add(Severity.Error, "MOD_DUPLICATE", $"Another mod definition uses the id '{def.modId}'.", p);
            }

            foreach (var d in def.dependencies)
                if (d == null || !IdRx.IsMatch(d.modId ?? ""))
                    Add(Severity.Error, "MOD_DEP", "A dependency has an invalid mod id.", defPath);

            // ---- environment ---------------------------------------------------------------
            var info = SdkInfo.Load();
            if (!string.IsNullOrEmpty(info.unityVersion) && MajorMinor(Application.unityVersion) != MajorMinor(info.unityVersion))
                Add(Severity.Error, "UNITY_VERSION",
                    $"This SDK was made for Unity {info.unityVersion}; you are running {Application.unityVersion}. Mods must be built with the same Unity major.minor version.");

            var layerDiff = ProjectSetup.LayerMismatches();
            if (layerDiff.Count > 0)
                Add(Severity.Warning, "PROJECT_LAYERS",
                    $"{layerDiff.Count} layer(s) differ from the game's (first: {layerDiff[0]}). Mods store layers by number, so the game " +
                    "would see your objects on the wrong layer. Run " + ProjectSetup.MenuPath.Replace("/", " > ") + ".");
            var agentDiff = ProjectSetup.NavAgentMismatches();
            if (agentDiff.Count > 0)
                Add(Severity.Warning, "NAV_AGENT",
                    $"This project's NavMesh agent isn't the game's ({string.Join(", ", agentDiff)}). Your NavMesh is baked with it: enemies would " +
                    "be sent over steps and gaps they can't take. Run " + ProjectSetup.MenuPath.Replace("/", " > ") + ", then bake the NavMesh again.");
            var tagsMissing = ProjectSetup.MissingTags();
            if (tagsMissing.Count > 0)
                Add(Severity.Info, "PROJECT_TAGS", $"{tagsMissing.Count} of the game's tags are not in this project (e.g. {tagsMissing[0]}). " +
                    "Run " + ProjectSetup.MenuPath.Replace("/", " > ") + " to use them.");

            // mod shaders are compiled for this project's pipeline: built-in = HDRP/Lit ships with 1 of 13 passes, pink in game
            // exact game look: everything renders over the game's HDRP default profile, so the modder's project must too
            var lookProblem = LookKit.DefaultProfileProblem();
            if (lookProblem != null)
                Add(Severity.Error, "LOOK_DEFAULT_PROFILE", lookProblem + " Bakes and previews wouldn't match the game. Run " + ProjectSetup.MenuPath.Replace("/", " > ") + ".");

            // Steam Audio comes with the SDK in the game's exact version; a second copy in the project would clash
            var extraSteamAudio = AssetDatabase.FindAssets("SteamAudioUnity t:AssemblyDefinitionAsset")
                .Select(AssetDatabase.GUIDToAssetPath).Where(p => p.StartsWith("Assets/", StringComparison.Ordinal)).ToList();
            if (extraSteamAudio.Count > 0)
                Add(Severity.Error, "STEAM_AUDIO_DUPLICATE",
                    $"Steam Audio is in the project ({extraSteamAudio[0]}) as well as in the SDK. Delete the project's copy: the SDK carries the game's version.");

            // the game renders in Linear: colours, textures and lighting baked in Gamma come out wrong in it
            if (PlayerSettings.colorSpace != ColorSpace.Linear)
                Add(Severity.Error, "COLOR_SPACE", "This project uses the Gamma color space; the game uses Linear, so colours, textures and baked " +
                    "lighting would be wrong in the game. Run " + ProjectSetup.MenuPath.Replace("/", " > ") + ", then bake the lighting again.");

            int encoding = ProjectSetup.LightmapEncoding();
            if (encoding >= 0 && encoding != ProjectSetup.HighLightmapEncoding)
                Add(Severity.Error, "LIGHTMAP_ENCODING", $"Lightmaps are stored at {(encoding == 0 ? "Low" : "Normal")} quality; the game (and HDRP) use High, " +
                    "so baked lighting would look wrong. Run " + ProjectSetup.MenuPath.Replace("/", " > ") + " (the lightmaps re-import, no new bake needed).");

            var hdrp = ProjectSetup.HdrpProblem(out bool hdrpError);
            if (hdrp != null)
                Add(hdrpError ? Severity.Error : Severity.Warning, hdrpError ? "RENDER_PIPELINE" : "HDRP_SETTINGS",
                    hdrp + (hdrpError ? " Mod materials would build without the passes the game draws with and show pink (or not at all)." : "") +
                    " Run " + ProjectSetup.MenuPath.Replace("/", " > ") + ".");

            if (Type.GetType("bw_PostComponent, Assembly-CSharp") == null)
                Add(Severity.Error, "STUB_MISSING",
                    "The game's stub assembly (Assembly-CSharp.dll from the SDK) is not loaded. Most likely a script was added to the project " +
                    "and shadows it (see RUNTIME_SCRIPTS below); otherwise reinstall the Blackwood Mod SDK package.");

            // The stub IS Assembly-CSharp. Runtime scripts in the project would be compiled into a second
            // Assembly-CSharp and shadow it, after which the game's components stop resolving.
            foreach (var a in CompilationPipeline.GetAssemblies(AssembliesType.Editor))
            {
                if (a.name != "Assembly-CSharp" && a.name != "Assembly-CSharp-firstpass") continue;
                var own = a.sourceFiles.Where(f => f.StartsWith("Assets/", StringComparison.Ordinal)).ToArray();
                if (own.Length == 0) continue;
                Add(Severity.Error, "RUNTIME_SCRIPTS",
                    $"{own.Length} runtime script(s) outside an assembly definition would shadow the game's components " +
                    $"(first: {own[0]}). Delete them; code mods are not supported by this SDK version.", own[0]);
            }

            // ---- content -------------------------------------------------------------------
            if (string.IsNullOrEmpty(root))
            {
                Add(Severity.Error, "MOD_ROOT", "The mod definition must be saved as an asset inside the mod's folder.");
                return issues;
            }

            var allPaths = AssetDatabase.FindAssets("", new[] { root })
                .Select(AssetDatabase.GUIDToAssetPath).Where(p => !AssetDatabase.IsValidFolder(p)).Distinct().ToList();

            foreach (var p in allPaths)
                if (CodeExtensions.Contains(Path.GetExtension(p).ToLowerInvariant()))
                    Add(Severity.Error, "MOD_CODE", "Code is not supported in mods yet; remove this file.", p);

            if (allPaths.Count(p => p != defPath) == 0)
                Add(Severity.Warning, "MOD_EMPTY", "The mod folder contains no content.", root);

            if (def.entryScene != null)
            {
                var sp = AssetDatabase.GetAssetPath(def.entryScene);
                if (!sp.StartsWith(root + "/", StringComparison.Ordinal))
                    Add(Severity.Error, "ENTRY_SCENE", "The entry scene must be inside the mod's folder.", sp);
            }
            else
            {
                Add(Severity.Info, "NO_ENTRY_SCENE", "No entry scene: this is a content-only mod (prefabs/data).", defPath);
            }

            // enemy presets in the folder, plus any the spawners point at (CheckGameObjects adds those)
            var presets = new Dictionary<UnityEngine.Object, string>();
            var presetType = Type.GetType("Poolable_EnemyProperties, Assembly-CSharp");
            if (presetType != null)
                foreach (var p in allPaths.Where(p => p.EndsWith(".asset", StringComparison.OrdinalIgnoreCase)))
                    foreach (var o in AssetDatabase.LoadAllAssetsAtPath(p))
                        if (o != null && presetType.IsInstanceOfType(o) && !presets.ContainsKey(o)) presets[o] = p;

            // missing scripts: a component whose script is not in the stub (or a typo'd/renamed one)
            foreach (var p in allPaths.Where(p => p.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)))
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (go == null) continue;
                int missing = go.GetComponentsInChildren<Transform>(true).Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject));
                if (missing > 0) Add(Severity.Error, "MISSING_SCRIPT", $"{missing} component(s) with a missing script.", p);
                CheckGameObjects(new[] { go }, p, info, issues, presets);
            }

            if (openScenes)
            {
                var scenes = allPaths.Where(p => p.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)).ToList();
                bool anyDirty = false;
                for (int i = 0; i < SceneManager.sceneCount; i++) if (SceneManager.GetSceneAt(i).isDirty) anyDirty = true;
                if (scenes.Count > 0 && anyDirty)
                    Add(Severity.Warning, "SCENES_SKIPPED", "Scenes were not checked for missing scripts because a scene has unsaved changes. Save and validate again.");
                else
                    foreach (var sp in scenes)
                    {
                        var already = SceneManager.GetSceneByPath(sp);
                        var scene = already.IsValid() && already.isLoaded ? already : EditorSceneManager.OpenScene(sp, OpenSceneMode.Additive);
                        int missing = 0;
                        foreach (var r in scene.GetRootGameObjects())
                            foreach (var t in r.GetComponentsInChildren<Transform>(true))
                                missing += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                        if (missing > 0) Add(Severity.Error, "MISSING_SCRIPT", $"{missing} component(s) with a missing script in the scene.", sp);
                        CheckGameObjects(scene.GetRootGameObjects(), sp, info, issues, presets);
                        CheckRace(scene.GetRootGameObjects(), sp, info, issues);
                        if (!(already.IsValid() && already.isLoaded)) EditorSceneManager.CloseScene(scene, true);
                    }
            }

            CheckEnemyPresets(presets, info, issues);
            issues.AddRange(CheckRules(def.rules, info, defPath));

            // anything the mod uses from outside its folder gets copied into the mod's bundle
            var outside = new HashSet<string>();
            // not the definition: it's never built, and its preview image is copied as a file, not bundled
            foreach (var p in allPaths.Where(p => p != defPath))
                foreach (var dep in AssetDatabase.GetDependencies(p, true))
                    if (!dep.StartsWith(root + "/", StringComparison.Ordinal) && dep.StartsWith("Assets/", StringComparison.Ordinal)
                        && !dep.StartsWith(ProjectSetup.SdkAssetsFolder + "/", StringComparison.Ordinal)   // SDK presets (lighting settings): editor-only
                        && !CodeExtensions.Contains(Path.GetExtension(dep).ToLowerInvariant()))
                        outside.Add(dep);
            if (outside.Count > 0)
                Add(Severity.Warning, "OUTSIDE_ASSETS",
                    $"{outside.Count} asset(s) outside the mod folder are used and will be copied into the bundle (first: {outside.First()}). " +
                    "Move them into the mod folder if they are yours.");

            return issues;
        }

        /// <summary>
        /// Time trial checks (Race Kit): one car start and one track, the car a car the game has, checkpoints in a
        /// drivable order and facing the way the car goes through them, ground under the start and every gate (a reset
        /// puts the car there), and on a circuit the finish just in front of the car.
        /// </summary>
        public static void CheckRace(GameObject[] roots, string path, SdkInfo info, List<Issue> issues)
        {
            var trackT = Type.GetType("BW_RaceTrack, Assembly-CSharp");
            var startT = Type.GetType("BW_RaceCarStart, Assembly-CSharp");
            var gateT = Type.GetType("BW_RaceCheckpoint, Assembly-CSharp");
            if (trackT == null || startT == null || gateT == null || roots == null) return;
            void Add(Severity s, string code, string msg) => issues.Add(new Issue(s, code, msg, path));

            var tracks = roots.SelectMany(r => r.GetComponentsInChildren(trackT, true)).ToList();
            var starts = roots.SelectMany(r => r.GetComponentsInChildren(startT, true)).ToList();
            var allGates = roots.SelectMany(r => r.GetComponentsInChildren(gateT, true)).ToList();
            var driftT = RaceKit.DriftType;
            var drifts = driftT != null ? roots.SelectMany(r => r.GetComponentsInChildren(driftT, true)).ToList() : new List<Component>();
            CheckDrift(drifts, tracks.Count > 0, starts.Count > 0, Add);
            if (tracks.Count == 0 && starts.Count == 0)
            {
                if (allGates.Count > 0)
                    Add(Severity.Warning, "RACE_CHECKPOINT_UNUSED", $"{allGates.Count} checkpoint(s) but no track: they do nothing. Create the track in Blackwood Mod SDK > Race Kit.");
                return;
            }

            if (starts.Count > 1) Add(Severity.Warning, "RACE_MULTI_START", $"{starts.Count} car starts: the game uses the first ('{starts[0].name}'). Remove the others.");
            if (tracks.Count > 1) Add(Severity.Warning, "RACE_MULTI_TRACK", $"{tracks.Count} tracks: the game uses the first ('{tracks[0].name}'). Remove the others.");
            if (tracks.Count > 0 && starts.Count == 0)
                Add(Severity.Error, "RACE_NO_START", "There's a track but no Car Start: the race needs the car. Place one in the Race Kit.");
            if (starts.Count > 0 && tracks.Count == 0 && drifts.Count == 0)
                Add(Severity.Info, "RACE_FREE_DRIVE", "Car Start without a track or drift event: the player just drives around, no timing.");

            Component start = starts.Count > 0 ? starts[0] : null;
            if (start != null)
            {
                string car = new SerializedObject(start).FindProperty("carId").stringValue;
                var cars = info != null && info.cars != null && info.cars.Length > 0 ? info.cars : new[] { RaceKit.DefaultCar };
                if (Array.IndexOf(cars, car) < 0)
                    Add(Severity.Error, "RACE_CAR_UNKNOWN", $"Car '{car}' isn't one of the game's cars ({string.Join(", ", cars)}). Pick one in the Race Kit.");
                if (!Physics.Raycast(start.transform.position + Vector3.up * 2f, Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore))
                    Add(Severity.Warning, "RACE_START_AIR", $"Nothing to drive on under the Car Start ('{start.name}'): the car would fall. Put it on the road.");
            }
            if (tracks.Count == 0) return;

            var track = tracks[0];
            var so = new SerializedObject(track);
            int laps = so.FindProperty("laps").intValue;
            if (laps < 1) Add(Severity.Error, "RACE_LAPS", "Laps must be at least 1 (1 = a point-to-point track).");
            else if (laps > 20) Add(Severity.Warning, "RACE_LAPS", $"{laps} laps is a very long race.");

            var list = so.FindProperty("checkpoints");
            var gates = new List<Component>();
            for (int i = 0; i < list.arraySize; i++) gates.Add(list.GetArrayElementAtIndex(i).objectReferenceValue as Component);
            if (gates.Count == 0) { Add(Severity.Error, "RACE_NO_CHECKPOINTS", "The track has no checkpoints. It needs at least the finish line."); return; }
            if (gates.Any(g => g == null)) { Add(Severity.Error, "RACE_CHECKPOINT_MISSING", "The track's checkpoint list has an empty slot (a deleted checkpoint). Remove it in the Race Kit."); return; }
            var twice = gates.GroupBy(g => g).FirstOrDefault(x => x.Count() > 1);
            if (twice != null) Add(Severity.Error, "RACE_CHECKPOINT_TWICE", $"'{twice.Key.name}' is in the checkpoint list more than once. Each gate counts once per lap; place another gate instead.");
            int unused = allGates.Count(g => !gates.Contains(g));
            if (unused > 0) Add(Severity.Warning, "RACE_CHECKPOINT_UNUSED", $"{unused} checkpoint(s) aren't in the track's list, so they do nothing. Add them in the Race Kit or delete them.");

            Vector3 prev = start != null ? start.transform.position : gates[0].transform.position;
            for (int i = 0; i < gates.Count; i++)
            {
                var g = gates[i];
                var size = new SerializedObject(g).FindProperty("size").vector3Value;
                string label = i == gates.Count - 1 ? "the finish line" : $"checkpoint {i + 1} ('{g.name}')";
                if (size.x < 4f || size.y < 2f || size.z < 1f)
                    Add(Severity.Warning, "RACE_GATE_SIZE", $"The gate of {label} is very small ({size.x:0.#} x {size.y:0.#} x {size.z:0.#} m): the car can easily miss it. Make it as wide as the road, at least 4 x 2 x 1 m.");
                Vector3 dir = g.transform.position - prev; dir.y = 0f;
                Vector3 fwd = g.transform.forward; fwd.y = 0f;
                if (dir.sqrMagnitude > 1f && Vector3.Dot(fwd.normalized, dir.normalized) < 0.2f)
                    Add(Severity.Warning, "RACE_GATE_FACING", $"The car reaches {label} from the side or the wrong way: only driving forward through a gate (its blue arrow) counts. Use 'Aim gates along the route' in the Race Kit.");
                if (!Physics.Raycast(g.transform.position + Vector3.up * 1f, Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore))
                    Add(Severity.Warning, "RACE_GATE_AIR", $"Nothing to drive on under {label}: a reset puts the car there. Use 'Put gates on the ground'.");
                prev = g.transform.position;
            }

            if (start != null)
            {
                var first = gates[0];
                var fs = new SerializedObject(first).FindProperty("size").vector3Value;
                var local = Quaternion.Inverse(first.transform.rotation) * (start.transform.position - (first.transform.position + first.transform.up * fs.y * 0.5f));
                if (Mathf.Abs(local.x) <= fs.x * 0.5f && Mathf.Abs(local.y) <= fs.y * 0.5f && Mathf.Abs(local.z) <= fs.z * 0.5f)
                    Add(Severity.Error, "RACE_START_IN_GATE", "The Car Start is inside the first checkpoint's gate: it would count as passed before the car moves. Move one of them.");
                if (laps > 1)
                {
                    var finish = gates[gates.Count - 1].transform.position;
                    float d = Vector3.Distance(finish, start.transform.position);
                    if (d > 60f)
                        Add(Severity.Warning, "RACE_FINISH_FAR", $"On a circuit ({laps} laps) the finish line should be just in front of the Car Start (it's {d:0} m away): every lap ends there and the next starts.");
                    else if (Vector3.Dot(start.transform.forward, finish - start.transform.position) <= 0f)
                        Add(Severity.Warning, "RACE_FINISH_BEHIND", "On a circuit the finish line should be in front of the Car Start, not behind it.");
                }
            }
        }

        /// <summary>Drift event checks (Race Kit): one event, a car to drive, a sensible length and medal targets in order.</summary>
        static void CheckDrift(List<Component> drifts, bool hasTrack, bool hasStart, Action<Severity, string, string> Add)
        {
            if (drifts.Count == 0) return;
            if (drifts.Count > 1) Add(Severity.Warning, "DRIFT_MULTI", $"{drifts.Count} drift events: the game uses the first ('{drifts[0].name}'). Remove the others.");
            if (hasTrack) Add(Severity.Warning, "DRIFT_AND_TRACK", "The scene has a time trial track and a drift event: the track wins and the drift event does nothing. Keep one of them.");
            if (!hasStart) Add(Severity.Error, "DRIFT_NO_START", "There's a drift event but no Car Start: the event needs the car. Place one in the Race Kit.");

            var so = new SerializedObject(drifts[0]);
            float duration = so.FindProperty("duration").floatValue;
            if (duration < 10f) Add(Severity.Error, "DRIFT_DURATION", $"The drift event lasts {duration:0.#} s: give it at least 10 seconds.");
            else if (duration > 1800f) Add(Severity.Warning, "DRIFT_DURATION", $"The drift event lasts {duration / 60f:0} minutes, which is very long.");
            int bronze = so.FindProperty("bronze").intValue, silver = so.FindProperty("silver").intValue, gold = so.FindProperty("gold").intValue;
            if (bronze <= 0) Add(Severity.Warning, "DRIFT_MEDALS", "The bronze target is 0: every run that doesn't crash out gets a medal.");
            if (!(bronze <= silver && silver <= gold))
                Add(Severity.Error, "DRIFT_MEDALS", $"Medal targets must go up: bronze {bronze:N0} <= silver {silver:N0} <= gold {gold:N0}.");
            if (so.FindProperty("maxCrashes").intValue < 0) Add(Severity.Error, "DRIFT_CRASHES", "Crashes allowed can't be negative (0 = no limit).");
        }

        /// <summary>The mod's rules (Mod Rules window): weapons and melee items this game has, in the right slots.</summary>
        public static List<Issue> CheckRules(ModRules rules, SdkInfo info, string path = null)
        {
            var issues = new List<Issue>();
            void Add(Severity s, string code, string msg) => issues.Add(new Issue(s, code, msg, path));
            if (rules == null) return issues;
            if (rules.difficulty < -1 || rules.difficulty > 3)
                Add(Severity.Error, "RULES_DIFFICULTY", $"Difficulty {rules.difficulty} doesn't exist. Pick one in Mod Rules (or the player's own).");
            var c = rules.combat;
            if (c != null)
            {
                foreach (var (v, what) in new[] { (c.playerDamageTaken, "Damage to the player"), (c.enemyDamageTaken, "Damage to enemies") })
                    if (v < ModRules.CombatRules.Min || v > ModRules.CombatRules.Max)
                        Add(Severity.Error, "RULES_DAMAGE", $"{what} x{v} is out of range: {ModRules.CombatRules.Min}-{ModRules.CombatRules.Max}.");
            }

            var p = rules.player;
            if (p != null)
            {
                if (p.health == 0 || p.health > 100 || p.health < -1)
                    Add(Severity.Error, "RULES_HEALTH", $"Starting health {p.health} is out of range: 1-100, or the game's (full).");
                if (p.armor > 200 || p.armor < -1)
                    Add(Severity.Error, "RULES_ARMOR", $"Starting armor {p.armor} is out of range: 0-200, or the game's.");
                if (p.health > 0 && p.health < 25 && p.regen == ModRules.PlayerRules.RegenOff)
                    Add(Severity.Warning, "RULES_LOW_HEALTH", $"The player starts on {p.health} health with no regeneration: one or two hits end the run.");
            }

            var l = rules.loadout;
            if (l == null || !l.enabled) return issues;

            var names = info.weaponNames ?? new string[0];
            string SlotOf(string w)
            {
                int i = Array.IndexOf(names, w);
                return i >= 0 && info.weaponSlots != null && i < info.weaponSlots.Length ? info.weaponSlots[i] : "";
            }
            void Slot(string label, string mode, string weapon, string want)
            {
                if (mode != ModRules.LoadoutRules.Weapon) return;
                if (string.IsNullOrEmpty(weapon)) { Add(Severity.Error, "RULES_WEAPON_UNKNOWN", $"The {label} slot is set to a weapon but none is picked."); return; }
                if (Array.IndexOf(names, weapon) < 0) { Add(Severity.Error, "RULES_WEAPON_UNKNOWN", $"{label} weapon '{weapon}' isn't one of the game's weapons. Pick one from the list."); return; }
                var slot = SlotOf(weapon);
                if (!string.IsNullOrEmpty(slot) && slot != want)
                    Add(Severity.Error, "RULES_WEAPON_SLOT", $"'{weapon}' is a {slot} weapon, it can't go in the {label} slot (the game would put it in the {slot} slot instead).");
            }
            Slot("primary", l.primary, l.primaryWeapon, "primary");
            Slot("secondary", l.secondary, l.secondaryWeapon, "secondary");

            void Attach(string label, string mode, string weapon, ModRules.Attachments att)
            {
                if (att == null || mode != ModRules.LoadoutRules.Weapon) return;
                int w = AttachmentCatalog.Weapon(info, weapon);
                if (w < 0) return;   // the weapon itself is already reported
                foreach (var s in ModRules.Attachments.Slots)
                {
                    var id = att.Get(s.slot);
                    if (string.IsNullOrEmpty(id) || id == ModRules.Attachments.NoneId) continue;
                    if (Array.IndexOf(info.attachmentIds ?? new string[0], id) < 0)
                    { Add(Severity.Error, "RULES_ATTACHMENT_UNKNOWN", $"{label} {s.label}: attachment '{id}' isn't one of the game's."); continue; }
                    if (!AttachmentCatalog.HasSocket(info, w, s.socket))
                    { Add(Severity.Error, "RULES_ATTACHMENT_FIT", $"{label} {s.label}: '{weapon}' has no {s.label.ToLowerInvariant()} slot."); continue; }
                    if (!AttachmentCatalog.Fitting(info, w, s.types).Exists(i => info.attachmentIds[i] == id))
                        Add(Severity.Error, "RULES_ATTACHMENT_FIT", $"{label} {s.label}: '{AttachmentCatalog.Name(info, id)}' doesn't fit '{weapon}' there.");
                }
            }
            Attach("Primary", l.primary, l.primaryWeapon, l.primaryAttachments);
            Attach("Secondary", l.secondary, l.secondaryWeapon, l.secondaryAttachments);
            if (!string.IsNullOrEmpty(l.melee) && Array.IndexOf(info.meleeItemNames ?? new string[0], l.melee) < 0)
                Add(Severity.Error, "RULES_MELEE_UNKNOWN", $"Melee item '{l.melee}' isn't one of the game's melee items.");

            bool noPrimary = l.primary == ModRules.LoadoutRules.None, noSecondary = l.secondary == ModRules.LoadoutRules.None;
            if (noPrimary && noSecondary && string.IsNullOrEmpty(l.melee))
                Add(Severity.Info, "RULES_UNARMED", "The player starts with no weapons at all. Fine for a melee or pickup-only map; place weapon pickups otherwise.");
            if ((l.startWith == ModRules.LoadoutRules.StartPrimary && noPrimary) || (l.startWith == ModRules.LoadoutRules.StartSecondary && noSecondary))
                Add(Severity.Warning, "RULES_START_EMPTY", $"The player starts with the {l.startWith} weapon in hand, but that slot is empty: they start holstered.");
            if (l.ammo == ModRules.LoadoutRules.AmmoAmount && ((!noPrimary && l.primaryAmmo <= 0) || (!noSecondary && l.secondaryAmmo <= 0)))
                Add(Severity.Warning, "RULES_NO_RESERVE", "A weapon starts with no reserve ammo: only its loaded magazine, then pickups.");
            return issues;
        }

        /// <summary>
        /// The scene-content checks (core components, events, spawners, wave capacity, enemy presets) for a scene
        /// that is already open, saved or not. Used by the Wave Kit right after it generates.
        /// </summary>
        internal static List<Issue> ValidateLoadedScene(Scene scene)
        {
            var issues = new List<Issue>();
            var presets = new Dictionary<UnityEngine.Object, string>();
            var info = SdkInfo.Load();
            CheckGameObjects(scene.GetRootGameObjects(), scene.path, info, issues, presets);
            CheckEnemyPresets(presets, info, issues);
            return issues;
        }

        // The game supplies these when it runs the mod (ModHost scene). A second copy in the mod fights the real
        // singletons, and the hub/menu ones write the player's save.
        static readonly HashSet<string> CoreTypes = new HashSet<string>
        {
            "JW_Global_script", "SceneLoadManager", "BW_EnemyPool", "BW_WeaponPool", "BW_MeleeItemPool",
            "BW_HitgraphicsPool", "BW_MagazinePool_Manager", "JW_Player_script", "JW_Cam_script",
            "BW_HubDayManager", "BW_MainMenuManager_Steam", "BW_MissionComputerUI", "LoadSceneAsyncAfterDelay",
            "CarEntities", "SharedSingleData", "BW_PlayerCar_script", "BW_CarCamera_script"
        };

        // Game parts that write progress, Steam stats/achievements or run menus. The game refuses a mod that has one
        // (BW_ModHost.ForbiddenTypes, same list incl. CoreTypes), so they're errors here.
        static readonly HashSet<string> GameOnlyTypes = new HashSet<string>
        {
            "BW_SteamAchievementTrigger", "BW_CinematicSequenceAchievement", "BW_DEV_SaveResetter",
            "BW_MissionStartCinematicLauncher", "BW_ModManagementMenuUI", "BW_WorkshopMenu", "BW_WeaponRackEntityComponent",
        };
        const string GameOnlyNamespace = "BlackWood.Store";

        // event calls that load another scene. A mod run is a sandbox: leaving goes through the mission coordinator
        // (Call_OnMissionEnd / Call_ForfeitToHub), which the game turns into "back to the main menu".
        static readonly HashSet<string> SceneLoadCalls = new HashSet<string>
        {
            "BW_SceneLoaderAsync.LoadSceneDirect", "BW_SceneLoaderAsync.PreloadScene", "SceneLoadManager.FadeOutAndLoadScene"
        };

        // core calls with a coordinator-side replacement
        static readonly Dictionary<string, string> CoreRelays = new Dictionary<string, string>
        {
            { "JW_Global_script.UpdateSceneCard", "BW_MissionCoordinator.call_UpdateSceneCard" },
            { "JW_Global_script.UpdateSceneRules", "BW_MissionCoordinator.call_SceneRuleUpdate" },
        };

        // shaders of other pipelines: the game is HDRP, these render pink (Unity's default cube material is "Standard")
        static readonly string[] NonHdrpShaderPrefixes = { "Standard", "Legacy Shaders/", "Universal Render Pipeline/", "Mobile/", "Unlit/", "Particles/Standard", "Hidden/InternalErrorShader" };

        static void CheckShaders(GameObject[] roots, string path, List<Issue> issues)
        {
            int bad = 0;
            string first = null;
            foreach (var root in roots)
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            foreach (var m in r.sharedMaterials)
            {
                if (m == null || m.shader == null) continue;
                var n = m.shader.name;
                if (!NonHdrpShaderPrefixes.Any(p => n.StartsWith(p, StringComparison.Ordinal))) continue;
                bad++;
                if (first == null) first = $"'{GetPath(r.transform)}' ({m.name}: {n})";
            }
            if (bad > 0)
                issues.Add(new Issue(Severity.Warning, "SHADER_NOT_HDRP",
                    $"{bad} material slot(s) use a shader the game can't draw (HDRP only, these show pink). First: {first}. " +
                    "Use HDRP/Lit (or another HDRP shader) for your materials.", path));

            // The game's looks expose automatically for real surfaces. An untextured material near white reflects more light
            // than anything real (concrete ~0.35, white paint ~0.8), so a sunlit level of them blows out in the game.
            // The SDK's own placeholders (game props) are swapped for the real prop, so they don't count.
            var white = new HashSet<Material>();
            foreach (var root in roots)
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            foreach (var m in r.sharedMaterials)
            {
                if (m == null || m.shader == null || !m.shader.name.StartsWith("HDRP/", StringComparison.Ordinal) || !m.HasProperty("_BaseColor")) continue;
                var mp = AssetDatabase.GetAssetPath(m);
                if (mp.StartsWith(ProjectSetup.SdkAssetsFolder + "/", StringComparison.Ordinal) || mp.StartsWith("Packages/", StringComparison.Ordinal)) continue;   // placeholders' look-alikes too
                if (m.HasProperty("_BaseColorMap") && m.GetTexture("_BaseColorMap") != null) continue;
                var c = m.GetColor("_BaseColor");
                if (0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b > 0.85f) white.Add(m);
            }
            if (white.Count > 0)
                issues.Add(new Issue(Severity.Warning, "MATERIAL_TOO_WHITE",
                    $"{white.Count} untextured material(s) are almost pure white ({string.Join(", ", white.Take(4).Select(m => m.name))}). Nothing real is " +
                    "that bright (concrete is about 0.35, white paint 0.8), and the game's exposure is set for real surfaces, so the level looks " +
                    "washed out in the game. Set the Base Color to a grey around 0.3-0.6, or use a texture.", path));
        }

#if STEAMAUDIO_ENABLED
        // The game's levels carry Steam Audio acoustic geometry, an exported static mesh and a probe batch with baked reverb;
        // without them a level's sounds play dry (no reflections, no room reverb).
        static void CheckSteamAudio(GameObject[] roots, string path, List<Issue> issues)
        {
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) return;
            var all = roots.SelectMany(r => r.GetComponentsInChildren<Component>(true)).Where(c => c != null).ToList();
            var geometry = all.OfType<SteamAudio.SteamAudioGeometry>().ToList();
            var staticMesh = all.OfType<SteamAudio.SteamAudioStaticMesh>().FirstOrDefault();
            var probes = all.OfType<SteamAudio.SteamAudioProbeBatch>().ToList();
            bool hasLevel = all.OfType<MeshRenderer>().Any();
            if (geometry.Count == 0)
            {
                if (hasLevel)
                    issues.Add(new Issue(Severity.Warning, "NO_STEAM_AUDIO",
                        "The level has no Steam Audio geometry: its sounds play dry, without the reflections and reverb every game level has. " +
                        "Blackwood Mod SDK > Sound > Add Steam Audio to Scene, then Bake Steam Audio.", path));
                return;
            }
            if (staticMesh == null || staticMesh.asset == null || staticMesh.asset.data == null || staticMesh.asset.data.Length == 0)
                issues.Add(new Issue(Severity.Warning, "STEAM_AUDIO_NOT_EXPORTED",
                    "The level's Steam Audio geometry isn't exported: no reflections or transmission in the game. Blackwood Mod SDK > Sound > Bake Steam Audio.", path));
            if (probes.Count == 0 || !probes.Any(SteamAudioKit.HasBakedReverb))
                issues.Add(new Issue(Severity.Warning, "REVERB_NOT_BAKED",
                    "No probe batch with baked reverb: the game's listener uses baked reverb, so the level would have none. Blackwood Mod SDK > Sound > Bake Steam Audio.", path));
        }
#else
        static void CheckSteamAudio(GameObject[] roots, string path, List<Issue> issues) { }
#endif

        // Game props placed as BW_GamePrefabSlot: the game swaps each for its prefab by id, so the id must be in its catalog.
        // Takedowns hang on a wall: in the game's levels the wall is 1.02 m behind the takedown's anchor (local -Z).
        public const float TakedownWallDistance = 1.02f, TakedownWallTolerance = 0.2f;

        static void CheckGamePrefabs(GameObject[] roots, string path, List<Issue> issues)
        {
            var slotType = Type.GetType("BW_GamePrefabSlot, Assembly-CSharp");
            if (slotType == null) return;
            var slots = roots.SelectMany(r => r.GetComponentsInChildren(slotType, true)).ToList();
            if (slots.Count == 0) return;
            var catalog = SdkInfo.Load().gamePrefabs ?? new SdkInfo.GamePrefab[0];

            var unknown = new List<Component>();
            var broken = new List<string>();
            var badWalls = new List<string>();
            bool inScene = roots.Length > 0 && roots[0].scene.IsValid() && roots[0].scene.isLoaded;
            if (inScene) Physics.SyncTransforms();
            int levelMask = 1 << CoverKit.Layer(CoverKit.LevelLayerName);
            foreach (var s in slots)
            {
                var id = new SerializedObject(s).FindProperty("prefabId")?.stringValue;
                var entry = catalog.FirstOrDefault(p => p.id == id);
                if (entry == null) { unknown.Add(s); continue; }
                if (entry.missingScripts > 0) broken.Add(s.name);
                // wall takedowns: the prefab's preview box is the wall (centred 1.02 m behind, local -Z); its front face is
                // where a real Level wall has to start
                if (entry.category == "Takedowns" && entry.name.Contains("Wall") && inScene && s.gameObject.activeInHierarchy)
                {
                    var t = s.transform;
                    float front = -entry.boundsCenter.z - entry.boundsSize.z * 0.5f;
                    var from = t.position + t.up * Mathf.Clamp(entry.boundsCenter.y, 0.3f, 1.5f);
                    bool hit = Physics.Raycast(from, -t.forward, out var h, front + TakedownWallTolerance + 0.5f, levelMask, QueryTriggerInteraction.Ignore);
                    if (!hit || Mathf.Abs(h.distance - front) > TakedownWallTolerance)
                        badWalls.Add(hit ? $"{s.name} ({h.distance:F2} m, wants {front:F2})" : $"{s.name} (no wall within {front + TakedownWallTolerance:F2} m)");
                }
            }
            if (unknown.Count > 0)
                issues.Add(new Issue(Severity.Error, "GAME_PREFAB_UNKNOWN",
                    $"{unknown.Count} game prop placeholder(s) ask for a prefab this game version doesn't have (first: '{GetPath(unknown[0].transform)}'). " +
                    "The game would skip them. Replace them from Blackwood Mod SDK > Game Prefabs.", path));
            if (broken.Count > 0)
                issues.Add(new Issue(Severity.Info, "GAME_PREFAB_BROKEN",
                    $"{broken.Count} placed game prop(s) have missing scripts in the game itself ({string.Join(", ", broken.Take(3))}). They behave as in the game's levels.", path));
            if (badWalls.Count > 0)
                issues.Add(new Issue(Severity.Warning, "TAKEDOWN_WALL",
                    $"{badWalls.Count} wall takedown(s) don't have a Level wall where their preview box shows it (behind them, blue axis facing away): " +
                    $"{string.Join(", ", badWalls.Take(4))}. Enemies would be slammed into thin air.", path));

            // solid props' previews only shape the NavMesh if the surface collects them
            if (inScene && slots.Any(s => catalog.FirstOrDefault(p => p.id == new SerializedObject(s).FindProperty("prefabId")?.stringValue)?.solid == true))
            {
                var propsRoot = roots.FirstOrDefault(r => r.name == PrefabKit.RootName);
                var surfaces = roots.SelectMany(r => r.GetComponentsInChildren<Unity.AI.Navigation.NavMeshSurface>(true)).ToList();
                bool covered = surfaces.Count == 0 || surfaces.Any(sf =>
                    sf.collectObjects != Unity.AI.Navigation.CollectObjects.Children ||
                    (propsRoot != null && propsRoot.transform.IsChildOf(sf.transform)));
                if (!covered)
                    issues.Add(new Issue(Severity.Warning, "GAME_PREFAB_NAVMESH",
                        $"The NavMesh Surface only collects its own children, so the solid game props under '{PrefabKit.RootName}' aren't baked in: " +
                        "enemies would path through them. Set its Collect Objects to All (or Volume) and bake again.", path));
            }
        }

        // Every sound in the game goes through its mixer (Global.mixer): that's what the player's volume sliders drive.
        // ModHost re-routes mod sources to the real mixer by group name, so they must point at a group of the SDK's copy.
        static void CheckSound(GameObject[] roots, string path, List<Issue> issues)
        {
            var sources = roots.SelectMany(r => r.GetComponentsInChildren<AudioSource>(true)).Where(s => s != null).ToList();
            if (sources.Count == 0) return;
            var unrouted = sources.Where(s => s.outputAudioMixerGroup == null).ToList();
            if (unrouted.Count > 0)
                issues.Add(new Issue(Severity.Error, "SOUND_NOT_ROUTED",
                    $"{unrouted.Count} AudioSource(s) aren't routed to the game's mixer (first: '{GetPath(unrouted[0].transform)}'): they'd ignore the " +
                    "player's volume settings. Blackwood Mod SDK > Sound > Route Selected Sounds To..., or add them from GameObject > Blackwood Mod SDK > Sound.", path));
            var foreign = sources.Where(s => s.outputAudioMixerGroup != null && !SoundKit.IsGameGroup(s.outputAudioMixerGroup)).ToList();
            if (foreign.Count > 0)
                issues.Add(new Issue(Severity.Error, "SOUND_FOREIGN_MIXER",
                    $"{foreign.Count} AudioSource(s) use a mixer that isn't the game's (first: '{GetPath(foreign[0].transform)}' -> " +
                    $"{foreign[0].outputAudioMixerGroup.audioMixer?.name}). Route them to a group of {SoundKit.Folder}/{SoundKit.MixerFile}.", path));
            var top = sources.Where(s => s.outputAudioMixerGroup != null && SoundKit.IsGameGroup(s.outputAudioMixerGroup) &&
                                         SoundKit.TopGroups.Contains(s.outputAudioMixerGroup.name)).ToList();
            if (top.Count > 0)
                issues.Add(new Issue(Severity.Warning, "SOUND_TOP_GROUP",
                    $"{top.Count} AudioSource(s) are routed to '{top[0].outputAudioMixerGroup.name}', above the Effects/Music/Dialogue sliders " +
                    $"(first: '{GetPath(top[0].transform)}'). Route them to the group that matches the sound (ambience: AMB Environmental Loop).", path));
        }

        // Level music = one BW_MusicChoreographer (ModHost hands the first one to the game as the level's music player)
        // playing a BW_MusicStageProperties asset. Stages are switched by name from events, a typo just logs in the game.
        static void CheckMusic(GameObject[] roots, string path, List<Issue> issues)
        {
            var type = MusicKit.ChoreographerType;
            if (type == null) return;
            var players = roots.SelectMany(r => r.GetComponentsInChildren(type, true)).Where(c => c != null).ToList();

            if (players.Count > 1)
                issues.Add(new Issue(Severity.Warning, "MUSIC_TWO_PLAYERS",
                    $"{players.Count} music choreographers in the scene; the game uses '{GetPath(players[0].transform)}' as the level music. " +
                    "Keep one and put every track on its stage asset (a radio is a stage with Use Spatial Source).", path));

            var known = new HashSet<string>();
            foreach (var p in players)
            {
                string where = GetPath(p.transform);
                var so = new SerializedObject(p);
                var ost = so.FindProperty("_assignedOST")?.objectReferenceValue;
                var spatial = so.FindProperty("spatialSource")?.objectReferenceValue as AudioSource;
                var src = p.GetComponent<AudioSource>();

                if (spatial != null && spatial.gameObject == p.gameObject)
                    issues.Add(new Issue(Severity.Error, "MUSIC_SPATIAL_SAME_OBJECT",
                        $"'{where}' has its Spatial Source on its own object; the choreographer flattens that one to 2D. Put the 3D source on a separate object (the radio prop).", path));
                if (src != null && src.outputAudioMixerGroup != null && SoundKit.IsGameGroup(src.outputAudioMixerGroup) && src.outputAudioMixerGroup.name != "Music")
                    issues.Add(new Issue(Severity.Warning, "MUSIC_GROUP",
                        $"'{where}' plays through '{src.outputAudioMixerGroup.name}', so the player's Music slider doesn't control it. Route its AudioSource to Music.", path));

                if (ost == null)
                {
                    issues.Add(new Issue(Severity.Error, "MUSIC_NO_STAGES",
                        $"'{where}' has no stage asset (_assignedOST); the game turns music off for the level. Blackwood Mod SDK > Sound > Add Level Music makes one.", path));
                    continue;
                }
                var stages = new SerializedObject(ost).FindProperty("stages");
                int count = stages != null ? stages.arraySize : 0;
                if (count == 0)
                    issues.Add(new Issue(Severity.Error, "MUSIC_NO_STAGES", $"Music asset '{ost.name}' has no stages.", AssetDatabase.GetAssetPath(ost)));

                var names = new HashSet<string>();
                var advances = new List<(string from, string to)>();
                for (int i = 0; i < count; i++)
                {
                    var st = stages.GetArrayElementAtIndex(i);
                    string n = st.FindPropertyRelative("name")?.stringValue;
                    if (string.IsNullOrEmpty(n))
                    {
                        issues.Add(new Issue(Severity.Warning, "MUSIC_STAGE_NAME", $"Stage #{i} in '{ost.name}' has no name; the game skips it.", AssetDatabase.GetAssetPath(ost)));
                        continue;
                    }
                    if (!names.Add(n))
                        issues.Add(new Issue(Severity.Warning, "MUSIC_STAGE_NAME", $"Two stages in '{ost.name}' are called '{n}'; the later one wins.", AssetDatabase.GetAssetPath(ost)));
                    var clip = st.FindPropertyRelative("clip")?.objectReferenceValue as AudioClip;
                    if (clip == null)
                        issues.Add(new Issue(Severity.Warning, "MUSIC_STAGE_CLIP", $"Stage '{n}' in '{ost.name}' has no clip; playing it does nothing.", AssetDatabase.GetAssetPath(ost)));
                    else if (!MusicKit.HasGameImport(clip))
                        issues.Add(new Issue(Severity.Warning, "MUSIC_CLIP_IMPORT",
                            $"Music clip '{clip.name}' (stage '{n}') is loaded whole into memory; the game streams its music. {MusicKit.FixImportMenu.Replace("/", " > ")}.", AssetDatabase.GetAssetPath(clip)));
                    if (st.FindPropertyRelative("useSpatialSource")?.boolValue == true && spatial == null)
                        issues.Add(new Issue(Severity.Error, "MUSIC_SPATIAL_MISSING",
                            $"Stage '{n}' plays from the Spatial Source, but '{where}' has none; the stage won't play.", path));
                    string adv = st.FindPropertyRelative("autoAdvanceTo")?.stringValue;
                    if (!string.IsNullOrEmpty(adv)) advances.Add((n, adv));
                }
                foreach (var (from, to) in advances)
                    if (!names.Contains(to))
                        issues.Add(new Issue(Severity.Error, "MUSIC_UNKNOWN_STAGE", $"Stage '{from}' in '{ost.name}' auto-advances to '{to}', which isn't a stage.", AssetDatabase.GetAssetPath(ost)));
                known.UnionWith(names);
            }

            // PlayStage("...") calls from events: on the choreographer itself, or through the scene binder
            foreach (var root in roots)
            foreach (var c in root.GetComponentsInChildren<Component>(true))
            {
                if (c == null || c is Transform) continue;
                var so = new SerializedObject(c);
                var it = so.GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.String || it.name != "m_MethodName") continue;
                    if (it.stringValue != "PlayStage" && it.stringValue != "CallMusicEvent_PlayStage") continue;
                    string call = it.propertyPath.Substring(0, it.propertyPath.Length - ".m_MethodName".Length);
                    var target = so.FindProperty(call + ".m_Target")?.objectReferenceValue;
                    if (it.stringValue == "PlayStage" && (target == null || !type.IsInstanceOfType(target))) continue;
                    string stage = so.FindProperty(call + ".m_Arguments.m_StringArgument")?.stringValue;
                    string where = GetPath(c.transform);
                    if (players.Count == 0)
                        issues.Add(new Issue(Severity.Error, "MUSIC_NO_PLAYER",
                            $"'{where}' plays music stage '{stage}', but the scene has no level music. Blackwood Mod SDK > Sound > Add Level Music.", path));
                    else if (string.IsNullOrEmpty(stage) || !known.Contains(stage))
                        issues.Add(new Issue(Severity.Error, "MUSIC_UNKNOWN_STAGE",
                            $"'{where}' plays music stage '{stage}', which isn't on the level music's stage asset (has: {string.Join(", ", known)}). Stage names are case-sensitive.", path));
                }
            }
        }

        // Game layer masks (BW_GlobalLayersProperties): cover = Level|CoverParkourOnly, enemy sight + camera = Level|SurfaceMesh,
        // shooting includes Default but not CoverParkourOnly. So level geometry belongs on Level, and a cover volume only
        // works over something solid on Level.
        // Baked lights, probe volumes and baked reflection probes only exist in the game as their bake output (stored next
        // to the scene, packed into the mod). Occlusion data is never used: the game culls with the active scene's
        // data only, and mod scenes load on top of the game's host scene.
        static void CheckLighting(GameObject[] roots, string path, List<Issue> issues)
        {
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return;
            var yaml = File.ReadAllText(path);
            bool hasLightingData = Regex.IsMatch(yaml, @"m_LightingDataAsset: \{fileID: \d+, guid: [0-9a-f]{32}") &&
                                   !yaml.Contains("m_LightingDataAsset: {fileID: 20201, guid: 0000000000000000f000000000000000");
            bool hasOcclusion = Regex.IsMatch(yaml, @"m_OcclusionCullingData: \{fileID: \d+, guid: [0-9a-f]{32}");

            var all = roots.SelectMany(r => r.GetComponentsInChildren<Component>(true)).Where(c => c != null).ToList();
            int bakedLights = all.OfType<Light>().Count(l => l.enabled && l.lightmapBakeType != LightmapBakeType.Realtime);
            // static level renderers meant to get lightmaps but without one (65535/65534 = none): never baked, cleared or stale.
            // The scene keeps its LightingData link after a clear, so that alone says nothing.
            bool inScene = roots.Length > 0 && roots[0].scene.IsValid() && roots[0].scene.isLoaded;
            int unlit = !inScene ? 0 : all.OfType<MeshRenderer>().Count(r => r.enabled &&
                (GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ContributeGI) != 0 &&
                r.receiveGI == ReceiveGI.Lightmaps && (r.lightmapIndex < 0 || r.lightmapIndex >= 65534));
            if (bakedLights > 0 && (!hasLightingData || unlit > 0))
                issues.Add(new Issue(Severity.Warning, "LIGHTING_NOT_BAKED",
                    $"{bakedLights} baked/mixed light(s) but the lighting isn't baked" + (unlit > 0 ? $" ({unlit} static renderer(s) have no lightmap)" : "") + ": baked lights give no light in the game and mixed ones " +
                    "lose their baked shadows. Blackwood Mod SDK > Lighting > Bake Lighting.", path));

            // realtime probes render each face with its own camera and HDRP gives every one its own sky copy: up to
            // 128 MB each at High. A dozen of them ran 16 GB PCs out of memory, so the game drops the sky to low for the run.
            int realtimeProbes = all.OfType<UnityEngine.Rendering.HighDefinition.HDProbe>().Count(pr => pr.mode == UnityEngine.Rendering.HighDefinition.ProbeSettings.Mode.Realtime);
            if (realtimeProbes > 0)
                issues.Add(new Issue(Severity.Warning, "REALTIME_REFLECTION_PROBE",
                    $"{realtimeProbes} realtime reflection probe(s): each one costs several sky renders of video memory (gigabytes at High " +
                    "post-processing), so the game lowers sky reflections while your mod runs. Set their Type to Baked and run " +
                    "Blackwood Mod SDK > Lighting > Bake Lighting.", path));

            // one sun per level, like the game's: imported environments often bring their own, which doubles the
            // daylight (or turns a night level into day) and the game's exposure washes everything out.
            // The rig's Sun counts even at night strength (4.5 lux); its Moon (0.5 lux) and dim fill lights don't.
            var suns = all.OfType<Light>().Where(l => l.enabled && l.gameObject.activeInHierarchy && l.type == LightType.Directional &&
                (l.intensity >= SunMinLux || IsRigSun(l))).ToList();
            if (suns.Count > 1)
            {
                var extra = suns.FirstOrDefault(l => !IsRigSun(l)) ?? suns[1];
                issues.Add(new Issue(Severity.Warning, "MULTIPLE_SUNS",
                    $"{suns.Count} suns (the light rig's Sun and directional lights of {SunMinLux:0} lux or more) are on: " + string.Join(", ", suns.Select(l => $"'{GetPath(l.transform)}' {l.intensity:0.#} lux")) +
                    $". The game's levels have one. An extra sun adds its light on top and the game's exposure washes the level out. " +
                    $"Imported environments often bring their own sun: turn off '{GetPath(extra.transform)}' and keep the Sun from GameObject > Blackwood Mod SDK > Lighting > Sun and Moon.", path));
            }

            bool hasProbeVolume = all.Any(c => c.GetType().Name == "ProbeVolume");
            bool apvBaked = all.Any(c => c.GetType().Name == "ProbeVolumePerSceneData");
            if (hasProbeVolume && !apvBaked)
                issues.Add(new Issue(Severity.Warning, "PROBES_NOT_BAKED",
                    "The probe volume has no baked data: moving things (enemies, the player, props) get no bounce light. Bake the lighting.", path));
            // bakes take their sky light from the static lighting sky; without one the probes hold almost no light
            if ((hasProbeVolume || apvBaked) && inScene && !LookKit.HasStaticSky(roots[0].scene))
                issues.Add(new Issue(Severity.Warning, "PROBES_NO_SKY",
                    "The scene has no static lighting sky, so its probe lighting is baked without sky light: in the game the shade comes out " +
                    "nearly black. Blackwood Mod SDK > Lighting > Bake Lighting sets it from the stage look and bakes again.", path));

            // full sun outdoors is past the game's automatic exposure (it stops at EV 14): the level burns out to white
            var daySun = suns.FirstOrDefault(l => l.intensity >= LookKit.DaylightLux);
            bool fixedExposure = all.OfType<UnityEngine.Rendering.Volume>().Any(v => v.enabled && v.gameObject.activeInHierarchy &&
                (LookKit.IsExposureAdjust(v.sharedProfile) || (LookKit.IsGameLook(v.sharedProfile) && LookKit.HasActiveFixedExposure(v.sharedProfile))));
            if (daySun != null && !fixedExposure)
                issues.Add(new Issue(Severity.Warning, "DAYLIGHT_EXPOSURE",
                    $"'{GetPath(daySun.transform)}' is full daylight ({daySun.intensity:0} lux), but the game's automatic exposure stops at EV {LookKit.GameAutoExposureCeiling:0}, " +
                    "a stop short of sunlight: sunlit surfaces burn out to white, colours wash out and skin turns orange. " +
                    $"Blackwood Mod SDK > Lighting > Exposure, about EV {LookKit.DaylightEv}.", path));

            // performance: every renderer and mesh collider costs the game CPU time each frame, whatever its size.
            // Imported city packs often bring tens of thousands of small pieces (Hong Kong Holdout's first cut: 28000
            // renderers, unplayable; 816 after Optimize Level).
            if (inScene)
            {
                int renderers = all.OfType<Renderer>().Count(r => r.enabled && r.gameObject.activeInHierarchy && !(r is ParticleSystemRenderer));
                int meshColliders = all.OfType<MeshCollider>().Count(c => c.enabled && c.gameObject.activeInHierarchy);
                if (renderers > PerfMaxRenderers)
                    issues.Add(new Issue(Severity.Warning, "PERF_RENDERERS",
                        $"{renderers} renderers in the scene (budget about {PerfMaxRenderers}): the game will run slowly however small each one is. " +
                        "Blackwood Mod SDK > Optimize Level removes the ones no player can see and merges the rest.", path));
                if (meshColliders > PerfMaxMeshColliders)
                    issues.Add(new Issue(Severity.Warning, "PERF_COLLIDERS",
                        $"{meshColliders} mesh colliders (budget about {PerfMaxMeshColliders}): physics, bullets and the AI's sight checks slow down. " +
                        "Blackwood Mod SDK > Optimize Level merges them, or give small props no collider.", path));
            }

            var unbakedReflections = all.OfType<ReflectionProbe>().Where(r => r.enabled && r.mode == UnityEngine.Rendering.ReflectionProbeMode.Baked)
                .Where(r =>
                {
                    var hd = r.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == "HDAdditionalReflectionData");
                    var tex = hd != null ? new SerializedObject(hd).FindProperty("m_BakedTexture") : null;
                    return tex != null && tex.objectReferenceValue == null;
                }).ToList();
            if (unbakedReflections.Count > 0)
                issues.Add(new Issue(Severity.Warning, "REFLECTIONS_NOT_BAKED",
                    $"{unbakedReflections.Count} baked reflection probe(s) have no capture (first: '{GetPath(unbakedReflections[0].transform)}'): shiny surfaces " +
                    "reflect nothing useful. Bake the lighting.", path));

            // looks: only the game's stage looks, so the mod looks like the game (ModHost swaps them for the game's own assets)
            var volumes = all.Where(c => c.GetType().Name == "Volume").Cast<UnityEngine.Rendering.Volume>().ToList();
            int volumeLayer = LookKit.VolumeLayer;
            var offLayer = volumes.Where(v => volumeLayer >= 0 && v.gameObject.layer != volumeLayer).ToList();
            if (offLayer.Count > 0)
                issues.Add(new Issue(Severity.Error, "VOLUME_LAYER",
                    $"{offLayer.Count} volume(s) aren't on the {LookKit.VolumeLayerName} layer (first: '{GetPath(offLayer[0].transform)}' on " +
                    $"'{LayerMask.LayerToName(offLayer[0].gameObject.layer)}'). The game's camera only reads volumes on {LookKit.VolumeLayerName}, so the " +
                    "look wouldn't apply in the game (the Scene view reads every layer, so it looks right here). Set the object's layer to " +
                    $"{LookKit.VolumeLayerName}, or pick the look again with Lighting > Stage Look....", path));
            var foreign = volumes.Where(v => v.sharedProfile != null && !LookKit.IsGameLook(v.sharedProfile) && !LookKit.IsExposureAdjust(v.sharedProfile)).ToList();
            foreach (var v in volumes.Where(v => v.sharedProfile == null && v.HasInstantiatedProfile()))
                foreign.Add(v);
            if (foreign.Count > 0)
                issues.Add(new Issue(Severity.Error, "LOOK_NOT_GAME",
                    $"{foreign.Count} volume(s) use a profile that isn't one of the game's stage looks (first: '{GetPath(foreign[0].transform)}'). " +
                    "Mods have to look like the game: use Blackwood Mod SDK > Lighting > Stage Look (and Lighting > Exposure for a level that needs " +
                    "a fixed exposure or stronger baked light).", path));
            foreach (var v in volumes.Where(v => LookKit.IsExposureAdjust(v.sharedProfile)))
            {
                v.sharedProfile.TryGet(out UnityEngine.Rendering.HighDefinition.Exposure ex);
                v.sharedProfile.TryGet(out UnityEngine.Rendering.HighDefinition.IndirectLightingController ilc);
                if (ex != null && ex.fixedExposure.overrideState && (ex.fixedExposure.value < LookKit.MinEv || ex.fixedExposure.value > LookKit.MaxEv))
                    issues.Add(new Issue(Severity.Error, "EXPOSURE_RANGE", $"Exposure {ex.fixedExposure.value} is outside {LookKit.MinEv}..{LookKit.MaxEv} EV. Set it in Lighting > Exposure.", path));
                if (ilc != null && ilc.indirectDiffuseLightingMultiplier.overrideState && ilc.indirectDiffuseLightingMultiplier.value > LookKit.MaxBaked)
                    issues.Add(new Issue(Severity.Error, "EXPOSURE_RANGE", $"Baked light x{ilc.indirectDiffuseLightingMultiplier.value} is more than x{LookKit.MaxBaked}. Set it in Lighting > Exposure.", path));
            }
            if (inScene && !volumes.Any(v => LookKit.IsGameLook(v.sharedProfile)))
                issues.Add(new Issue(Severity.Warning, "NO_STAGE_LOOK",
                    "No stage look: the level renders with only the game's base look, like no level in the game does. " +
                    "Pick one in Blackwood Mod SDK > Lighting > Stage Look.", path));

            // the game makes the mod scene active once loaded, so its occlusion data is used like a single-scene level's
            if (!hasOcclusion && inScene && all.OfType<MeshRenderer>().Count(r => (GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.OccluderStatic) != 0) > 200)
                issues.Add(new Issue(Severity.Info, "NO_OCCLUSION",
                    "Big level without occlusion culling data: bake it (Window > Rendering > Occlusion Culling) so hidden geometry isn't drawn.", path));
        }

        const float SunMinLux = 10f;
        public const int PerfMaxRenderers = 4000, PerfMaxMeshColliders = 3000;

        // the Sun of LookKit's light rig (Lighting/Sun)
        static bool IsRigSun(Light l) =>
            l.name == "Sun" && l.transform.parent != null && l.transform.parent.parent == null && l.transform.parent.name == LightingKit.RootName;

        // a solid counts as the volume's cover only if it fills a real part of it above its base: the floor under a
        // volume touches it too, but hides nobody
        static bool ShieldsVolume(Bounds solid, Bounds volume)
        {
            float overlapX = Mathf.Min(solid.max.x, volume.max.x) - Mathf.Max(solid.min.x, volume.min.x);
            float overlapZ = Mathf.Min(solid.max.z, volume.max.z) - Mathf.Max(solid.min.z, volume.min.z);
            float aboveBase = Mathf.Min(solid.max.y, volume.max.y) - Mathf.Max(solid.min.y, volume.min.y + 0.1f);
            return overlapX > 0.05f && overlapZ > 0.05f && aboveBase > 0.2f;
        }

        static void CheckLevelLayers(GameObject[] roots, string path, List<Issue> issues)
        {
            int level = CoverKit.Layer(CoverKit.LevelLayerName), coverLayer = CoverKit.Layer(CoverKit.CoverLayerName);
            if (level < 0) return;
            var solid = new List<Collider>();
            var onDefault = new List<Collider>();
            var volumes = new List<Collider>();
            foreach (var root in roots)
            foreach (var c in root.GetComponentsInChildren<Collider>(true))
            {
                if (c == null || c.isTrigger) continue;
                // anything that moves or belongs to a game component (spawners, pickups, presets) isn't level geometry
                if (c.attachedRigidbody != null) continue;
                int l = c.gameObject.layer;
                if (l == level) solid.Add(c);
                else if (l == 0) onDefault.Add(c);
                else if (l == coverLayer) volumes.Add(c);
            }

            if (onDefault.Count > 0)
                issues.Add(new Issue(Severity.Warning, "LEVEL_LAYER",
                    $"{onDefault.Count} solid collider(s) are on the Default layer (first: '{GetPath(onDefault[0].transform)}'). The game walks on and shoots " +
                    "Default, but enemies see through it, the camera clips through it and the player can't take cover or vault on it. " +
                    "Put level geometry on the Level layer.", path));

            var untagged = volumes.Where(v => v.tag != CoverKit.CoverTag).ToList();   // tag string, CompareTag errors on an undefined tag
            if (untagged.Count > 0)
                issues.Add(new Issue(Severity.Warning, "COVER_TAG",
                    $"{untagged.Count} collider(s) on {CoverKit.CoverLayerName} aren't tagged {CoverKit.CoverTag} (first: '{GetPath(untagged[0].transform)}'). " +
                    "The player only takes auto cover on tagged colliders.", path));

            // bounds need active colliders in a loaded scene (prefab assets have none); inactive ones are skipped, not guessed at
            bool inScene = roots.Length > 0 && roots[0].scene.IsValid();
            var floating = !inScene ? new List<Collider>() : volumes.Where(v => v.enabled && v.gameObject.activeInHierarchy &&
                                              !solid.Any(s => s.enabled && s.gameObject.activeInHierarchy && ShieldsVolume(s.bounds, v.bounds))).ToList();
            if (floating.Count > 0)
                issues.Add(new Issue(Severity.Warning, "COVER_NOT_SOLID",
                    $"{floating.Count} cover volume(s) don't overlap anything solid on the Level layer (first: '{GetPath(floating[0].transform)}'). " +
                    $"{CoverKit.CoverLayerName} doesn't stop bullets or enemy sight: the player would hide behind nothing. Put the volume over a prop on Level.", path));

            bool hasEncounter = roots.Any(r => r.GetComponentsInChildren<Component>(true).Any(c => c != null && c.GetType().Name == "bw_Encounter_Coordinator"));
            bool hasCover = roots.Any(r => r.GetComponentsInChildren<Collider>(true).Any(c => c.tag == CoverKit.CoverTag));
            if (hasEncounter && !hasCover)
                issues.Add(new Issue(Severity.Info, "NO_PLAYER_COVER",
                    "The level has encounters but nothing tagged for player cover. Select your cover props and use " +
                    CoverKit.FitMenu.Replace("/", " > ") + ".", path));
        }

        // Enemies take cover only from posts inside their hardpoint zone; the game's test is an upright cylinder,
        // radius = lossyScale.x / 2, height = lossyScale.y centred on the zone.
        static bool InZone(Transform zone, Vector3 p)
        {
            var local = Quaternion.Inverse(zone.rotation) * (p - zone.position);
            var s = zone.lossyScale;
            if (local.y < -s.y / 2f || local.y > s.y / 2f) return false;
            return new Vector2(local.x, local.z).sqrMagnitude <= (0.5f * s.x) * (0.5f * s.x);
        }

        static void CheckHardpoints(GameObject[] roots, string path, List<Issue> issues)
        {
            var zones = new List<Component>();
            var posts = new List<Component>();
            foreach (var root in roots)
            foreach (var c in root.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                var n = c.GetType().Name;
                if (n == "bw_HardpointZone") zones.Add(c);
                else if (n == "bw_PostComponent") posts.Add(c);
            }

            // enemies use a cover post's forward (blue axis) for which side the cover is on: something solid has to be
            // right in front of it at chest height (the Wave Subway audit rule: hit within 1.6 m at 0.5 m)
            if (posts.Count > 0 && roots.Length > 0 && roots[0].scene.IsValid())
            {
                Physics.SyncTransforms();
                int solidMask = (1 << CoverKit.Layer(CoverKit.LevelLayerName)) | 1;   // Level, plus Default (flagged separately)
                var blind = posts.Where(p => p.gameObject.activeInHierarchy && new SerializedObject(p).FindProperty("postType")?.intValue == 0 &&
                                             !Physics.Raycast(p.transform.position + Vector3.up * 0.5f, p.transform.forward, 1.6f, solidMask, QueryTriggerInteraction.Ignore)).ToList();
                if (blind.Count > 0)
                    issues.Add(new Issue(Severity.Warning, "POST_FACING",
                        $"{blind.Count} cover post(s) have nothing solid within 1.6 m in front of them (first: '{GetPath(blind[0].transform)}'). " +
                        "A cover post's blue axis must point at the cover, or enemies crouch in the open.", path));
            }
            if (zones.Count == 0 || posts.Count == 0) return;

            var outside = posts.Where(p => !zones.Any(z => InZone(z.transform, p.transform.position))).ToList();
            if (outside.Count > 0)
                issues.Add(new Issue(Severity.Warning, "POST_NO_ZONE",
                    $"{outside.Count} of {posts.Count} post(s) are outside every hardpoint zone, enemies never use them (first: '{GetPath(outside[0].transform)}'). " +
                    "Grow or add a zone over them (the Wave Kit refits a single zone when you Generate).", path));

            foreach (var z in zones)
            {
                int cover = posts.Count(p => InZone(z.transform, p.transform.position) && new SerializedObject(p).FindProperty("postType")?.intValue == 0);
                if (cover == 0)
                    issues.Add(new Issue(Severity.Warning, "ZONE_NO_COVER",
                        $"Hardpoint zone '{GetPath(z.transform)}' has no cover posts inside it. Enemies sent there have no cover to take and stand still.", path));
            }
        }

        // Enemies collide with Default, Ignore Raycast, Level, CoverParkourOnly and StairCollider. A NavMesh baked from fewer
        // layers (or from render meshes) runs through boxes and cover, and one over a low cover volume (a rubbish pile)
        // sends enemies at something their capsule can't climb: they push into it and stay there.
        static void CheckNavMesh(GameObject[] roots, string path, List<Issue> issues)
        {
            string fix = NavKit.BakeMenu.Replace("/", " > ");
            foreach (var s in roots.SelectMany(r => r.GetComponentsInChildren<Unity.AI.Navigation.NavMeshSurface>(true)))
            {
                var problem = NavKit.SurfaceProblem(s);
                if (problem != null)
                    issues.Add(new Issue(Severity.Warning, "NAV_LAYERS",
                        $"NavMesh Surface '{GetPath(s.transform)}' {problem}, but enemies collide with {string.Join(", ", NavKit.BakeLayerNames)}: " +
                        $"they'd be sent through things and get stuck. Fix: {fix}", path));
            }
            var open = roots.SelectMany(r => r.GetComponentsInChildren<BoxCollider>(true)).Where(NavKit.IsCoverVolume).Where(b => !NavKit.IsBlocked(b)).ToList();
            if (open.Count > 0)
                issues.Add(new Issue(Severity.Warning, "NAV_COVER",
                    $"{open.Count} cover volume(s) don't keep the NavMesh off them (first: '{GetPath(open[0].transform)}'). Low ones (piles, crates) get " +
                    $"NavMesh on top that enemies can't climb, so they get stuck against them. Fix: {fix}", path));
        }

        static readonly HashSet<string> CutsceneErrors = new HashSet<string> { "CUTSCENE_NO_TIMELINE", "CUTSCENE_CAMERA", "CUTSCENE_ENEMIES_STUCK", "CUTSCENE_DELETED" };

        static void CheckCutscenes(GameObject[] roots, string path, List<Issue> issues)
        {
            // cutscenes live in scenes: prefab assets (no valid scene) have none to check
            if (roots.Length == 0 || !roots[0].scene.IsValid()) return;
            foreach (var (code, message, _) in CutsceneKit.Check(roots[0].scene))
                issues.Add(new Issue(CutsceneErrors.Contains(code) ? Severity.Error : Severity.Warning, code, message, path));
        }

        // Asset-store buildings are often single-sided shells: where a wall's back faces the sun it drops out of the shadow
        // map and lets sunlight onto the street behind it (bright patches on the ground in the shade). Two-sided shadows fix it.
        static void CheckShadows(GameObject[] roots, string path, List<Issue> issues)
        {
            if (!roots.SelectMany(r => r.GetComponentsInChildren<Light>(true)).Any(l => l.type == LightType.Directional && l.shadows != LightShadows.None)) return;
            var renderers = roots.SelectMany(r => r.GetComponentsInChildren<MeshRenderer>(true)).ToList();
            int one = renderers.Count(r => r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.On);
            if (one > 0 && !renderers.Any(r => r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.TwoSided))
                issues.Add(new Issue(Severity.Info, "SHADOWS_ONE_SIDED",
                    $"{one} renderer(s) cast one-sided shadows. If the sun leaks through walls (bright patches in the shade), the walls are single-sided: " +
                    $"{LightingKit.TwoSidedMenu.Replace("/", " > ")}.", path));
        }

        static void CheckGameObjects(GameObject[] roots, string path, SdkInfo info, List<Issue> issues, Dictionary<UnityEngine.Object, string> presets)
        {
            var reportedCore = new HashSet<string>();
            int poolTypes = info.enemyPoolTypes != null ? info.enemyPoolTypes.Length : 0;
            CheckShaders(roots, path, issues);
            CheckSound(roots, path, issues);
            CheckMusic(roots, path, issues);
            CheckWeaponPickups(roots, path, info, issues);
            CheckGamePrefabs(roots, path, issues);
            CheckHardpoints(roots, path, issues);
            CheckLevelLayers(roots, path, issues);
            CheckLighting(roots, path, issues);
            CheckShadows(roots, path, issues);
            CheckNavMesh(roots, path, issues);
            CheckCutscenes(roots, path, issues);
            CheckSteamAudio(roots, path, issues);

            foreach (var root in roots)
            foreach (var c in root.GetComponentsInChildren<Component>(true))
            {
                if (c == null || c is Transform) continue;
                string typeName = c.GetType().Name;
                string where = GetPath(c.transform);

                if (CoreTypes.Contains(typeName) && reportedCore.Add(typeName))
                    issues.Add(new Issue(Severity.Error, "CORE_IN_MOD",
                        $"'{where}' has {typeName}. The game provides that when it runs your mod; remove it from the mod.", path));

                string ns = c.GetType().Namespace;
                if ((GameOnlyTypes.Contains(typeName) || (ns != null && ns.StartsWith(GameOnlyNamespace, StringComparison.Ordinal)))
                    && reportedCore.Add(typeName))
                    issues.Add(new Issue(Severity.Error, "GAME_ONLY",
                        $"'{where}' has {typeName}, which touches the player's progress, Steam or the game's menus. Mods can't use it (the game won't load a map with it); remove it.", path));

                if (typeName == "BW_Spawner_PooledEnemy")
                {
                    var so = new SerializedObject(c);
                    var idx = so.FindProperty("_bindEnemyPoolType");
                    if (idx != null && poolTypes > 0 && (idx.intValue < 0 || idx.intValue >= poolTypes))
                        issues.Add(new Issue(Severity.Error, "POOL_TYPE",
                            $"Spawner '{where}' uses enemy pool type {idx.intValue}; the game has 0-{poolTypes - 1} ({string.Join(", ", info.enemyPoolTypes.Select((n, i) => i + "=" + n))}).", path));

                    var preset = so.FindProperty("_SpawnEnemyProperty");
                    if (preset != null && preset.objectReferenceValue == null)
                        issues.Add(new Issue(Severity.Warning, "SPAWN_NO_ENEMY", $"Spawner '{where}' has no enemy preset (_SpawnEnemyProperty).", path));
                    else if (preset != null && !presets.ContainsKey(preset.objectReferenceValue))
                        presets[preset.objectReferenceValue] = AssetDatabase.GetAssetPath(preset.objectReferenceValue);
                }

                CheckEvents(c, where, path, issues);

                if (typeName == "bw_PostLibrary")
                {
                    var all = new SerializedObject(c).FindProperty("_AllPosts");
                    int gone = 0;
                    for (int i = 0; all != null && i < all.arraySize; i++) if (all.GetArrayElementAtIndex(i).objectReferenceValue == null) gone++;
                    if (gone > 0)
                        issues.Add(new Issue(Severity.Error, "POSTS_MISSING",
                            $"Post Library '{where}' still lists {gone} post(s) that were deleted. The game's encounter coordinator throws on them, so enemies never " +
                            $"get a post and stay where they spawned. Fix: {WaveKit.RefreshPostsMenu.Replace("/", " > ")}", path));
                }

                if (typeName == "bw_Encounter_Coordinator")
                {
                    var selector = Type.GetType("JW_PostSelectorComponent, Assembly-CSharp");
                    if (selector != null && c.GetComponent(selector) == null)
                        issues.Add(new Issue(Severity.Error, "ENCOUNTER_SETUP",
                            $"Encounter '{where}' has no JW_PostSelectorComponent next to its coordinator; it errors as soon as enemies look for cover. " +
                            "Add the component, or build encounters with Create > Encounter Kit.", path));
                    CheckWaveCapacity(c, where, path, info, issues);
                }
            }
        }

        // One encounter coordinator = one wave. Worst case every spawner in it is alive at the same time.
        // Dead bodies (and the weapon/melee item they still hold) go back to the pools when the next encounter
        // starts (ResetEnemyPoolOnEncounter, on by default) or on a 7-45 s timer, so the count is per wave.
        // Weapon pickups (BW_Spawner_PooledWeapon) take their gun from the same pool as the enemies' and keep it for the
        // whole run (lying there or in the player's hands), so they add to every wave's count of that weapon.
        static void CheckWeaponPickups(GameObject[] roots, string path, SdkInfo info, List<Issue> issues)
        {
            var type = PickupKit.PickupType;
            if (type == null) return;
            var pickups = roots.SelectMany(r => r.GetComponentsInChildren(type, true)).Where(c => c != null).ToList();
            if (pickups.Count == 0) return;
            var names = info.weaponNames ?? new string[0];

            var count = new Dictionary<string, int>();
            foreach (var p in pickups)
            {
                string where = GetPath(p.transform);
                var so = new SerializedObject(p);
                string w = so.FindProperty("PoolableWeapon")?.stringValue;
                if (string.IsNullOrEmpty(w) || (names.Length > 0 && !names.Contains(w)))
                {
                    issues.Add(new Issue(Severity.Error, "PICKUP_WEAPON",
                        $"Weapon pickup '{where}' asks for '{w}', which isn't one of the game's weapons ({string.Join(", ", names)}); nothing appears. " +
                        $"Fix it with {PickupKit.SetMenu.Replace("/", " > ")}", path));
                    continue;
                }
                if (so.FindProperty("_SpawnWeaponModConfig")?.objectReferenceValue != null)
                    issues.Add(new Issue(Severity.Error, "PICKUP_ATTACHMENTS",
                        $"Weapon pickup '{where}' has a weapon mod config. Pickups can't carry attachments; clear it and the gun comes with its default setup (a fitted gun can be set in Mod Rules > Attachments for the starting loadout).", path));
                count[w] = count.TryGetValue(w, out var n) ? n + 1 : 1;
            }

            if (info.weaponMax == null || info.weaponMax.Length != names.Length) return;
            var coordType = Type.GetType("bw_Encounter_Coordinator, Assembly-CSharp");
            var waves = coordType == null ? new List<Component>() : roots.SelectMany(r => r.GetComponentsInChildren(coordType, true)).Where(c => c != null).ToList();
            foreach (var kv in count)
            {
                int idx = Array.IndexOf(names, kv.Key);
                int max = info.weaponMax[idx];
                int worstWave = 0;
                string worstName = null;
                foreach (var c in waves)
                {
                    WaveWeaponCounts(c).TryGetValue(kv.Key, out int inWave);
                    if (inWave > worstWave) { worstWave = inWave; worstName = c.name; }
                }
                if (kv.Value + worstWave > max)
                    issues.Add(new Issue(Severity.Error, "PICKUP_WEAPON_CAP",
                        $"{kv.Value} '{kv.Key}' pickup(s)" + (worstWave > 0 ? $" plus {worstWave} enemies holding one in '{worstName}'" : "") +
                        $" need more than the game's pool has ({max}). Pickups keep theirs for the whole run, so the rest of the enemies spawn " +
                        "unarmed or a pickup doesn't appear. Use another weapon for some of them.", path));
            }
        }

        static Dictionary<string, int> WaveWeaponCounts(Component coordinator)
        {
            var weapons = new Dictionary<string, int>();
            var list = new SerializedObject(coordinator).FindProperty("pooledEnemies");
            if (list == null || !list.isArray) return weapons;
            for (int i = 0; i < list.arraySize; i++)
            {
                var spawner = list.GetArrayElementAtIndex(i).objectReferenceValue;
                var preset = spawner == null ? null : new SerializedObject(spawner).FindProperty("_SpawnEnemyProperty")?.objectReferenceValue;
                string w = preset == null ? null : new SerializedObject(preset).FindProperty("PoolableWeapon")?.stringValue;
                if (!string.IsNullOrEmpty(w)) weapons[w] = weapons.TryGetValue(w, out var n) ? n + 1 : 1;
            }
            return weapons;
        }

        static void CheckWaveCapacity(Component coordinator, string where, string path, SdkInfo info, List<Issue> issues)
        {
            bool haveEnemy = info.enemyPoolInitial != null && info.enemyPoolInitial.Length == (info.enemyPoolTypes?.Length ?? -1);
            bool haveWeapon = info.weaponMax != null && info.weaponMax.Length == (info.weaponNames?.Length ?? -1)
                              && info.weaponInitial != null && info.weaponInitial.Length == info.weaponMax.Length;
            bool haveMelee = info.meleeMax != null && info.meleeMax.Length == (info.meleeItemNames?.Length ?? -1)
                             && info.meleeInitial != null && info.meleeInitial.Length == info.meleeMax.Length;
            if (!haveEnemy && !haveWeapon && !haveMelee) return;

            var so = new SerializedObject(coordinator);
            var list = so.FindProperty("pooledEnemies");
            if (list == null || !list.isArray || list.arraySize == 0) return;

            var bodies = new Dictionary<int, int>();
            var weapons = new Dictionary<string, int>();
            var melee = new Dictionary<string, int>();
            for (int i = 0; i < list.arraySize; i++)
            {
                var spawner = list.GetArrayElementAtIndex(i).objectReferenceValue;
                if (spawner == null) continue;
                var sso = new SerializedObject(spawner);

                var type = sso.FindProperty("_bindEnemyPoolType");
                int t = type != null ? type.intValue : 0;
                bodies[t] = bodies.TryGetValue(t, out var nb) ? nb + 1 : 1;

                var preset = sso.FindProperty("_SpawnEnemyProperty")?.objectReferenceValue;
                if (preset == null) continue;
                var pso = new SerializedObject(preset);
                string w = pso.FindProperty("PoolableWeapon")?.stringValue;
                string m = pso.FindProperty("PoolableMeleeItem")?.stringValue;
                if (!string.IsNullOrEmpty(w)) weapons[w] = weapons.TryGetValue(w, out var nw) ? nw + 1 : 1;
                if (!string.IsNullOrEmpty(m)) melee[m] = melee.TryGetValue(m, out var nm) ? nm + 1 : 1;
            }

            var hitches = new List<string>();

            if (haveEnemy)
                foreach (var kv in bodies)
                {
                    if (kv.Key < 0 || kv.Key >= info.enemyPoolInitial.Length) continue;   // POOL_TYPE already reported
                    int warm = info.enemyPoolInitial[kv.Key];
                    if (kv.Value > warm) hitches.Add($"{kv.Value} '{info.enemyPoolTypes[kv.Key]}' enemies (pool warms up {warm})");
                }

            if (haveWeapon)
                foreach (var kv in weapons)
                {
                    int idx = Array.IndexOf(info.weaponNames, kv.Key);
                    if (idx < 0) continue;   // POOL_WEAPON already reported
                    if (kv.Value > info.weaponMax[idx])
                        issues.Add(new Issue(Severity.Error, "POOL_WEAPON_CAP",
                            $"Wave '{where}' can have {kv.Value} enemies holding '{kv.Key}' at once, but the game's pool caps that weapon at {info.weaponMax[idx]} " +
                            $"(the player's own weapons count too). The rest spawn unarmed. Mix in other weapons or split the wave.", path));
                    else if (kv.Value > info.weaponInitial[idx])
                        hitches.Add($"{kv.Value} x '{kv.Key}' (pool warms up {info.weaponInitial[idx]})");
                }

            if (haveMelee)
                foreach (var kv in melee)
                {
                    int idx = Array.IndexOf(info.meleeItemNames, kv.Key);
                    if (idx < 0) continue;   // POOL_MELEE already reported
                    if (kv.Value > info.meleeMax[idx])
                        issues.Add(new Issue(Severity.Error, "POOL_MELEE_CAP",
                            $"Wave '{where}' can have {kv.Value} enemies with melee item '{kv.Key}' at once, but the game's pool caps it at {info.meleeMax[idx]}. " +
                            "The rest spawn without it. Mix in other items or split the wave.", path));
                    else if (kv.Value > info.meleeInitial[idx])
                        hitches.Add($"{kv.Value} x '{kv.Key}' (pool warms up {info.meleeInitial[idx]})");
                }

            if (hitches.Count > 0)
                issues.Add(new Issue(Severity.Warning, "POOL_PREWARM",
                    $"Wave '{where}' can need more than the game keeps ready: {string.Join(", ", hitches)}. " +
                    "The extras are created mid-fight, which can hitch. Fine for a few; consider smaller or staggered waves.", path));

            var reset = so.FindProperty("ResetEnemyPoolOnEncounter");
            if (reset != null && !reset.boolValue)
                issues.Add(new Issue(Severity.Info, "POOL_CARRYOVER",
                    $"Wave '{where}' has ResetEnemyPoolOnEncounter off: bodies (and their weapons) from the wave before stay out of the pool for up to 45 s, " +
                    "so the counts above can be higher in practice.", path));
        }

        static void CheckEvents(Component c, string where, string path, List<Issue> issues)
        {
            var so = new SerializedObject(c);
            var it = so.GetIterator();
            while (it.Next(true))
            {
                if (it.propertyType != SerializedPropertyType.String || it.name != "m_MethodName" || string.IsNullOrEmpty(it.stringValue)) continue;

                string call = it.propertyPath.Substring(0, it.propertyPath.Length - ".m_MethodName".Length);
                var target = so.FindProperty(call + ".m_Target");
                var typeProp = so.FindProperty(call + ".m_TargetAssemblyTypeName");
                string targetType = typeProp != null ? (typeProp.stringValue ?? "").Split(',')[0].Trim() : "";
                if (target != null && target.objectReferenceValue != null) targetType = target.objectReferenceValue.GetType().Name;
                string key = targetType + "." + it.stringValue;

                if (SceneLoadCalls.Contains(key))
                {
                    issues.Add(new Issue(Severity.Error, "LEAVES_RUN",
                        $"'{where}' calls {key}. Mods can't load scenes; end the run with BW_MissionCoordinator.Call_OnMissionEnd or Call_ForfeitToHub.", path));
                }
                else if (target != null && target.objectReferenceValue == null)
                {
                    if (CoreRelays.TryGetValue(key, out var relay))
                        issues.Add(new Issue(Severity.Error, "CORE_TARGET",
                            $"'{where}' calls {key}, but the game's core isn't in your scene. Call {relay} on your mission coordinator instead.", path));
                    else
                        issues.Add(new Issue(Severity.Warning, "EVENT_NO_TARGET",
                            $"'{where}' has an event call to {key} with no target object; it will do nothing.", path));
                }
            }
        }

        static void CheckEnemyPresets(Dictionary<UnityEngine.Object, string> presets, SdkInfo info, List<Issue> issues)
        {
            var weapons = new HashSet<string>(info.weaponNames ?? new string[0]);
            var melee = new HashSet<string>(info.meleeItemNames ?? new string[0]);

            foreach (var kv in presets)
            {
                if (kv.Key == null) continue;
                var so = new SerializedObject(kv.Key);
                var w = so.FindProperty("PoolableWeapon");
                var m = so.FindProperty("PoolableMeleeItem");

                if (w != null && weapons.Count > 0 && !string.IsNullOrEmpty(w.stringValue) && !weapons.Contains(w.stringValue))
                    issues.Add(new Issue(Severity.Error, "POOL_WEAPON",
                        $"Enemy preset '{kv.Key.name}' uses weapon '{w.stringValue}', which the game's weapon pool doesn't have. Valid: {string.Join(", ", weapons.OrderBy(x => x))}.", kv.Value));

                if (m != null && melee.Count > 0 && !string.IsNullOrEmpty(m.stringValue) && !melee.Contains(m.stringValue))
                    issues.Add(new Issue(Severity.Error, "POOL_MELEE",
                        $"Enemy preset '{kv.Key.name}' uses melee item '{m.stringValue}', which the game's melee pool doesn't have. Valid: {string.Join(", ", melee.OrderBy(x => x))}.", kv.Value));
            }
        }

        static string GetPath(Transform t)
        {
            var s = t.name;
            while (t.parent != null) { t = t.parent; s = t.name + "/" + s; }
            return s;
        }

        // the card image: the game reads PNG/JPG straight from the file, the Workshop takes 1 MB at most
        static void CheckPreview(ModDefinition def, string root, string defPath, List<Issue> issues)
        {
            void Add(Severity s, string code, string msg, string path = null) => issues.Add(new Issue(s, code, msg, path));
            if (def.previewImage == null)
            {
                Add(Severity.Info, "NO_PREVIEW", "No preview image: the game and the Workshop show a placeholder card.", defPath);
                return;
            }
            var p = AssetDatabase.GetAssetPath(def.previewImage);
            var ext = Path.GetExtension(p).ToLowerInvariant();
            if (ext != ".png" && ext != ".jpg" && ext != ".jpeg")
                Add(Severity.Warning, "PREVIEW_FORMAT", $"The preview image is {ext}; use a PNG or JPG file, or the mod gets no card image.", p);
            else if (File.Exists(p) && new FileInfo(p).Length > 1024 * 1024)
                Add(Severity.Warning, "PREVIEW_TOO_BIG", $"The preview image is {new FileInfo(p).Length / 1024} KB; the Steam Workshop takes 1024 KB at most. " +
                    "Save it smaller (a 16:9 JPG works well).", p);
            if (!string.IsNullOrEmpty(root) && p.StartsWith(root + "/", StringComparison.Ordinal))
                Add(Severity.Warning, "PREVIEW_IN_MOD", "The preview image is inside the mod folder, so it's also packed into the mod. Move it outside the folder.", p);
        }

        public static bool HasErrors(IEnumerable<Issue> issues) => issues.Any(i => i.severity == Severity.Error);

        public static bool IsValidId(string id) => id != null && IdRx.IsMatch(id);

        static string MajorMinor(string v)
        {
            var parts = (v ?? "").Split('.');
            return parts.Length >= 2 ? parts[0] + "." + parts[1] : v;
        }
    }
}
