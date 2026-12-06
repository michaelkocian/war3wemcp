namespace War3weMcp.Exceptions;

/// <summary>
/// An operation on the World Editor failed in an expected way. The message is written for the
/// MCP client and is returned to it verbatim.
/// </summary>
public class EditorException : Exception
{
    public EditorException(string message) : base(message)
    {
    }

    public EditorException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
