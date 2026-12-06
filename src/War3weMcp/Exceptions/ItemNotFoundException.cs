namespace War3weMcp.Exceptions;

/// <summary>No editor item (object, script, folder) matches the given reference.</summary>
public sealed class ItemNotFoundException(string message) : EditorException(message);
