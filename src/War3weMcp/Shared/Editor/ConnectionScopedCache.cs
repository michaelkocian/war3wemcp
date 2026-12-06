namespace War3weMcp.Shared.Editor;

/// <summary>
/// Holds one driver per editor connection: the driver and its caches are rebuilt whenever the
/// session re-attaches (editor restarted, caches reset).
/// </summary>
public sealed class ConnectionScopedCache<TDriver>(Func<WorldEditorConnection, TDriver> createDriver) where TDriver : class
{
    private WorldEditorConnection? owner;
    private TDriver? driver;

    public TDriver Get(WorldEditorConnection connection)
    {
        if (!ReferenceEquals(owner, connection) || driver is null)
        {
            owner = connection;
            driver = createDriver(connection);
        }
        return driver;
    }
}
