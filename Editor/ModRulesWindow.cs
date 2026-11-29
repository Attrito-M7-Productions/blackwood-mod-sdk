using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Mod Rules: the game settings a mod changes for its run (starting loadout and ammo, difficulty lock). Edits the
    /// definition's <see cref="ModRules"/>; Build writes them into mod.json and the game applies them when the level loads.
    /// </summary>
    public sealed class ModRulesWindow : EditorWindow
    {
        ModDefinition mod;
        Vector2 scroll;
        bool showPrimaryAtt, showSecondaryAtt;

        [MenuItem("Blackwood Mod SDK/Mod Rules", priority = 4)]
        public static void Open() => Open(null);

        public static void Open(ModDefinition def)
        {
            var w = GetWindow<ModRulesWindow>("Mod Rules");
            w.minSize = new Vector2(420, 360);
            if (def != null) w.mod = def;
            else if (w.mod == null) w.mod = Selection.activeObject as ModDefinition ?? WaveKitWindow.ModForActiveScene();
        }

        void OnFocus()
        {
            if (mod == null) mod = Selection.activeObject as ModDefinition ?? WaveKitWindow.ModForActiveScene();
        }

        void OnGUI()
        {
            mod = (ModDefinition)EditorGUILayout.ObjectField("Mod", mod, typeof(ModDefinition), false);
            if (mod == null) { EditorGUILayout.HelpBox("Pick a mod definition (or open your mod's scene).", MessageType.Info); return; }
            if (mod.rules == null) mod.rules = new ModRules();
            var r = mod.rules;
            var l = r.loadout ?? (r.loadout = new ModRules.LoadoutRules());
            var info = SdkInfo.Load();

            EditorGUILayout.HelpBox("These change the game for your mod's run only. The player's own weapons, ammo and difficulty come back when it ends; nothing here touches their save.", MessageType.None);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUI.BeginChangeCheck();

            // ---- difficulty
            EditorGUILayout.LabelField("Difficulty", EditorStyles.boldLabel);
            var diffOptions = new[] { "Player's choice" }.Concat(ModRules.DifficultyNames.Select(n => "Locked: " + n)).ToArray();
            int diff = EditorGUILayout.Popup(new GUIContent("Difficulty", "Player's choice = whatever they picked in Settings. Locked = your mod always plays at this difficulty."),
                Mathf.Clamp(r.difficulty + 1, 0, diffOptions.Length - 1), diffOptions);
            r.difficulty = diff - 1;

            // ---- player
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Player", EditorStyles.boldLabel);
            var p = r.player ?? (r.player = new ModRules.PlayerRules());
            p.health = OptionalInt(new GUIContent("Starting health", "Out of 100. Game's = full health."), p.health, 1, 100, 100);
            p.armor = OptionalInt(new GUIContent("Starting armor", "Full armor at the start (also its most). Game's = what the game gives."), p.armor, 0, 200, 50);
            int rg = EditorGUILayout.Popup(new GUIContent("Health regeneration", "Game default: health slowly comes back after a few seconds without damage, up to the next quarter."),
                p.regen == ModRules.PlayerRules.RegenOff ? 1 : 0, new[] { "Game default", "Off" });
            p.regen = rg == 1 ? ModRules.PlayerRules.RegenOff : ModRules.PlayerRules.RegenDefault;
            EditorGUILayout.LabelField(new GUIContent("Allowed moves", "Untick to switch a move off for your whole mod."));
            using (new EditorGUI.IndentLevelScope())
            {
                p.allowSprint = EditorGUILayout.Toggle("Sprint", p.allowSprint);
                p.allowCover = EditorGUILayout.Toggle("Cover", p.allowCover);
                p.allowParkour = EditorGUILayout.Toggle("Parkour (vault, climb)", p.allowParkour);
                p.allowDive = EditorGUILayout.Toggle("Dive", p.allowDive);
                p.allowRoll = EditorGUILayout.Toggle("Roll", p.allowRoll);
                p.allowWeaponThrow = EditorGUILayout.Toggle("Weapon throw", p.allowWeaponThrow);
            }

            // ---- combat
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Combat", EditorStyles.boldLabel);
            var c = r.combat ?? (r.combat = new ModRules.CombatRules());
            c.playerDamageTaken = Scale(new GUIContent("Damage to player", "How hard enemies hit the player. 1 = the game's, 0.5 = half, 2 = double."), c.playerDamageTaken);
            c.enemyDamageTaken = Scale(new GUIContent("Damage to enemies", "How hard the player (and explosions) hit enemies. Takedowns always kill."), c.enemyDamageTaken);

            // ---- loadout
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Starting loadout", EditorStyles.boldLabel);
            int mode = EditorGUILayout.Popup(new GUIContent("Loadout", "Player's own = the weapons they equipped in the game, like the game's missions. Set by this mod = what you pick below."),
                l.enabled ? 1 : 0, new[] { "Player's own", "Set by this mod" });
            l.enabled = mode == 1;
            if (l.enabled)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    string pw = l.primaryWeapon, sw = l.secondaryWeapon;
                    SlotField("Primary", "primary", ref l.primary, ref l.primaryWeapon, info);
                    if (l.primaryWeapon != pw) (l.primaryAttachments ?? (l.primaryAttachments = new ModRules.Attachments())).Clear();   // another gun, other slots
                    AttachmentFields(ref showPrimaryAtt, l.primary, l.primaryWeapon, l.primaryAttachments ?? (l.primaryAttachments = new ModRules.Attachments()), info);
                    SlotField("Secondary", "secondary", ref l.secondary, ref l.secondaryWeapon, info);
                    if (l.secondaryWeapon != sw) (l.secondaryAttachments ?? (l.secondaryAttachments = new ModRules.Attachments())).Clear();
                    AttachmentFields(ref showSecondaryAtt, l.secondary, l.secondaryWeapon, l.secondaryAttachments ?? (l.secondaryAttachments = new ModRules.Attachments()), info);

                    var melee = new[] { "None" }.Concat(info.meleeItemNames ?? new string[0]).ToArray();
                    int mi = Mathf.Max(0, Array.IndexOf(melee, l.melee));
                    mi = EditorGUILayout.Popup("Melee", mi, melee);
                    l.melee = mi == 0 ? "" : melee[mi];

                    var starts = new[] { ModRules.LoadoutRules.StartSecondary, ModRules.LoadoutRules.StartPrimary, ModRules.LoadoutRules.StartHolstered };
                    int si = Mathf.Max(0, Array.IndexOf(starts, l.startWith));
                    si = EditorGUILayout.Popup(new GUIContent("In hand at start", "The weapon the player holds when the level starts."), si, new[] { "Secondary", "Primary", "Holstered" });
                    l.startWith = starts[si];

                    EditorGUILayout.Space();
                    var ammos = new[] { ModRules.LoadoutRules.AmmoDefault, ModRules.LoadoutRules.AmmoAmount, ModRules.LoadoutRules.AmmoInfinite };
                    int ai = Mathf.Max(0, Array.IndexOf(ammos, l.ammo));
                    ai = EditorGUILayout.Popup(new GUIContent("Ammo", "Game default = the game's normal starting ammo. Set amount = reserve rounds per weapon. Infinite = reloads never run out."),
                        ai, new[] { "Game default", "Set amount", "Infinite" });
                    l.ammo = ammos[ai];
                    if (l.ammo == ModRules.LoadoutRules.AmmoAmount)
                    {
                        using (new EditorGUI.IndentLevelScope())
                        {
                            if (l.primary != ModRules.LoadoutRules.None) l.primaryAmmo = AmmoField("Primary reserve", l.primaryAmmo, l.primary == ModRules.LoadoutRules.Weapon ? l.primaryWeapon : null, info);
                            if (l.secondary != ModRules.LoadoutRules.None) l.secondaryAmmo = AmmoField("Secondary reserve", l.secondaryAmmo, l.secondary == ModRules.LoadoutRules.Weapon ? l.secondaryWeapon : null, info);
                            EditorGUILayout.HelpBox("Reserve rounds, on top of the loaded magazine. Weapons sharing an ammo type share the total. Capped at what the player can carry.", MessageType.None);
                        }
                    }
                }
            }

            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(mod, "Mod Rules");
                EditorUtility.SetDirty(mod);
                AssetDatabase.SaveAssetIfDirty(mod);
            }

            // ---- live checks
            EditorGUILayout.Space();
            var issues = ModValidator.CheckRules(r, info);
            if (issues.Count == 0) EditorGUILayout.HelpBox("No problems. Build the mod to apply the rules.", MessageType.Info);
            foreach (var i in issues)
                EditorGUILayout.HelpBox($"{i.code}: {i.message}", i.severity == Severity.Error ? MessageType.Error : i.severity == Severity.Warning ? MessageType.Warning : MessageType.Info);
            EditorGUILayout.EndScrollView();
        }

        // "Player's own" / "None" / the game's weapons for that slot
        static void SlotField(string label, string slot, ref string mode, ref string weapon, SdkInfo info)
        {
            var names = info.weaponNames ?? new string[0];
            var slots = info.weaponSlots ?? new string[0];
            var fits = names.Where((n, i) => i >= slots.Length || string.IsNullOrEmpty(slots[i]) || slots[i] == slot).ToList();
            var options = new List<string> { "Player's own", "None" };
            options.AddRange(fits);
            int sel = mode == ModRules.LoadoutRules.None ? 1 : mode == ModRules.LoadoutRules.Weapon ? Mathf.Max(0, fits.IndexOf(weapon)) + 2 : 0;
            if (mode == ModRules.LoadoutRules.Weapon && !fits.Contains(weapon) && !string.IsNullOrEmpty(weapon)) { options.Add(weapon + " (not a " + slot + " weapon)"); sel = options.Count - 1; }
            int pick = EditorGUILayout.Popup(label, sel, options.ToArray());
            if (pick == sel) return;
            if (pick == 0) { mode = ModRules.LoadoutRules.Player; weapon = ""; }
            else if (pick == 1) { mode = ModRules.LoadoutRules.None; weapon = ""; }
            else if (pick - 2 < fits.Count) { mode = ModRules.LoadoutRules.Weapon; weapon = fits[pick - 2]; }
        }

        // a foldout of the gun's attachment slots: weapon's default / none / what fits
        static void AttachmentFields(ref bool open, string mode, string weapon, ModRules.Attachments att, SdkInfo info)
        {
            if (mode != ModRules.LoadoutRules.Weapon) return;
            int w = AttachmentCatalog.Weapon(info, weapon);
            if (w < 0 || info.attachmentIds == null || info.attachmentIds.Length == 0) return;
            using (new EditorGUI.IndentLevelScope())
            {
                int set = ModRules.Attachments.Slots.Count(s => !string.IsNullOrEmpty(att.Get(s.slot)));
                open = EditorGUILayout.Foldout(open, $"Attachments ({(set == 0 ? "weapon's default" : set + " changed")})", true);
                if (!open) return;
                using (new EditorGUI.IndentLevelScope())
                {
                    foreach (var s in ModRules.Attachments.Slots)
                    {
                        if (!AttachmentCatalog.HasSocket(info, w, s.socket)) continue;
                        var fit = AttachmentCatalog.Fitting(info, w, s.types);
                        var def = AttachmentCatalog.Default(info, w, s.slot);
                        var labels = new List<string> { "Weapon's default" + (string.IsNullOrEmpty(def) ? " (none)" : " (" + AttachmentCatalog.Name(info, def) + ")"), "None" };
                        labels.AddRange(fit.Select(i => info.attachmentNames[i] + (s.types.Length > 1 ? "  [" + info.attachmentTypes[i] + "]" : "")));
                        var cur = att.Get(s.slot);
                        int sel = string.IsNullOrEmpty(cur) ? 0 : cur == ModRules.Attachments.NoneId ? 1 : fit.FindIndex(i => info.attachmentIds[i] == cur) + 2;
                        if (sel < 0) { labels.Add(cur + " (doesn't fit)"); sel = labels.Count - 1; }
                        int pick = EditorGUILayout.Popup(s.label, sel, labels.ToArray());
                        if (pick == sel) continue;
                        att.Set(s.slot, pick == 0 ? "" : pick == 1 ? ModRules.Attachments.NoneId : pick - 2 < fit.Count ? info.attachmentIds[fit[pick - 2]] : cur);
                    }
                }
            }
        }

        // 0.25x-4x, snapped to quarters, 1 = the game's
        static float Scale(GUIContent label, float value)
        {
            var v = EditorGUILayout.Slider(label, value, ModRules.CombatRules.Min, ModRules.CombatRules.Max);
            return Mathf.Round(v * 4f) / 4f;
        }

        // "Game's" or a set value
        static int OptionalInt(GUIContent label, int value, int min, int max, int firstValue)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                bool set = value >= min;
                bool now = EditorGUILayout.Toggle(label, set, GUILayout.Width(EditorGUIUtility.labelWidth + 18));
                if (!now) { EditorGUILayout.LabelField("Game's", EditorStyles.miniLabel); return -1; }
                if (!set) value = firstValue;
                return EditorGUILayout.IntSlider(value, min, max);
            }
        }

        static int AmmoField(string label, int value, string weapon, SdkInfo info)
        {
            int mag = 0;
            int i = weapon == null ? -1 : Array.IndexOf(info.weaponNames ?? new string[0], weapon);
            if (i >= 0 && info.weaponMagazine != null && i < info.weaponMagazine.Length) mag = info.weaponMagazine[i];
            var v = Mathf.Max(0, EditorGUILayout.IntField(label, value));
            if (mag > 0) EditorGUILayout.LabelField(" ", $"about {v / (float)mag:0.#} magazines of {mag}", EditorStyles.miniLabel);
            return v;
        }
    }
}
