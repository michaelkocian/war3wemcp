namespace War3weMcp.Exceptions;

/// <summary>Another MCP server instance kept the World Editor busy for too long.</summary>
public sealed class EditorBusyException(TimeSpan waited)
    : EditorException($"Another War3weMcp instance has been using the World Editor for over {waited.TotalSeconds:0} s. "
                      + "Only one command can drive the editor at a time; retry when it is done.");
