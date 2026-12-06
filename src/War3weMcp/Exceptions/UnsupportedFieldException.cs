namespace War3weMcp.Exceptions;

/// <summary>
/// A field whose type the World Editor's own Paste always stores as 0, so it cannot be set or
/// copied through the field clipboard.
/// </summary>
public sealed class UnsupportedFieldException(string fieldName, uint fieldType)
    : EditorException($"UNSUPPORTED field '{fieldName}': the World Editor's Paste always stores 0 for this field type "
                      + $"({fieldType}), so the MCP cannot set or copy it; nothing was changed. Set it by hand in the Object Editor.");
