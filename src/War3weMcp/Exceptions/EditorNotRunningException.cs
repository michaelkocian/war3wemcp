namespace War3weMcp.Exceptions;

/// <summary>No World Editor process with a main window was found.</summary>
public sealed class EditorNotRunningException()
    : EditorException("The World Editor is not running. Start it with the -launch flag "
                      + "(\"World Editor.exe\" -launch; a plain start bounces to Battle.net) and open a map.");
