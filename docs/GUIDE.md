# A short guide

The full manual, [USER_GUIDE.md](USER_GUIDE.md), is in Russian. This page is enough to begin.

## First start

1. Unpack the archive into any folder except the game's and run `ExanimaCreationKit.exe`. For English press **EN** at the top right.
2. The editor finds Exanima through Steam by itself. If it does not: **Game → Game folder…**
3. It opens an **island** with an abandoned town: that is your first level. The first time it is put together out of the game's own houses and ground on your computer, which takes about ten seconds. A small test room is there as well: **File → Start room (small, for trying things)**.

Your files of the game are only read. Everything is made in separate copies with their own saves.

## The window

- **Library** (left) — everything you can put into a scene. Drag a picture into the view.
- **Properties** (right) — what is selected: its place, size, look, contents, behaviour.
- **Scene** (left) — a list of what stands in the level.
- **Editors** (menu) — abilities, movements, items, races, creatures' minds, world physics.

## Camera and editing, as in Blender

| What | How |
|---|---|
| turn the view | middle mouse button |
| move the view | Shift + middle mouse button |
| nearer, farther | mouse wheel |
| fly | hold the right mouse button, then W A S D, Q and E |
| the character's camera, as in the game | Num 0 or Num 1 |
| go to what is selected | Num . |
| select | left mouse button |
| move, turn, scale | G, R, S |
| copy in place | Shift + D |
| undo | Ctrl + Z |
| save into the project | Ctrl + S |

Walls, floors and ground have brushes of their own; all keys are listed under **Help → Hotkeys**.

## Play

**F5** starts the game in the scene you have open, right where your character stands: no intro, no menus. It runs in its own copy, so your own saves are never touched. In the game **F5** saves, **F9** goes back to that save, and the menu (Esc) has ten more places to save.

## Build a game, share a mod

- **Build the game** (the button above the view) makes a separate copy of the game with everything from your project: its own main menu, its own saves. Your game in Steam stays as it is. The same window gives you a small `.eckmod` file for friends.
- **File → Build mod for players…** makes only that file. It holds differences from the game's files, not the files themselves.
- Players put mods in with the mod installer, `installer\ExanimaModInstaller.exe`: **＋ Add mod…**, then **Install**. The editor is not needed for that. If something is in the way, it names the file and says what to do; **Show the log** opens the folder with its log.
- In such a copy the main menu has **Mods**, where they are switched on and off.
- Three mods are the kit's own: **Multiplayer**, **Saving and loading** (both go in by themselves; take them off the list if you do not want them) and **Over-the-shoulder and first-person views**. They are switched on and off at once, without building anything anew.

## Play together

With the mod **Multiplayer** the main menu of a copy has a network game for up to four players: one creates it and tells the others the address, they join. Everybody needs the same mods, but the kit's own three do not count; players without mods play with players without mods. Over the internet the host has to open the port in the router, or everybody joins one virtual network. If the host's game closes, the others play on and look for it for five minutes: start it again, choose "Host" and then "Continue", and they come back by themselves. Everybody needs the same version of the kit: 0.9.85 does not play with older ones and says so. Two people on two computers have played 0.9.84 for half an hour; what was not the same for both of them (the fire a lever lets out of a grate, creatures that stood still like posts, flags) has been mended in 0.9.85, which has been tried on one computer so far.

## If something goes wrong

- The editor's log is at the bottom of the window; its files are in `userdata\logs` next to the program.
- **Project → Check project** looks for mistakes in levels, items and events.
- Windows may ask whether you trust the program, because it is not signed: *More info* → *Run anyway*.
