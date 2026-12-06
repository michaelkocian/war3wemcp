using System.Diagnostics;
using War3weMcp.Shared.Interop;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Shared.Editor;

/// <summary>Finds the World Editor's main window without opening its process.</summary>
public static class WorldEditorLocator
{
    private const string MainWindowClass = "OsWindow";
    private const string MainWindowTitle = "Warcraft III World Editor";
    private const string ProcessName = "World Editor";

    /// <summary>
    /// The main windows of every running World Editor. The game itself uses the same window class,
    /// so a window counts only if its process is the editor or its title names the editor.
    /// </summary>
    public static List<IntPtr> FindMainWindows() =>
        WindowInspector.FindTopLevelWindowsOfClass(MainWindowClass)
            .Where(IsWorldEditorWindow)
            .GroupBy(WindowInspector.GetProcessId)
            .Select(windowsOfProcess => windowsOfProcess.OrderByDescending(WindowInspector.IsVisible).First())
            .ToList();

    private static bool IsWorldEditorWindow(IntPtr windowHandle)
    {
        if (WindowInspector.GetTitle(windowHandle).StartsWith(MainWindowTitle, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        try
        {
            using var process = Process.GetProcessById((int)WindowInspector.GetProcessId(windowHandle));
            return process.ProcessName.Equals(ProcessName, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;                                       // the process exited meanwhile
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// The title of the modal dialog blocking the main window, or null if the main window takes
    /// input. A modal dialog (map loading, save prompt, preferences, ...) disables its owner;
    /// tool palettes are owned by the main window too but never disable it.
    /// </summary>
    public static string? FindBlockingDialog(IntPtr mainWindow)
    {
        if (WindowInspector.IsEnabled(mainWindow))
        {
            return null;
        }
        var processId = WindowInspector.GetProcessId(mainWindow);
        var blocking = WindowInspector.GetTopLevelWindows(processId)
            .Where(window => window.Handle != mainWindow && WindowInspector.IsEnabled(window.Handle))
            .OrderByDescending(window => window.ClassName == DialogClass.Name && WindowInspector.GetOwner(window.Handle) == mainWindow)
            .FirstOrDefault();
        return blocking.Handle == IntPtr.Zero ? "" : blocking.Title;
    }
}
