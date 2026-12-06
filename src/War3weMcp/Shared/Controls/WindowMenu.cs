using War3weMcp.Shared.Interop;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Shared.Controls;

/// <summary>One command of a window's menu bar: "File/Save Map", its WM_COMMAND id and shortcut ("Ctrl+S").</summary>
public sealed record MenuCommand(string Path, int Id, string Shortcut, IntPtr Submenu);

/// <summary>
/// A window's menu bar, read live. Menu handles are system-wide, so another process's menus can
/// be walked directly; the labels carry their accelerator after a tab ("&amp;Save Map\tCtrl+S").
/// </summary>
public static class WindowMenu
{
    private const int LabelCapacity = 256;

    /// <summary>Every command of the window's menu bar, in menu order (separators and submenu headers left out).</summary>
    public static List<MenuCommand> GetCommands(IntPtr window)
    {
        var commands = new List<MenuCommand>();
        var menuBar = NativeMethods.GetMenu(window);
        if (menuBar != IntPtr.Zero)
        {
            Collect(menuBar, "", commands);
        }
        return commands;
    }

    private static void Collect(IntPtr menu, string parentPath, List<MenuCommand> commands)
    {
        var count = NativeMethods.GetMenuItemCount(menu);
        for (var position = 0; position < count; position++)
        {
            var buffer = new char[LabelCapacity];
            var length = NativeMethods.GetMenuStringW(menu, (uint)position, buffer, buffer.Length, MenuFlag.ByPosition);
            var label = new string(buffer, 0, Math.Max(0, length));
            var tab = label.IndexOf('\t');
            var shortcut = tab >= 0 ? label[(tab + 1)..].Trim() : "";
            var name = (tab >= 0 ? label[..tab] : label).Replace("&", "").Trim();
            var submenu = NativeMethods.GetSubMenu(menu, position);
            if (name.Length == 0)
            {
                continue;                                        // a separator
            }
            var path = parentPath.Length > 0 ? $"{parentPath}/{name}" : name;
            if (submenu != IntPtr.Zero)
            {
                Collect(submenu, path, commands);
            }
            else
            {
                commands.Add(new MenuCommand(path, (int)NativeMethods.GetMenuItemID(menu, position), shortcut, menu));
            }
        }
    }

    /// <summary>
    /// A command's live state (grayed, checked). The owner sets checks and grays only when a menu
    /// opens, so WM_INITMENUPOPUP is sent for its submenu first, as opening it would.
    /// </summary>
    public static (bool Enabled, bool Checked) GetState(IntPtr window, MenuCommand command)
    {
        WindowControl.Send(window, WindowMessage.InitMenuPopup, (long)command.Submenu);
        var state = NativeMethods.GetMenuState(command.Submenu, (uint)command.Id, 0);
        return ((state & (MenuFlag.Grayed | MenuFlag.Disabled)) == 0, (state & MenuFlag.Checked) != 0);
    }

    /// <summary>
    /// The command matching <paramref name="reference"/>: its id, full path ("File/Save Map"),
    /// shortcut ("Ctrl+S"), or name ("Save Map"; exact first, then substring), case-insensitive.
    /// </summary>
    public static MenuCommand? Find(IEnumerable<MenuCommand> commands, string reference)
    {
        var list = commands.ToList();
        var trimmed = reference.Trim();
        Func<MenuCommand, bool>[] tests =
        [
            command => int.TryParse(trimmed, out var id) && command.Id == id,
            command => command.Path.Equals(trimmed, StringComparison.OrdinalIgnoreCase),
            command => command.Shortcut.Length > 0 && command.Shortcut.Equals(trimmed, StringComparison.OrdinalIgnoreCase),
            command => command.Path.Split('/')[^1].Equals(trimmed, StringComparison.OrdinalIgnoreCase),
            command => command.Path.Contains(trimmed, StringComparison.OrdinalIgnoreCase),
        ];
        return tests.Select(test => list.FirstOrDefault(test)).FirstOrDefault(command => command is not null);
    }
}
