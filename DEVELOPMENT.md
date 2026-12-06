# War3weMcp — development notes

How the server drives the World Editor, what was learned along the way, the tool reference
and the known limitations. For installing and using it, see [README.md](README.md).

---

## How it works

The MCP attaches to the live World Editor and works through its real UI (standard Windows
controls), so results appear instantly in the editor and are saved with the map like any
manual edit. No game files are modified and no code is injected.

### Object Editor

The object list and field list are **standard Windows common controls**
(`SysTreeView32` + `SysListView32`), driven from outside the process via Win32 messages:

- **Find an object** — read the tree (TREEITEM structs straight from memory), match by name.
- **Jump to a field** — resolve a field name to its row and select it directly
  (`LVM_SETITEMSTATE`). ~5 ms per row, no arrow-key walking.
- **Set any value — no dialog, no foreground** — the editor's field **Copy** (`256`) /
  **Paste** (`257`) go through an *internal* field clipboard in its own memory (the system
  clipboard is never touched). That buffer is located once per session (~3 s memory scan),
  then for each edit: Copy the target field (loads its field code + type), overwrite the
  value in the buffer via `WriteProcessMemory`, Paste, and restore the buffer. Works for
  ints, reals, bools, strings, enums and lists (the latter take the raw string value).
- Copy/Paste act on whichever pane has **keyboard focus** — with the object tree focused
  they copy/paste *whole objects*. The driver focuses the field list (`AttachThreadInput` +
  `SetFocus`, measured via `GetGUIThreadInfo`; if that fails, the module is activated inside
  the editor's thread and the foreground is handed back) before each command.

Internal clipboard layout (offsets from the field-code start):

| Offset | Contents |
|---|---|
| +0x00 | field code, 4cc (`uhpm`, `ua1c`, `unam`, …) |
| +0x04 | type: 0 int, 1 real, 2 unreal, 3 string, 4 bool; others (enums/lists) are string-encoded, except a few int-backed enum/flag types (24 Attacks Enabled, 46 Death Type, 50 Team Color, 66 Target Type, 69 Required Spell Detail, 73 Options) whose value the editor's own Paste always stores as 0 — they cannot be set this way; `set_fields` detects it, resets the field and raises |
| +0x10 | int32, or float32 ×2 |
| +0x18 | string data pointer (→ +0x30 when inline) |
| +0x20 | string length |
| +0x28 | capacity; bit 63 set = inline buffer |
| +0x30 | inline string buffer (≤15 bytes + NUL) |
| +0x40 | source object id (`hkni`, …) |

Long text is staged in one 64 KB scratch block reserved in the editor when the server
attaches (never re-allocated per edit; released when the connection ends).

Gotchas learned the hard way: the editor **accepts duplicate ids** silently (objects then
share data), and a field Copy records the source object id at +0x40 **except** for fields
modified on a custom object — so ids are read from the first field that carries one.

#### Option lists (choice and flag fields)

Fields like *Primary Attribute*, *Armor Type* or *Targets Allowed* store raw codes (`STR`,
`none`, `enemies`, `sapper`) that don't follow from their display names ("Strength",
"Unarmored", "Enemy", "Suicidal"). The MCP has **no built-in lists**: it learns them from the
running editor, only when needed.

- `set_fields` tries a value as given. If the editor shows it verbatim, it didn't recognize
  it; only then is the field type's option list learned and the value translated
  ("Strength" -> `STR`, "Ground, Enemy" -> `ground,enemies`), or rejected with the valid
  options. Raw values the editor knows, or the value the field already holds, never trigger
  learning.
- Learning opens the field's own Modify dialog (`264`): a dropdown or a checkbox per flag.
  A few options are sampled first; if their labels equal their raw values (order strings,
  hotkeys), the dropdown's items are taken as the list. Otherwise the MCP picks each option,
  presses OK, reads the stored raw value back through the internal clipboard (~0.3 s), and
  finally restores the field exactly.
- **Asset fields** (models, icons, …) open a picker with *Preset* (categories of built-in
  assets, each labelled by the objects using it), *Import* (the map's imported files) and
  *Custom* (a path). `list_values` lists the categories with counts and the imports; with
  `category` it lists that category's preset names (read once per category and editor
  version). Setting the field to a name ("Impale <Normal>", or faster
  "Abilities: Impale <Normal>") selects that entry in the picker and presses OK. A file path
  given directly is pasted without a dialog.
- Results are cached per field type in
  `%LOCALAPPDATA%\w3we-mcp\values\<World Editor version>.json`. A patch changes the
  version, so the lists are relearned instead of going stale.

### Trigger Editor

Its tree (`SysTreeView32` id 11) and script box (`Edit` id 17) are standard controls too.

- **New** (`512` category, `515` custom script) and **Clear** (`264`, deletes without
  confirming, a category with all its contents) act on the tree only while it has keyboard
  focus. New starts an in-place rename, finished with `WM_SETTEXT` on the label edit +
  `TVM_ENDEDITLABELNOW`.
- **Code** is written with `EM_SETSEL` + `EM_REPLACESEL`. Windows marshals both across
  processes, and they send `EN_CHANGE`, which is what makes the editor store the text.
  `WM_SETTEXT` only changes the box and is lost on the next selection.
- **Moving and copying** use the editor's own Cut/Copy/Paste, so name, code, enabled state
  and comment are kept.
- **Item kinds** come from the panel the editor shows for a selected item: script = code box
  without "Initially On", GUI trigger = function tree/"Initially On", comment = comment box
  only, variable = name box, category = nothing. Tree image indices are per-item icons and
  say nothing about the kind.
- **Run order**: the editor merges the enabled scripts into `war3map.lua` in tree order, then
  the map's own custom script code. `validate_triggers` parses each script as Lua 5.3
  (Loretta) and flags load-time use of globals assigned only by a later script, since the
  editor's own validation ignores Lua.

### Editor commands

`list_editor_commands` reads every module's menus live (paths, ids, shortcuts);
`run_editor_command` sends any of them. `save_map` and `test_map` wrap File > Save (filling
Save As when a path is given) and Test Map, reading and answering the dialogs they raise.

### Performance

| Operation | Cost |
|---|---|
| Locate object by name | ~10 ms full tree read |
| Select a field row | ~5 ms (direct, no arrows) |
| Locate the internal clipboard | ~3–8 s, once per session |
| Set a value | ~0.05–0.08 s |
| First field lookup per layout (unit/hero/building) | ~2 s (field-name map, then cached) |
| `where` filter | one field read per object, ~20–60 ms each |
| 100 units × 20 fields | ~2 min, fully in the background |

---

## Feasibility notes

Going "deeper" (hooking the editor's internal functions) was investigated before settling
on GUI automation. The findings, so a future contributor doesn't re-walk them:

### The editor is heavily protected
- **Code is encrypted at rest.** `World Editor.exe`'s `.text` is uniformly encrypted on
  disk and decrypted **one page at a time, on demand** at runtime — ~90% of code pages read
  as zero in memory until executed. Static analysis of the on-disk binary is near-useless.
- **No GUI/core split.** There is no lightly-guarded GUI layer in the binary to target. The
  *unprotected* layer is the OS GUI itself — the standard controls and the Win32 message
  pump — which is exactly what this project uses.
- **Foreign DLLs are blocked.** `CreateRemoteThread`+`LoadLibrary` of an unsigned DLL
  fails while Microsoft-signed system DLLs load fine; the block is the protector's own
  loader hook (`worldedit_loader.dll`). **Frida injection is also refused.**
- Basic process access (`OpenProcess`/read/write memory) **does** work — only *executing
  injected code* is blocked.

### Why GUI automation won
- It needs no injection and defeats no protection — it uses the OS message boundary, the
  one layer the protector can't encrypt.
- The *system* clipboard is irrelevant (synthesized `CF_TEXT` pastes do nothing), but the
  editor's internal field clipboard is plain process memory, and `WriteProcessMemory`
  works. So every value is set via fake-clipboard paste: no dialogs, editor stays in the
  background.

---

## Build

Building needs the .NET 10 SDK:

```
dotnet publish src\War3weMcp -c Release -o publish
```

This produces `publish\War3weMcp.exe` (~50 MB, self-contained single file).

While MCP clients are connected the exe is in use and `dotnet publish -o publish` fails. Use
`scripts\update-mcp.ps1` instead: it publishes to a staging folder, renames the running exe
aside, copies the new build in and stops the host; each relay then restarts the host from the
new build and replays its client's handshake, so clients stay connected (relay problems are
logged to `%TEMP%\War3weMcp-relay.log`).

## Process model

Every client session (each Claude Code window, every `/mcp` reconnect) starts its own process,
but that process is only a relay: it forwards stdin/stdout over a named pipe to **one shared
host** process, starting it if none runs. The host owns the tray icon and the editor and runs
the tools of all clients one at a time, in arrival order (a named mutex guards the editor
across processes as well). It exits 30 s after the last client disconnects (or via the tray's
Exit). If the host dies, relays restart it and replay the handshake; in-flight calls get an
error instead of hanging. Cancellation (`notifications/cancelled`) reaches every wait and loop
in the drivers.

Started by double-click instead of by an MCP client, the exe only explains this and offers to
copy the registration command.

### Tray icon

| Color | Meaning |
|---|---|
| green | World Editor is ready |
| blue | a tool is running (the tooltip names it) |
| amber | editor starting, minimized, blocked by a dialog, several editors open, or no map loaded |
| red | World Editor is not running |

Right-click shows the status, the last command (with its duration, or its error), and
**Exit**.

### Startup and connection edge cases

Every tool call first checks the editor and fails with a clear message instead of hanging:

- **Editor not running** says how to start it (`-launch`). The game uses the same window
  class, but only the World Editor process counts.
- **Several editors running** asks to close all but one.
- **Still starting** (main window not shown yet) asks to retry.
- **Minimized** editor is restored without activation; a hidden Object Editor is reopened
  through its menu command.
- **Blocked by a modal dialog** (map loading, save prompt, preferences, …) names the dialog.
- **No map loaded**: the module (Object/Trigger Editor) does not open within 30 s. The call
  reports that and the tray turns amber until a call succeeds.
- **Editor runs as administrator** (memory access denied) explains the elevation mismatch.
- **Editor closed or restarted** re-attaches on the next call. Closed *during* a call, it
  reports the lost connection.
- **Module window replaced** (closed and reopened, or another map opened): every cache tied
  to it (object trees, field rows, clipboard address) is dropped automatically.

---

## Tools

The MCP is **generic**: it has no built-in knowledge of any field or object. Fields are
named by a substring of their display name (as `list_fields` shows them), categories are
the folders of the editor's object tree, and every Object Editor tool works on any tab via
`object_type` (`units` default, `items`, `destructibles`, `doodads`, `abilities`, `buffs`,
`upgrades`). Each tool's full contract is in its MCP description.

Every multi-object tool takes a **selection**: explicit `objects` and/or

- `category` — comma-separated terms, all must hold, each naming a folder of the object
  tree (units: `orc`, `melee`, `heroes`, …; any tab: `standard`, `custom`). `a|b` = either,
  `!a` = not. Plurals are fine. E.g. `"orc, melee, units|heroes"`.
- `name` — substring of the object name.
- `where` — `{field: condition}` on any field, condition = value or `"<op>value"` with
  `> >= < <= = != ~ !~`, e.g. `{"Attack 1 - Range": ">300", "Movement - Type": "Fly"}`.

Fields with levels appear as `Level N - …`; `Level * - …` sets all levels (a list = one value
per level). Values: numbers/bools by type; text, enum and list fields take the raw stored
string (`get_field(..., raw=True)` shows it), including WC3 color codes `|cffRRGGBB…|r`.
Values may contain **`{type:object}` references**, replaced by that object's raw id — that is
how objects are linked across tabs (buff → ability → unit/item). A value may also be a dict
`{object: value}` to give each selected object its own value in one call. A name that repeats
in the map is reported by its unique key, e.g. `Neutral Hostile/Melee/Units/Barbed Arachnathid#2`.

### Object Editor

| Tool | Does |
|---|---|
| `list_objects(category, name, where)` | list matching objects (no args: every object of the tab) |
| `object_ids(<selection>)` | raw 4-char ids (`hfoo`, `A002`, …) |
| `list_fields(object, prefix)` | every field of an object with value and type |
| `list_values(object, field, category, name)` | what the editor offers for a field: options `[display, raw]`, or an asset picker's categories, presets and imports |
| `get_field(object, field, raw)` | read one value |
| `read_fields(fields, <selection>, raw)` | read fields across a selection |
| `set_fields(fields, <selection>)` | set any field type, dialog-free (internal clipboard) |
| `reset_fields(fields, <selection>)` | reset fields to default (the editor's Ctrl+R) |
| `reset_objects(<selection>)` | reset whole objects to the standard defaults |
| `set_field_ladder(field, start, end \| step, <selection>)` | evenly spaced values in order |
| `edit_list_field(field, add, remove, <selection>)` | add/remove raw codes in list fields |
| `copy_field(source, field, <selection>)` | native Copy/Paste of one object's value |
| `create_objects(base, fields, count, id)` | create custom objects as copies of `base` |
| `delete_objects(objects)` | delete custom objects |

Example chain — a custom buff on a custom ability on a custom item:

```
create_objects("Stunned (Pause)", {"Text - Tooltip": "Dazzled"}, object_type="buffs")
create_objects("Item Armor Bonus (+1)", {"Text - Name": "Glow", "Stats - Buffs": "{buffs:Dazzled}"},
               object_type="abilities")
edit_list_field("Abilities - Abilities", add=["{abilities:Glow}"], objects=["Ruby"], object_type="items")
```

### Trigger Editor (Lua scripts)

Only **Lua** custom scripts are supported (no GUI triggers, no JASS); the map's script
language must be Lua (Scenario > Map Options). Scripts are named by key `Folder/Name`, exact
name or substring; the map's own custom script code is addressed by the map's name.

| Tool | Does |
|---|---|
| `list_lua_scripts(folder, details)` | folders and their scripts in tree (= run) order, plus the map's name |
| `get_lua_script(script)` | read a script's code |
| `set_lua_script(script, code, folder)` | replace a script's code, or create it (and its folder); returns syntax errors |
| `edit_lua_script(script, edits)` | exact old/new text replacements; returns syntax errors |
| `move_lua_script` / `move_lua_folder` | move an item before/after another, or to a position in a folder |
| `reorder_lua_folder(folder, order)` | put a folder's items in the given order |
| `copy_lua_script(script, new_name, folder)` | duplicate a script |
| `set_lua_script_enabled(scripts, enabled)` | enable/disable (or read) scripts |
| `rename_lua_script` / `delete_lua_scripts` | rename or delete scripts |
| `create_lua_folder` / `rename_lua_folder` / `delete_lua_folders` | folders (the editor's categories) |
| `validate_triggers()` | the editor's own validation plus a Lua syntax and load-order check |
| `get_compiled_script(map_path, start_line, max_lines)` | the compiled `war3map.lua` and where each script landed |

Every script written through the server (`set_lua_script`, `edit_lua_script`) ends with the
line `-- Used https://github.com/michaelkocian/war3wemcp`: it is appended if missing and
never duplicated.

### Editor and session

| Tool | Does |
|---|---|
| `list_editor_commands(module, filter)` | every menu command of the editor's modules |
| `run_editor_command(command, module, answer)` | run a menu command by path or id, answering its dialog |
| `save_map(path)` | File > Save (or Save As to `path`) |
| `test_map(answer)` | Test Map; dialogs on the way are reported and answered on the next call |
| `refresh()` | drop the connection and every cache |

---

## Known limitations

Missing features:

- **Selecting by raw id** — `object_ids` reads ids, but objects can't be addressed by id
  (`hfoo`, `A002`) in a selection; only by name or tree key (`{type:id}` references in values
  do work).
- **Excluding by name** — `name` only matches (no `!name`). Workaround:
  `where={"Text - Name": "!~Bear Form"}`.
- **Int-backed enum/flag fields** (Attacks Enabled, Death Type, Team Color, Target Type, …)
  can't be set through the clipboard (see the layout table).
- **Not covered at all**: placing units/items/regions/cameras, map options and players, GUI
  triggers and variables, item tables.
- **Undo** — none. `reset_fields`/`reset_objects` return to the *standard* defaults, not to
  earlier values.

Rough edges:

- **Field copy across tabs** isn't possible — the editor pastes a field only into the same
  field of the same object type.
- **Empty-list markers** differ by field (`""` or `"_"`); to restore a pristine default use
  `reset_fields`.
- **Concurrency** — tools share the editor's single internal clipboard, so commands run one
  at a time; parallel calls queue (batch with per-object values instead).
- **Visible activity** — selection moves in the tree/field list and the tab switches while
  tools run (by design: control only, no simulated keys). Creating objects briefly shows the
  editor's id prompt, confirmed automatically.
- **Text readback** is capped at 1500 characters in display reads (`raw=True` returns the
  full stored value); stored text may be up to ~60 KB.
- **Patch fragility** — the internal clipboard layout, menu command ids and control ids
  were found on the current Reforged build and may change with editor updates.

## Project layout

C# (.NET 10, WinForms tray, the official `ModelContextProtocol` SDK), in a vertical slice
architecture: one slice per editor driver, each holding its driver, models and MCP tools;
shared plumbing lives beside the slices.

| Path | Purpose |
|---|---|
| `src/War3weMcp/Program.cs` | entry point: relay mode (what a client starts) or host mode (the tray and the MCP sessions) |
| `src/War3weMcp/Hosting/` | the stdio relay, the named pipe, the host serving one MCP session per relay |
| `src/War3weMcp/Features/ObjectEditor/` | Object Editor slice: driver (partial classes per concern), models, tools |
| `src/War3weMcp/Features/TriggerEditor/` | Trigger Editor slice: Lua scripts, folders, Lua analysis |
| `src/War3weMcp/Features/Commands/` | menu commands, save, test map |
| `src/War3weMcp/Features/Session/` | `refresh` |
| `src/War3weMcp/Shared/Editor/` | locating the editor, connection, readiness checks, the serializing gateway, activity for the tray |
| `src/War3weMcp/Shared/Timing/` | polling helpers |
| `src/War3weMcp/Shared/Interop/` | Win32 P/Invoke and named message constants |
| `src/War3weMcp/Shared/Memory/` | remote process memory: reads, writes, scratch block, memory scan |
| `src/War3weMcp/Shared/Windows/`, `Shared/Controls/` | window queries/messages; remote tree view, list view, combo box |
| `src/War3weMcp/Shared/Files/` | reading MPQ archives (compiled map script) |
| `src/War3weMcp/Exceptions/` | editor exceptions |
| `src/War3weMcp/Extensions/` | shared extension methods |
| `src/War3weMcp/Tray/` | tray icon, status icons |
| `scripts/update-mcp.ps1` | rebuild and hot-swap the exe under connected clients |
