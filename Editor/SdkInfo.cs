using System;
using System.IO;
using UnityEngine;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>Written into the package by the SDK build (sdk.json): which game / Unity / stub this SDK belongs to.</summary>
    [Serializable]
    public class SdkInfo
    {
        public string sdkVersion = "";
        public string gameVersion = "";
        public string unityVersion = "";
        public string stubSha256 = "";
        public string builtUtc = "";
        public int modApi;   // the game's mod API level at SDK build, goes into every mod.json
        public uint steamAppId;              // the game's Steam app, for Workshop publishing (0 = SDK without it)
        public string steamworksVersion = "";

        // pool keys the game's ModHost actually has (exported from the game at SDK build). Empty = unknown, skip checks.
        public string[] enemyPoolTypes = new string[0];   // index == BW_Spawner_PooledEnemy._bindEnemyPoolType
        public string[] weaponNames = new string[0];
        public string[] meleeItemNames = new string[0];

        // pool sizes, same order as the names above. Empty = unknown, capacity checks skipped.
        public int[] enemyPoolInitial = new int[0];
        public int[] weaponInitial = new int[0];
        public int[] weaponMax = new int[0];
        public string[] weaponSlots = new string[0];   // per weapon: "primary" or "secondary" (empty = unknown, older SDK data)
        public int[] weaponMagazine = new int[0];      // rounds per magazine
        public string[] weaponIds = new string[0];       // per weapon: the id attachments list as compatible
        public string[] weaponSockets = new string[0];   // per weapon: its attachment sockets, comma separated
        public string[] weaponDefaults = new string[0];  // per weapon: default attachments "Sight=id;Muzzle=id"
        public string[] attachmentIds = new string[0];   // the game's attachments, same order in each
        public string[] attachmentNames = new string[0];
        public string[] attachmentTypes = new string[0]; // Sight, Flashlight, Laser, Foregrip, Muzzle, Barrel, Magazine, Stock
        public string[] attachmentWeapons = new string[0]; // comma separated weapon ids it fits, "" = every gun
        public int[] meleeInitial = new int[0];
        public int[] meleeMax = new int[0];

        // the game's 32 layer names (empty = unnamed) and its tags. Bundles store layers by number, so the modder's
        // project needs the same table. Empty = unknown, setup and checks skipped.
        public string[] layers = new string[0];
        public string[] tags = new string[0];

        // the game's NavMesh agent (type 0). A mod's NavMesh is baked with the project's agent settings, so they must
        // match the enemies the game drives over it. Null = older SDK data, setup and checks skipped.
        public NavAgent navAgent;

        [Serializable]
        public class NavAgent { public float radius, height, slope, climb; }

        // the game animations cutscenes may use (Packages/com.blkwd.modsdk/Animations), from the game's Export Cutscene
        // Animations. Empty = older SDK data.
        public GameAnimation[] animations = new GameAnimation[0];

        [Serializable]
        public class GameAnimation
        {
            public string id, file, label, role;   // role: player, enemy or any
            public float length;
            public bool loop;
            public Vector3 averageSpeed;           // root motion, metres per second (z = forward)
        }

        // the game props a mod may place (BW_GamePrefabSlot.prefabId), from the game's Export Game Prefab Catalog
        public GamePrefab[] gamePrefabs = new GamePrefab[0];

        // the cars a time trial may drive (BW_RaceCarStart.carId), from the game's car catalog. Empty = older SDK data.
        public string[] cars = new string[0];

        [Serializable]
        public class GamePrefab
        {
            public string id;
            public string name;
            public string category;      // Destructibles, Throwables, Takedowns
            public string group;         // library sub folder (Glass, Explosive, Presets...)
            public Vector3 boundsCenter; // the real prefab's renderer bounds, in its own space
            public Vector3 boundsSize;
            public bool solid;           // blocks movement in the game: its placeholder counts for the NavMesh bake
            public int missingScripts;   // already broken in the game itself
            public string preview;       // editor-only look-alike mesh in the package's Previews folder ("" = box)
            public string[] previewMaterials; // its materials, submesh order
        }


        /// <summary>The package's asset path ("Packages/com.blkwd.modsdk"), for loading the assets it ships.</summary>
        public static string PackageAssetPath
        {
            get
            {
                var pi = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(SdkInfo).Assembly);
                return pi != null ? pi.assetPath : null;
            }
        }

        static SdkInfo cached;

        public static string PackageRoot
        {
            get
            {
                var pi = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(SdkInfo).Assembly);
                return pi != null ? pi.resolvedPath : null;
            }
        }

        public static SdkInfo Load()
        {
            if (cached != null) return cached;
            var root = PackageRoot;
            var path = root == null ? null : Path.Combine(root, "sdk.json");
            cached = path != null && File.Exists(path) ? JsonUtility.FromJson<SdkInfo>(File.ReadAllText(path)) : new SdkInfo();
            return cached;
        }
    }
}
