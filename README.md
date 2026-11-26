# Blackwood Mod SDK

Unity package for authoring levels, encounters and content for the game. Start with the
[Creator Guide](Documentation~/creator-guide.md) (**Blackwood Mod SDK > Creator Guide** opens it) and the example mod (**Blackwood Mod SDK > Import Example Mod (Wave
Arena)**). The file format the game reads: [Documentation~/mod-format.md](Documentation~/mod-format.md).

Menu: `Blackwood Mod SDK` (New Mod, Mod Manager, Wave Kit, Create > Encounter Kit) and `GameObject > Blackwood Mod SDK`.

## Install

You need **Unity 6000.5.3f1** (Unity 6.5) and Git installed.

1. Create a new project (the **3D** or **High Definition 3D** template).
2. **Window > Package Manager > + > Install package from git URL...** and enter
   `https://github.com/Attrito-M7-Productions/blackwood-mod-sdk.git`
   (add `#v0.18.6` at the end to get exactly that version).
3. **Blackwood Mod SDK > Set Up Project (Layers, Tags, HDRP)**, then follow the steps below or import the example mod.

Each release is also attached to the GitHub release as a `.tgz` (**Install package from tarball...**).

## Wave mode in nine steps

1. **New Mod...** creates the mod folder and its scene (and sets the project's layers, tags and HDRP settings to the game's;
   rerun anytime from **Set Up Project (Layers, Tags, HDRP)**).
2. Build the level (floor, walls and props on the `Level` layer, materials on HDRP shaders such as `HDRP/Lit`), add
   **Border Walls** where the player could leave the map, then add a `NavMeshSurface` and bake it.
3. Place a **Player Start** and a few **Wave Spawn Points** out of the player's sight (`GameObject > Blackwood Mod SDK`).
4. **Wave Kit**: set enemy types and how many of each per wave, then **Generate waves**. Fix anything it flags.
5. **Cover**: select the props to fight around, then **GameObject > Blackwood Mod SDK > Cover > Fit Cover To Selected
   Props (Player + Enemies)**. Players get a cover/parkour volume per prop (up to 1.2 m = vault, up to 1.9 m = climb,
   taller = cover only); enemies get cover posts around it (low cover: pop up; high cover: lean out the ends), on the
   NavMesh, facing the prop. Bake the NavMesh first. The prop itself needs a solid collider on `Level`.
6. **Lighting and look**: **Blackwood Mod SDK > Lighting > Add Lighting Setup to Scene** gives the level the game's
   day Sun and Moon, a stage look, a probe volume and a reflection probe, then **Bake Lighting**. Pick the level's look
   from the game's in **Stage Look...** (custom volume profiles are rejected: mods look like the game). Night instead of
   day: GameObject > Blackwood Mod SDK > Lighting > Sun and Moon - Night. New mods bake with the game's draft preset;
   switch to **Use Final Settings** before release.
7. **Sound**: add sounds from GameObject > Blackwood Mod SDK > Sound (ambient loops, radios, effects) with your own
   clips. Every AudioSource must use a group of the game's mixer, so the player's volume settings apply. Then
   **Blackwood Mod SDK > Sound > Add Steam Audio to Scene** and **Bake Steam Audio** for the game's reflections and
   reverb (Steam Audio comes with the SDK; don't install another copy).
8. **Game props**: **Blackwood Mod SDK > Game Prefabs** places the game's destructibles, explosives, throwables and
   environmental takedowns. You see a box the size of the real prop; the game puts the real one there. Place solid props
   before baking the NavMesh. A wall takedown needs a wall where its box shows it.
9. Add open posts (enemies standing in the open) under the post library if you want them, then validate and build in
   the **Mod Manager**. On the mod definition, pick its **Category** (or leave Auto) and a **Preview Image** (16:9 PNG
   or JPG): the game's Workshop Contents screen lists the mod under that category with that card image.

## Publishing to the Steam Workshop

In the **Mod Manager**, select the mod and press **Publish to Workshop** (Windows editor, with Steam running and logged
in to the account that owns Blackwood). It validates, builds and uploads the mod: title, description, preview image,
its category as the Workshop tag, and an optional change note. The item id is saved on the mod definition
(**Workshop Id**), so the same button then says **Update on Workshop** and updates that item.

* **Workshop Visibility** on the definition (default Private) is used until the item's first upload succeeds. After
  that, change it on the item's Steam page (**Open item page**).
* The preview image has to be 1 MB or smaller (Steam's limit). A JPG keeps a 16:9 image well under it.
* If Steam asks you to accept the Workshop agreement, your item stays hidden until you do
  (**Open the Steam Workshop agreement**).
* To publish a copy as a brand new item, clear **Workshop Id** on the definition first.
* The SDK brings its own Steamworks.NET (MIT). Don't add the Steamworks.NET package to the mod project as well.

## License

The SDK's code and documentation: Apache License 2.0 ([LICENSE](LICENSE)). The game content in the package (the game's
scripts DLL, looks, render, lighting and audio settings, game data) may only be used to make mods for Blackwood
([LICENSE-GAME-CONTENT.md](LICENSE-GAME-CONTENT.md)). Details and third-party components: [NOTICE](NOTICE).
