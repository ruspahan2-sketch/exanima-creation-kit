# Exanima Creation Kit

*[На русском](README.ru.md)*

An unofficial editor and modding kit for **Exanima** (Bare Mettle Entertainment): levels, creatures, items, abilities, movements, weather and water, mods, and whole games built with them.

**You need your own copy of Exanima** — Steam, `V 0.9.5.2g`. There are no files of the game here: not in the sources, not in the program. The editor reads them from your copy and never changes them; everything it makes goes into separate copies.

## Download

Open **Releases** and take **`ExanimaCreationKit-0.9.83.zip`**. Unpack it into any folder except the game's and run `ExanimaCreationKit.exe`. Nothing has to be installed.

The program is not signed, so Windows may ask whether you trust it: *More info* → *Run anyway*.

The editor speaks Russian and English: the button **EN / РУС** at the top right.

## What it does

- **A 3D view that looks like the game**, with controls like Blender's: move, turn, scale, several things at once, undo.
- **Levels**: any of the game's 29 levels, a room of your own, or an island with an abandoned town. Walls and floors are painted with a brush; ground, water, sky and weather are yours to change.
- **Creatures**: race, face, clothes, weapons, behaviour, talks, traders.
- **Items**: numbers, looks, your own models (GLB, glTF, OBJ, FBX).
- **Abilities and moves** made of blocks, and your own movements from Blender.
- **F5** starts the game right in the scene you have open.
- **Build a game**: everything in the project becomes a separate copy of the game with its own saves and a main menu that has "Mods" and "Network game".
- **Play together**: up to four players in one level.

A short guide is in [docs/GUIDE.md](docs/GUIDE.md). The full manual, [docs/USER_GUIDE.md](docs/USER_GUIDE.md), and the other documents are in Russian.

## Building from source

You need 64-bit Windows, the .NET SDK 8 or newer, and the C++ tools of Visual Studio 2022. Run `publish.bat`: the finished program appears in `dist\ECK`.

A few files are missing from the sources because their licences do not allow handing them out as separate files. The editor builds without them, but water is silent and there are ten close-combat moves instead of twelve. Details: [THIRD_PARTY.md](THIRD_PARTY.md).

How it is made: [architecture](docs/ARCHITECTURE.md), [file formats of the game](docs/RESEARCH.md), [level format](docs/LEVEL_FORMATS.md) (in Russian), [plugins](docs/PLUGINS.md).

## Rights

Exanima is a game and a trademark of Bare Mettle Entertainment. This kit is made by fans; it is not affiliated with or endorsed by Bare Mettle. Other people's libraries, fonts, sounds and movements, and their licences, are listed in [THIRD_PARTY.md](THIRD_PARTY.md).

No licence has been chosen for the code yet: all rights stay with its author.
