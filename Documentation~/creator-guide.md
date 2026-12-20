# Blackwood Mod SDK: Creator Guide

This guide takes you from an empty Unity project to your own mod in Blackwood, and then onto the Steam Workshop.

**How to read it:** do **Before you start** and **Your first hour** in order. They take about an hour and end with a
mod running in the game. Everything after that is for when you need it. You can open this guide again at any time from
**Blackwood Mod SDK > Creator Guide** (the menu at the top of Unity), or the **Guide** button in the Mod Manager.

**With screenshots:** the [wiki](https://github.com/Attrito-M7-Productions/blackwood-mod-sdk/wiki) has the same steps,
page by page, with pictures of every window.

---

## What you can make

* **Wave missions**: a level where enemies come in waves, with the game's enemies, weapons, cover and parkour.
* **Time trials**: a race track for the game's car. Players race the clock and a ghost: their own best run, or a
  player from the track's Steam leaderboard.
* **Drift events**: an area for the game's car. Players score points with drifts and tricks before the clock runs out.
* **Maps**: a level the player can walk around in.
* **Content**: prefabs and data other mods can use (no level of its own).

A mod is built from the game's own components and props, plus your own models, materials, textures and sounds.

A few things to know before you start:
* A mod is played as a **separate run**. Money, progress, unlocks and saves don't carry over in either direction, and
  Steam achievements and stats are off while it runs.
* Mods can't contain code (C# scripts).
* Mods can't use the game's own levels, characters or art, apart from the game props that come with the SDK.
* Mods always look like the game: their lighting and colour come from the game's stage looks.

---

## Words used in this guide

Unity has its own names for its windows. These are the ones this guide uses:

| Word | What it is |
|---|---|
| **Scene** | One level. It's saved as a `.unity` file. |
| **Scene view** | The big 3D view where you look around the level and move things. Hold the right mouse button and use W A S D to fly; scroll to move closer. |
| **Hierarchy** | The list of everything in the open scene (usually on the left). Click a name there to select it. |
| **Inspector** | The panel showing the selected object's settings (usually on the right). |
| **Project window** | Your files (usually at the bottom). |
| **Console** | Unity's message list: **Window > General > Console**. The SDK writes what it did there. |
| **Game object** | Anything in the Hierarchy: a wall, a light, a camera. |
| **Mod definition** | The file with your mod's name, id and version (`<id>.moddef.asset`). |
| **Validate** | Check the mod for problems. **Build**: turn it into files the game can load. **Install**: copy those files into the game. |

---

## Before you start

You need:
* **Windows**.
* **Unity 6000.5.3f1**, exactly that version. Mods built with any other version don't load. To get it: Unity Hub >
  **Installs** > **Install Editor** > **Archive** tab, then find 6000.5.3f1.
* **Blackwood** on Steam, to test and publish your mod.
* The SDK file, `com.blkwd.modsdk-<version>.tgz`.

### Set up a project

1. In Unity Hub, press **New project**, pick Unity 6000.5.3f1 and the **3D** template, and create it. (The SDK switches
   the project to the game's HDRP graphics for you.)
2. In Unity, open **Window > Package Manager**. Press the **+** at the top left, choose **Install package from
   tarball...**, and pick the SDK `.tgz` file.
   * The first time takes a while: Unity installs the packages the SDK needs.
   * If Unity warns that the package is **unsigned**, close the warning. It's unsigned because it comes from us, not
     from the Asset Store.
3. From the top menu, run **Blackwood Mod SDK > Set Up Project (Layers, Tags, HDRP)**. It gives the project the game's
   layers, graphics settings, lighting presets, stage looks and sound mixer.

**After every SDK update, run Set Up Project again.**

Don't add your own copy of Steam Audio or Steamworks.NET to the project. The SDK brings the game's versions.

---

## Your first hour

You'll open the example mod, check it, and play it in the game. Your own mods work the same way.

### 1. Open the example

Run **Blackwood Mod SDK > Import Example Mod (Wave Arena)**. The example's level opens. Look at the Hierarchy:

| Object | What it is |
|---|---|
| `Level` | The arena: floor, walls and cover blocks. |
| `Player Start` | Where the player appears. |
| `Wave Spawn Points` | Where enemies come in, out of the player's sight. |
| `Mission`, `EncounterWaveCollection`, `Encounter_GlobalSetup` | The waves, made by the Wave Kit. |
| `Cover Volumes` | Where the player can take cover and vault or climb, made by the Cover Kit. |
| `Borders` | Invisible walls that keep the player in the map. |
| `Lighting` | The game's sun and moon, a stage look and the baked light. |
| `Sounds` | Empty: a place for your own sounds. |
| `Steam Audio` | The data for the game's echoes and reverb. |
| `Game Props` | The game's breakable props, an explosive, a throwable and a wall takedown. |

![The example's level in the Scene view: cover blocks, the takedown wall and the game props shown as their real models inside their size outlines](images/scene-view.png)

### 2. Check and build it

1. Open **Blackwood Mod SDK > Mod Manager**.
2. In its list, click **Wave Arena (Example)**.
3. Press **Validate**. Messages appear under the buttons. There should be no errors (red). The **?** next to a
   message explains it.
4. Press **Build**. When it's done, a line under the buttons starts with **Built**. If a build fails, a message says why.

![The Mod Manager, with Rules next to Validate and Build](images/mod-manager.png)

### 3. Put it into the game

The game loads mods from its **Mods folder**:
`C:\Users\<you>\AppData\LocalLow\AttritoM7 Productions\Blackwood\Mods`

1. In the Mod Manager, find **Game Mods folder** and press **...** next to it.
2. Go to `C:\Users\<you>\AppData\LocalLow\AttritoM7 Productions\Blackwood` and select the **Mods** folder. (If there's
   no Mods folder, make one there.) The `AppData` folder is hidden in File Explorer: type `%USERPROFILE%\AppData\LocalLow`
   into the address bar of the folder picker to get there.
3. Close the game if it's running.
4. Make sure the right mod is selected in the Mod Manager's list, then press **Build and install into game**.
5. A message says **Installed**, with the folder it went into. The Console says the same. If it says the install
   failed, read the reason: usually the game was still running.

You only set the Mods folder once. Every project on this PC uses the same setting.

### 4. Play it

1. Start Blackwood.
2. On the main menu, open **Workshop Content**, pick **Wave Based Missions**, and play *Wave Arena*.

That's the whole loop: **change something, Build and install, start the game.** Your own mod works the same way.

---

## Making your own mod

**Blackwood Mod SDK > New Mod...** asks for an id, a name and an author, and creates `Assets/Mods/<id>/` with a level scene and a
**mod definition** (`<id>.moddef.asset`). Everything inside that folder is your mod; keep your models, materials,
textures and sounds in it.

![New Mod](images/new-mod.png)

### The mod definition

| Field | |
|---|---|
| **Mod Id** | Unique, 3-32 characters: lowercase letters, digits, `-`, `_`. Never change it after publishing. |
| **Display Name**, **Author**, **Description** | What players see. The description can use `<b>bold</b>` and `<i>italic</i>`. |
| **Version** | `1.0.0` style. Raise it with every update. |
| **Category** | Where the game lists it: Custom Missions, Wave Based Missions, Maps or Others. *Auto* picks for you. |
| **Preview Image** | The card image in the game and on the Workshop: a 16:9 PNG or JPG, 1 MB or smaller. Keep it **outside** the mod folder. |
| **Min/Max Game Version** | Leave empty unless you know your mod only works with some game versions. |
| **Entry Scene** | The level the game opens. Empty for a content-only mod. |
| **Workshop Id**, **Workshop Visibility** | Filled in by publishing; see **Publishing**. |

### A wave mission, step by step

1. **Build the level.** Floor, walls and props on the **Level** layer with solid colliders (anything on *Default* is
   walked on but enemies see through it and the player can't take cover on it). Use HDRP materials (`HDRP/Lit`).
   Add **GameObject > Blackwood Mod SDK > Border Wall** wherever the player could leave the map.
   **Imported environments** (city packs, kitbashed streets) usually come as thousands of small pieces, each with its
   own collider, and the game runs slowly however small each one is. Once the NavMesh and Player Start are in (steps 2
   and 3), open **Blackwood Mod SDK > Optimize Level...**: **Remove Hidden** deletes the pieces no player can see from
   where they can walk, **Merge** combines the rest into one renderer per material per grid cell and one collider per
   cell. Each step is one undo. Then bake the NavMesh again (and later the lighting and Steam Audio).
2. **NavMesh.** **Blackwood Mod SDK > NavMesh > Set Up and Bake**. It adds a *NavMesh Surface* if there is none, sets
   it up like the game's levels (colliders, the layers enemies collide with), keeps the NavMesh off cover volumes, bakes,
   and saves the NavMesh next to the scene. Then it moves cover posts that ended up off the NavMesh back onto it
   (or removes them when there's no walkable ground near) and checks every spawn point can reach the Player Start.
   Run it again whenever the level or its solid props change. Low cover (bags, crates) on its own isn't high enough
   to cut the NavMesh, so without the blockers enemies try to walk through it and get stuck;
   **NavMesh > Block Cover Volumes** adds them to existing cover volumes without a bake.
3. **Player and spawns.** **GameObject > Blackwood Mod SDK > Player Start**, then a few **Wave Spawn Points** out of the
   player's sight.
4. **Waves.** **Blackwood Mod SDK > Wave Kit**: add enemy types (body, weapon, melee item), set how many of each come
   in each wave, then **Generate waves**. It builds the mission and waves in the scene and refits the hardpoint zone.
   **Last wave repeats** makes the run endless: every time the last wave is cleared it starts again and the round
   counts up. With **Extra enemies per repeat** it grows each round (copies of that wave's own enemies, so the mix
   stays the same) up to **Grows up to**; **Tougher per repeat** makes enemies take a little less damage each round,
   down to **Toughest**. **Enemies push harder each repeat** turns on flanking for the endless wave: when the group
   loses sight of the player, enemies circle round behind them, a little sooner and closer every round, and every
   2 rounds one more enemy attacks and one fewer camps at a far post. The steps and limits are on the wave's
   **BW Wave Escalation** component. The Wave Kit warns when the grown wave needs more of one gun than the game has.
   Dying starts the run over from wave 1.
   **Actions** on a wave's row set what happens to the player when that wave starts: give a weapon (in hand or
   holstered; it replaces the gun in that slot, and a player already carrying it keeps theirs), give a melee item, refill ammo, heal to a set health (instead of the
   kit's top-up) or set armor. For the endless last wave, **Also on every repeat** runs them again each round.

   ![The Wave Kit with the example's three waves, an endless last wave and wave 2's actions](images/wave-kit.png)
5. **Cover.** Select the props to fight around and use **GameObject > Blackwood Mod SDK > Cover > Fit Cover To Selected
   Props (Player + Enemies)**. The player gets a cover volume per prop (up to 1.2 m: vault, up to 1.9 m: climb, taller:
   cover only); enemies get cover posts around it on the NavMesh. Bake the NavMesh first.
6. **Lighting.** **Blackwood Mod SDK > Lighting > Add Lighting Setup to Scene**, pick a look in **Stage Look...**, then
   **Bake Lighting**. Bakes use the fast draft preset; switch to **Use Final Settings (release quality)** before you
   publish. Night instead of day: **GameObject > Blackwood Mod SDK > Lighting > Sun and Moon - Night**.

   Bakes take their sky light from the scene's static lighting sky; **Lighting Setup**, **Stage Look...** and **Bake
   Lighting** point it at the stage look's sky for you. Without it the shade comes out nearly black in the game.

   **Exposure**: **Blackwood Mod SDK > Lighting > Exposure...** sets a fixed exposure and how strong the baked light is,
   on top of the stage look. Higher exposure = darker. Two cases need it:
   * **Outdoors in full sun.** The game's automatic exposure stops at EV 14, a stop short of daylight, so sunlit
     streets burn out to white, colours wash out and skin turns orange. About **EV 14.5** looks right. The Day sun
     (Lighting Setup, or **Sun and Moon - Day**) adds it by itself.
   * **Levels lit for another pipeline or brightness**, like an imported night city: the automatic exposure would
     brighten a dark night into day, and lamps baked for another pipeline come out dim. Night streets: about 5-6.
   Nothing else of the look changes.

   **Light leaks**: walls and roofs made of single-sided planes let the sun through from behind.
   **Lighting > Two-Sided Shadows** makes every static renderer cast shadows from both sides; bake again after it.

   **Fake interiors**: buildings the player never enters can show rooms behind their windows.
   **GameObject > Blackwood Mod SDK > Fake Interior Box** makes one, or select boxes you have and use **Blackwood Mod
   SDK > Create > Fake Interiors On Selected**. Each side is split into rooms with depth, at one draw call per box.
   Room size and brightness are on the two materials in `Assets/BlackwoodModSdk/Interiors`.
7. **Sound.** Add sounds from **GameObject > Blackwood Mod SDK > Sound** with your own clips; every AudioSource has to
   play through a group of the game's mixer so the player's volume settings apply. Then **Blackwood Mod SDK > Sound >
   Add Steam Audio to Scene** and **Bake Steam Audio** for the game's reflections and reverb.

   **Level music** (optional) works like the game's missions: **Blackwood Mod SDK > Sound > Add Level Music** adds a
   *Level Music* object (the game's music choreographer) and a stage asset in your mod's `Data/Music` folder, with two
   stages, *Calm* and *Combat*. Each stage has a clip, whether it loops, a fade-in time, a volume, and optionally
   *Auto Advance To* another stage when a non-looping clip ends. Put your clips on the stages, then
   **Use Game Music Import Settings** so they stream like the game's music. In the **Wave Kit**, the **Music** column
   picks the stage each wave starts (*(keep)* leaves the current one playing); Generate wires it up. Anywhere else, any
   event can call **PlayStage** on *Level Music* with a stage name, the same way the game's levels do. Switching
   stages crossfades. A level has one music player; the game routes it through the player's **Music** slider. Mods
   can't use the game's own soundtrack.
8. **Game props.** **Blackwood Mod SDK > Game Prefabs** places the game's destructibles, explosives, throwables and
   environmental takedowns. You see a look-alike of the real prop (its shape and colours) inside a faint outline of
   the space it takes; the game swaps in the real one. Place solid props before baking the NavMesh. A wall takedown has
   no model of its own: it shows as a box, and needs a Level wall behind it, where its box shows. Scenes made with an
   older SDK get the models when you open them (save the scene to keep them).

   ![Game Prefabs](images/game-prefabs.png)
   **Weapon pickups:** **GameObject > Blackwood Mod SDK > Weapon Pickup**, then pick the gun. The game drops that gun
   there, with a full magazine, once the level has loaded; in the editor it shows as an orange outline with the gun's
   name. Put one inside a wave's object (under *EncounterWaveCollection*) and it drops when that wave starts instead.
   Change the gun later with **Blackwood Mod SDK > Create > Set Weapon of Selected Pickups...**. Each pickup uses one
   of that gun's slots in the game's weapon pool for the whole run, the same pool the enemies' guns come from.
9. **Rules.** **Blackwood Mod SDK > Mod Rules** (or **Rules** in the Mod Manager) sets what your mod changes in the
   game for its run:
   * **Starting loadout.** *Player's own* (default) uses the weapons they equipped in the game, like the game's
     missions. *Set by this mod* lets you pick the primary and secondary (or *None*), a melee item and which weapon is
     in hand at the start. Only weapons that fit a slot are listed: rifles and shotguns are primaries, pistols are
     secondaries. Under a picked weapon, **Attachments** lists the gun's slots (sight, muzzle, barrel, foregrip,
     stock, magazine, rails): *Weapon's default*, *None*, or any attachment that fits that gun there. A setup that
     would leave the gun unable to fire falls back to its defaults in the game.

     What you leave unset with *Set by this mod*:
     * A slot on *Player's own* gets the gun the player equipped, with their own attachments.
     * Attachments you don't change on your gun are **the gun's defaults**, not the player's build of that gun, so
       your map plays the same for everyone.
     * No melee item picked = none (the game's missions don't hand one out either).
     * The weapon in hand defaults to the secondary, as in the game's missions.
   * **Ammo.** *Game default* (the game's normal starting ammo, never the player's own ammo boxes), *Set amount*
     (reserve rounds per weapon, on top of the loaded magazine) or *Infinite* (reloads never run out).
   * **Player.** Starting health (out of 100) and armor, health regeneration on or off, and which moves are allowed
     (sprint, cover, parkour, dive, roll, weapon throw). A mod can only switch moves off; the game still locks them
     where it always does (cutscenes). With regeneration on, health comes back after a few seconds without damage,
     up to the next quarter.
   * **Combat.** How hard enemies hit the player and how hard enemies get hit (0.25x to 4x, 1 = the game's).
     Takedowns, grapples and cutscene kills always kill, whatever the setting.
   * **Difficulty.** *Player's choice* or locked to one difficulty. While locked, the difficulty in the pause menu's
     settings is greyed out.

   The player's own weapons, ammo and difficulty come back when the run ends. Rules take effect when you build.
10. **Validate and build** in the **Mod Manager**, then test it in the game.

**Tip:** the example mod is a good place to copy parts from. To start from it, duplicate its folder into `Assets/Mods/`,
rename the definition and give it a new **Mod Id**.

### A time trial, step by step

A time trial is a level with a road and a **Race Kit** track on it. The game brings the car, the countdown, the
timing, resets, the results screen, best times, the leaderboard and a ghost to race; you build the track.

1. **Make the level**: the road and everything around it, with colliders (the car drives on colliders). Put road and
   level geometry on the **Level** layer. Leave room: the car is about 2 x 5 m and fast.
2. Open **Blackwood Mod SDK > Race Kit**.
3. **Place Car Start**: move the Scene view to where the race starts and press the button. The green box is the car,
   the arrow its nose. Pick the **Car** (the game's cars).
4. **Create Track**: makes the track and its **finish line** 15 m in front of the car.
5. **Add Checkpoints** along the route, in driving order: move the Scene view to each spot and press
   **Add Checkpoint**. New checkpoints go before the finish, so the finish stays last. Reorder with **Up**/**Down**.
   * Each checkpoint is a **gate** (the blue box): the car's centre has to go through it, driving forward (the arrow).
     Make it as wide as the road and a few metres deep: select it and set its **Size**.
   * **Aim gates along the route** turns every gate to face the way the car comes through.
   * **Put gates on the ground** drops the gates and the Car Start onto the road. A reset puts the car on the last
     gate it went through, so there has to be road under every gate.
6. **Laps**: 1 for a point-to-point (sprint) track. For a circuit (2 or more), leave the finish line just in front of
   the car: the first pass at the start doesn't count, every lap ends when the car comes back through it.
7. Pick the **Ghost to race**:
   * **Your Best**: the player's own best run (the default).
   * **Player Ahead**: the player one place above them on the track's Steam leaderboard. While they have no time yet,
     it's the number 1. A new best moves them up, so the next race is against the next player.
   * **Top Player**: the leaderboard's number 1.

   Leaderboard ghosts need Steam and a mod from the Workshop (leaderboards are off for a mod copied into the Mods
   folder). Otherwise, or when that player's ghost can't be loaded, the player races their own best.
8. Set **Reset below** and **Reset when flipped** if your track needs it (falling off, or a car on its roof, puts the
   car back on its last gate).
9. **Validate and build** in the **Mod Manager**. The mod's category becomes **Time Trials** by itself.

In the game the checkpoints are invisible: a marker shows the player the next one and how far it is. Add your own
cones, arches or signs to make the route clear. The player's best time and ghost are kept per track: moving or
resizing a gate, or changing the laps, starts a fresh best.

**Want to try it first?** **Demo Circuit** in the Race Kit makes a flat 400 m pad with a 2-lap circuit at the Scene
view centre. Build it and race it in the game.

### A drift event, step by step

A drift event is a timed score attack in the game's car, using the scoring of the game's own Parking Lot challenge.
Drifts, burnouts, high speed, 180 spins and J-turns score points. Points build into a chain with a multiplier, and the
chain is added to the score a moment after the player stops scoring. A hard crash loses the chain. Doing the same
thing in the same spot over and over is worth less and less, so players have to use the whole area. The game brings
the car, the countdown, the scoring, resets, the results screen, best scores and the leaderboard; you build the area.

1. **Make the level**: somewhere with room to slide a car: a car park, an empty lot, a wide road or an industrial
   yard. Give it colliders and put it on the **Level** layer. Walls, pillars and parked cars make it interesting, but
   hitting them hard counts as a crash.
2. Open **Blackwood Mod SDK > Race Kit**.
3. **Place Car Start** where the event begins and pick the **Car**.
4. **Create Drift Event** (under **Drift event**). Set:
   * **Length**: how long the event lasts, in seconds. The game's own challenge is 180 (3 minutes).
   * **Bronze**, **Silver** and **Gold score**: the points for each medal, lowest first.
   * **Crashes allowed**: hard crashes before the run fails. 0 means crashes never end the run.
   * **Reset below** and **Reset when flipped**: when the car is put back at the start.
5. **Validate and build** in the **Mod Manager**. The mod's category becomes **Drift Events** by itself.

A mod is either a time trial or a drift event, not both. The player's best score and the leaderboard are kept per
event: changing the length, the crashes allowed or the car starts a fresh one (the medal targets don't).

**Picking the medal targets:** play your event a few times. A good run of yours is about silver; gold should take
real practice.

### A cutscene, step by step

The **Cutscene Kit** makes cutscenes the way the game's own levels do: camera shots, enemies walking in and taunting,
the player walking into place, a title and subtitles.

A cutscene usually plays **before a wave**:
* The **intro** plays when the mission starts, before wave 1.
* Others play when the wave before theirs is cleared, like reinforcements arriving before wave 4.
* Its enemies **are** that wave. When the cutscene ends they don't vanish: they start fighting from where they stand.

**Plays** in the kit sets what starts it:
* **Before A Wave**: as above.
* **When The Last Wave Is Cleared**: the mission's outro. The mission ends when it's over. (Not with an endless last
  wave: that wave never ends.)
* **When The Player Enters An Area**: once, when the player walks into the **Trigger Area** box under the cutscene.
  Move and size the box in the Scene view.
* **Nothing (I Call It Myself)**: call the cutscene's **Play Cinematic Sequence** from your own event.

There are two ways to make one:
* **With the kit's plan** (steps 1 to 7 below): you set shots, marks and animations in the kit and it builds the
  Timeline for you.
* **By hand in the Timeline window**, like the game's own missions: see "Make a cutscene by hand" after step 7.

Open **Blackwood Mod SDK > Cutscene Kit**. Keep it open next to the Scene view the whole time.

#### 1. Make the cutscene

1. Press **New**. A new object named **Intro Cutscene** appears in the Hierarchy. (The first cutscene is always the
   intro. To rename it, right-click it in the Hierarchy and choose **Rename**.)
2. **Plays** is **Before A Wave** and **Before Wave** is 1. For a cutscene before a later wave, set that wave's
   number.

To get rid of a cutscene, select it and press **Delete** in the kit. Don't delete it in the Hierarchy: the kit's
Delete also gives the wave its normal start back.

#### 2. Add the shots

A **shot** is one camera. It glides from a **start view** to an **end view** over its length. You set both views by
moving the Scene view, then pressing a button.

Add all your shots first, then set their ends:

1. A new cutscene already has **Shot 1**. Fly the Scene view to where Shot 1 starts and press **Start = Scene View** on
   Shot 1.
2. For each more shot: fly to where it starts and press **Add Shot From Scene View** (at the bottom of the shots).
3. Now give each shot except the last its end view: fly to where it should end and press **End = Scene View** on that
   shot. (Until you do, the shot holds still.)
4. Set each shot's length in seconds.

Good to know:
* **Look From Start** and **Look From End** move the Scene view back to a shot's view, so you can check or change it.
* **Start = Scene View** replaces a shot's start view.
* The **last shot's end is set for you**. The kit shows *End: the game camera (automatic)*: the camera ends exactly
  where the gameplay camera will be (behind the player's right shoulder), so there's no jump when play starts. Start the
  last shot somewhere behind the player. To set the end yourself instead, untick **End On The Game Camera**.
* **From The Shot Before** sets how one shot changes to the next: *Blend* glides, *Fade* dips to black, *Cut* cuts.
  *Auto* glides when the two cameras are close and fades when they're far apart.
* **Fade In From Black** starts the whole cutscene from black.

#### 3. Move the player (optional)

Without anything set, the player just stands at the cutscene's spot in the gameplay pose, gun out.

To give the player a single animation, pick it in **Animation** (idle, walk, sprint, a few more).

To make the player do several things one after another, press **Add Player Step** once per step:
* Each step has an **Animation** and a blue mark in the Scene view, labelled *Player 1*, *Player 2* and so on.
* The first step starts at the cutscene object's position, facing the way it faces.
* A **walk** or **sprint** walks the player in a straight line to the step's mark. Drag the mark in the Scene view.
* An **idle** (or another standing animation) plays where the player stands, turned to face the mark, for the step's
  **Seconds**.
* After the last step, the player stands on its mark until the cutscene ends. A ring marked *Player ends here* shows
  where gameplay starts.
* Tick **Hide The Gun** on a step where holding a gun would look wrong. The gun comes back at the end.

In a cutscene before a later wave, the player is wherever they were when the last wave was cleared. With no animation
they stay there (so pick shots that don't need them). With an animation or steps they're moved to the cutscene's spot
first.

#### 4. Set up the enemies

With **Enemies From The Wave** ticked, the cutscene uses that wave's enemies: the same types, guns and number as in the
Wave Kit. If you change the waves later, the cutscene follows.

Each enemy has two marks in the Scene view: **red** where it starts and **green** where it ends. Drag them.
* **Walk**: how it walks from red to green (gun up, gun down, fists up).
* **Then**: what it does when it arrives (aim, taunt, back off), facing the player.
* **Starts At (s)**: how many seconds into the cutscene it starts walking.
* The kit warns you when a walk goes into a wall.

Your own animations: in **Walk** or **Then**, pick *(your own clip)*, then set **Or Your Own Walk** / **Or Your Own
Clip**. Any humanoid animation works (import its model with Rig set to Humanoid; a Mixamo download is fine). A walk
needs root motion.

#### 5. Title and subtitles (optional)

Open **Title and subtitles**: a big title, a smaller line **Under The Title**, and subtitle lines with a start time.

#### 6. Build it and check the length

1. Press **Build**. It makes the cameras and the timeline, and hooks the cutscene into its wave.
2. Look at **Length**. The cutscene is exactly as long as its shots added together. If the player, the enemies, the
   title or subtitles need longer, a yellow warning says by how much. Press **Make The Last Shot Longer** and **Build**
   again.
3. Press **Open Timeline** and drag the white line to preview it in the Scene view. (Change things in the kit, not in
   the Timeline: Build remakes the timeline from the kit's plan.)
4. Turn on **Preview With Stand-ins** to see the player and the enemies while you scrub or press Play in the Timeline
   window. They're white copies of the game's characters. They're saved with the scene but tagged EditorOnly, so
   they're never put into your mod: the game uses the real player and enemies. They stay on after Build. Turn the
   button off to remove them.
5. Turn on **Preview Through The Cameras** to see the cutscene the way the player will, through its own cameras.
   It opens the **Game** tab: scrub or press Play in the Timeline window and watch it there. It adds a preview
   camera, tagged EditorOnly like the stand-ins, so it's never put into your mod. Turn the button off to remove it.

#### 7. See it in the game

**Build** only changes your scene. To play it in the game:
1. Close the game.
2. Press **Build Mod And Install Into Game** in the kit (it saves the scene, builds the mod and installs it).
3. Start the game and play the mod.

### Make a cutscene by hand

This is how the game's own missions make theirs: you work in Unity's Timeline window, and the kit only sets the
cutscene up and hooks it into the mission.

1. Make the cutscene with **New** (or take one the kit built) and press **Make It By Hand In The Timeline**. What the
   kit built so far stays as your starting point. From now on **Build** is called **Set Up And Wire**: it adds the
   tracks the game needs if they're missing, sets the cutscene up and hooks it into the mission. It never changes
   your tracks, clips or keys.
2. Pick what starts it under **Plays**. List its **Enemies** (their types; before a wave they're that wave's). Press
   **Set Up And Wire**.
3. Turn on **Preview With Stand-ins** and **Preview Through The Cameras**, and press **Open Timeline**. Watch the
   **Game** tab to see it through your cameras.
4. Work in the Timeline window. The game knows these tracks by name, so keep their names:
   * **cameraTrack**: the shots. Frame the Scene view and press **Add Camera From Scene View** in the kit: it puts a
     camera on screen at the playhead for 3 s. Drag the shot's ends to change that. To move a camera, select it,
     press the red record button on its **Move** track and move it at different times.
   * **AttackerTrack**: the player. Drag animation clips onto it: the game's are in
     `Packages/com.blkwd.modsdk/Animations`, or bring your own (a Mixamo download is fine: set its model's **Rig >
     Animation Type** to **Humanoid** first, or nothing moves). Set where each clip plays in the clip's
     Inspector (Clip Transform Offsets). These are in the cutscene's space: the game puts the player under the
     cutscene while it plays.
   * **_GetXEnemy0**, **_GetXEnemy1** and so on: the enemies, in the order of the kit's Enemies list. Their clip
     positions are in world space.
   * **Subtitles**: the game's subtitle line. Add a clip and type its text in the Inspector.
   * **Actions**: moments where the game does something. Put the playhead there, pick an action in the kit (an enemy
     shoots or dies, the player takes cover, hides the guns, the game's sound fades) and press **Add Action**.
   * Anything else Timeline has works too: audio, switching objects on and off, animating props.
5. Press **Set Up And Wire** again after you change the enemies or what starts it, and before you install. (It sets
   the skip point from the Timeline's length.)

Your own models on the player or enemy tracks: tag them **EditorOnly**, or they'd be put into the mod and stand in
the level. The validator warns about it.

**Back To The Kit's Plan** lets the kit build it again: the next Build replaces everything you made by hand.

#### More

* **Camera Hand-over** turns the player's camera to match the last shot when the cutscene ends. **Turn The Player
  Too** turns the player with it.
* **Skippable**: players can hold a button to skip it.
* The kit's plan is saved next to its timeline (`<name>.cutscene.asset`). It's for the editor only and isn't packed
  into the mod.
* After you change the waves in the Wave Kit, before-wave cutscenes update by themselves. If there are fewer waves
  now, the validator tells you which cutscene points at a wave that's gone.
* The endless last wave can have a cutscene before its first round, but it can't take the cutscene's enemies.
* People who aren't enemies (bystanders, a contact) aren't in the kit yet: place your own humanoid model and animate it
  in the Timeline yourself.
* The SDK comes with a short list of the game's animations (`Packages/com.blkwd.modsdk/Animations`). They work on the
  player, the game's enemies and any humanoid model.

**Time trials.** In a level with a race track, the kit shows **New Race Intro** and **New Finish** instead of New.
* **Race intro** plays once the player is in the car, before the countdown. **Shots: Fly Over The Track** makes a
  flight along the track that ends behind the car. With **End On The Car Camera**, the last shot ends exactly where the
  driving camera is.
* **Finish** plays when the car crosses the finish line, before the results. The game moves the cutscene object onto
  the car where it stopped, so frame the shots around the cutscene object. **Shots: Around The Car** makes three shots
  to start from.
* The player stays in the car. There are no enemies or player animations. One intro and one finish per track; Build
  connects them to the track. Restarting the race doesn't play the intro again.

---

## Testing in the game

1. Close the game. (The game keeps its mod files open, so installing while it runs fails.)
2. In the **Mod Manager**, select your mod in the list and press **Build and install into game**.
3. Check the message: **Installed** names the folder the mod went into. It should be the game's Mods folder,
   `C:\Users\<you>\AppData\LocalLow\AttritoM7 Productions\Blackwood\Mods`.
4. Start the game, open **Workshop Content**, and play your mod.

**I don't see my changes in the game.**
* Check that you selected the right mod in the Mod Manager's list before pressing the button. The message names the
  mod it installed.
* Check the **Game Mods folder** in the Mod Manager is the game's Mods folder (above).
* Check you started the game **after** installing.

**My mod shows twice in the game.** You have two mods with the same name: one installed by you, one from the Workshop,
or two folders in the Mods folder. Each mod's folder in the Mods folder is named after its **Mod Id**.

**The game shows my mod with a red !** The game couldn't load it. Select it and press **Details** to see why.

Your built mod is also in `BuiltMods/<id>/` in your project folder, with a zip next to it.

---

## Publishing

Steam has to be running, logged in with the account that owns Blackwood.

1. Set **Workshop Visibility** on the definition (default **Private**: only you see it while you check it).
2. In the **Mod Manager**, write an optional change note and press **Publish to Workshop**. It validates, builds and
   uploads the mod: name, description, preview image, category and the change note.
3. **Open item page** to check it on Steam, then set it to Public there.

The item's id is saved on the definition, so the same button now says **Update on Workshop** and updates the same item.
Raise the **Version** before each update. Visibility is only set on the first publish; change it on the item page after
that. To publish a copy as a brand new item, clear **Workshop Id** first.

If Steam asks you to accept the **Steam Workshop agreement**, do it (the button opens it); until then nobody else can
see your item.

---

## When the game updates

Every mod records the game version and mod API level it was built for. After a game update:

* Most mods keep working without changes.
* If the game changed something your mod uses, the game shows *"Made for an older version of Blackwood ... rebuild it
  with the current Mod SDK"*. Update the SDK, open your project, **Set Up Project** again, rebuild and update the
  Workshop item.
* A mod built with a newer SDK than the player's game asks the player to update the game.

---

## What mods can't do

The game enforces these, whatever is in the mod:

* No code: C# scripts, assemblies and runtime script files are rejected.
* No progress: money, loadout, unlocks, mission state and saves are restored when the run ends (a mod's **Rules**
  change the loadout and difficulty for its run only). Only settings (volumes, controls, graphics) are kept.
* No Steam: achievements, stats and leaderboards are off for the whole run.
* No game systems that belong to the main game: the store, the hub, menus, achievement triggers. The validator calls
  these **GAME_ONLY**; a map that has them anyway is refused.
* No loading other scenes: a mission ends through its mission coordinator.

---

## Validator messages

**Errors** stop the build. **Warnings** build, but something won't work as you expect in the game. **Info** is advice.
Most messages name the object; click them in the Mod Manager to select it. The **?** next to a message opens this table
at that message.

### Project

| Code | | What to do |
|---|---|---|
| `UNITY_VERSION` | Error | Open the project with the Unity version the SDK was made for. |
| `COLOR_SPACE` | Error | The project is in Gamma; the game is Linear. Run **Set Up Project**, then bake the lighting again. |
| `LIGHTMAP_ENCODING` | Error | Lightmaps aren't stored at High quality like the game's. Run **Set Up Project**. |
| `PROJECT_LAYERS` | Warning | Your layers differ from the game's. Run **Set Up Project**. |
| `PROJECT_TAGS` | Info | Some of the game's tags are missing. Run **Set Up Project**. |
| `RENDER_PIPELINE` | Error | The project isn't on HDRP: materials would be pink in the game. Run **Set Up Project**. |
| `NAV_AGENT` | Warning | The NavMesh agent size differs from the game's enemies, so the NavMesh leads them through gaps they don't fit. Run **Set Up Project**, then bake the NavMesh again. |
| `HDRP_SETTINGS` | Warning | HDRP is on, but not with the game's settings. Run **Set Up Project**. |
| `LOOK_DEFAULT_PROFILE` | Error | HDRP isn't set up like the game. Run **Set Up Project**. |
| `STEAM_AUDIO_DUPLICATE` | Error | Delete the project's own Steam Audio; the SDK brings the game's. |
| `STUB_MISSING` | Error | The SDK's copy of the game's components isn't loaded: a script in the project shadows it (see `RUNTIME_SCRIPTS`), or reinstall the SDK. |
| `RUNTIME_SCRIPTS` | Error | Delete C# scripts from the project; mods can't have code. |

### The mod

| Code | | What to do |
|---|---|---|
| `MOD_NULL`, `MOD_ROOT` | Error | The definition has to be an asset inside the mod's folder. |
| `MOD_ID` | Error | 3-32 characters: lowercase letters, digits, `-`, `_`. |
| `MOD_DUPLICATE` | Error | Two definitions use the same id: change one. |
| `MOD_VERSION` | Error | Use `1.2.3` (or `1.2.3-beta.1`). |
| `MOD_GAMEVER` | Error | Min/Max Game Version has to be a version number, or empty. |
| `MOD_DEP` | Error | A dependency has an invalid mod id. |
| `MOD_NAME`, `MOD_AUTHOR` | Warning | Fill in the display name and author. |
| `NO_PREVIEW` | Info | No preview image: the card shows a placeholder. Pick one on the definition. |
| `PREVIEW_FORMAT` | Warning | The preview image has to be a PNG or JPG file. |
| `PREVIEW_TOO_BIG` | Warning | The preview image is over 1 MB, Steam's limit. Save it smaller (a JPG). |
| `PREVIEW_IN_MOD` | Warning | Move the preview image outside the mod folder, or it's packed into the mod too. |
| `MOD_EMPTY` | Warning | The mod folder has no content. |
| `MOD_CODE` | Error | Remove the script file from the mod. |
| `ENTRY_SCENE` | Error | The entry scene has to be inside the mod's folder. |
| `NO_ENTRY_SCENE` | Info | No entry scene: a content-only mod. |
| `SHADER_NOT_HDRP` | Warning | A material uses a shader the game can't draw (it shows pink). Use `HDRP/Lit` or another HDRP shader. |
| `MISSING_SCRIPT` | Error | Something has a missing script (a component from a package the game doesn't have). Remove it. |
| `SCENES_SKIPPED` | Warning | Save your scenes and validate again. |
| `OUTSIDE_ASSETS` | Warning | The mod uses assets outside its folder; they get packed in. Move them into the mod folder. |

### Game parts

| Code | | What to do |
|---|---|---|
| `GAME_ONLY` | Error | Remove the component: it touches progress, Steam or the game's menus. |
| `CORE_IN_MOD` | Error | Remove it: the game provides it when it runs your mod. |
| `LEAVES_RUN` | Error | Mods can't load scenes; end the run through the mission coordinator. |
| `CORE_TARGET` | Error | The event calls the game's core, which isn't in your scene: call the mission coordinator instead. |
| `EVENT_NO_TARGET` | Warning | An event call has no target and does nothing. |
| `ENCOUNTER_SETUP` | Error | An encounter is missing its post selector; build encounters with the Wave Kit or the Encounter Kit. |
| `GAME_PREFAB_UNKNOWN` | Error | A game prop placeholder asks for a prop this game version doesn't have. Replace it from **Game Prefabs**. |
| `GAME_PREFAB_BROKEN` | Info | That game prop has missing scripts in the game itself; it behaves as in the game's levels. |
| `GAME_PREFAB_NAVMESH` | Warning | Set the NavMesh Surface's **Collect Objects** to *All* and bake again, or enemies walk through solid props. |
| `NAV_LAYERS` | Warning | The NavMesh Surface bakes render meshes or misses layers enemies collide with, so the NavMesh runs through solid things. **NavMesh > Set Up and Bake**. |
| `NAV_COVER` | Warning | Cover volumes don't keep the NavMesh off them, so enemies path through low cover and get stuck. **NavMesh > Set Up and Bake**. |
| `TAKEDOWN_WALL` | Warning | A wall takedown has no Level wall behind it. |

### Enemies and waves

| Code | | What to do |
|---|---|---|
| `POOL_TYPE`, `POOL_WEAPON`, `POOL_MELEE` | Error | The spawner or enemy preset uses an enemy type, weapon or melee item the game doesn't have. The message lists the valid ones. |
| `SPAWN_NO_ENEMY` | Warning | The spawner has no enemy preset. |
| `POOL_WEAPON_CAP`, `POOL_MELEE_CAP` | Error | A wave puts more of one weapon (or melee item) in enemies' hands than the game can; the rest spawn without it. Mix weapons or split the wave. |
| `POOL_PREWARM` | Warning | A wave needs more than the game keeps ready, which can hitch mid-fight. Fine for a few. |
| `POOL_CARRYOVER` | Info | Bodies from the previous wave stay for a while, so counts can run higher. |
| `PICKUP_WEAPON` | Error | A weapon pickup names a gun the game doesn't have, so nothing appears. **Create > Set Weapon of Selected Pickups...**. |
| `PICKUP_WEAPON_CAP` | Error | Pickups of one gun plus the most enemies holding it in one wave are more than the game's pool has. Use another gun for some. |
| `PICKUP_ATTACHMENTS` | Error | Weapon pickups can't carry attachments. Clear the pickup's weapon mod config; to hand out a fitted gun, set it in the starting loadout (**Mod Rules > Attachments**). |

### Cutscenes

| Code | | What to do |
|---|---|---|
| `CUTSCENE_NO_TIMELINE` | Error | The cutscene has no Timeline, or its Director Script isn't set. Press **Build** in the Cutscene Kit. |
| `CUTSCENE_CAMERA` | Error | No Cinemachine track named `cameraTrack`: the game only puts that track on screen. |
| `CUTSCENE_ENEMIES_STUCK` | Error | The cutscene spawns enemies but never hands them to an encounter: they'd stand frozen after it. Press **Build**. |
| `CUTSCENE_ENEMY_TRACK` | Warning | An enemy has no `_GetXEnemy` track and stands where it spawned. |
| `CUTSCENE_CAMERA_PRIORITY` | Warning | A cutscene camera's priority isn't -1, so it can take over the game camera outside the cutscene. |
| `CUTSCENE_INTRO` | Warning | A before-wave cutscene isn't played by its wave. Press **Build** in the Cutscene Kit. If the mission has fewer waves now, set **Before Wave** to one it has (the message says how many), then Build. |
| `CUTSCENE_DELETED` | Error | A cutscene was deleted from the Hierarchy and its wave has nothing to start it. Open the Cutscene Kit: it puts the wave's start back. Use the kit's **Delete** next time. |
| `CUTSCENE_OUTRO` | Warning | A cutscene set to play when the last wave is cleared isn't played by it (the waves were regenerated, or the last wave is endless). Press **Build** (or **Set Up And Wire**). |
| `CUTSCENE_AREA` | Warning | A cutscene set to play when the player walks in has no Trigger Area. Press **Build** (or **Set Up And Wire**). |
| `CUTSCENE_PREVIEW_MODEL` | Warning | A model on a cutscene's player or enemy track isn't tagged EditorOnly: it goes into the mod and stands in the level. Tag it EditorOnly, or use **Preview With Stand-ins**. |
| `CUTSCENE_ANIM_NOT_HUMANOID` | Warning | An animation on the player's or an enemy's track isn't humanoid, so nobody moves during it. Unity imports models as Generic: select the model, set **Rig > Animation Type** to **Humanoid**, press **Apply**, and put the clip on the track again. |
| `CUTSCENE_PREVIEW_CAMERA` | Warning | A camera on a cutscene's camera track isn't tagged EditorOnly: it goes into the mod and renders in the level. Tag it EditorOnly, or use **Preview Through The Cameras**. |
| `CUTSCENE_RACE` | Warning | A race intro or finish cutscene isn't the one the race track plays, or there's no track. Press **Build**. |

### Rules

| Code | | What to do |
|---|---|---|
| `RULES_WEAPON_UNKNOWN` | Error | A loadout slot is set to a weapon the game doesn't have, or none is picked. Pick one in **Mod Rules**. |
| `RULES_WEAPON_SLOT` | Error | A primary weapon in the secondary slot or the other way round. The game would put it in its own slot. |
| `RULES_ATTACHMENT_UNKNOWN` | Error | A loadout attachment isn't one the game has. Pick it again in **Mod Rules**. |
| `RULES_ATTACHMENT_FIT` | Error | A loadout attachment doesn't fit that gun, or the gun has no such slot. |
| `RULES_MELEE_UNKNOWN` | Error | The loadout's melee item isn't one the game has. |
| `RULES_DAMAGE` | Error | A damage setting is outside 0.25x-4x. |
| `RULES_HEALTH` | Error | Starting health has to be 1-100 (or the game's). |
| `RULES_ARMOR` | Error | Starting armor has to be 0-200 (or the game's). |
| `RULES_LOW_HEALTH` | Warning | Very low starting health with regeneration off: one or two hits end the run. |
| `RULES_DIFFICULTY` | Error | The locked difficulty doesn't exist. Pick one in **Mod Rules**. |
| `RULES_START_EMPTY` | Warning | The weapon set to be in hand at the start is *None*: the player starts holstered. |
| `RULES_NO_RESERVE` | Warning | A weapon starts with 0 reserve rounds: only its loaded magazine, then pickups. |
| `RULES_UNARMED` | Info | No weapons and no melee item: fine for a pickup-only map. |

### Time trials

| Code | | What to do |
|---|---|---|
| `RACE_NO_START` | Error | There's a track but no Car Start. Place one in the **Race Kit**. |
| `RACE_CAR_UNKNOWN` | Error | The Car Start names a car the game doesn't have. Pick one in the **Race Kit**. |
| `RACE_NO_CHECKPOINTS` | Error | The track has no checkpoints. It needs at least the finish line. |
| `RACE_CHECKPOINT_MISSING` | Error | The checkpoint list has an empty slot (a deleted gate). Remove it in the **Race Kit**. |
| `RACE_CHECKPOINT_TWICE` | Error | The same gate is in the list twice. Place another gate instead. |
| `RACE_START_IN_GATE` | Error | The Car Start is inside the first gate, so it would count before the car moves. |
| `RACE_LAPS` | Error / Warning | Laps below 1, or a very long race. |
| `RACE_START_AIR` | Warning | Nothing to drive on under the Car Start: the car would fall. |
| `RACE_GATE_AIR` | Warning | Nothing under a gate. A reset puts the car there. **Put gates on the ground**. |
| `RACE_GATE_FACING` | Warning | The car reaches a gate from the side or the wrong way; only driving forward through it counts. **Aim gates along the route**. |
| `RACE_GATE_SIZE` | Warning | A very small gate is easy to miss. Make it as wide as the road. |
| `RACE_FINISH_FAR`, `RACE_FINISH_BEHIND` | Warning | On a circuit the finish line should be just in front of the Car Start. |
| `RACE_CHECKPOINT_UNUSED` | Warning | Gates that aren't in the track's list do nothing. |
| `RACE_MULTI_START`, `RACE_MULTI_TRACK` | Warning | More than one: the game uses the first. |
| `RACE_FREE_DRIVE` | Info | A Car Start without a track or drift event: the player just drives around. |
| `CORE_IN_MOD` (car parts) | Error | Mods can't carry the game's car parts (CarEntities and the like). The Car Start brings the car. |

### Drift events

| Code | | What to do |
|---|---|---|
| `DRIFT_NO_START` | Error | There's a drift event but no Car Start. Place one in the **Race Kit**. |
| `DRIFT_DURATION` | Error / Warning | The event is shorter than 10 seconds, or very long. Set its **Length**. |
| `DRIFT_MEDALS` | Error / Warning | The medal targets must go up from bronze to gold; a bronze of 0 gives every run a medal. |
| `DRIFT_CRASHES` | Error | Crashes allowed can't be negative. 0 means no limit. |
| `DRIFT_AND_TRACK` | Warning | The scene has a time trial track too. The track wins: delete one of them. |
| `DRIFT_MULTI` | Warning | More than one drift event: the game uses the first. |

### Cover

| Code | | What to do |
|---|---|---|
| `LEVEL_LAYER` | Warning | Put solid level geometry on the **Level** layer. |
| `COVER_TAG` | Warning | Cover colliders need the cover tag; use the Cover Kit. |
| `COVER_NOT_SOLID` | Warning | A cover volume doesn't overlap a solid prop on Level: the player would hide behind nothing. |
| `NO_PLAYER_COVER` | Info | The level has encounters but no player cover. Use **Fit Cover To Selected Props**. |
| `POST_FACING` | Warning | A cover post's blue axis has to point at its cover. |
| `POST_NO_ZONE` | Warning | Posts outside every hardpoint zone are never used. Grow the zone (the Wave Kit refits it). |
| `ZONE_NO_COVER` | Warning | A hardpoint zone has no cover posts in it. |
| `POSTS_MISSING` | Error | The post library still lists cover posts you deleted, so enemies stand where they spawn. **Blackwood Mod SDK > Create > Refresh Post Library**. |

### Lighting and look

| Code | | What to do |
|---|---|---|
| `LIGHTING_NOT_BAKED`, `PROBES_NOT_BAKED`, `REFLECTIONS_NOT_BAKED` | Warning | **Blackwood Mod SDK > Lighting > Bake Lighting**. |
| `PROBES_NO_SKY` | Warning | The probe lighting is baked without sky light, so the shade comes out nearly black in the game. **Lighting > Bake Lighting** sets the static lighting sky from the stage look and bakes again. |
| `DAYLIGHT_EXPOSURE` | Warning | A full-daylight sun with the game's automatic exposure, which stops at EV 14: sunlit surfaces burn out to white and skin turns orange. **Lighting > Exposure...**, about EV 14.5. |
| `MULTIPLE_SUNS` | Warning | More than one sun is on. Imported environments often bring their own sun, which doubles the daylight and washes the level out in the game. Turn it off and keep the Sun from **GameObject > Blackwood Mod SDK > Lighting > Sun and Moon**. |
| `MATERIAL_TOO_WHITE` | Warning | Untextured materials near pure white blow out in the game: its exposure is set for real surfaces. Use a grey Base Color (0.3-0.6) or a texture. |
| `VOLUME_LAYER` | Error | A volume isn't on the **PostProcess** layer. The game's camera only reads that layer, so the look wouldn't show in the game (the Scene view shows every layer). Set the layer, or pick the look again with **Lighting > Stage Look...**. |
| `LOOK_NOT_GAME` | Error | Volumes have to use one of the game's stage looks (**Lighting > Stage Look...**) or be the exposure adjustment (**Lighting > Exposure...**). |
| `EXPOSURE_RANGE` | Error | The exposure adjustment is outside -2..16 EV, or the baked light is more than x32. Set it in **Lighting > Exposure...**. |
| `NO_STAGE_LOOK` | Warning | Pick a stage look. |
| `SHADOWS_ONE_SIDED` | Info | Static renderers cast shadows from one side only; single-sided walls and roofs leak light. **Lighting > Two-Sided Shadows**, then bake again. |
| `NO_OCCLUSION` | Info | Big level: bake occlusion culling (Window > Rendering > Occlusion Culling). |

### Performance

| Code | | What to do |
|---|---|---|
| `PERF_RENDERERS` | Warning | More than about 4000 renderers: the game will run slowly however small each one is. **Blackwood Mod SDK > Optimize Level...** removes the hidden ones and merges the rest. |
| `PERF_COLLIDERS` | Warning | More than about 3000 mesh colliders: physics, bullets and the enemies' sight checks slow down. **Optimize Level...** merges them; small props often need no collider at all. |

### Sound

| Code | | What to do |
|---|---|---|
| `SOUND_NOT_ROUTED`, `SOUND_FOREIGN_MIXER` | Error | Route every AudioSource to a group of the game's mixer (**Sound > Route Selected Sounds To...**). |
| `SOUND_TOP_GROUP` | Warning | Route to the group that matches the sound (ambience: *AMB Environmental Loop*), not above the volume sliders. |
| `NO_STEAM_AUDIO`, `STEAM_AUDIO_NOT_EXPORTED`, `REVERB_NOT_BAKED` | Warning | **Sound > Add Steam Audio to Scene**, then **Bake Steam Audio**. |
| `MUSIC_NO_STAGES` | Error | The level music has no stage asset, or the asset has no stages: the game turns the level's music off. **Sound > Add Level Music** makes one. |
| `MUSIC_NO_PLAYER` | Error | Something plays a music stage but the scene has no level music. **Sound > Add Level Music**. |
| `MUSIC_UNKNOWN_STAGE` | Error | An event (or an *Auto Advance To*) names a stage the music asset doesn't have. Names are case-sensitive. |
| `MUSIC_SPATIAL_SAME_OBJECT`, `MUSIC_SPATIAL_MISSING` | Error | A stage with *Use Spatial Source* needs a 3D AudioSource on a separate object (a radio prop) in *Spatial Source*. |
| `MUSIC_TWO_PLAYERS` | Warning | Only the first level music is used. Keep one and put every track on its stages. |
| `MUSIC_GROUP` | Warning | Route the level music's AudioSource to *Music*, so the Music slider controls it. |
| `MUSIC_STAGE_CLIP`, `MUSIC_STAGE_NAME` | Warning | A stage without a clip plays nothing; one without a name (or a duplicate name) is skipped. |
| `MUSIC_CLIP_IMPORT` | Warning | **Sound > Use Game Music Import Settings**: music streams from disk instead of sitting in memory. |

---

## Troubleshooting

* **Everything is pink in the game.** The project wasn't on the game's HDRP settings when you built. Run **Set Up
  Project** and build again.
* **Objects are on the wrong layer in the game** (the player falls through, enemies see through walls). Run **Set Up
  Project** and build again; layers are stored by number.
* **Enemies walk through props, get stuck at low cover or stand still.** **NavMesh > Set Up and Bake** after placing
  solid props. Check the NavMesh and cover warnings.
* **The level is too dark or flat in the game.** Bake the lighting, and pick a stage look. Shade nearly black after a
  bake: bake again with **Bake Lighting** (it sets the sky the bake uses).
* **An outdoor level is washed out white, skin looks orange.** Full sun is past the game's automatic exposure: **Lighting >
  Exposure...**, about EV 14.5.
* **The game runs slowly in the level.** Too many separate objects: **Optimize Level...** (see the validator's PERF_
  warnings).
* **Publishing says Steam isn't running / the account doesn't own the game.** Start Steam with the account that owns
  Blackwood and try again.
* **The game says the mod was made for an older version.** See **When the game updates**.
* **I built and installed but the game shows the old version, or nothing.** See **Testing in the game**: usually the
  wrong mod was selected, the Mods folder isn't the game's, or the game was running.
* **A cutscene doesn't play, or ends before the enemies arrive.** Press **Build** in the Cutscene Kit, then **Build Mod
  And Install Into Game**. Check the **Length** warning: a cutscene is only as long as its shots.

The file format the game reads is described in [mod-format.md](mod-format.md).
