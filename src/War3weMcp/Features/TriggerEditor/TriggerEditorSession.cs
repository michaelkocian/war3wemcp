using War3weMcp.Shared.Editor;

namespace War3weMcp.Features.TriggerEditor;

/// <summary>The session's Trigger Editor driver, rebuilt whenever the editor connection is.</summary>
internal sealed class TriggerEditorSession
{
    private readonly ConnectionScopedCache<TriggerEditorDriver> drivers = new(connection => new TriggerEditorDriver(connection));

    /// <summary>The driver, with the Trigger Editor opened if needed.</summary>
    public TriggerEditorDriver GetDriver(EditorSession session)
    {
        var driver = drivers.Get(session.Connect());
        driver.GetWindow();
        return driver;
    }
}
