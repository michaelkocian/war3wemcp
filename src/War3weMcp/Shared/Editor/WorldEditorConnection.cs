using War3weMcp.Shared.Memory;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Shared.Editor;

/// <summary>
/// An attached World Editor: its main window and its process opened for memory access. One
/// connection lives as long as the editor's main window; the drivers cache their lookups per
/// connection.
/// </summary>
public sealed class WorldEditorConnection : IDisposable
{
    private string? fileVersion;

    public WorldEditorConnection(IntPtr mainWindow)
    {
        MainWindow = mainWindow;
        Process = new RemoteProcess(WindowInspector.GetProcessId(mainWindow));
    }

    public IntPtr MainWindow { get; }

    public RemoteProcess Process { get; }

    public uint ProcessId => Process.ProcessId;

    public bool IsAlive => WindowInspector.Exists(MainWindow) && !Process.HasExited;

    /// <summary>The editor executable's file version; option lists are cached per version.</summary>
    public string FileVersion => fileVersion ??= Process.GetFileVersion();

    /// <summary>The editor's visible top-level windows (modules, dialogs, palettes).</summary>
    public List<TopLevelWindow> GetTopLevelWindows() => WindowInspector.GetTopLevelWindows(ProcessId);

    /// <summary>The first visible top-level window with exactly this title, or 0.</summary>
    public IntPtr FindTopLevelWindow(string title) =>
        GetTopLevelWindows().FirstOrDefault(window => window.Title == title).Handle;

    public void Dispose() => Process.Dispose();
}
