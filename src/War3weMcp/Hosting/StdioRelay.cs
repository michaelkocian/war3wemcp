using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace War3weMcp.Hosting;

/// <summary>
/// What an MCP client actually starts: it copies stdin/stdout to and from the host's pipe,
/// launching the host first if none is running. It has no tray icon and holds no editor state,
/// so any number of clients share one host, and killing a relay never leaves a stale icon behind.
/// If the host goes away (killed, crashed, Exit in the tray) the relay starts a new one and replays
/// the client's initialize handshake to it, so the client keeps working without reconnecting;
/// calls that were in flight get an error response instead of hanging forever.
/// </summary>
internal static class StdioRelay
{
    public const string LaunchHostArgument = "--launch-host";
    public const string HostArgument = "--host";

    private static readonly TimeSpan ConnectAttempt = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ConnectDeadline = TimeSpan.FromSeconds(15);
    /// <summary>The executable as started, captured before anything can rename it (a build being swapped in under a running relay).</summary>
    private static readonly string ExecutablePath = Environment.ProcessPath!;
    private static readonly string LogPath = Path.Combine(Path.GetTempPath(), "War3weMcp-relay.log");

    public static async Task<int> RunAsync()
    {
        try
        {
            PreloadAssemblies(typeof(Process).Assembly, []);
            return await new RelaySession().RunAsync();
        }
        catch (Exception exception)
        {
            Log($"relay failed: {exception}");
            throw;
        }
    }

    /// <summary>
    /// Loads an assembly and everything it references now. A single-file build loads assemblies
    /// lazily from its own exe; once update-mcp.ps1 renamed that exe, a relay that had never
    /// started a host could no longer load System.Diagnostics.Process to restart one.
    /// </summary>
    private static void PreloadAssemblies(System.Reflection.Assembly assembly, HashSet<string> loaded)
    {
        foreach (var reference in assembly.GetReferencedAssemblies())
        {
            if (loaded.Add(reference.FullName))
            {
                try
                {
                    PreloadAssemblies(System.Reflection.Assembly.Load(reference), loaded);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    /// <summary>Appends a line to the relay log: the relay has no console the client shows, so failures would vanish.</summary>
    private static void Log(string message)
    {
        try
        {
            File.AppendAllText(LogPath, $"{DateTime.Now:s} [{Environment.ProcessId}] {message}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }
    }

    /// <summary>
    /// Started by a relay through <see cref="LaunchHostArgument"/>: starts the host and exits at once,
    /// so the host is no child of the relay and outlives it (a client killing the relay's process
    /// tree must not take the shared host down). Shell execution passes no inherited handles,
    /// so the host never holds a client's stdio pipes open.
    /// </summary>
    public static void LaunchHost() => StartSelf(HostArgument);

    private static async Task<NamedPipeClientStream?> ConnectToHostAsync()
    {
        var launched = false;
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < ConnectDeadline)
        {
            var pipe = PipeEndpoint.CreateClient();
            try
            {
                await pipe.ConnectAsync((int)ConnectAttempt.TotalMilliseconds);
                return pipe;
            }
            catch (TimeoutException)
            {
                await pipe.DisposeAsync();
            }
            if (!launched)
            {
                StartSelf(LaunchHostArgument);
                launched = true;
            }
        }
        return null;
    }

    private static void StartSelf(string argument) =>
        Process.Start(new ProcessStartInfo(ExecutablePath, argument) { UseShellExecute = true })?.Dispose();

    /// <summary>
    /// One client's relay. MCP over stdio is newline-delimited JSON-RPC, so messages are relayed
    /// line by line, which lets the relay note the handshake and the requests still awaiting a reply.
    /// </summary>
    private sealed class RelaySession
    {
        private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
        private static readonly TimeSpan HostWaitForResend = TimeSpan.FromSeconds(20);

        private readonly SemaphoreSlim pipeLock = new(1, 1);
        private readonly Lock outputLock = new();
        /// <summary>{request id (raw JSON): method} of client requests the host has not answered yet.</summary>
        private readonly ConcurrentDictionary<string, string> pending = new();
        private Stream output = Stream.Null;
        private NamedPipeClientStream? pipe;
        private int pipeGeneration;
        private string? initializeRequest;
        private string? initializeId;
        private string? initializedNotification;
        /// <summary>The id of a replayed initialize, whose response the client must not see twice.</summary>
        private volatile string? swallowedId;

        public async Task<int> RunAsync()
        {
            if (!await ConnectAsync(replayHandshake: false))
            {
                await Console.Error.WriteLineAsync("War3weMcp: could not reach or start the host process.");
                return 1;
            }
            await using var input = Console.OpenStandardInput();
            await using var stdout = Console.OpenStandardOutput();
            output = stdout;
            var fromClient = RelayClientAsync(input);
            while (true)
            {
                var fromHost = RelayHostAsync(pipe!);
                if (await Task.WhenAny(fromClient, fromHost) == fromClient)
                {
                    if (fromClient.IsFaulted)
                    {
                        Log($"client relay failed: {fromClient.Exception}");
                    }
                    return 0;                                    // the client closed stdin
                }
                Log("host connection lost; restarting the host");
                FailPendingRequests();
                if (!await ConnectAsync(replayHandshake: true))
                {
                    Log("could not restart the host");
                    await Console.Error.WriteLineAsync("War3weMcp: the host went away and could not be restarted.");
                    return 1;
                }
            }
        }

        private async Task<bool> ConnectAsync(bool replayHandshake)
        {
            await pipeLock.WaitAsync();
            try
            {
                if (pipe is not null)
                {
                    await pipe.DisposeAsync();
                }
                pipe = await ConnectToHostAsync();
                if (pipe is null)
                {
                    return false;
                }
                Interlocked.Increment(ref pipeGeneration);
                if (replayHandshake && initializeRequest is not null)
                {
                    swallowedId = initializeId;
                    await WriteLineAsync(pipe, initializeRequest);
                    if (initializedNotification is not null)
                    {
                        await WriteLineAsync(pipe, initializedNotification);
                    }
                }
                return true;
            }
            finally
            {
                pipeLock.Release();
            }
        }

        private async Task RelayClientAsync(Stream input)
        {
            using var reader = new StreamReader(input, Utf8);
            while (await reader.ReadLineAsync() is { } line)
            {
                if (line.Length == 0)
                {
                    continue;
                }
                NoteClientMessage(line);
                await SendToHostAsync(line);
            }
        }

        /// <summary>Sends a client line to the host; if the host is gone, waits for the replacement and resends.</summary>
        private async Task SendToHostAsync(string line)
        {
            var deadline = Stopwatch.StartNew();
            while (true)
            {
                var generation = Volatile.Read(ref pipeGeneration);
                await pipeLock.WaitAsync();
                try
                {
                    if (pipe is { IsConnected: true })
                    {
                        await WriteLineAsync(pipe, line);
                        return;
                    }
                }
                catch (IOException)
                {
                }
                finally
                {
                    pipeLock.Release();
                }
                if (deadline.Elapsed > HostWaitForResend)
                {
                    return;                                      // its request id is failed by the reconnect
                }
                while (Volatile.Read(ref pipeGeneration) == generation && deadline.Elapsed < HostWaitForResend)
                {
                    await Task.Delay(100);
                }
            }
        }

        private async Task RelayHostAsync(NamedPipeClientStream hostPipe)
        {
            try
            {
                using var reader = new StreamReader(hostPipe, Utf8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                while (await reader.ReadLineAsync() is { } line)
                {
                    var id = GetResponseId(line);
                    if (id is not null)
                    {
                        if (id == swallowedId)
                        {
                            // the replayed handshake is done: the host may be a new build, so the client re-reads the tool list
                            swallowedId = null;
                            WriteToClient("""{"jsonrpc":"2.0","method":"notifications/tools/list_changed"}""");
                            continue;
                        }
                        pending.TryRemove(id, out _);
                    }
                    WriteToClient(line);
                }
            }
            catch (IOException)
            {
            }
        }

        private void NoteClientMessage(string line)
        {
            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("method", out var method))
                {
                    return;
                }
                var name = method.GetString() ?? "";
                var hasId = root.TryGetProperty("id", out var id);
                if (name == "initialize")
                {
                    initializeRequest = line;
                    initializeId = hasId ? id.GetRawText() : null;
                }
                else if (name == "notifications/initialized")
                {
                    initializedNotification = line;
                }
                if (hasId)
                {
                    pending[id.GetRawText()] = name;
                }
            }
            catch (JsonException)
            {
            }
        }

        /// <summary>The id of a JSON-RPC response (an id and no method), as raw JSON, or null.</summary>
        private static string? GetResponseId(string line)
        {
            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                return root.ValueKind == JsonValueKind.Object && !root.TryGetProperty("method", out _) && root.TryGetProperty("id", out var id)
                    ? id.GetRawText()
                    : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private void FailPendingRequests()
        {
            foreach (var (id, method) in pending.ToArray())
            {
                if (!pending.TryRemove(id, out _) || method == "initialize")
                {
                    continue;
                }
                var message = JsonSerializer.Serialize($"The War3weMcp host process ended during '{method}' and was restarted; the call did not finish. Retry it.");
                WriteToClient($$$"""{"jsonrpc":"2.0","id":{{{id}}},"error":{"code":-32603,"message":{{{message}}}}}""");
            }
        }

        private void WriteToClient(string line)
        {
            var bytes = Utf8.GetBytes(line + "\n");
            lock (outputLock)
            {
                output.Write(bytes);
                output.Flush();
            }
        }

        private static async Task WriteLineAsync(Stream stream, string line)
        {
            await stream.WriteAsync(Utf8.GetBytes(line + "\n"));
            await stream.FlushAsync();
        }
    }
}
