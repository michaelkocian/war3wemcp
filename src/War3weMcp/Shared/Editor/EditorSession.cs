using War3weMcp.Exceptions;
using War3weMcp.Shared.Timing;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Shared.Editor;

/// <summary>
/// The session's connection to the World Editor. Every tool call goes through
/// <see cref="Connect"/>, which checks that the editor can be driven right now and re-attaches
/// after it was restarted (which drops every cached lookup). The drivers themselves notice
/// another map being opened: it recreates their module windows.
/// Called only under the <see cref="EditorGateway"/> lock.
/// </summary>
public sealed class EditorSession : IDisposable
{
    private WorldEditorConnection? connection;

    /// <summary>The live connection, (re)attached as needed.</summary>
    public WorldEditorConnection Connect()
    {
        var mainWindow = LocateSingleEditor();
        if (connection is not null && !IsSameEditor(connection, mainWindow))
        {
            Reset();
        }
        EnsureDrivable(mainWindow);
        return connection ??= new WorldEditorConnection(mainWindow);
    }

    /// <summary>Drops the connection and with it every driver cache.</summary>
    public void Reset()
    {
        connection?.Dispose();
        connection = null;
    }

    /// <summary>The editor's state for the tray. Cheap and side-effect free: window queries only.</summary>
    public static EditorStatus ProbeStatus()
    {
        var mainWindows = WorldEditorLocator.FindMainWindows();
        if (mainWindows.Count == 0)
        {
            return EditorStatus.NotRunning;
        }
        if (mainWindows.Count > 1)
        {
            return new EditorStatus(EditorState.Busy, $"{mainWindows.Count} World Editors are running; close all but one");
        }
        var mainWindow = mainWindows[0];
        if (!WindowInspector.IsVisible(mainWindow))
        {
            return new EditorStatus(EditorState.Starting, "World Editor is starting");
        }
        if (WindowInspector.IsMinimized(mainWindow))
        {
            return new EditorStatus(EditorState.Minimized, "World Editor is minimized");
        }
        var blockingDialog = WorldEditorLocator.FindBlockingDialog(mainWindow);
        if (blockingDialog is not null)
        {
            return new EditorStatus(EditorState.Busy, DescribeBlockingDialog(blockingDialog));
        }
        return new EditorStatus(EditorState.Ready, "World Editor is ready");
    }

    private static IntPtr LocateSingleEditor()
    {
        var mainWindows = WorldEditorLocator.FindMainWindows();
        return mainWindows.Count switch
        {
            0 => throw new EditorNotRunningException(),
            1 => mainWindows[0],
            _ => throw new EditorNotReadyException(
                $"{mainWindows.Count} World Editors are running (process ids "
                + string.Join(", ", mainWindows.Select(WindowInspector.GetProcessId))
                + "). Close all but one, so it is clear which one to drive."),
        };
    }

    private static bool IsSameEditor(WorldEditorConnection current, IntPtr mainWindow) =>
        current.MainWindow == mainWindow && current.IsAlive;

    /// <summary>Fails with a clear message when the editor cannot take commands right now.</summary>
    private static void EnsureDrivable(IntPtr mainWindow)
    {
        if (!WindowInspector.IsVisible(mainWindow))
        {
            throw new EditorNotReadyException("The World Editor is still starting; retry when its main window is shown and a map is open.");
        }
        if (WindowInspector.IsMinimized(mainWindow))             // restored in the background: it keeps its place behind other windows
        {
            WindowControl.RestoreWithoutActivating(mainWindow);
            if (!Poll.Until(() => !WindowInspector.IsMinimized(mainWindow), TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(50)))
            {
                throw new EditorNotReadyException("The World Editor is minimized and did not restore; restore it (it may stay in the background). "
                                                  + "Its Object Editor cannot take keyboard focus while minimized.");
            }
        }
        var blockingDialog = WorldEditorLocator.FindBlockingDialog(mainWindow);
        if (blockingDialog is not null)
        {
            throw new EditorNotReadyException($"{DescribeBlockingDialog(blockingDialog)}. "
                                              + "Finish or close it in the editor (a map may still be loading) and retry.");
        }
    }

    private static string DescribeBlockingDialog(string title) =>
        title.Length > 0 ? $"World Editor is busy: the dialog '{title}' is open" : "World Editor is busy: a dialog is open";

    public void Dispose() => Reset();
}
