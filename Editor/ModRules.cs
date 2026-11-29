using System;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// The game settings a mod changes for its own run (Blackwood Mod SDK > Mod Rules), written into mod.json as "rules".
    /// Everything starts at the game's normal behaviour. Has to match BW_ModRules in the game field for field.
    /// None of it reaches the player's save: the game restores their data and difficulty when the run ends.
    /// </summary>
    [Serializable]
    public class ModRules
    {
        public LoadoutRules loadout = new LoadoutRules();
        public PlayerRules player = new PlayerRules();
        public CombatRules combat = new CombatRules();

        /// <summary>-1 = the player's own difficulty; 0 easy, 1 medium, 2 hard, 3 very hard = locked for this mod.</summary>
        public int difficulty = -1;

        public static readonly string[] DifficultyNames = { "Easy", "Medium", "Hard", "Very Hard" };

        [Serializable]
        public class CombatRules
        {
            public const float Min = 0.25f, Max = 4f;
            /// <summary>Damage the player takes, x (1 = the game's).</summary>
            public float playerDamageTaken = 1f;
            /// <summary>Damage enemies take from the player, explosions and so on, x.</summary>
            public float enemyDamageTaken = 1f;
        }

        [Serializable]
        public class PlayerRules
        {
            public const string RegenDefault = "default";
            public const string RegenOff = "off";

            /// <summary>Starting health 1-100; -1 = the game's (full).</summary>
            public int health = -1;
            /// <summary>Starting armor, full (also its cap) 0-200; -1 = the game's.</summary>
            public int armor = -1;
            public string regen = RegenDefault;
            public bool allowSprint = true;
            public bool allowCover = true;
            public bool allowParkour = true;
            public bool allowDive = true;
            public bool allowRoll = true;
            public bool allowWeaponThrow = true;
        }

        [Serializable]
        public class LoadoutRules
        {
            public const string Player = "player";
            public const string Weapon = "weapon";
            public const string None = "none";
            public const string AmmoDefault = "default";
            public const string AmmoAmount = "amount";
            public const string AmmoInfinite = "infinite";
            public const string StartPrimary = "primary";
            public const string StartSecondary = "secondary";
            public const string StartHolstered = "holstered";

            /// <summary>False = the player's own weapons, as in the game's missions; the rest is ignored.</summary>
            public bool enabled;
            public string primary = Player;
            public string primaryWeapon = "";
            public string secondary = Player;
            public string secondaryWeapon = "";
            public string melee = "";
            public string startWith = StartSecondary;
            public string ammo = AmmoDefault;
            public int primaryAmmo = 120;
            public int secondaryAmmo = 48;
            public Attachments primaryAttachments = new Attachments();
            public Attachments secondaryAttachments = new Attachments();
        }

        /// <summary>Per slot: "" = the weapon's default, "none" = empty, else an attachment id. Set weapons only.</summary>
        [Serializable]
        public class Attachments
        {
            public const string NoneId = "none";
            public string sight = "", muzzle = "", barrel = "", foregrip = "", stock = "", magazine = "";
            public string railTop = "", railLeft = "", railRight = "", railBottom = "";

            /// <summary>Slot, the gun's socket it goes in, and the attachment types it takes.</summary>
            public static readonly (string slot, string label, string socket, string[] types)[] Slots =
            {
                ("sight", "Sight", "RailRearTop", new[] { "Sight" }),
                ("muzzle", "Muzzle", "Muzzle", new[] { "Muzzle" }),
                ("barrel", "Barrel / handguard", "Barrel", new[] { "Barrel" }),
                ("foregrip", "Foregrip", "Foregrip", new[] { "Foregrip" }),
                ("stock", "Stock / grip", "Stock", new[] { "Stock" }),
                ("magazine", "Magazine", "Magazine", new[] { "Magazine" }),
                ("railTop", "Rail, top", "RailFrontTop", new[] { "Laser", "Flashlight" }),
                ("railLeft", "Rail, left", "RailFrontLeft", new[] { "Laser", "Flashlight" }),
                ("railRight", "Rail, right", "RailFrontRight", new[] { "Laser", "Flashlight" }),
                ("railBottom", "Rail, bottom", "RailFrontBottom", new[] { "Laser", "Flashlight" }),
            };

            public string Get(string slot) => (string)typeof(Attachments).GetField(slot).GetValue(this) ?? "";
            public void Set(string slot, string value) => typeof(Attachments).GetField(slot).SetValue(this, value ?? "");
            public void Clear() { foreach (var s in Slots) Set(s.slot, ""); }
        }
    }

    /// <summary>The game's attachments as the SDK knows them (sdk.json, from Export Pool Names).</summary>
    public static class AttachmentCatalog
    {
        public static int Weapon(SdkInfo info, string weapon) => Array.IndexOf(info.weaponNames ?? new string[0], weapon);

        public static bool HasSocket(SdkInfo info, int w, string socket) =>
            w >= 0 && info.weaponSockets != null && w < info.weaponSockets.Length && Array.IndexOf(info.weaponSockets[w].Split(','), socket) >= 0;

        /// <summary>Attachment indexes that go in <paramref name="types"/> and fit weapon <paramref name="w"/>.</summary>
        public static System.Collections.Generic.List<int> Fitting(SdkInfo info, int w, string[] types)
        {
            var list = new System.Collections.Generic.List<int>();
            var ids = info.attachmentIds ?? new string[0];
            string wid = w >= 0 && info.weaponIds != null && w < info.weaponIds.Length ? info.weaponIds[w] : "";
            for (int i = 0; i < ids.Length; i++)
            {
                if (i >= info.attachmentTypes.Length || Array.IndexOf(types, info.attachmentTypes[i]) < 0) continue;
                var fits = i < info.attachmentWeapons.Length ? info.attachmentWeapons[i] : "";
                if (!string.IsNullOrEmpty(fits) && Array.IndexOf(fits.Split(','), wid) < 0) continue;
                list.Add(i);
            }
            return list;
        }

        public static string Name(SdkInfo info, string id)
        {
            int i = Array.IndexOf(info.attachmentIds ?? new string[0], id);
            return i >= 0 && i < info.attachmentNames.Length ? info.attachmentNames[i] : id;
        }

        /// <summary>The weapon's default attachment for a slot's socket ("" = none).</summary>
        public static string Default(SdkInfo info, int w, string slot)
        {
            if (w < 0 || info.weaponDefaults == null || w >= info.weaponDefaults.Length) return "";
            string key = slot == "sight" ? "Sight" : slot == "muzzle" ? "Muzzle" : slot == "barrel" ? "Barrel" : slot == "foregrip" ? "Foregrip" :
                         slot == "stock" ? "Stock" : slot == "magazine" ? "Magazine" : null;
            if (key == null) return "";   // rail defaults have no fixed socket
            foreach (var part in info.weaponDefaults[w].Split(';'))
                if (part.StartsWith(key + "=", StringComparison.Ordinal)) return part.Substring(key.Length + 1);
            return "";
        }
    }
}
