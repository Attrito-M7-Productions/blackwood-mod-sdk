# Blackwood Mod SDK

A Unity package for making mods for Blackwood: wave missions, time trials, drift events, maps and content, with cutscenes, and
publishing them to the Steam Workshop.

**Start here:** the [Creator Guide](Documentation~/creator-guide.md). In Unity, **Blackwood Mod SDK > Creator Guide**
opens it. Its first two sections take about an hour and end with the example mod running in the game.

**With screenshots:** the [wiki](https://github.com/Attrito-M7-Productions/blackwood-mod-sdk/wiki) has the same steps,
page by page, with pictures of every window.

## Install

You need **Unity 6000.5.3f1** (exactly that version) and Blackwood on Steam.

1. In Unity Hub, create a new project with Unity 6000.5.3f1 and the **3D** template.
2. In Unity, **Window > Package Manager**, press **+**, choose **Install package from tarball...** and pick the
   `com.blkwd.modsdk-<version>.tgz` from the [latest release](https://github.com/Attrito-M7-Productions/blackwood-mod-sdk/releases/latest).
   (Or **Install package from git URL...** with `https://github.com/Attrito-M7-Productions/blackwood-mod-sdk.git`,
   which needs Git installed. Add `#v<version>` at the end for one exact version.)
3. Run **Blackwood Mod SDK > Set Up Project (Layers, Tags, HDRP)**. Run it again after every SDK update.
4. Run **Blackwood Mod SDK > Import Example Mod (Wave Arena)** and follow **Your first hour** in the Creator Guide.

## What's where

* **Blackwood Mod SDK** menu: New Mod, Mod Manager (validate, build, install, publish), Wave Kit, Cutscene Kit, Race
  Kit, Game Prefabs, Lighting, Sound, NavMesh, Mod Rules.
* **GameObject > Blackwood Mod SDK** menu: Player Start, spawn points, border walls, cover, lights, sounds, pickups.
* [Releases](https://github.com/Attrito-M7-Productions/blackwood-mod-sdk/releases): what changed in each version, with the download.
* [mod-format.md](Documentation~/mod-format.md): the file format the game reads.

## License

The SDK's code and documentation: Apache License 2.0 ([LICENSE](LICENSE)). The game content in the package (the game's
scripts DLL, looks, render, lighting and audio settings, game data) may only be used to make mods for Blackwood
([LICENSE-GAME-CONTENT.md](LICENSE-GAME-CONTENT.md)). Details and third-party components: [NOTICE](NOTICE).
