namespace War3weMcp.Exceptions;

/// <summary>
/// The World Editor is running but cannot be driven right now: it is still starting, minimized,
/// or a modal dialog (map loading, a save prompt, preferences, ...) blocks it.
/// </summary>
public sealed class EditorNotReadyException(string message) : EditorException(message);
