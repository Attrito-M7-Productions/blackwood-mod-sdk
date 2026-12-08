using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// What the Wave Kit builds from. Stored on the <see cref="ModDefinition"/> (editor-only, never put into the
    /// built mod), so re-opening the window shows the last settings and Generate can be run again after edits.
    /// </summary>
    [Serializable]
    public class WaveKitSettings
    {
        [Serializable]
        public class EnemyType
        {
            public string name = "Pistol";
            [Tooltip("Index into the game's enemy pool (body / outfit set).")]
            public int bodyType;
            [Tooltip("Weapon pool name; empty = unarmed.")]
            public string weapon = "Pistol";
            [Tooltip("Melee pool name; empty = none.")]
            public string melee = "";
        }

        [Serializable]
        public class Wave
        {
            [Tooltip("How many of each enemy type, same order as the enemy types.")]
            public List<int> counts = new List<int>();
            [Tooltip("Level music stage to play when this wave starts (Sound > Add Level Music); empty = keep what's playing.")]
            public string music = "";

            // things that happen to the player when this wave starts (BW_WaveActions)
            [Tooltip("Weapon pool name handed to the player when the wave starts; empty = none.")]
            public string giveWeapon = "";
            [Tooltip("Switch to the given weapon (off = it goes in its holster).")]
            public bool giveWeaponInHand = true;
            [Tooltip("Melee pool name handed to the player when the wave starts; empty = none.")]
            public string giveMelee = "";
            [Tooltip("Fill the player's reserve ammo when the wave starts.")]
            public bool refillAmmo;
            [Tooltip("Raise the player's health to at least this when the wave starts; -1 = the kit's health top-up.")]
            public int healTo = -1;
            [Tooltip("Give the player full armor of this amount when the wave starts; -1 = leave it.")]
            public int armor = -1;

            public int Total => counts.Sum();
            public bool HasActions => !string.IsNullOrEmpty(giveWeapon) || !string.IsNullOrEmpty(giveMelee) || refillAmmo || healTo >= 0 || armor >= 0;
        }

        public List<EnemyType> enemyTypes = new List<EnemyType>();
        public List<Wave> waves = new List<Wave>();

        [Tooltip("On: the last wave starts again every time it is cleared, until the player dies. Off: clearing it ends the run.")]
        public bool lastWaveRepeats = true;

        [Tooltip("Endless last wave: enemies added each time it repeats (0 = the same wave every time).")]
        [Range(0, 10)] public int extraPerRepeat = 2;
        [Tooltip("Endless last wave: the most enemies it grows to.")]
        [Range(1, 60)] public int maxEnemies = 20;
        [Tooltip("Endless last wave: each repeat, enemies take this much less damage (0.05 = 5% less). 0 = off.")]
        [Range(0f, 0.5f)] public float toughnessPerRepeat = 0f;
        [Tooltip("Endless last wave: the least damage enemies take after toughening (0.5 = half).")]
        [Range(0.1f, 1f)] public float minDamageTaken = 0.5f;
        [Tooltip("Endless last wave: run its wave actions again every time it repeats (off = only when it first starts).")]
        public bool actionsOnRepeat = true;
        [Tooltip("Endless last wave: enemies push harder every repeat. Flanking turns on, flankers move in sooner and closer, more enemies attack and fewer camp. Needs game version with BW_WaveEscalation.rampPressure; older games ignore it.")]
        public bool rampPressure = false;

        [Tooltip("Before every wave after the first, top the player's health up to at least this much (0 = off).")]
        [Range(0, 100)] public float healthTopUp = 45f;

        [Tooltip("Hidden and far spawn points go first; ones the player can see or stands close to wait (count is kept).")]
        public bool staggerSpawns = true;
        [Range(2f, 40f)] public float staggerCloseDistance = 15f;

        public bool IsEmpty => waves.Count == 0 || enemyTypes.Count == 0;

        /// <summary>A starting point: two enemy types, waves of 4 / 6 / 8 / 10 / 12, last one repeating.</summary>
        public static WaveKitSettings Default(SdkInfo info)
        {
            var s = new WaveKitSettings();
            string Pick(params string[] wanted)
            {
                var names = info?.weaponNames ?? new string[0];
                foreach (var w in wanted) if (names.Contains(w)) return w;
                return names.Length > 0 ? names[0] : wanted[0];
            }
            s.enemyTypes.Add(new EnemyType { name = "Pistol", weapon = Pick("Pistol") });
            s.enemyTypes.Add(new EnemyType { name = "Rifle", weapon = Pick("Rifle", "RifleBM") });
            for (int i = 0; i < 5; i++)
                s.waves.Add(new Wave { counts = new List<int> { 3 + i, 1 + i } });
            return s;
        }

        /// <summary>Keeps every wave's count list the same length as the enemy type list.</summary>
        public void Normalize()
        {
            foreach (var w in waves)
            {
                while (w.counts.Count < enemyTypes.Count) w.counts.Add(0);
                if (w.counts.Count > enemyTypes.Count) w.counts.RemoveRange(enemyTypes.Count, w.counts.Count - enemyTypes.Count);
            }
            extraPerRepeat = Mathf.Clamp(extraPerRepeat, 0, 10);
            maxEnemies = Mathf.Clamp(maxEnemies, 1, 60);
            toughnessPerRepeat = Mathf.Clamp(toughnessPerRepeat, 0f, 0.5f);
            minDamageTaken = Mathf.Clamp(minDamageTaken, 0.1f, 1f);
        }

        /// <summary>How many enemies the endless last wave reaches (its own size when it doesn't grow).</summary>
        public int EndlessMax => waves.Count == 0 ? 0 : !lastWaveRepeats || extraPerRepeat == 0 ? waves[waves.Count - 1].Total : Mathf.Max(maxEnemies, waves[waves.Count - 1].Total);
    }

    /// <summary>
    /// Builds a wave-mode level from <see cref="WaveKitSettings"/>, the way the game's own wave levels are wired:
    /// one mission stage per wave (stage enter turns its wave on and sets the round number), one encounter coordinator
    /// per wave (clearing it switches to the next stage), shared post library + hardpoints, enemy presets as assets.
    /// Everything it makes lives under objects it owns, so Generate can be run again: it replaces its previous output.
    /// </summary>
    public static class WaveKit
    {
        public const string WavesRootName = "EncounterWaveCollection";
        public const string GlobalSetupName = "Encounter_GlobalSetup";
        public const string SpawnPointsName = "Wave Spawn Points";
        public const string PlayerStartName = "Player Start";
        public const string MissionName = "Mission";

        static Type T(string name) => Type.GetType(name + ", Assembly-CSharp");

        static readonly string[] Needed =
        {
            "bw_Encounter_Coordinator", "JW_PostSelectorComponent", "BW_Spawner_PooledEnemy", "bw_PostLibrary", "bw_PostComponent",
            "bw_HardpointCoordinator", "bw_HardpointZone", "BW_MissionCoordinator", "BW_MissionStageProperties", "BW_MissionDefinition",
            "Poolable_EnemyProperties"
        };

        public static List<string> MissingTypes() => Needed.Where(n => T(n) == null).ToList();

        // ------------------------------------------------------------------ scene markers

        [MenuItem("GameObject/Blackwood Mod SDK/Wave Spawn Point", false, 14)]
        static void SpawnPointMenu(MenuCommand c)
        {
            var root = FindOrCreateRoot(SpawnPointsName);
            var go = new GameObject("Spawn Point (" + root.transform.childCount + ")");
            Undo.RegisterCreatedObjectUndo(go, "Create Spawn Point");
            go.transform.SetParent(root.transform, false);
            go.transform.position = SceneViewPivot();
            Selection.activeGameObject = go;
        }

        [MenuItem("GameObject/Blackwood Mod SDK/Player Start", false, 15)]
        static void PlayerStartMenu(MenuCommand c)
        {
            var go = FindRoot(PlayerStartName);
            if (go == null)
            {
                go = new GameObject(PlayerStartName);
                Undo.RegisterCreatedObjectUndo(go, "Create Player Start");
                go.transform.position = SceneViewPivot();
            }
            Selection.activeGameObject = go;
        }

        public static GameObject FindRoot(string name) =>
            SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(r => r.name == name);

        static GameObject FindOrCreateRoot(string name)
        {
            var go = FindRoot(name);
            if (go != null) return go;
            go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            return go;
        }

        static Vector3 SceneViewPivot()
        {
            var sv = SceneView.lastActiveSceneView;
            return sv != null ? sv.pivot : Vector3.zero;
        }

        public static Transform PlayerStart() => FindRoot(PlayerStartName)?.transform;

        public static List<Transform> SpawnPoints()
        {
            var root = FindRoot(SpawnPointsName);
            var list = new List<Transform>();
            if (root != null) foreach (Transform t in root.transform) if (t.gameObject.activeInHierarchy) list.Add(t);
            return list;
        }

        /// <summary>Four spawn points on a circle around the player start, as a starting point to drag into place.</summary>
        public static void CreateSampleSpawnPoints(float radius = 20f)
        {
            var root = FindOrCreateRoot(SpawnPointsName);
            var start = PlayerStart() != null ? PlayerStart().position : SceneViewPivot();
            for (int i = 0; i < 4; i++)
            {
                var go = new GameObject("Spawn Point (" + root.transform.childCount + ")");
                Undo.RegisterCreatedObjectUndo(go, "Create Spawn Point");
                go.transform.SetParent(root.transform, false);
                float a = i * Mathf.PI * 0.5f + Mathf.PI * 0.25f;
                go.transform.position = Ground(start + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius);
            }
        }

        // ------------------------------------------------------------------ checks (shown live in the window)

        public sealed class Check
        {
            public MessageType type;
            public string text;
            public Check(MessageType t, string s) { type = t; text = s; }
        }

        public static List<Check> Preview(WaveKitSettings s, SdkInfo info)
        {
            var list = new List<Check>();
            if (s.enemyTypes.Count == 0) list.Add(new Check(MessageType.Error, "Add at least one enemy type."));
            if (s.waves.Count == 0) list.Add(new Check(MessageType.Error, "Add at least one wave."));

            int bodies = info.enemyPoolTypes?.Length ?? 0;
            var weapons = info.weaponNames ?? new string[0];
            var melee = info.meleeItemNames ?? new string[0];
            foreach (var e in s.enemyTypes)
            {
                if (bodies > 0 && (e.bodyType < 0 || e.bodyType >= bodies))
                    list.Add(new Check(MessageType.Error, $"Enemy type '{e.name}' uses body {e.bodyType}; the game has 0-{bodies - 1}."));
                if (weapons.Length > 0 && !string.IsNullOrEmpty(e.weapon) && !weapons.Contains(e.weapon))
                    list.Add(new Check(MessageType.Error, $"Enemy type '{e.name}' uses weapon '{e.weapon}', which the game's pool doesn't have."));
                if (melee.Length > 0 && !string.IsNullOrEmpty(e.melee) && !melee.Contains(e.melee))
                    list.Add(new Check(MessageType.Error, $"Enemy type '{e.name}' uses melee item '{e.melee}', which the game's pool doesn't have."));
            }

            for (int w = 0; w < s.waves.Count; w++)
            {
                var wave = s.waves[w];
                if (wave.Total == 0) { list.Add(new Check(MessageType.Error, $"Wave {w + 1} has no enemies.")); continue; }

                // same arithmetic as the validator's POOL_* checks: one wave = worst case all of it alive at once
                var perBody = new Dictionary<int, int>();
                var perWeapon = new Dictionary<string, int>();
                var perMelee = new Dictionary<string, int>();
                for (int i = 0; i < s.enemyTypes.Count && i < wave.counts.Count; i++)
                {
                    var e = s.enemyTypes[i];
                    perBody[e.bodyType] = perBody.TryGetValue(e.bodyType, out var b) ? b + wave.counts[i] : wave.counts[i];
                    if (!string.IsNullOrEmpty(e.weapon))
                        perWeapon[e.weapon] = perWeapon.TryGetValue(e.weapon, out var c) ? c + wave.counts[i] : wave.counts[i];
                    if (!string.IsNullOrEmpty(e.melee))
                        perMelee[e.melee] = perMelee.TryGetValue(e.melee, out var m) ? m + wave.counts[i] : wave.counts[i];
                }
                CapChecks(list, w, perWeapon, weapons, info.weaponInitial, info.weaponMax, "weapon", "unarmed");
                CapChecks(list, w, perMelee, melee, info.meleeInitial, info.meleeMax, "melee item", "without it");
                foreach (var kv in perBody)
                    if (info.enemyPoolInitial != null && kv.Key >= 0 && kv.Key < info.enemyPoolInitial.Length && kv.Value > info.enemyPoolInitial[kv.Key])
                        list.Add(new Check(MessageType.Warning, $"Wave {w + 1}: {kv.Value} enemies, the game keeps {info.enemyPoolInitial[kv.Key]} ready; the extras are created mid-fight (can hitch)."));
            }

            // wave actions: names the game's pools have, weapons counted against the pool next to the enemies holding them
            for (int w = 0; w < s.waves.Count; w++)
            {
                var wv = s.waves[w];
                if (!string.IsNullOrEmpty(wv.giveWeapon) && weapons.Length > 0 && !weapons.Contains(wv.giveWeapon))
                    list.Add(new Check(MessageType.Error, $"Wave {w + 1} gives weapon '{wv.giveWeapon}', which the game's pool doesn't have."));
                if (!string.IsNullOrEmpty(wv.giveMelee) && melee.Length > 0 && !melee.Contains(wv.giveMelee))
                    list.Add(new Check(MessageType.Error, $"Wave {w + 1} gives melee item '{wv.giveMelee}', which the game's pool doesn't have."));
                if (wv.healTo > 100) list.Add(new Check(MessageType.Error, $"Wave {w + 1} heals to {wv.healTo}: health goes up to 100."));
                if (wv.armor > 200) list.Add(new Check(MessageType.Error, $"Wave {w + 1} gives {wv.armor} armor: armor goes up to 200."));
            }

            // the endless wave grows by copying its own spawners round robin: each enemy type keeps its share
            var lastWave = s.waves.Count > 0 ? s.waves[s.waves.Count - 1] : null;
            if (lastWave != null && lastWave.Total > 0 && s.EndlessMax > lastWave.Total)
            {
                if (s.maxEnemies < lastWave.Total)
                    list.Add(new Check(MessageType.Info, $"The endless wave's max ({s.maxEnemies}) is below the last wave's {lastWave.Total} enemies: it never grows."));
                var perWeapon = new Dictionary<string, int>();
                for (int i = 0; i < s.enemyTypes.Count && i < lastWave.counts.Count; i++)
                    if (!string.IsNullOrEmpty(s.enemyTypes[i].weapon))
                        perWeapon[s.enemyTypes[i].weapon] = (perWeapon.TryGetValue(s.enemyTypes[i].weapon, out var c) ? c : 0) + lastWave.counts[i];
                foreach (var kv in perWeapon)
                {
                    int idx = Array.IndexOf(weapons, kv.Key);
                    if (idx < 0 || info.weaponMax == null || idx >= info.weaponMax.Length || kv.Value == 0) continue;
                    int atMax = Mathf.CeilToInt(kv.Value * (float)s.EndlessMax / lastWave.Total);
                    if (atMax > info.weaponMax[idx])
                    {
                        int fine = Mathf.FloorToInt(info.weaponMax[idx] * (float)lastWave.Total / kv.Value);
                        list.Add(new Check(MessageType.Warning, $"The endless wave grows to {s.EndlessMax} enemies: about {atMax} x '{kv.Key}', but the game has {info.weaponMax[idx]}. Past about {fine} enemies some spawn unarmed. Lower the max or mix in another weapon."));
                    }
                }
            }

            if (PlayerStart() == null)
                list.Add(new Check(MessageType.Info, $"No '{PlayerStartName}' in the scene: one is created at the Scene view pivot. Move it to where the player should start."));
            if (SpawnPoints().Count == 0)
                list.Add(new Check(MessageType.Warning, $"No spawn points under '{SpawnPointsName}': four are created around the player start. Move them out of sight of it."));
            if (UnityEngine.Object.FindObjectsByType(T("bw_PostComponent") ?? typeof(Transform), FindObjectsSortMode.None).Length == 0)
                list.Add(new Check(MessageType.Info, "There are no cover/open posts yet: enemies will run straight at the player. Add posts under the post library after generating."));
            if (NavMesh.CalculateTriangulation().vertices.Length == 0)
                list.Add(new Check(MessageType.Warning, "No baked NavMesh: enemies can't move. Run " + NavKit.BakeMenu.Replace("/", " > ") + " (spawners are placed on the ground meanwhile)."));
            return list;
        }

        // same arithmetic as the validator's POOL_*_CAP / POOL_PREWARM: past the cap enemies spawn without the item,
        // past the warm-up count the extras are instantiated mid-fight
        static void CapChecks(List<Check> list, int wave, Dictionary<string, int> counts, string[] names, int[] initial, int[] max, string what, string without)
        {
            foreach (var kv in counts)
            {
                int idx = Array.IndexOf(names, kv.Key);
                if (idx < 0 || max == null || idx >= max.Length) continue;
                if (kv.Value > max[idx])
                    list.Add(new Check(MessageType.Error, $"Wave {wave + 1}: {kv.Value} x '{kv.Key}', the game caps that {what} at {max[idx]}; the rest spawn {without}."));
                else if (initial != null && idx < initial.Length && kv.Value > initial[idx])
                    list.Add(new Check(MessageType.Warning, $"Wave {wave + 1}: {kv.Value} x '{kv.Key}' is more than the {initial[idx]} kept ready; the extras are created mid-fight."));
            }
        }

        // ------------------------------------------------------------------ generate

        public sealed class Result
        {
            public bool success;
            public string error;
            public int waves, spawners;
            public List<Issue> issues = new List<Issue>();
            public List<string> musicWarnings = new List<string>();
        }

        public static Result Generate(ModDefinition def, WaveKitSettings s)
        {
            var r = new Result();
            var missing = MissingTypes();
            if (missing.Count > 0) { r.error = "Game components missing from the SDK's stub: " + string.Join(", ", missing) + ". Update the SDK."; return r; }
            if (def == null) { r.error = "Pick the mod this level belongs to."; return r; }
            s.Normalize();
            if (s.IsEmpty || s.waves.Any(w => w.Total == 0)) { r.error = "Every wave needs at least one enemy, and there must be at least one enemy type."; return r; }

            var scene = SceneManager.GetActiveScene();
            if (!scene.path.StartsWith(def.RootFolder + "/", StringComparison.Ordinal))
            { r.error = $"Open the mod's scene first (the active scene must be inside {def.RootFolder})."; return r; }

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Wave Kit: Generate");

            var dataFolder = EnsureFolder(def.RootFolder + "/Data/WaveKit");

            // ---- markers
            var start = PlayerStart();
            if (start == null) { PlayerStartMenu(null); start = PlayerStart(); }
            if (SpawnPoints().Count == 0) CreateSampleSpawnPoints();
            var spawnPoints = SpawnPoints();

            // ---- assets: enemy presets, stage infos, mission definition, health card
            var presets = s.enemyTypes.Select((e, i) => UpsertPreset(dataFolder, i, e)).ToList();
            var stageInfos = new List<UnityEngine.Object>();
            for (int w = 0; w < s.waves.Count; w++) stageInfos.Add(UpsertStage(dataFolder, w, start));
            var missionDef = UpsertMissionDefinition(dataFolder, def);
            UnityEngine.Object card = null;
            if (s.healthTopUp > 0f && T("BW_GlobalSceneCards") != null) card = UpsertHealthCard(dataFolder, s.healthTopUp);
            RemoveStaleAssets(dataFolder, presets.Concat(stageInfos).Append(missionDef).Append(card));

            // ---- shared encounter setup (kept between runs: it holds the modder's posts)
            var global = FindRoot(GlobalSetupName) ?? NewGo(GlobalSetupName, null);
            var library = FindInScene(T("bw_PostLibrary")) ?? NewGo("Post Library", global.transform, T("bw_PostLibrary")).GetComponent(T("bw_PostLibrary"));
            var hardpoints = FindInScene(T("bw_HardpointCoordinator"));
            if (hardpoints == null)
            {
                var hc = NewGo("Hardpoint Coordinator", global.transform, T("bw_HardpointCoordinator"));
                var zone = NewGo("Hardpoint Zone", hc.transform, T("bw_HardpointZone"));
                FitZone(zone.transform, start, spawnPoints);
                hardpoints = hc.GetComponent(T("bw_HardpointCoordinator"));
            }
            SyncChildren(library, "_AllPosts", T("bw_PostComponent"));
            SyncChildren(hardpoints, "_Zones", T("bw_HardpointZone"));

            // Enemies only take cover from posts inside their zone (_currentHardpoint._foundCover), and a zone takes at
            // most maxBot of them. With a single zone (the kit's own, no hand-made layout yet) keep it over every post
            // and big enough for the largest wave, else posts added after the first Generate are never used.
            var zones = hardpoints.GetComponentsInChildren(T("bw_HardpointZone"), true);
            if (zones.Length == 1)
            {
                var postPositions = library.GetComponentsInChildren(T("bw_PostComponent"), true).Select(p => p.transform.position).ToList();
                Undo.RecordObject(zones[0].transform, "Wave Kit: fit hardpoint zone");
                if (postPositions.Count > 0) FitZoneToPosts(zones[0].transform, start, postPositions);
                else FitZone(zones[0].transform, start, spawnPoints);
                int biggest = Mathf.Max(s.waves.Max(w => w.Total), s.EndlessMax);   // the endless wave's growth too
                Set(zones[0], "minBot", p => p.intValue = 1);
                Set(zones[0], "maxBot", p => p.intValue = Mathf.Max(2, biggest));
            }

            // ---- mission coordinator (kept; its stage list is rebuilt)
            var mission = FindInScene(T("BW_MissionCoordinator")) ?? NewGo(MissionName, null, T("BW_MissionCoordinator")).GetComponent(T("BW_MissionCoordinator"));
            Set(mission, "_properties", p => p.objectReferenceValue = missionDef);

            // ---- waves (rebuilt from scratch)
            var oldRoot = FindRoot(WavesRootName);
            if (oldRoot != null) Undo.DestroyObjectImmediate(oldRoot);
            var wavesRoot = NewGo(WavesRootName, null);

            var waveGos = new List<GameObject>();
            for (int w = 0; w < s.waves.Count; w++)
            {
                var go = NewGo("Wave " + (w + 1), wavesRoot.transform, T("bw_Encounter_Coordinator"));
                Undo.AddComponent(go, T("JW_PostSelectorComponent"));
                var coord = go.GetComponent(T("bw_Encounter_Coordinator"));

                var spawners = new List<UnityEngine.Object>();
                var used = new List<Vector3>();
                int n = 0;
                for (int e = 0; e < s.enemyTypes.Count; e++)
                    for (int k = 0; k < s.waves[w].counts[e]; k++, n++)
                    {
                        var sp = spawnPoints[n % spawnPoints.Count];
                        var sg = NewGo($"Spawner ({n}) {s.enemyTypes[e].name}", go.transform, T("BW_Spawner_PooledEnemy"));
                        sg.transform.position = SlotNear(sp.position, n / spawnPoints.Count, used);
                        var look = start.position - sg.transform.position; look.y = 0f;
                        if (look.sqrMagnitude > 0.01f) sg.transform.rotation = Quaternion.LookRotation(look);
                        var spawner = sg.GetComponent(T("BW_Spawner_PooledEnemy"));
                        int body = s.enemyTypes[e].bodyType;
                        Set(spawner, "_bindEnemyPoolType", p => p.intValue = body);
                        var preset = presets[e];
                        Set(spawner, "_SpawnEnemyProperty", p => p.objectReferenceValue = preset);
                        spawners.Add(spawner);
                    }
                r.spawners += spawners.Count;

                SetRefs(coord, "pooledEnemies", spawners);
                Set(coord, "playOnAWake", p => p.boolValue = true);
                // dropped enemy guns go back to the pool when each wave (and each endless repeat) starts; without
                // this they pile up on the ground until a gun type hits its pool cap and new enemies spawn unarmed
                Set(coord, "ResetWeaponPoolOnEncounter", p => p.boolValue = true);
                Set(coord, "_selectedPostLibrary", p => p.objectReferenceValue = library);
                Set(coord, "_selectedHardpointCoordinator", p => p.objectReferenceValue = hardpoints);
                Set(coord, "PoolUsingLineOfSight", p => p.boolValue = s.staggerSpawns);
                Set(coord, "StaggerSpawnByProximity", p => p.boolValue = s.staggerSpawns);
                float close = s.staggerCloseDistance;
                Set(coord, "staggerCloseDistance", p => p.floatValue = close);
                go.SetActive(false);
                waveGos.Add(go);
            }

            // ---- wiring
            Undo.RecordObject(mission, "Wave Kit stages");
            var mt = mission.GetType();
            var stagesField = mt.GetField("_stages", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var stageType = mt.GetNestedType("Stage", BindingFlags.Public | BindingFlags.NonPublic);
            var stages = stagesField?.GetValue(mission) as System.Collections.IList;
            if (stages == null || stageType == null) { Undo.CollapseUndoOperations(undoGroup); r.error = "BW_MissionCoordinator has no stage list (game changed?)."; return r; }
            stages.Clear();

            var setRound = MakeAction<int>(mission, "SetCustomRoundNumber");
            var switchStage = MakeAction<int>(mission, "SwitchToStage");
            var endRun = VoidAction(mission, "Call_OnMissionEnd");
            // level music, like the game's wave levels: the stage's On Enter calls PlayStage("...") on the choreographer
            var music = MusicKit.Find(scene);
            var playStage = music != null ? MakeAction<string>(music, "PlayStage") : null;
            var musicStages = MusicKit.StageNames(music);
            // per-wave actions: one BW_WaveActions on the mission, only when some wave has actions
            var actionsType = T("BW_WaveActions");
            Component actions = null;
            if (actionsType != null)
            {
                actions = ((Component)mission).GetComponent(actionsType);
                if (s.waves.Any(x => x.HasActions)) { if (actions == null) actions = Undo.AddComponent(((Component)mission).gameObject, actionsType); }
                else if (actions != null) { Undo.DestroyObjectImmediate(actions); actions = null; }
            }
            else if (s.waves.Any(x => x.HasActions)) r.musicWarnings.Add("This SDK's game scripts have no BW_WaveActions: wave actions are skipped. Update the SDK.");

            for (int w = 0; w < waveGos.Count; w++)
            {
                var stage = Activator.CreateInstance(stageType);
                var enter = new UnityEvent();
                var exit = new UnityEvent();
                stageType.GetField("Name").SetValue(stage, "Wave " + (w + 1));
                stageType.GetField("_info").SetValue(stage, stageInfos[w]);
                stageType.GetField("OnEnterStage").SetValue(stage, enter);
                stageType.GetField("OnExitStage").SetValue(stage, exit);

                UnityAction<bool> setActive = waveGos[w].SetActive;
                UnityEventTools.AddBoolPersistentListener(enter, setActive, true);
                if (setRound != null) UnityEventTools.AddIntPersistentListener(enter, setRound, w + 1);
                string stageMusic = s.waves[w].music;
                if (playStage != null && !string.IsNullOrEmpty(stageMusic))
                {
                    UnityEventTools.AddStringPersistentListener(enter, playStage, stageMusic);
                    if (!musicStages.Contains(stageMusic)) r.musicWarnings.Add($"Wave {w + 1} plays music stage '{stageMusic}', which the level music doesn't have.");
                }
                else if (!string.IsNullOrEmpty(stageMusic) && music == null)
                    r.musicWarnings.Add($"Wave {w + 1} has music stage '{stageMusic}' but the scene has no level music (Sound > Add Level Music).");
                bool ownHeal = s.waves[w].healTo >= 0 && actions != null;
                if (w > 0 && card != null && !ownHeal) AddObjectListener(enter, mission, "call_UpdateSceneCard", card);
                AddWaveActions(enter, actions, s.waves[w], r, w);
                UnityEventTools.AddBoolPersistentListener(exit, setActive, false);
                stages.Add(stage);

                var coord = waveGos[w].GetComponent(T("bw_Encounter_Coordinator"));
                var done = GetEvent(coord, "onCompletion");
                if (done == null) continue;
                bool last = w == waveGos.Count - 1;
                if (!last)
                {
                    if (switchStage != null) UnityEventTools.AddIntPersistentListener(done, switchStage, w + 1);
                }
                else if (s.lastWaveRepeats)
                {
                    // BW_WaveEscalation counts the round up and grows the wave (before it switches back on)
                    var escType = T("BW_WaveEscalation");
                    var esc = escType != null ? (waveGos[w].GetComponent(escType) ?? Undo.AddComponent(waveGos[w], escType)) : null;
                    if (esc != null)
                    {
                        Set(esc, "mission", p => p.objectReferenceValue = mission);
                        int number = w + 1;
                        Set(esc, "waveNumber", p => p.intValue = number);
                        int extra = s.extraPerRepeat, max = s.maxEnemies;
                        float tough = s.toughnessPerRepeat, floor = s.minDamageTaken;
                        Set(esc, "extraPerRepeat", p => p.intValue = extra);
                        Set(esc, "maxEnemies", p => p.intValue = max);
                        Set(esc, "toughnessPerRepeat", p => p.floatValue = tough);
                        Set(esc, "minDamageTaken", p => p.floatValue = floor);
                        bool ramp = s.rampPressure;
                        Set(esc, "rampPressure", p => p.boolValue = ramp);
                        UnityEventTools.AddVoidPersistentListener(done, (UnityAction)Delegate.CreateDelegate(typeof(UnityAction), esc, "OnRepeat"));
                    }
                    else if (setRound != null) UnityEventTools.AddIntPersistentListener(done, setRound, w + 2);   // an SDK without it: same wave, fixed round
                    bool lastOwnHeal = s.waves[w].healTo >= 0 && actions != null && s.actionsOnRepeat;
                    if (card != null && !lastOwnHeal) AddObjectListener(done, mission, "call_UpdateSceneCard", card);
                    if (s.actionsOnRepeat) AddWaveActions(done, actions, s.waves[w], null, w);
                    // off and on again restarts the coordinator (OnEnable spawns a fresh wave)
                    UnityEventTools.AddBoolPersistentListener(done, setActive, false);
                    UnityEventTools.AddBoolPersistentListener(done, setActive, true);
                }
                else if (endRun != null)
                {
                    UnityEventTools.AddVoidPersistentListener(done, endRun);
                }
                EditorUtility.SetDirty(coord);
            }
            EditorUtility.SetDirty(mission);

            // ---- remember the settings with the mod
            Undo.RecordObject(def, "Wave Kit settings");
            def.waveKit = s;
            EditorUtility.SetDirty(def);
            AssetDatabase.SaveAssets();

            EditorSceneManager.MarkSceneDirty(scene);
            Undo.CollapseUndoOperations(undoGroup);

            // an intro cutscene played before the old wave 1: point it at the new one
            foreach (var line in CutsceneKit.RebuildIntros(scene)) Debug.Log("[Mod SDK] " + line);

            r.waves = waveGos.Count;
            r.issues = ModValidator.ValidateLoadedScene(scene);
            r.success = true;
            Selection.activeGameObject = wavesRoot;
            return r;
        }

        // ------------------------------------------------------------------ assets

        static string EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return path;
            var parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
            return path;
        }

        static UnityEngine.Object Upsert(string path, Type type)
        {
            var a = AssetDatabase.LoadAssetAtPath(path, type);
            if (a != null) return a;
            a = ScriptableObject.CreateInstance(type);
            AssetDatabase.CreateAsset(a, path);
            return a;
        }

        // a previous run with more waves / other enemy types / health top-up on leaves assets this run doesn't use;
        // everything in the folder is packed into the mod, so they go. Only the kit's own file patterns are touched.
        static void RemoveStaleAssets(string folder, IEnumerable<UnityEngine.Object> keep)
        {
            var keepPaths = new HashSet<string>(keep.Where(o => o != null).Select(AssetDatabase.GetAssetPath));
            foreach (var guid in AssetDatabase.FindAssets("", new[] { folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var file = System.IO.Path.GetFileName(path);
                bool ours = file.StartsWith("stage_") || file.StartsWith("enemy_") || file == "card_health_topup.asset";
                if (ours && file.EndsWith(".asset") && !keepPaths.Contains(path)) AssetDatabase.DeleteAsset(path);
            }
        }

        static string Safe(string s)
        {
            var chars = (s ?? "").Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '_').ToArray();
            var t = new string(chars).Trim('_');
            return t.Length == 0 ? "enemy" : t;
        }

        static UnityEngine.Object UpsertPreset(string folder, int index, WaveKitSettings.EnemyType e)
        {
            var a = Upsert($"{folder}/enemy_{index:00}_{Safe(e.name)}.asset", T("Poolable_EnemyProperties"));
            var info = SdkInfo.Load();
            string bodyName = info.enemyPoolTypes != null && e.bodyType >= 0 && e.bodyType < info.enemyPoolTypes.Length ? info.enemyPoolTypes[e.bodyType] : "";
            Set(a, "PoolableEnemy", p => p.stringValue = bodyName);   // informational: the body comes from the spawner's pool index
            Set(a, "PoolableWeapon", p => p.stringValue = e.weapon ?? "");
            Set(a, "PoolableMeleeItem", p => p.stringValue = e.melee ?? "");
            EditorUtility.SetDirty(a);
            return a;
        }

        static UnityEngine.Object UpsertStage(string folder, int wave, Transform start)
        {
            var a = Upsert($"{folder}/stage_{wave + 1:00}.asset", T("BW_MissionStageProperties"));
            // where the player is put when the run starts or restarts from this wave's checkpoint
            Set(a, "_playerSetPos", p => p.vector3Value = start.position);
            Set(a, "_playerSetRot", p => p.vector3Value = new Vector3(0f, start.eulerAngles.y, 0f));
            Set(a, "_cameraSetRot", p => p.vector3Value = new Vector3(0f, start.eulerAngles.y, 0f));
            EditorUtility.SetDirty(a);
            return a;
        }

        static UnityEngine.Object UpsertMissionDefinition(string folder, ModDefinition def)
        {
            var a = Upsert($"{folder}/mission.asset", T("BW_MissionDefinition"));
            Set(a, "missionId", p => { if (string.IsNullOrEmpty(p.stringValue)) p.stringValue = "MOD_" + def.modId.ToUpperInvariant(); });
            EditorUtility.SetDirty(a);
            return a;
        }

        static UnityEngine.Object UpsertHealthCard(string folder, float minimum)
        {
            var a = Upsert($"{folder}/card_health_topup.asset", T("BW_GlobalSceneCards"));
            Set(a, "_PropertyUpdate", p => p.stringValue = "_playerSetHealthMinimum");
            Set(a, "_propertyFloat", p => p.floatValue = minimum);
            EditorUtility.SetDirty(a);
            return a;
        }

        // ------------------------------------------------------------------ scene helpers

        static GameObject NewGo(string name, Transform parent, Type component = null)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            if (parent != null) go.transform.SetParent(parent, false);
            if (component != null) Undo.AddComponent(go, component);
            return go;
        }

        static Component FindInScene(Type t)
        {
            if (t == null) return null;
            var scene = SceneManager.GetActiveScene();
            foreach (var r in scene.GetRootGameObjects())
            {
                var c = r.GetComponentInChildren(t, true);
                if (c != null) return c;
            }
            return null;
        }

        static void SyncChildren(Component owner, string field, Type childType)
        {
            if (owner == null || childType == null) return;
            var items = owner.GetComponentsInChildren(childType, true).Cast<UnityEngine.Object>().ToList();
            SetRefs(owner, field, items);
        }

        /// <summary>The scene's post library, made under Encounter_GlobalSetup if there is none yet.</summary>
        public static Component EnsurePostLibrary()
        {
            var t = T("bw_PostLibrary");
            if (t == null) return null;
            var lib = FindInScene(t);
            if (lib != null) return lib;
            var global = FindRoot(GlobalSetupName) ?? NewGo(GlobalSetupName, null);
            return NewGo("Post Library", global.transform, t).GetComponent(t);
        }

        /// <summary>
        /// After posts were added outside Generate: refresh the library's _AllPosts (the coordinator loops it with
        /// no null checks) and, with a single hardpoint zone, refit it over the posts like Generate does.
        /// </summary>
        public const string RefreshPostsMenu = "Blackwood Mod SDK/Create/Refresh Post Library";

        // after cover posts were deleted by hand (or by a script), the library still lists them and the game's encounter
        // coordinator throws on the empty entries: enemies never get a post and stand where they spawned
        [MenuItem(RefreshPostsMenu, priority = 23)]
        static void MenuRefreshPosts()
        {
            SyncPostsAndZone();
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }

        public static void SyncPostsAndZone()
        {
            var lib = FindInScene(T("bw_PostLibrary"));
            SyncChildren(lib, "_AllPosts", T("bw_PostComponent"));
            var hp = FindInScene(T("bw_HardpointCoordinator"));
            if (hp == null) return;
            SyncChildren(hp, "_Zones", T("bw_HardpointZone"));
            var zones = hp.GetComponentsInChildren(T("bw_HardpointZone"), true);
            var start = PlayerStart();
            if (zones.Length != 1 || lib == null || start == null) return;
            var posts = lib.GetComponentsInChildren(T("bw_PostComponent"), true).Select(p => p.transform.position).ToList();
            if (posts.Count == 0) return;
            Undo.RecordObject(zones[0].transform, "Refit hardpoint zone");
            FitZoneToPosts(zones[0].transform, start, posts);
        }

        static void FitZone(Transform zone, Transform start, List<Transform> spawnPoints)
        {
            // one cylinder over the fight: centred on the player start, reaching halfway to the spawn points
            float reach = spawnPoints.Count > 0 ? spawnPoints.Average(p => Vector3.Distance(p.position, start.position)) : 20f;
            float d = Mathf.Clamp(reach, 10f, 40f);
            zone.position = start.position + Vector3.up;
            zone.localScale = new Vector3(d, 4f, d);
        }

        // upright cylinder (the zone's test: radius = scale.x / 2, height = scale.y centred) around every post + the start
        static void FitZoneToPosts(Transform zone, Transform start, List<Vector3> posts)
        {
            var pts = new List<Vector3>(posts) { start.position };
            float minX = pts.Min(p => p.x), maxX = pts.Max(p => p.x), minZ = pts.Min(p => p.z), maxZ = pts.Max(p => p.z);
            float minY = pts.Min(p => p.y), maxY = pts.Max(p => p.y);
            var centre = new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, (minZ + maxZ) * 0.5f);
            float r = pts.Max(p => new Vector2(p.x - centre.x, p.z - centre.z).magnitude) + 1.5f;
            zone.SetPositionAndRotation(centre, Quaternion.identity);
            zone.localScale = new Vector3(r * 2f, (maxY - minY) + 4f, r * 2f);
        }

        static Vector3 Ground(Vector3 p)
        {
            if (NavMesh.SamplePosition(p, out var hit, 3f, NavMesh.AllAreas)) return hit.position;
            return Physics.Raycast(p + Vector3.up * 3f, Vector3.down, out var rh, 10f, ~0, QueryTriggerInteraction.Ignore) ? rh.point : p;
        }

        // spawners around a point on a growing ring, kept a body-width apart
        static Vector3 SlotNear(Vector3 centre, int ring, List<Vector3> used)
        {
            for (int tries = 0; tries < 24; tries++)
            {
                float a = (ring * 137.5f + tries * 41f) * Mathf.Deg2Rad;
                float rad = ring == 0 && tries == 0 ? 0f : 0.9f + 0.6f * ((ring + tries) % 5);
                var p = Ground(centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * rad);
                if (used.All(u => Vector3.Distance(u, p) >= 0.9f)) { used.Add(p); return p; }
            }
            var fallback = Ground(centre);
            used.Add(fallback);
            return fallback;
        }

        // ------------------------------------------------------------------ serialized / event helpers

        internal static void Set(UnityEngine.Object target, string property, Action<SerializedProperty> apply)
        {
            var so = new SerializedObject(target);
            var p = so.FindProperty(property);
            if (p == null) { Debug.LogWarning($"[Mod SDK] {target.GetType().Name} has no serialized field '{property}' (game changed?)."); return; }
            apply(p);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetRefs(UnityEngine.Object target, string property, IList<UnityEngine.Object> items)
        {
            Set(target, property, p =>
            {
                p.arraySize = items.Count;
                for (int i = 0; i < items.Count; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
            });
        }

        internal static UnityEventBase GetEvent(Component c, string field)
        {
            var f = c.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (f == null) { Debug.LogWarning($"[Mod SDK] {c.GetType().Name}.{field} not found (game changed?)."); return null; }
            var e = f.GetValue(c) as UnityEventBase;
            if (e == null && f.FieldType == typeof(UnityEvent)) { e = new UnityEvent(); f.SetValue(c, e); }
            return e;
        }

        // a wave's actions as persistent calls on BW_WaveActions (r = null: the endless repeat, no new warnings)
        static void AddWaveActions(UnityEventBase ev, Component actions, WaveKitSettings.Wave wave, Result r, int w)
        {
            if (actions == null || !wave.HasActions) return;
            if (!string.IsNullOrEmpty(wave.giveWeapon))
            {
                var give = MakeAction<string>(actions, wave.giveWeaponInHand ? "GiveWeaponInHand" : "GiveWeapon");
                if (give != null) UnityEventTools.AddStringPersistentListener(ev, give, wave.giveWeapon);
            }
            if (!string.IsNullOrEmpty(wave.giveMelee))
            {
                var melee = MakeAction<string>(actions, "GiveMelee");
                if (melee != null) UnityEventTools.AddStringPersistentListener(ev, melee, wave.giveMelee);
            }
            if (wave.refillAmmo) { var refill = VoidAction(actions, "RefillAmmo"); if (refill != null) UnityEventTools.AddVoidPersistentListener(ev, refill); }
            if (wave.healTo >= 0) { var heal = MakeAction<float>(actions, "HealTo"); if (heal != null) UnityEventTools.AddFloatPersistentListener(ev, heal, Mathf.Clamp(wave.healTo, 1, 100)); }
            if (wave.armor >= 0) { var arm = MakeAction<float>(actions, "SetArmor"); if (arm != null) UnityEventTools.AddFloatPersistentListener(ev, arm, Mathf.Clamp(wave.armor, 0, 200)); }
        }

        internal static UnityAction<TArg> MakeAction<TArg>(UnityEngine.Object target, string method)
        {
            var m = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(TArg) }, null);
            if (m == null) { Debug.LogWarning($"[Mod SDK] {target.GetType().Name}.{method}({typeof(TArg).Name}) not found (game changed?)."); return null; }
            return (UnityAction<TArg>)Delegate.CreateDelegate(typeof(UnityAction<TArg>), target, m);
        }

        internal static UnityAction VoidAction(UnityEngine.Object target, string method)
        {
            var m = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (m == null) { Debug.LogWarning($"[Mod SDK] {target.GetType().Name}.{method}() not found (game changed?)."); return null; }
            return (UnityAction)Delegate.CreateDelegate(typeof(UnityAction), target, m);
        }

        // UnityEventTools.AddObjectPersistentListener<T> for a T only known at runtime (a stub type)
        static void AddObjectListener(UnityEventBase ev, UnityEngine.Object target, string method, UnityEngine.Object arg)
        {
            var argType = arg.GetType();
            var m = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public, null, new[] { argType }, null);
            if (m == null) { Debug.LogWarning($"[Mod SDK] {target.GetType().Name}.{method}({argType.Name}) not found; update the SDK."); return; }
            var delType = typeof(UnityAction<>).MakeGenericType(argType);
            var del = Delegate.CreateDelegate(delType, target, m);
            var add = typeof(UnityEventTools).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .First(x => x.Name == "AddObjectPersistentListener" && x.IsGenericMethodDefinition)
                .MakeGenericMethod(argType);
            add.Invoke(null, new object[] { ev, del, arg });
        }
    }
}
