namespace War3weMcp.Shared.Timing;

/// <summary>
/// The running tool's cancellation token (an MCP client's notifications/cancelled). Tools run one
/// at a time under the <see cref="Editor.EditorGateway"/> lock, so one ambient token is enough; the
/// drivers check it wherever they wait or loop (every <see cref="Poll"/>, every object selection),
/// so a cancelled call stops within one step instead of running to the end in the background.
/// </summary>
public static class ToolCancellation
{
    private static readonly AsyncLocal<CancellationToken> current = new();

    public static CancellationToken Current
    {
        get => current.Value;
        set => current.Value = value;
    }

    /// <summary>Throws <see cref="OperationCanceledException"/> once the client has cancelled the running tool.</summary>
    public static void ThrowIfCancelled() => current.Value.ThrowIfCancellationRequested();
}
