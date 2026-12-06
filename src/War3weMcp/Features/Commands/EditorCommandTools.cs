using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol.Server;
using War3weMcp.Exceptions;
using War3weMcp.Features.ObjectEditor;
using War3weMcp.Features.TriggerEditor;
using War3weMcp.Shared.Controls;
using War3weMcp.Shared.Editor;
using War3weMcp.Shared.Timing;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Features.Commands;

/// <summary>
/// The editor's menu commands, read live from each module's menu bar (no built-in list), plus
/// saving and testing the map. Every shortcut the editor shows in its menus is reachable here.
/// </summary>
[McpServerToolType]
internal sealed class EditorCommandTools(EditorGateway gateway, TriggerEditorSession triggerEditor, ObjectEditorSession objectEditor)
{
    private const string ModuleDescription = """

            module: the window whose menu is used — "main" (the World Editor: terrain, File, Scenario,
            Advanced, ...), "trigger", "object", or another module by its window title ("Sound
            Editor", "Object Manager", ...; opened through the main Module menu when needed).
        """;

    private static readonly TimeSpan ModuleOpenTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan SaveTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan TestBuildTimeout = TimeSpan.FromMinutes(2);

    [McpServerTool(Name = "list_editor_commands", ReadOnly = true)]
    [Description("""
        The menu commands of an editor window with their shortcuts, read live: [{"path":
        "File/Save Map", "id": 4, "shortcut": "Ctrl+S"}, ...]. filter: substring of the path or
        shortcut.
        """ + ModuleDescription)]
    public List<Dictionary<string, object>> ListEditorCommands(string module = "main", string filter = "",
        CancellationToken cancellationToken = default) =>
        gateway.Run("list_editor_commands", cancellationToken, session =>
            WindowMenu.GetCommands(GetModuleWindow(session, module))
                .Where(command => filter.Length == 0 || command.Path.Contains(filter, StringComparison.OrdinalIgnoreCase)
                                                     || command.Shortcut.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .Select(command => new Dictionary<string, object> { ["path"] = command.Path, ["id"] = command.Id, ["shortcut"] = command.Shortcut })
                .ToList());

    [McpServerTool(Name = "run_editor_command")]
    [Description("""
        Run a menu command, as clicking it (or pressing its shortcut) would. command: its path
        ("File/Save Map"), name ("Save Map"), shortcut ("Ctrl+S") or id. Dialogs the command
        opens within wait_seconds are returned as [{"title", "text"}]; answer: a button caption
        ("OK", "Cancel", "Yes", "No") to press on each of them, else they are left open for you
        (or the user) to handle. Refused while the command is grayed out.
        Returns {"command": path, "dialogs": [...], "answered": bool}.
        """ + ModuleDescription)]
    public Dictionary<string, object> RunEditorCommand(string command, string module = "main", double wait_seconds = 2, string answer = "",
        CancellationToken cancellationToken = default) =>
        gateway.Run("run_editor_command", cancellationToken, session =>
        {
            var window = GetModuleWindow(session, module);
            var menuCommand = FindCommand(window, command, module);
            var connection = session.Connect();
            var before = DialogText.Snapshot(connection);
            WindowControl.PostCommand(window, menuCommand.Id);
            var dialogs = DialogText.WaitForNew(connection, before, TimeSpan.FromSeconds(Math.Max(0, wait_seconds)));
            var described = dialogs.Select(DialogText.Describe).ToList();
            var answered = answer.Length > 0 && dialogs.All(dialog => DialogText.Answer(dialog, answer));
            return new Dictionary<string, object> { ["command"] = menuCommand.Path, ["dialogs"] = described, ["answered"] = answered };
        });

    [McpServerTool(Name = "save_map")]
    [Description("""
        File > Save Map (Ctrl+S), waiting until the editor has written the map. A map that was
        never saved opens the Save As dialog: give `path` (a full .w3x path) to fill it in;
        without one the dialog is cancelled and an error says so. Dialogs the save raises
        (warnings, errors) are returned. Returns {"saved": bool, "title": window title,
        "dialogs": [...]}.
        """)]
    public Dictionary<string, object> SaveMap(string path = "", CancellationToken cancellationToken = default) =>
        gateway.Run("save_map", cancellationToken, session =>
        {
            var connection = session.Connect();
            var window = connection.MainWindow;
            var before = DialogText.Snapshot(connection);
            WindowControl.PostCommand(window, FindCommand(window, "File/Save Map", "main").Id);
            var dialogs = new List<DialogInfo>();
            var deadline = DateTime.UtcNow + SaveTimeout;
            while (DateTime.UtcNow < deadline)
            {
                if (!IsUnsaved(window) && DialogText.WaitForNew(connection, before, TimeSpan.Zero).Count == 0)
                {
                    break;
                }
                foreach (var dialog in DialogText.WaitForNew(connection, before, TimeSpan.FromMilliseconds(500)))
                {
                    before.Add(dialog);
                    var info = DialogText.Describe(dialog);
                    if (IsFileDialog(dialog))
                    {
                        if (path.Length == 0)
                        {
                            DialogText.Answer(dialog, "Cancel");
                            throw new EditorException("This map has never been saved, so the editor asks where to save it. "
                                                      + "Call save_map with path (a full .w3x path).");
                        }
                        FillFileDialog(dialog, path);
                        continue;
                    }
                    dialogs.Add(info);
                }
            }
            return new Dictionary<string, object>
            {
                ["saved"] = !IsUnsaved(window),
                ["title"] = WindowInspector.GetTitle(window),
                ["dialogs"] = dialogs,
            };
        });

    [McpServerTool(Name = "test_map")]
    [Description("""
        File > Test Map (Ctrl+F9): the editor compiles and saves a test copy
        (%TEMP%\WorldEditTestMap.w3x) and starts Warcraft III with it. Waits until the test copy
        is written; dialogs the editor raises meanwhile (script errors, warnings) are returned
        and closed with `answer` if given. Without `answer` the call stops at the first dialog
        and leaves it open ("waiting_for_answer": true); call test_map again with `answer` to
        press that button, and the same build goes on (no second test is started). Then
        get_compiled_script reads the compiled war3map.lua.
        Returns {"built": bool, "path", "dialogs": [...], "waiting_for_answer": bool}.
        """)]
    public Dictionary<string, object> TestMap(string answer = "", CancellationToken cancellationToken = default) =>
        gateway.Run("test_map", cancellationToken, session =>
        {
            var testMap = Path.Combine(Path.GetTempPath(), "WorldEditTestMap.w3x");
            var dialogs = new List<DialogInfo>();
            var resumed = pendingTest is not null && answer.Length > 0 && WindowInspector.Exists(pendingTest.Dialog);
            var builtBefore = resumed ? pendingTest!.BuiltBefore : File.Exists(testMap) ? File.GetLastWriteTimeUtc(testMap) : DateTime.MinValue;
            if (resumed)                                         // the previous call stopped at this dialog: answering it lets that build go on
            {
                dialogs.Add(DialogText.Describe(pendingTest!.Dialog));
                DialogText.Answer(pendingTest.Dialog, answer);
            }
            pendingTest = null;
            var connection = session.Connect();
            var window = connection.MainWindow;
            var before = DialogText.Snapshot(connection);
            if (!resumed)
            {
                WindowControl.PostCommand(window, FindCommand(window, "File/Test Map", "main").Id);
            }
            var deadline = DateTime.UtcNow + TestBuildTimeout;
            var built = false;
            while (DateTime.UtcNow < deadline && !built)
            {
                foreach (var dialog in DialogText.WaitForNew(connection, before, TimeSpan.FromMilliseconds(500)))
                {
                    before.Add(dialog);
                    dialogs.Add(DialogText.Describe(dialog));
                    if (answer.Length > 0)
                    {
                        DialogText.Answer(dialog, answer);
                    }
                    else
                    {
                        pendingTest ??= new PendingTest(dialog, builtBefore);
                    }
                }
                built = File.Exists(testMap) && File.GetLastWriteTimeUtc(testMap) > builtBefore && IsFileComplete(testMap);
                if (pendingTest is not null)
                {
                    break;                                       // a dialog waits for an answer; the build may not go on
                }
            }
            return new Dictionary<string, object>
            {
                ["built"] = built,
                ["path"] = testMap,
                ["built_at"] = built ? File.GetLastWriteTime(testMap).ToString("s", CultureInfo.InvariantCulture) : "",
                ["dialogs"] = dialogs,
                ["waiting_for_answer"] = pendingTest is not null,
            };
        });

    /// <summary>
    /// A Test Map build the last test_map call left waiting at a dialog (no answer given), so the
    /// next call with an answer presses it instead of being refused for the open dialog. Static:
    /// the SDK may create the tool object per call; calls are serialized by the gateway.
    /// </summary>
    private static PendingTest? pendingTest;

    private sealed record PendingTest(IntPtr Dialog, DateTime BuiltBefore);

    // ---- helpers ----

    private IntPtr GetModuleWindow(EditorSession session, string module)
    {
        var connection = session.Connect();
        switch (module.Trim().ToLowerInvariant())
        {
            case "" or "main" or "world editor" or "terrain" or "terrain editor":
                return connection.MainWindow;
            case "trigger" or "triggers" or "trigger editor":
                return triggerEditor.GetDriver(session).GetWindow();
            case "object" or "objects" or "object editor":
                return objectEditor.GetDriver(session, "").GetWindow();
        }
        var open = connection.GetTopLevelWindows().FirstOrDefault(window => window.Title.Contains(module.Trim(), StringComparison.OrdinalIgnoreCase));
        if (open.Handle != IntPtr.Zero)
        {
            return open.Handle;
        }
        var opener = WindowMenu.GetCommands(connection.MainWindow)
                         .FirstOrDefault(command => command.Path.StartsWith("Module/", StringComparison.Ordinal)
                                                    && command.Path.Contains(module.Trim(), StringComparison.OrdinalIgnoreCase))
                     ?? throw new EditorException($"No editor module '{module}'; use main, trigger, object or a Module menu entry.");
        WindowControl.PostCommand(connection.MainWindow, opener.Id);
        var name = opener.Path["Module/".Length..];
        var window = Poll.Until(() => connection.GetTopLevelWindows()
            .FirstOrDefault(candidate => candidate.Title.Contains(name, StringComparison.OrdinalIgnoreCase)).Handle, ModuleOpenTimeout, TimeSpan.FromMilliseconds(200));
        return window != IntPtr.Zero ? window : throw new EditorException($"The {name} did not open.");
    }

    private static MenuCommand FindCommand(IntPtr window, string reference, string module)
    {
        var commands = WindowMenu.GetCommands(window);
        var command = WindowMenu.Find(commands, reference)
                      ?? throw new EditorException($"No menu command matching '{reference}' in the {module} window; see list_editor_commands.");
        if (!WindowMenu.GetState(window, command).Enabled)
        {
            throw new EditorException($"'{command.Path}' is grayed out right now (nothing selected, or no map loaded?).");
        }
        return command;
    }

    /// <summary>The main window title marks unsaved changes: "World Editor - [Map *]".</summary>
    private static bool IsUnsaved(IntPtr mainWindow) => WindowInspector.GetTitle(mainWindow).Contains(" *]", StringComparison.Ordinal);

    /// <summary>The common Save As dialog: a file name box (combo box edit, control 1148, or a plain edit 1152).</summary>
    private static bool IsFileDialog(IntPtr dialog) =>
        WindowInspector.FindChildByControlId(dialog, FileDialogControl.FileNameCombo) != IntPtr.Zero
        || WindowInspector.FindChildByControlId(dialog, FileDialogControl.FileNameEdit) != IntPtr.Zero;

    private static void FillFileDialog(IntPtr dialog, string path)
    {
        var nameBox = WindowInspector.FindChildByControlId(dialog, FileDialogControl.FileNameCombo);
        if (nameBox != IntPtr.Zero)
        {
            nameBox = WindowInspector.GetChildren(nameBox).FirstOrDefault(child => WindowInspector.GetClassName(child) == "Edit");
        }
        if (nameBox == IntPtr.Zero)
        {
            nameBox = WindowInspector.FindChildByControlId(dialog, FileDialogControl.FileNameEdit);
        }
        WindowControl.SetText(nameBox, path);
        var save = WindowInspector.FindChildByControlId(dialog, FileDialogControl.OkButton);
        WindowControl.PostClick(save);
    }

    /// <summary>True once the editor has finished writing (the file can be opened exclusively).</summary>
    private static bool IsFileComplete(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return stream.Length > 0;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Control ids of the common file dialog.</summary>
    private static class FileDialogControl
    {
        public const int FileNameCombo = 1148;
        public const int FileNameEdit = 1152;
        public const int OkButton = 1;
    }
}
