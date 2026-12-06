using War3weMcp.Shared.Editor;

namespace War3weMcp.Features.ObjectEditor;

/// <summary>The session's Object Editor driver, rebuilt whenever the editor connection is.</summary>
internal sealed class ObjectEditorSession
{
    private readonly ConnectionScopedCache<ObjectEditorDriver> drivers = new(connection => new ObjectEditorDriver(connection));

    /// <summary>The driver, switched to the <paramref name="objectType"/> tab (an empty type keeps the current tab).</summary>
    public ObjectEditorDriver GetDriver(EditorSession session, string objectType)
    {
        var driver = drivers.Get(session.Connect());
        if (objectType.Trim().Length > 0)
        {
            driver.UseObjectType(objectType);
        }
        return driver;
    }
}
