using System.IO.Pipes;

namespace War3weMcp.Hosting;

/// <summary>
/// The named pipe between the per-client relays and the single host. Its name carries the
/// version, so a relay never talks to a host from another build; only the current user can open it.
/// </summary>
internal static class PipeEndpoint
{
    private static readonly string PipeName = $"War3weMcp-{Application.ProductVersion.Split('+')[0]}";

    /// <summary>
    /// A listening instance. The host creates the first one with <paramref name="firstInstance"/>,
    /// which fails if another host already owns the name — that is what makes the host a singleton.
    /// </summary>
    public static NamedPipeServerStream CreateServer(bool firstInstance)
    {
        var options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
        if (firstInstance)
        {
            options |= PipeOptions.FirstPipeInstance;
        }
        return new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, options);
    }

    public static NamedPipeClientStream CreateClient() =>
        new(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
}
