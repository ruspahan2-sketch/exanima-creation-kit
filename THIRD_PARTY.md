# Third-party work

Exanima Creation Kit and its mod installer are built with the libraries below (NuGet). All of them may be distributed as part of a program. The licence texts are on the packages' pages; those that have to travel with the program lie next to it as `*.txt` files.

| Library | Version | Licence | Used for |
|---|---|---|---|
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent | 12.2.2 | MIT | windows of the editor and the installer |
| SkiaSharp, HarfBuzzSharp (through Avalonia) | 3.119 / 8.3 | MIT | drawing the windows |
| Silk.NET.OpenGL | 2.23.0 | MIT | the editor's 3D view |
| BCnEncoder.Net | 2.3.0 | MIT or Unlicense | BC1–BC5 textures |
| CommunityToolkit.HighPerformance (through BCnEncoder.Net) | 8.4.0 | MIT | — |
| SharpGLTF.Toolkit, SharpGLTF.Core | 1.0.7 | MIT | exporting models to GLB, reading your own GLB and glTF models |
| StbImageSharp | 2.30.16 | Unlicense or MIT | reading PNG |
| StbImageWriteSharp | 1.16.7 | public domain (stb) | writing PNG |
| BepuPhysics, BepuUtilities | 2.4.0 | Apache-2.0 | the "Physics" mode of the 3D view |
| Meshoptimizer.NET (BoyBaykiller) with meshoptimizer (Arseny Kapoulkine) | 1.0.7 | MIT | simplified copies of distant things in the editor |
| meshoptimizer (Arseny Kapoulkine) | 0.25 | MIT | the same in the game module; sources in `src/Eck.Runtime/thirdparty/meshoptimizer` |
| BsDiff (LogosBible) | 1.1.0 | MIT | differences between files in mods (bsdiff 4) |
| SharpZipLib (through BsDiff) | 1.4.2 | MIT | bzip2 inside those differences |

**The game module** (`runtime/eck_runtime.dll`) is the kit's own C code, built with MSVC and its static C library. It recognises the game's build by byte patterns from the address library of Hearth Loader (Copyright (c) 2026 ColtonDev, MIT, github.com/cmfyanon12/Hearth_Loader): four patterns and two addresses for build 0.9.5.2. No code of Hearth Loader is included.

**Files of Exanima** (Bare Mettle Entertainment) are not part of the kit or of mods made with it: the kit reads them from the game installed on your computer. The editor's game-like look also takes its font and frames from there at run time.

**Fonts.**
- Tenor Sans, Copyright (c) 2011 Denis Masharov, SIL Open Font License 1.1: the editor's smooth font, embedded unchanged. Licence: `TenorSans-OFL.txt`.
- The Russian letters the kit adds to a copy of the game are made from Linux Biolinum 1.1.8, Copyright (c) 2003–2012 Philipp H. Poll, and the letters of its menu from Gentium Plus Bold 6.101, Copyright (c) 2003–2022 SIL International, both SIL Open Font License 1.1. Only pictures of the letters are included. Licence: `RussianLetters-OFL-1.1.txt`.
- The Russian translation of the game is the kit's own; no other translation was used.

**Views over the shoulder and out of the eyes.** Which functions move the game's camera, and how a camera on a boom behaves, was learned from the mod ExCamera (Copyright (c) 2026 NecrosisDev, MIT). The code is the kit's own. Licence: `ExCamera-MIT.txt`.

**Sounds of water.** Steps in water, splashes and falls are cut from a recording made by the author of the kit. Waves, surf, pond, brook, bubbles and the hum under water are Sound Effects by SummersSound (Summers Creative Media Ltd., the "Water" set, © 2026): they may be used and altered in one's own projects, but the original recordings may not be distributed on their own. The voice of a drowning man comes from "Water Splash and sand footsteps" by Peludo, CC0 1.0 (opengameart.org).

**Close-combat movements.**
- "Flying Kick", "Lunging Combo", "Left Hook", "Counter Hook", "Uppercut Combo", "Guard" and "Kick Evasion" are adapted from motion capture of the Open Motion Project, Advanced Computing Center for the Arts and Design (ACCAD), The Ohio State University, https://accad.osu.edu/research/motion-lab/mocap-system-and-data, licensed under [Creative Commons Attribution 3.0](https://creativecommons.org/licenses/by/3.0/). Changes: parts of the takes were cut out, mirrored, joined, stretched into lunges, lowered and fitted to the body of the game. `research/tools/MotionMaker/Recipes.cs` says which part of which take each of them is made of.
- "Leg Sweep" is the kit's own: put together out of numbers (`research/tools/MotionMaker/Sweep.cs`).
- "Spinning Backfist" and "Prone Roll" were made by the author of the kit (GEM-X and Kimodo by NVIDIA, which claims no rights to the resulting movements).
- "Spinning Kick" and "Kip-Up" come from Mixamo (Adobe): allowed in one's own games and mods, not as separate files.

## What is missing from the sources

`src/Eck.Core/Levels/WaterSounds.bin` and two of the twelve files in `src/Eck.Core/Motions/Ready` (`kick.emc` and `kipup.emc`) are left out: they may not be handed out as separate files. The editor builds without them; water is then silent in the games it makes, and "Spinning Kick" and "Kip-Up" are not among the close-combat moves.

Tools used during development and not included: innoextract 1.9 (zlib), fontTools 4.69.1 (MIT).
