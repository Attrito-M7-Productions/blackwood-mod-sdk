using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Authoring-time description of one mod. Lives next to the mod's content (Assets/Mods/&lt;id&gt;/&lt;id&gt;.moddef.asset);
    /// everything in that folder is the mod. It is editor-only data: it is never put into the built mod, whose
    /// description is the generated mod.json.
    /// </summary>
    public class ModDefinition : ScriptableObject
    {
        [Tooltip("Unique id: lowercase letters, digits, '-' and '_' (3-32 chars). Never change it after publishing.")]
        public string modId = "";

        public string displayName = "";

        [Tooltip("Semantic version, e.g. 1.0.0")]
        public string version = "0.1.0";

        public string author = "";

        [Tooltip("Shown on the mod's card and in its details. Rich text works: <b>bold</b>, <i>italic</i>.")]
        [TextArea(3, 12)] public string description = "";

        [Tooltip("Where the game lists the mod on its Workshop Contents screen. Auto: Wave Kit = Wave Based Missions, " +
                 "a Race Kit track = Time Trials, a Race Kit drift event = Drift Events, a mission = Custom Missions, a level without one = Maps, no level = Others.")]
        public ModCategory category = ModCategory.Auto;

        [Tooltip("Card image in the game (and the Workshop preview): a PNG or JPG file, 16:9, e.g. 1110x624. " +
                 "Keep it outside the mod folder or it gets packed into the mod as well.")]
        public Texture2D previewImage;

        [Header("Compatibility")]
        [Tooltip("Lowest game version this mod works with (empty = any).")]
        public string minGameVersion = "";
        [Tooltip("Highest game version this mod is known to work with (empty = any).")]
        public string maxGameVersion = "";

        [Header("Content")]
        [Tooltip("Scene the game opens for this mod (optional: a content-only mod has none).")]
        public SceneAsset entryScene;

        public List<ModDependency> dependencies = new List<ModDependency>();

        [Header("Steam Workshop")]
        [Tooltip("Set by Publish to Workshop; later publishes update this item. Clear it only to publish as a new item.")]
        public ulong workshopId;

        // true once an upload into workshopId went through. Until then each publish sets the visibility below (an item
        // whose first upload failed is still empty and must not keep Steam's default visibility).
        [HideInInspector] public bool workshopUploaded;

        [Tooltip("Who can see the item when it's first published. Change it on the item's Steam page after that.")]
        public WorkshopVisibility workshopVisibility = WorkshopVisibility.Private;

        public enum WorkshopVisibility { Public, FriendsOnly, Private, Unlisted }

        // Wave Kit settings for this mod's level (edited in Blackwood Mod SDK > Wave Kit). Kept here because the
        // definition is the one asset in the mod folder that never goes into the built mod.
        [HideInInspector] public WaveKitSettings waveKit = new WaveKitSettings();

        // game settings the mod changes for its run (edited in Blackwood Mod SDK > Mod Rules), written into mod.json
        [HideInInspector] public ModRules rules = new ModRules();

        // new values at the end only: the definition stores the number
        public enum ModCategory { Auto, CustomMission, WaveBasedMission, Map, Other, TimeTrial, DriftEvent }

        /// <summary>mod.json's category ("missions", "waves", "timetrials", "drift", "maps", "others"); usesMission = the level
        /// has a mission coordinator, usesTrack = it has a Race Kit track, usesDrift = a Race Kit drift event.</summary>
        public string CategoryId(bool usesMission, bool usesTrack = false, bool usesDrift = false)
        {
            switch (category)
            {
                case ModCategory.CustomMission: return "missions";
                case ModCategory.WaveBasedMission: return "waves";
                case ModCategory.Map: return "maps";
                case ModCategory.Other: return "others";
                case ModCategory.TimeTrial: return "timetrials";
                case ModCategory.DriftEvent: return "drift";
            }
            if (entryScene == null) return "others";
            if (usesTrack) return "timetrials";
            if (usesDrift) return "drift";
            if (waveKit != null && waveKit.waves != null && waveKit.waves.Count > 0) return "waves";
            return usesMission ? "missions" : "maps";
        }

        [Serializable]
        public class ModDependency
        {
            public string modId;
            public string minVersion;
        }

        /// <summary>Asset folder that holds this mod's content (the folder of this asset).</summary>
        public string RootFolder
        {
            get
            {
                var path = AssetDatabase.GetAssetPath(this);
                return string.IsNullOrEmpty(path) ? "" : System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            }
        }
    }
}
