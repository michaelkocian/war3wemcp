namespace War3weMcp.Exceptions;

/// <summary>The World Editor process cannot be opened for memory access (usually: it runs elevated).</summary>
public sealed class EditorAccessDeniedException(int win32ErrorCode)
    : EditorException($"Cannot access the World Editor process (Windows error {win32ErrorCode}). "
                      + "It probably runs as administrator: either start the editor normally, or run the MCP client as administrator too.");
