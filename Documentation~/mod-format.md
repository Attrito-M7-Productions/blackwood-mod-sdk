# Blackwood Mod SDK - mod format and workflow

## Workflow

1. Install this package into a **new Unity project of the same Unity version** (the version is in `sdk.json`; the
   validator refuses a different major.minor). Use the HDRP template/settings the game uses.
2. `Blackwood Mod SDK > New Mod...` creates `Assets/Mods/<id>/` (Scenes, Prefabs, Data, Art, Audio), a
   `<id>.moddef.asset` and an empty entry scene.
3. Author the level and its encounters with the game's own components. `Blackwood Mod SDK > Create > Encounter Kit`
   (or the `GameObject > Blackwood Mod SDK` menu) creates a wired coordinator / spawners / posts / hardpoints.
4. `Blackwood Mod SDK > Mod Manager`: **Validate**, then **Build**. Output goes to `BuiltMods/<id>/` and
   `BuiltMods/<id>-<version>.zip`.

Everything inside `Assets/Mods/<id>/` is the mod. Anything the mod uses from outside that folder is copied into its
bundle (the validator warns).

## Rules (the validator enforces these)

* **No code.** This SDK version cannot ship C#. Do not add scripts anywhere in the project: a runtime script outside an
  assembly definition is compiled into a second `Assembly-CSharp`, which hides the game's components (error
  `RUNTIME_SCRIPTS`). Editor-only scripts inside `Editor` folders are fine.
* **The stub assembly is not the game.** Components in the SDK have empty method bodies. You cannot play-test game
  logic in your own editor; test by installing the mod into the game (Mod Manager > *Build and install into game*).
* **Same Unity version** as `sdk.json`.
* A prefab/scene with a *missing script* component will not work in game (error `MISSING_SCRIPT`).
* **No game core in the mod** (error `CORE_IN_MOD`). The game supplies the player, camera, globals, UI, pools and
  scene loading when it runs your mod. Don't add JW_Global_script, SceneLoadManager, the pools, the player or camera.
* **Your events can't reach the core.** Use the mission coordinator instead: `call_UpdateSceneCard` (scene/health
  cards) and `call_SceneRuleUpdate` (scene rules). Wiring `JW_Global_script` directly is error `CORE_TARGET`.
* **No scene loading** (error `LEAVES_RUN`). Mods run as a sandbox. End a run with the coordinator's
  `Call_OnMissionEnd` (completed) or `Call_ForfeitToHub` (gave up); the game takes the player back to the menu.
  No money, progress or save data comes out of a mod run.
* **Pool names must exist in the game.** Spawners pick an enemy body with `_bindEnemyPoolType` (an index), enemy
  presets name a weapon (`PoolableWeapon`) and melee item (`PoolableMeleeItem`). The validator lists the valid
  values (`POOL_TYPE`, `POOL_WEAPON`, `POOL_MELEE`).
* **Pool sizes.** The game keeps a fixed number of enemies, weapons and melee items ready. The validator counts,
  per encounter coordinator (one wave), how many could be alive at once. Past the warm-up count the extras are
  created mid-fight (`POOL_PREWARM`, can hitch). Weapons and melee items also have a hard cap per type: past it,
  enemies spawn **without** that weapon or item (`POOL_WEAPON_CAP`, `POOL_MELEE_CAP`). The player's own weapons count
  toward the cap. Leaving `ResetEnemyPoolOnEncounter` on (the default) clears the previous wave's bodies first.
* **Wave mode:** one coordinator stage per wave, one encounter coordinator per wave. Wave complete ->
  `SetCustomRoundNumber` / `SwitchToStage` on the coordinator; death restarts at the current wave.
* Some fields of game components are not in the SDK (they use assets modders do not have, e.g. cloth physics, Steam
  or input-device types). Those stay at the game's defaults.

## mod.json (format version 1)

Written next to the bundles. The game reads it; do not edit it by hand.

| field | meaning |
|---|---|
| `formatVersion` | `1` |
| `id`, `name`, `version`, `author`, `description` | from the mod definition |
| `minGameVersion`, `maxGameVersion` | optional compatibility range (empty = any) |
| `sdkVersion`, `unityVersion`, `builtUtc` | provenance |
| `modApi`, `gameVersion` | the game's mod API level and game version the SDK came from; a game with a lower level, or an older version, refuses the mod ("update the game") |
| `uses` | game types, `prefab:`, `look:` and `mixer:` names the mod's data depends on; a newer game refuses the mod only if one of them changed since `modApi` |
| `entryScene` | asset path of the scene to open (empty for content-only mods) |
| `dependencies` | `[{ "id", "minVersion" }]` other mods that must be loaded first |
| `bundles` | `[{ "file", "kind": "scenes" \| "assets", "size", "sha256" }]` |

Unity cannot put scenes and other assets in one bundle, so a mod has up to two: `<id>.scenes` and `<id>.assets`.
Bundles are built for Windows x64 with chunk-based compression.

## For maintainers

* `build_sdk.py` builds the stub (`Tools/ModStubGen`), writes `sdk.json`, writes deterministic `.meta` files and packs
  `Library/ModSdk/com.blkwd.modsdk-<version>.tgz`.
* **Never change the GUID of `Runtime/Plugins/Assembly-CSharp.dll`** (it is derived from the file's path in the
  package). Mods reference the game's scripts through that GUID; changing it breaks every existing mod.
* Rebuild the SDK for every game release and bump the package version.
