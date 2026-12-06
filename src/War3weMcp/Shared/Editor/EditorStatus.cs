namespace War3weMcp.Shared.Editor;

public enum EditorState
{
    NotRunning,
    Starting,
    Minimized,
    Busy,
    Ready,
}

/// <summary>What the World Editor looks like from outside, as the tray shows it.</summary>
public readonly record struct EditorStatus(EditorState State, string Description)
{
    public static EditorStatus NotRunning { get; } = new(EditorState.NotRunning, "World Editor is not running");
}
