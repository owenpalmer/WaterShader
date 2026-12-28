# WaterShader

Realistic water for School of Dragons (SoDOff), as a BepInEx mod: the sea gets real waves, reflections, clear shallows
and foam.

- **Waves**: 12 Gerstner waves around the wind direction (by default a 30 m swell down to 1.2 m chop, deep-water speeds). The
  sea is drawn on a dense grid that follows the camera (0.4 m cells near you, growing to 3 km), so the long waves
  actually move the surface; each wave fades out where the grid gets too coarse for it. Normals are computed per
  pixel from every wave, plus two drifting ripple layers.
- **Reflection**: the scene mirrored in the sea (a second camera, a quarter of the screen's resolution by default), or the sky alone,
  mixed by Fresnel: strong at grazing angles, weak looking straight down. Nothing under the water shows in it (a
  swimming dragon's body used to).
- **Refraction and colour**: what's under the water, bent by the waves and absorbed per colour over the distance the
  light travels through the water (red first), so shallows are clear and turquoise and depth fades to deep blue.
- **Light**: a sharp sun glint, and sunlight glowing through crests when you look towards the sun.
- **From below**: with the camera under the sea (the [Diving](https://github.com/owenpalmer/Diving) mod sets `_Underwater` on the material), a
  second pass draws the surface's underside: the sky and sun through the rippling window overhead, and outside it
  the water below mirrored, as real water does.
- **Foam** where the water is shallow (shores, rocks, dock posts) and where crests bunch up. Ground lying flat just
  under the surface (a rock shelf, a flattened beach) doesn't foam, only its edges; nor do dragons and players in the
  water.

The game's water is the AQUAS asset's shader; the mod finds every renderer with an AQUAS material: the sea (flat and
over 1 km wide) is hidden and replaced at the same height, except where the game's sea mesh had holes (islands with
ground below sea level, like Impossible Island's cenote, stay dry); smaller water (ponds) keeps its mesh with a calmer
material. Switching the mod off in the Mods tab (with [ModSettings](https://github.com/owenpalmer/ModSettings))
puts the game's water back.

## Install

You need the SoDOff School of Dragons client on Windows (or Linux with Wine).

1. **BepInEx 5 (x86)**, if you don't have it yet: download `BepInEx_win_x86_5.4.23.x.zip` from
   [BepInEx's releases](https://github.com/BepInEx/BepInEx/releases) (the **x86** one: the game is 32-bit) and unzip it
   into the game's folder, the one with `DOMain.exe` in it. Start the game once and close it: BepInEx makes its
   folders (`BepInEx/plugins`, `BepInEx/config`).
   On Linux with Wine, also set the `winhttp` DLL override to "native, builtin" (`winecfg` → Libraries), or BepInEx
   won't load.
2. Download **`WaterShader.dll`** from this repository's [Releases](../../releases) and put it in `BepInEx/plugins/`
   in the game's folder. It needs nothing else.
3. Start the game. To check it loaded: `BepInEx/LogOutput.log` has `Loading [WaterShader 0.2.0]`, and later
   `water replaced: sea: ...` once you're in a world with a sea.

**Uninstall**: delete `BepInEx/plugins/WaterShader.dll`. Its settings stay in
`BepInEx/config/sodmods.watershader.cfg`.

PC only (BepInEx doesn't run on the Android client). It changes only what you see: other players see their own water.

## Settings: F6 popup and Mods tab

**F6** (a setting) opens the water controls over the game: a plain Unity panel, drag it by its title; every slider
applies while you drag, so you can watch the water change. With
[ModSettings](https://github.com/owenpalmer/ModSettings), its Mods tab shows the same settings; without it, they're in
`BepInEx/config/sodmods.watershader.cfg`.

- Waves: height, swell length (the longest waves), choppiness, wind direction, ripples, ripple size.
- Colour: brightness and blue-to-green of the deep water, clarity, refraction.
- Light: reflection strength, sun glint, crest glow (sunlight through the crests).
- Shine: how much the water reflects looking straight down, how suddenly it turns shiny towards low angles (Fresnel
  falloff), how much the waves tilt the reflection, glint sharpness, reflection wobble. Looking low across the swell,
  wave faces turned away from you reflect nearly everything and faces turned towards you are nearly see-through: with
  the waves fully tilting the reflection that showed as shiny and matte patches, so by default they tilt it a quarter.
- Foam: shore foam depth, crest foam.
- Reflections: reflect the scene (off is cheaper: sky only), resolution. Reset defaults.

The config file is written a second after the last change, not on every step of a drag.

## Building

With the .NET SDK (6 or later), against your own game folder:

```bash
dotnet build -c Release -p:GameDir="C:/Games/School of Dragons" -p:BepInExDir="C:/Games/School of Dragons/BepInEx"
```

The DLL is `bin/Release/WaterShader.dll`.

The shader can't be compiled by the game: it ships as an AssetBundle compiled by Unity 2021.3.16f1 (the game's
version), embedded in the DLL. `bundle/watershader` is committed, so building the plugin needs no Unity.

To change the shader (`unity/Assets/WaterShader/Water.shader`):

```bash
./build-bundle.sh            # compile it into bundle/watershader
sod reload WaterShader       # rebuild the plugin and swap it into the running game
```

`build-bundle.sh` needs the Unity editor in `/mnt/shared/SoDOff/tools/unity/2021.3.16f1` (with Windows build
support) and Unity Hub in `tools/unityhub`, signed in with a Personal licence. Unity 2021.3 only takes the Hub's
licence in a windowed editor, so the first run opens one on `unity/` as a build server and leaves it open
(minimise it); later builds take seconds. `./build-bundle.sh --stop` closes it.

Setting up the editor on a new Ubuntu (downloads, the fixes it needed, the licence): see
[UNITY-LINUX.md](UNITY-LINUX.md).

## Code

- `Mod/Water.cs`: finding and replacing the water, the per-camera work (depth texture, reflection), install/undo.
- `Mod/Footprint.cs`: where the game had sea, from its own (hidden) sea meshes, so islands' holes stay dry.
  `Mod/CharacterMask.cs` (with `CharacterDepth.shader`): where the characters are on screen, so they don't foam.
- `Mod/OceanGrid.cs`: the sea's camera-following grid. `Mod/Waves.cs`: the wave set. `Mod/Reflection.cs`: planar
  reflection camera and the sky cubemap. `Mod/Textures.cs`: ripple and foam textures, generated at startup.
- `Mod/Settings.cs`: the settings and pushing them into the materials. `Mod/Popup.cs`: the F6 panel (IMGUI; the
  installed plugin's `Update`/`OnGUI` call whichever build installed last, so hot reloads keep working).
- `unity/`: the Unity project that compiles the shader (`Assets/Editor/BuildBundle.cs` builds it).

## License

MIT (see `LICENSE`). School of Dragons and its assets belong to their owners; this repository contains none of them.
