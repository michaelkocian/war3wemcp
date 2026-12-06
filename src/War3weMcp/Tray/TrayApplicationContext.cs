using War3weMcp.Extensions;
using War3weMcp.Shared.Editor;

namespace War3weMcp.Tray;

/// <summary>
/// The tray icon: its color shows whether the World Editor can be driven (green ready, blue
/// working, amber starting/minimized/busy/no map, red not running); its menu shows the status,
/// the connected clients, the last command, and Exit.
/// </summary>
internal sealed class TrayApplicationContext : ApplicationContext
{
    private const int NotifyIconTextLimit = 127;
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(2);

    private readonly ServerActivity activity;
    private readonly Action requestShutdown;
    private readonly StatusIcons icons = new();
    private readonly NotifyIcon notifyIcon;
    private readonly ToolStripMenuItem editorStatusItem;
    private readonly ToolStripMenuItem clientsItem;
    private readonly ToolStripMenuItem lastCommandItem;
    private readonly System.Windows.Forms.Timer probeTimer;
    private readonly SynchronizationContext userInterfaceContext;
    private EditorStatus editorStatus = EditorStatus.NotRunning;

    public TrayApplicationContext(ServerActivity activity, Action requestShutdown)
    {
        this.activity = activity;
        this.requestShutdown = requestShutdown;

        var titleItem = new ToolStripMenuItem($"War3weMcp {Application.ProductVersion.Split('+')[0]}") { Enabled = false };
        titleItem.Font = new Font(titleItem.Font, FontStyle.Bold);
        editorStatusItem = new ToolStripMenuItem { Enabled = false };
        clientsItem = new ToolStripMenuItem { Enabled = false };
        lastCommandItem = new ToolStripMenuItem { Enabled = false, Visible = false };
        var exitItem = new ToolStripMenuItem("Exit", null, (_, _) => Exit());
        var menu = new ContextMenuStrip();
        menu.Items.AddRange([titleItem, editorStatusItem, clientsItem, lastCommandItem, new ToolStripSeparator(), exitItem]);

        // Creating the menu installed the Windows Forms synchronization context on this thread.
        userInterfaceContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        notifyIcon = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
        probeTimer = new System.Windows.Forms.Timer { Interval = (int)ProbeInterval.TotalMilliseconds };
        probeTimer.Tick += (_, _) => ProbeEditor();
        probeTimer.Start();
        activity.Changed += OnActivityChanged;
        ProbeEditor();
    }

    /// <summary>Closes the tray from any thread (e.g. when the host stops after its clients left).</summary>
    public void CloseFromAnyThread() => userInterfaceContext.Post(_ => ExitThread(), null);

    private void OnActivityChanged() => userInterfaceContext.Post(_ => Render(), null);

    private void ProbeEditor()
    {
        editorStatus = EditorSession.ProbeStatus();
        Render();
    }

    private void Render()
    {
        var (level, statusText) = Describe();
        notifyIcon.Icon = icons[level];
        editorStatusItem.Text = statusText;
        clientsItem.Text = activity.ClientCount == 1 ? "1 client connected" : $"{activity.ClientCount} clients connected";

        string? lastCommandText = null;
        if (activity.LastTool is not null)
        {
            lastCommandText = activity.LastError is null
                ? $"Last command: {activity.LastTool} ({activity.LastDuration.TotalSeconds:0.0} s)"
                : $"Last command: {activity.LastTool} failed: {activity.LastError.Truncate(120)}";
        }
        lastCommandItem.Visible = lastCommandText is not null;
        lastCommandItem.Text = lastCommandText ?? "";

        var tooltip = $"War3weMcp — {statusText}";
        notifyIcon.Text = tooltip.Truncate(NotifyIconTextLimit);
    }

    private (StatusLevel Level, string Text) Describe()
    {
        if (activity.RunningTool is { } runningTool)
        {
            return (StatusLevel.Working, $"Running {runningTool}…");
        }
        return editorStatus.State switch
        {
            EditorState.NotRunning => (StatusLevel.Offline, editorStatus.Description),
            EditorState.Ready when activity.MapLikelyMissing => (StatusLevel.Attention, "World Editor is running, but no map seems loaded"),
            EditorState.Ready => (StatusLevel.Ready, editorStatus.Description),
            _ => (StatusLevel.Attention, editorStatus.Description),
        };
    }

    private void Exit()
    {
        requestShutdown();
        ExitThread();
    }

    protected override void ExitThreadCore()
    {
        activity.Changed -= OnActivityChanged;
        probeTimer.Stop();
        notifyIcon.Visible = false;
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            probeTimer.Dispose();
            notifyIcon.ContextMenuStrip?.Dispose();
            notifyIcon.Dispose();
            icons.Dispose();
        }
        base.Dispose(disposing);
    }
}
