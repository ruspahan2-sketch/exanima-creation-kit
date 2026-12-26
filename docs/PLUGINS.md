# Plugins for Exanima Creation Kit (API 3, since kit 0.9.35)

A plugin adds tools of its own to the kit without changing the kit. It is a .NET 8 assembly and a description, `plugin.json`, in a folder of its own inside the plugins folder.

## Where plugins live

- Editor: `userdata\plugins\<plugin folder>\` next to `ExanimaCreationKit.exe` (or `%APPDATA%\ExanimaCreationKit\plugins` if the editor cannot write next to itself). **Plugins → Open the plugins folder** opens it.
- Command line: `eck plugins` looks in the same place (`cli\eck.exe` → `userdata\plugins`); another folder: `--plugins <folder>`.
- Plugins are loaded **when the editor starts**. Restart it after you add, remove or update one.
- To switch one plugin off, rename its folder so that the name begins with "_". To switch all of them off, untick loading plugins at start in the window **Plugins…** (from the next start on).
- A plugin is a program: install only those you trust.

## plugin.json

```json
{
  "id": "hello",
  "name": "Sample plugin",
  "version": "1.2.0",
  "author": "Your name",
  "description": "What the plugin does.",
  "api": 3,
  "kit": "0.9.35",
  "kitMax": null,
  "assembly": "HelloPlugin.dll",
  "requires": [ { "id": "other-plugin", "version": "1.2" } ]
}
```

| Field | Meaning |
|---|---|
| `id` | lower-case Latin letters, digits, `.`, `-`, `_` (up to 64 characters); no two alike in the folder |
| `version` | version of the plugin, compared part by part: `1.10` is newer than `1.9` |
| `api` | version of the plugin API it was written for. The kit gives API **3** and still loads plugins for API **1** and **2** (API 2 adds level editing, API 3 adds script blocks) |
| `kit`, `kitMax` | the oldest and (optionally) the newest version of the kit it works with |
| `assembly` | file name of the assembly in the plugin's folder |
| `requires` | plugins it cannot work without, with their lowest versions; they are loaded first |

A plugin is **not loaded**, and the window **Plugins…** says why, when: plugin.json cannot be read or has a mistake; the API is another one; the kit's version does not fit; the assembly is missing; a required plugin is missing, too old or was not loaded itself; plugins require each other in a circle; the assembly has no class with `IEckPlugin`; `Register` threw an exception (then nothing of that plugin is added).

## Code

The assembly refers to the kit's `Eck.Core.dll` (and to Avalonia if the plugin makes windows) **without copying them**: the kit provides them. A sample project is in `sdk\HelloPlugin\HelloPlugin.csproj` (in the sources: `samples\HelloPlugin`). It builds both inside the kit's sources and in the finished program (`dotnet build -c Release`); the result is `bin\Release\net8.0\HelloPlugin.dll`.

```csharp
using Eck.Core.Plugins;

public sealed class Plugin : IEckPlugin
{
    public void Register(IPluginRegistry registry)
    {
        registry.AddTool(new PluginTool("My command", context =>
        {
            context.ShowText("My command", context.Game == null ? "No game is open" : "Packages: " + context.Game.PackageNames.Count);
        }));
    }
}
```

What can be added (`IPluginRegistry`):

| Method | Where it appears | What the plugin gives |
|---|---|---|
| `AddAssetKind(PluginAssetKind)` | the view of a resource in the game's resources, a section with the plugin's name | file extensions (`.rcd`) and a function "bytes → text" |
| `AddExporter(PluginExporter)` | the view of a resource, a button "Export: …"; `eck plugins export` | which resources it takes and a function "resource → bytes of a file" |
| `AddImporter(PluginImporter)` | menu "Plugins → Import: …"; `eck plugins import` | extensions (`"*"` for any) and a function "outside file → new file" |
| `AddTool(PluginTool)` | menu "Plugins → …"; `eck plugins run` | a command |
| `AddEditor(PluginEditor)` | menu "Plugins", a window of its own | a function that builds the content of the window (an Avalonia element) |
| `AddScriptBlock(ScriptBlockType)` (API 3) | the window where a trigger's script is put together from blocks, under the plugin's name; `eck script blocks` | the block's parameters, a function "values → text of the statement" and, if you like, one that reads a statement back into values |

`PluginContext`, which the plugin's code receives: `Game` is the open game (read only, may be `null`), `ProjectFolder` the folder of the open project (may be `null`), `PluginFolder` the plugin's folder (keep your files here), `Log(line)` writes to the log, `ShowText(title, text)` shows a text to the user, `Level` (API 2) is the level being edited (may be `null`).

## Editing a level (API 2, since 0.9.29)

`context.Level` is the level open in the editor (the start room or a level of the game); on the command line it is the level from `--level`. It is a `PluginLevel`:

| What | What for |
|---|---|
| `Document` | the document of the level (`LevelDocument`): `Placements`, `Instances`, `Creatures`, `Lights`, `MatrixOf`, `Move`, `Duplicate`, `Remove`, `AddLight`… — what the editor itself edits with |
| `Selection` | the records selected in the editor when the plugin was started (the last one is the active one); on the command line, `--select` |
| `Records` | all records that can be moved and removed: furniture, objects, creatures, lights |
| `NameOf(record)` | what the list of the scene calls it |
| `Edit("text", doc => …)` | **change the level only here**: everything done inside is one edit of the editor (one Ctrl + Z); the 3D view, the list and the properties follow by themselves. If the code inside throws, what it has done **is undone** and the level stays as it was. Returns `true` if something has changed |
| `Select(records)` | select records in the editor after the edit |

```csharp
registry.AddTool(new PluginTool("Raise the selected by a metre", context =>
{
    if (context.Level is not { } level || level.Selection.Count == 0)
    {
        context.ShowText("Raise", "Open a level and select objects.");
        return;
    }
    level.Edit("raise by a metre", doc =>
    {
        foreach (var record in level.Selection.Where(doc.Contains))
        {
            var m = LevelDocument.MatrixOf(record);
            m.Translation += new System.Numerics.Vector3(0, 100, 0); // centimetres, Y is up
            doc.Move(record, m);
        }
    });
}));
```

The code of a command does not run in the window's thread; the kit runs `Edit` and `Select` there itself, and the command waits. Read the level inside `Edit`: there it does not change under your hands. If the level was closed while the plugin worked, the edit is not made (an exception says why).

On the command line: `eck plugins run "<command>" --level exanima01 [--project <project folder>] [--select object:3,placement:5]`. The level is taken from the project's edits if there are any, otherwise from the game. A changed level is saved into the project (`levels\`, like Ctrl + S in the editor); without `--project` it is not saved (exit code 3). The game is never changed.

An example is the command in `sdk\HelloPlugin` that puts the selected objects at the height of the last one.

Rules:

- Commands, import and export **do not run in the window's thread** (the window does not freeze): do not touch elements of the window from them; `ShowText` and `Log` may be called from anywhere. The window of a plugin (`AddEditor`) is built in the window's thread.
- An exception in a plugin does not bring the editor down: it goes to the log and into a message.
- Files of the game are only read (`context.Game.Read(...)`): the kit does not change the game, and plugins must not either.

## Script blocks (API 3, since 0.9.35)

In the kit a trigger's script is put together from blocks. A plugin adds a kind of block of its own without changing the editor:

```csharp
registry.AddScriptBlock(new ScriptBlockType("concern", "Alarm the actor",
    [new ScriptParam("amount", "How much", ScriptParamKind.Number, "10")],
    values => $"Actor.AddConcern({values["amount"]});",
    "What the block does: the hint in the window",
    Parse: statement => Regex.Match(statement, @"^Actor\.AddConcern\((-?\d+)\);$") is { Success: true } m
        ? new Dictionary<string, string> { ["amount"] = m.Groups[1].Value }
        : null));
```

| What | What for |
|---|---|
| `Id` | name of the kind inside the plugin (the kit puts the plugin's id before it: `hello:concern`) |
| `Title`, `Help` | the title in the window and the hint: what the block does and what is known about it |
| `Params` | parameters: `ScriptParam(name, label, kind, default, choices, hint)`; the kind is `Text` (Latin letters, digits, space, `_ . $ -`), `Number`, `Hex`, `Choice` (the part of the choice before " — " goes into the script) or `Raw` (any text) |
| `Build` | values → text: a statement with ";" for an action, an expression without "?" for a condition (`IsCondition: true`) |
| `Parse` (may be left out) | statement (or condition) → values; the block is recognised only if `Build` makes the same text of these values |
| `Status` | what has been checked: `VERIFIED`, `PARTIALLY VERIFIED`, `UNKNOWN` (the default) |

The kit checks the values by the kind of the parameters, catches exceptions of `Build` and `Parse` (a block with a mistake gives a remark and the script is not inserted) and checks the finished text: characters, brackets, names of the game's functions. The game runs the script.

## What API 3 does not have

Nodes for the graph of events, editors of abilities and behaviour, and components of objects of your own: script blocks are the only place so far where a plugin adds nodes. A plugin cannot change the kit's menus and windows apart from its own entries. A level is edited only through its document (`Edit`): a plugin cannot add groups to the list of the scene or paint walls and floors with the brush.
