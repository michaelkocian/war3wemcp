using War3weMcp.Shared.Editor;
using War3weMcp.Shared.Interop;
using War3weMcp.Shared.Timing;

namespace War3weMcp.Shared.Windows;

/// <summary>A dialog the editor showed: its title and the text of its labels and text boxes.</summary>
public sealed record DialogInfo(string Title, string Text);

/// <summary>Reads and answers the editor's message boxes and dialogs (validation results, compile errors, prompts).</summary>
public static class DialogText
{
    private static readonly HashSet<string> TextClasses = ["Static", "Edit", "RichEdit20W", "RichEdit20A", "RICHEDIT50W"];

    /// <summary>The handles of the editor's visible top-level windows, to spot dialogs that appear next.</summary>
    public static HashSet<IntPtr> Snapshot(WorldEditorConnection connection) =>
        connection.GetTopLevelWindows().Select(window => window.Handle).ToHashSet();

    /// <summary>Dialogs that appeared since <paramref name="before"/>, waiting up to <paramref name="timeout"/> for the first one.</summary>
    public static List<IntPtr> WaitForNew(WorldEditorConnection connection, HashSet<IntPtr> before, TimeSpan timeout)
    {
        List<IntPtr> NewDialogs() => connection.GetTopLevelWindows()
            .Where(window => !before.Contains(window.Handle) && window.ClassName == DialogClass.Name)
            .Select(window => window.Handle).ToList();
        Poll.Until(() => NewDialogs().Count > 0, timeout, TimeSpan.FromMilliseconds(100));
        return NewDialogs();
    }

    public static DialogInfo Describe(IntPtr dialog)
    {
        var texts = WindowInspector.GetChildren(dialog)
            .Where(child => WindowInspector.IsVisible(child) && TextClasses.Contains(WindowInspector.GetClassName(child)))
            .Select(WindowControl.GetText)
            .Select(text => text.Replace("\r\n", "\n").Trim())
            .Where(text => text.Length > 0);
        return new DialogInfo(WindowInspector.GetTitle(dialog), string.Join("\n", texts));
    }

    /// <summary>
    /// Presses the button whose caption is <paramref name="button"/> (e.g. "OK", "Cancel", "No";
    /// mnemonics ignored), or closes the dialog when there is none. Returns whether it went away.
    /// </summary>
    public static bool Answer(IntPtr dialog, string button)
    {
        var target = WindowInspector.GetChildren(dialog).FirstOrDefault(child =>
            WindowInspector.GetClassName(child) == "Button"
            && WindowInspector.GetTitle(child).Replace("&", "").Trim().Equals(button.Trim(), StringComparison.OrdinalIgnoreCase));
        if (target != IntPtr.Zero)
        {
            WindowControl.PostClick(target);
        }
        else
        {
            WindowControl.PostClose(dialog);
        }
        return Poll.Until(() => !WindowInspector.Exists(dialog), TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(50));
    }
}
