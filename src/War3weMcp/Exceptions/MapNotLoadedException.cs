namespace War3weMcp.Exceptions;

/// <summary>An editor module (Object Editor, Trigger Editor) could not be opened, normally because no map is loaded.</summary>
public sealed class MapNotLoadedException(string moduleName)
    : EditorException($"Could not open the {moduleName}. Is a map loaded in the World Editor? "
                      + "Open or create a map (File > Open Map / New Map) and retry.");
