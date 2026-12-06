namespace War3weMcp.Shared.Editor;

/// <summary>What the server is doing, as the tray shows it. Thread-safe; raises <see cref="Changed"/> on every update.</summary>
public sealed class ServerActivity
{
    private readonly Lock gate = new();

    public event Action? Changed;

    /// <summary>The tool running right now, or null.</summary>
    public string? RunningTool { get; private set; }

    public string? LastTool { get; private set; }

    public TimeSpan LastDuration { get; private set; }

    /// <summary>The last tool's error message, or null if it succeeded.</summary>
    public string? LastError { get; private set; }

    /// <summary>True when the last tool failed because no module window could be opened (no map loaded).</summary>
    public bool MapLikelyMissing { get; private set; }

    /// <summary>How many MCP clients are connected to this host.</summary>
    public int ClientCount { get; private set; }

    public void ClientConnected()
    {
        lock (gate)
        {
            ClientCount++;
        }
        Changed?.Invoke();
    }

    public void ClientDisconnected()
    {
        lock (gate)
        {
            ClientCount--;
        }
        Changed?.Invoke();
    }

    public void ToolStarted(string toolName)
    {
        lock (gate)
        {
            RunningTool = toolName;
        }
        Changed?.Invoke();
    }

    public void ToolFinished(string toolName, TimeSpan duration, string? error, bool mapMissing)
    {
        lock (gate)
        {
            RunningTool = null;
            LastTool = toolName;
            LastDuration = duration;
            LastError = error;
            MapLikelyMissing = mapMissing;
        }
        Changed?.Invoke();
    }
}
