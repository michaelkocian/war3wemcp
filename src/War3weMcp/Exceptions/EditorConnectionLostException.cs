namespace War3weMcp.Exceptions;

/// <summary>The World Editor closed (or its memory became unreadable) in the middle of an operation.</summary>
public sealed class EditorConnectionLostException(string detail)
    : EditorException($"Lost the connection to the World Editor ({detail}). If it was closed, start it again and retry.");
