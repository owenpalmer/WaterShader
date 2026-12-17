# WaterShader

Realistic water for School of Dragons: the sea gets real waves, reflections, clear shallows and foam.

- **Waves**: 12 Gerstner waves around the wind direction (by default a 30 m swell down to 1.2 m chop, deep-water speeds). The
  sea is drawn on a dense grid that follows the camera (0.4 m cells near you, growing to 3 km), so the long waves
  actually move the surface; each wave fades out where the grid gets too coarse for it. Normals are computed per
  pixel from every wave, plus two drifting ripple layers.
- **Reflection**: the scene mirrored in the sea (a second camera, a quarter of the screen's resolution by default), or the sky alone,
  mixed by Fresnel: strong at grazing angles, weak looking straight down.
- **Refraction and colour**: what's under the water, bent by the waves and absorbed per colour over the distance the
  light travels through the water (red first), so shallows are clear and turquoise and depth fades to deep blue.
- **Light**: a sharp sun glint, and sunlight glowing through crests when you look towards the sun.
- **Foam** where the water is shallow (shores, rocks, dock posts) and where crests bunch up.

The game's water is the AQUAS asset's shader; the mod finds every renderer with an AQUAS material: the sea (flat and
over 1 km wide) is hidden and replaced at the same height, smaller water (ponds) keeps its mesh with a calmer
material. Switching the mod off in the Mods tab puts the game's water back.

## Settings: F6 popup and Mods tab

**F6** (a setting) opens the water controls over the game: a plain Unity panel, drag it by its title; every slider
applies while you drag, so you can watch the water change. The Mods tab shows the same settings.

- Waves: height, swell length (the longest waves), choppiness, wind direction, ripples.
- Colour: brightness and blue-to-green of the deep water, clarity, refraction.
- Light: reflection strength, sun glint, crest glow (sunlight through the crests).
- Foam: shore foam depth, crest foam.
- Reflections: reflect the scene (off is cheaper: sky only), resolution. Reset defaults.

The config file is written a second after the last change, not on every step of a drag.

## Building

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

Setting up the editor on a new Ubuntu (what was needed here):
- The editor: `LinuxEditorInstaller/Unity.tar.xz` from Unity's download archive (changeset 4016570cf34f). Windows
  support is the macOS package `UnitySetup-Windows-Mono-Support-for-Editor-2021.3.16f1.pkg`: its `Payload` (gzip +
  cpio) goes into `Editor/Data/PlaybackEngines/WindowsStandaloneSupport`.
- `libxml2.so.2` (only the FBX importer uses it): a link to the system's `libxml2.so.16` in `Editor/`.
- The bundled .NET 5 finds no usable OpenSSL on Ubuntu 22.04+, so the C# compiler aborts: `Editor/Data/NetCoreRuntime/dotnet`
  is a script running the workspace's .NET (`tools/dotnet`) with `DOTNET_ROLL_FORWARD=Major`, without csc's
  `/shared` compiler server; the original is `dotnet.net5`.
- The build backend never exits after compiling scripts when it gets `--stdin-canary` (the editor hangs at
  "Initial Asset Database Refresh", a known Linux issue): `Editor/Data/bee_backend` is a script dropping that flag
  and running `bee_backend_real`.

## Code

- `Mod/Water.cs`: finding and replacing the water, the per-camera work (depth texture, reflection), install/undo.
- `Mod/OceanGrid.cs`: the sea's camera-following grid. `Mod/Waves.cs`: the wave set. `Mod/Reflection.cs`: planar
  reflection camera and the sky cubemap. `Mod/Textures.cs`: ripple and foam textures, generated at startup.
- `Mod/Settings.cs`: the settings and pushing them into the materials. `Mod/Popup.cs`: the F6 panel (IMGUI; the
  installed plugin's `Update`/`OnGUI` call whichever build installed last, so hot reloads keep working).
- `unity/`: the Unity project that compiles the shader (`Assets/Editor/BuildBundle.cs` builds it).
