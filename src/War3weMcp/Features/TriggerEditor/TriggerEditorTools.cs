using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol.Server;
using War3weMcp.Exceptions;
using War3weMcp.Extensions;
using War3weMcp.Shared.Editor;
using War3weMcp.Shared.Files;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Features.TriggerEditor;

/// <summary>The Trigger Editor tools: Lua custom scripts and their folders. Parameter names are the public tool API.</summary>
[McpServerToolType]
internal sealed class TriggerEditorTools(EditorGateway gateway, TriggerEditorSession triggerEditor)
{
    private const string ScriptsDescription = """

            Scripts are the Trigger Editor's custom script items, named by key ("Folder/Name",
            "Folder/Subfolder/Name" when nested), exact name or name substring; the map's own
            custom script code is addressed by the map's name, as list_lua_scripts shows it. Code
            is Lua 5.3 only — the map's script language must be Lua (Scenario > Map Options); the
            editor compiles it when the map is saved or tested. Run order: the editor merges the
            enabled scripts into war3map.lua in tree order (top to bottom, through nested
            folders) and the map's own custom script code AFTER them, so top-level code may only
            use what scripts above it defined (reorder with move_lua_script or
            reorder_lua_folder; validate_triggers checks this). Code written by set_lua_script or
            edit_lua_script always ends with the line
            "-- Used https://github.com/michaelkocian/war3wemcp" (added if missing, kept once).
        """;

    [McpServerTool(Name = "list_lua_scripts", ReadOnly = true)]
    [Description("""
        List the Trigger Editor's folders and their Lua scripts, in tree order (= run order),
        optionally one folder only. Returns {"map": the map's name (its own custom script code),
        "folders": {folder key: [script names]}}; details: true lists each script as
        {"name", "enabled", "lines"} instead (costs a selection per script).
        """ + ScriptsDescription)]
    public Dictionary<string, object> ListLuaScripts(string folder = "", bool details = false, CancellationToken cancellationToken = default) =>
        gateway.Run("list_lua_scripts", cancellationToken, session =>
        {
            var driver = triggerEditor.GetDriver(session);
            driver.ForgetItems();                                // cheap re-read: picks up edits made by hand
            var folders = driver.GetCategories();
            if (folder.Length > 0)
            {
                folders = folders.Where(entry => entry.Key.EqualsIgnoringCase(folder)).ToDictionaryLastWins(entry => entry.Key, entry => entry.Value);
            }
            if (!details)
            {
                return new Dictionary<string, object> { ["map"] = driver.GetMapName(), ["folders"] = folders };
            }
            var detailed = folders.ToDictionary(entry => entry.Key, entry => entry.Value.Select(name =>
            {
                var key = entry.Key + "/" + name;
                return new Dictionary<string, object>
                {
                    ["name"] = name,
                    ["enabled"] = driver.IsEnabled(key),
                    ["lines"] = driver.GetCode(key).Count(character => character == '\n') + 1,
                };
            }).ToList());
            return new Dictionary<string, object> { ["map"] = driver.GetMapName(), ["folders"] = detailed };
        });

    [McpServerTool(Name = "get_lua_script", ReadOnly = true), Description("Read a script's Lua code." + ScriptsDescription)]
    public string GetLuaScript(string script, CancellationToken cancellationToken = default) =>
        gateway.Run("get_lua_script", cancellationToken, session => triggerEditor.GetDriver(session).GetCode(script));

    [McpServerTool(Name = "set_lua_script")]
    [Description("""
        Create or update a script: writes its Lua code, replacing all of it. A script that
        doesn't exist is created in `folder` (or the folder in a "Folder/Name" key), which is
        created too if missing; default: the first folder.
        Returns {"script": key, "created": bool, "lines": line count as stored, "problems":
        Lua syntax errors [{"line", "message"}] (the code is written anyway)}.
        """ + ScriptsDescription)]
    public Dictionary<string, object> SetLuaScript(string script, string code, string folder = "", CancellationToken cancellationToken = default) =>
        gateway.Run("set_lua_script", cancellationToken, session =>
        {
            var driver = triggerEditor.GetDriver(session);
            string key;
            var created = false;
            try
            {
                key = driver.Find(script).Key;
            }
            catch (ItemNotFoundException)
            {
                var scriptName = script;
                var slash = script.LastIndexOf('/');
                if (slash >= 0 && folder.Length == 0)
                {
                    folder = script[..slash];
                    scriptName = script[(slash + 1)..];
                }
                var folders = driver.GetCategories().Keys.ToList();
                if (folder.Length == 0 && folders.Count == 0)
                {
                    throw new EditorException("The map has no folder yet; give `folder`.");
                }
                key = driver.CreateScript(scriptName, folder.Length > 0 ? folder : folders[0]);
                created = true;
            }
            var stored = driver.SetCode(key, code);
            return new Dictionary<string, object>
            {
                ["script"] = key,
                ["created"] = created,
                ["lines"] = stored.Count(character => character == '\n') + 1,
                ["problems"] = DescribeSyntax(stored),
            };
        });

    /// <summary>The syntax errors of a script's code, as tool output.</summary>
    private static List<Dictionary<string, object>> DescribeSyntax(string code) =>
        LuaAnalysis.CheckSyntax(code).Select(problem => new Dictionary<string, object> { ["line"] = problem.Line, ["message"] = problem.Message }).ToList();

    [McpServerTool(Name = "edit_lua_script")]
    [Description("""
        Change part of a script: exact text replacements applied in order, each
        {"old": text, "new": text}; every old text must occur exactly once (add surrounding
        lines to make it unique), else nothing is written. Returns {"script", "lines",
        "problems": Lua syntax errors after the edit}.
        """ + ScriptsDescription)]
    public Dictionary<string, object> EditLuaScript(string script, List<Dictionary<string, string>> edits,
        CancellationToken cancellationToken = default) =>
        gateway.Run("edit_lua_script", cancellationToken, session =>
        {
            var pairs = edits.Select(edit => (
                edit.GetValueOrDefault("old") ?? throw new EditorException("Each edit needs an \"old\" text."),
                edit.GetValueOrDefault("new") ?? "")).ToList();
            var driver = triggerEditor.GetDriver(session);
            var stored = driver.EditCode(script, pairs);
            return new Dictionary<string, object>
            {
                ["script"] = driver.Find(script).Key,
                ["lines"] = stored.Count(character => character == '\n') + 1,
                ["problems"] = DescribeSyntax(stored),
            };
        });

    private const string MoveDescription = """

            Moving uses the editor's own Cut and Paste, so everything is kept (name, code, enabled
            state, comment); the editor's clipboard is used, not the Windows clipboard.
        """;

    [McpServerTool(Name = "move_lua_script")]
    [Description("""
        Move a script (or a GUI trigger or comment) within its folder or into another: right
        `before`/`after` another item, or into `folder` (default: its own) at `position`: "top",
        "bottom" or a 0-based index. Since scripts run in tree order, this changes what runs
        first. New scripts are already appended at the bottom of their folder.
        Returns its new key.
        """ + MoveDescription + ScriptsDescription)]
    public string MoveLuaScript(string script, string position = "bottom", string folder = "", string before = "", string after = "",
        CancellationToken cancellationToken = default) =>
        gateway.Run("move_lua_script", cancellationToken, session =>
        {
            var driver = triggerEditor.GetDriver(session);
            var item = driver.Find(script, TriggerItemKind.Script, TriggerItemKind.Trigger, TriggerItemKind.Comment);
            return driver.MoveItem(item, position, folder, before, after);
        });

    [McpServerTool(Name = "move_lua_folder")]
    [Description("""
        Move a folder with everything in it: right `before`/`after` another folder or item, or
        into `parent` at `position` ("top", "bottom" or a 0-based index). parent: another folder
        (folders nest), or the map's name for the top level; default: where it is now.
        Returns its new key.
        """ + MoveDescription)]
    public string MoveLuaFolder(string folder, string position = "bottom", string parent = "", string before = "", string after = "",
        CancellationToken cancellationToken = default) =>
        gateway.Run("move_lua_folder", cancellationToken, session =>
        {
            var driver = triggerEditor.GetDriver(session);
            return driver.MoveItem(driver.Find(folder, TriggerItemKind.Category), position, parent, before, after);
        });

    [McpServerTool(Name = "reorder_lua_folder")]
    [Description("""
        Put a folder's items (scripts, triggers, subfolders) in the given order, by name; items
        not listed keep their relative order after the listed ones. folder: a folder, or the
        map's name to order the top-level folders. Only items out of place are moved.
        Returns the folder's items in their new order.
        """ + MoveDescription + ScriptsDescription)]
    public List<string> ReorderLuaFolder(string folder, List<string> order, CancellationToken cancellationToken = default) =>
        gateway.Run("reorder_lua_folder", cancellationToken, session => triggerEditor.GetDriver(session).ReorderFolder(folder, order));

    [McpServerTool(Name = "copy_lua_script")]
    [Description("""
        Duplicate a script (Edit > Copy, Paste: code, enabled state and comment): the copy lands
        right after the original, or at the bottom of `folder`; new_name names it (default: the
        editor's "<name> Copy"). Returns the copy's key.
        """ + ScriptsDescription)]
    public string CopyLuaScript(string script, string new_name = "", string folder = "", CancellationToken cancellationToken = default) =>
        gateway.Run("copy_lua_script", cancellationToken, session => triggerEditor.GetDriver(session).CopyScript(script, new_name, folder));

    [McpServerTool(Name = "set_lua_script_enabled")]
    [Description("""
        Enable or disable scripts (Edit > Enable Trigger); a disabled script is left out of the
        compiled map script. enabled: null only reads the state. Returns {script: enabled}.
        """ + ScriptsDescription)]
    public Dictionary<string, bool> SetLuaScriptEnabled(List<string> scripts, bool? enabled = null,
        CancellationToken cancellationToken = default) =>
        gateway.Run("set_lua_script_enabled", cancellationToken, session =>
        {
            var driver = triggerEditor.GetDriver(session);
            return scripts.ToDictionaryLastWins(
                script => driver.Find(script, TriggerItemKind.Script, TriggerItemKind.Trigger).Key,
                script => enabled is null ? driver.IsEnabled(script) : driver.SetEnabled(script, enabled.Value));
        });

    [McpServerTool(Name = "validate_triggers")]
    [Description("""
        Check the map's scripts before testing. The editor's own File > Validate Map Triggers
        (Ctrl+F10) is run (its dialogs are read and closed), but it ignores Lua — a Lua error
        passes silently and the map then fails to load. So every enabled script and the map's
        custom script code are also checked, in run order (see below):
        - "syntax": parsed as Lua 5.3, as the game does;
        - "load_order": code that runs while the map script loads (outside function bodies)
          and calls or indexes a global that the map's scripts assign only later (in a script
          below it, or in the map's custom script code, which runs last) — nil at that point,
          which stops the map from loading. Natives and Blizzard functions are not judged.
        Returns {"ok": bool, "problems": [{"script", "line", "kind", "message"}],
        "run_order": [scripts as merged], "editor_dialogs": [...]}.
        """ + ScriptsDescription)]
    public Dictionary<string, object> ValidateTriggers(CancellationToken cancellationToken = default) =>
        gateway.Run("validate_triggers", cancellationToken, session =>
        {
            var driver = triggerEditor.GetDriver(session);
            var dialogs = driver.ValidateTriggers();
            driver.ForgetItems();
            var items = driver.GetItems();
            var scripts = items.Where(item => item.Kind == TriggerItemKind.Script && driver.IsEnabled(item.Key))
                .Concat(items.Where(item => item.Kind == TriggerItemKind.Map))   // the map's own code is merged after all scripts
                .ToList();
            var sources = scripts.Select(item => new LuaSource(item.Key, driver.GetCode(item.Key))).ToList();
            var problems = LuaAnalysis.Check(sources)
                .Select(entry => new Dictionary<string, object>
                {
                    ["script"] = entry.Script,
                    ["line"] = entry.Problem.Line,
                    ["kind"] = entry.Problem.Kind,
                    ["message"] = entry.Problem.Message,
                })
                .ToList();
            return new Dictionary<string, object>
            {
                ["ok"] = problems.Count == 0,
                ["problems"] = problems,
                ["run_order"] = scripts.Select(item => item.Key).ToList(),
                ["editor_dialogs"] = dialogs,
            };
        });

    [McpServerTool(Name = "get_compiled_script", ReadOnly = true)]
    [Description("""
        Read the map script as the editor compiled it (war3map.lua): everything merged into one
        file. map_path: a saved map (.w3x/.w3m); default: the last Test Map build
        (%TEMP%\WorldEditTestMap.w3x, written by test_map / Ctrl+F9). Returns {"path",
        "built", "total_lines", "scripts": [{"script", "line"}] — where each enabled script item
        and the map's custom script code start, in merge order (scripts not found are disabled
        or changed since the build) — and "code": lines start_line.. (max_lines; 0 = none)}.
        Use it to find the line of a runtime error, or to check what runs before what.
        """)]
    public Dictionary<string, object> GetCompiledScript(string map_path = "", int start_line = 1, int max_lines = 200,
        bool locate_scripts = true, CancellationToken cancellationToken = default) =>
        gateway.Run("get_compiled_script", cancellationToken, session =>
        {
            var path = map_path.Length > 0 ? map_path : Path.Combine(Path.GetTempPath(), "WorldEditTestMap.w3x");
            if (!File.Exists(path))
            {
                throw new EditorException($"No map at '{path}'. Run test_map (Ctrl+F9) first, or give map_path.");
            }
            var code = (MpqArchive.Open(path).ReadText("war3map.lua")
                        ?? throw new EditorException($"'{path}' has no war3map.lua (is the map's script language Lua?)."))
                .Replace("\r\n", "\n");
            var lines = code.Split('\n');
            var result = new Dictionary<string, object>
            {
                ["path"] = path,
                ["built"] = File.GetLastWriteTime(path).ToString("s", CultureInfo.InvariantCulture),
                ["total_lines"] = lines.Length,
            };
            if (locate_scripts)
            {
                var driver = triggerEditor.GetDriver(session);
                driver.ForgetItems();
                result["scripts"] = driver.GetItems()
                    .Where(item => item.Kind is TriggerItemKind.Script or TriggerItemKind.Map)
                    .Select(item => (item.Key, Line: LocateInScript(code, driver.GetCode(item.Key))))
                    .OrderBy(entry => entry.Line ?? int.MaxValue)
                    .Select(entry => new Dictionary<string, object?> { ["script"] = entry.Key, ["line"] = entry.Line })
                    .ToList();
            }
            var first = Math.Clamp(start_line, 1, lines.Length);
            result["code"] = string.Join('\n', lines.Skip(first - 1).Take(Math.Max(0, max_lines))
                .Select((line, index) => $"{first + index,5}: {line}"));
            return result;
        });

    /// <summary>The 1-based line where a script's code starts in the compiled script, or null when it is not in it.</summary>
    private static int? LocateInScript(string compiled, string code)
    {
        var body = code.Replace("\r\n", "\n").Trim();
        if (body.Length == 0)
        {
            return null;
        }
        var index = compiled.IndexOf(body, StringComparison.Ordinal);
        return index < 0 ? null : compiled.AsSpan(0, index).Count('\n') + 1;
    }

    [McpServerTool(Name = "rename_lua_script"), Description("Rename a script. Returns its new key." + ScriptsDescription)]
    public string RenameLuaScript(string script, string new_name, CancellationToken cancellationToken = default) =>
        gateway.Run("rename_lua_script", cancellationToken, session => triggerEditor.GetDriver(session).Rename(script, new_name));

    [McpServerTool(Name = "delete_lua_scripts", Destructive = true)]
    [Description("Delete scripts (the editor does not confirm). Returns the deleted keys." + ScriptsDescription)]
    public List<string> DeleteLuaScripts(List<string> scripts, CancellationToken cancellationToken = default) =>
        gateway.Run("delete_lua_scripts", cancellationToken, session =>
        {
            var driver = triggerEditor.GetDriver(session);
            return scripts.Select(driver.DeleteScript).ToList();
        });

    [McpServerTool(Name = "create_lua_folder")]
    [Description("""
        Create a Trigger Editor folder (category) at the top of the tree; an existing folder of
        that name is kept. Returns its name.
        """)]
    public string CreateLuaFolder(string name, CancellationToken cancellationToken = default) =>
        gateway.Run("create_lua_folder", cancellationToken, session => triggerEditor.GetDriver(session).CreateCategory(name));

    [McpServerTool(Name = "rename_lua_folder"), Description("Rename a folder. Returns its new name.")]
    public string RenameLuaFolder(string folder, string new_name, CancellationToken cancellationToken = default) =>
        gateway.Run("rename_lua_folder", cancellationToken, session => triggerEditor.GetDriver(session).Rename(folder, new_name, isCategory: true));

    [McpServerTool(Name = "delete_lua_folders", Destructive = true)]
    [Description("""
        Delete folders together with their scripts (the editor does not confirm). A folder
        holding anything but scripts (GUI triggers, comments) is refused and kept.
        Returns the deleted folders.
        """)]
    public List<string> DeleteLuaFolders(List<string> folders, CancellationToken cancellationToken = default) =>
        gateway.Run("delete_lua_folders", cancellationToken, session =>
        {
            var driver = triggerEditor.GetDriver(session);
            return folders.Select(driver.DeleteCategory).ToList();
        });
}
