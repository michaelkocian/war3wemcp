using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using War3weMcp.Exceptions;
using War3weMcp.Shared.Timing;

namespace War3weMcp.Shared.Editor;

/// <summary>
/// The single way into the editor. Overlapping commands would interleave selections and pastes
/// (and once spun a handle-redirect cycle forever), so every tool runs alone: one lock inside
/// this process (the one host serves every MCP client, so their commands queue here), and a named
/// mutex shared with any other War3weMcp host (another build running at the same time). Editor errors come back to the client as their message; anything else as an
/// internal error with its message.
/// </summary>
public sealed class EditorGateway(EditorSession session, ServerActivity activity, ILogger<EditorGateway> logger) : IDisposable
{
    private const string CrossProcessMutexName = @"Local\War3weMcp-editor";
    private static readonly TimeSpan CrossProcessWait = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LockPollInterval = TimeSpan.FromMilliseconds(100);

    private readonly Lock processLock = new();
    private readonly Mutex crossProcessMutex = new(false, CrossProcessMutexName);

    /// <summary>
    /// Runs one tool's work against the editor, serialized with every other command. A cancelled
    /// call stops waiting for its turn, and a running one stops at its next wait or step
    /// (<see cref="ToolCancellation"/>).
    /// </summary>
    public T Run<T>(string toolName, Func<EditorSession, T> operation, CancellationToken cancellationToken = default)
    {
        while (!processLock.TryEnter(LockPollInterval))
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            AcquireCrossProcessMutex();
            var stopwatch = Stopwatch.StartNew();
            activity.ToolStarted(toolName);
            ToolCancellation.Current = cancellationToken;
            string? error = null;
            var mapMissing = false;
            try
            {
                return operation(session);
            }
            catch (OperationCanceledException)
            {
                error = "cancelled";
                throw;
            }
            catch (EditorException exception)
            {
                error = exception.Message;
                mapMissing = exception is MapNotLoadedException;
                throw new McpException(exception.Message, exception);
            }
            catch (Exception exception) when (exception is not McpException and not OperationCanceledException)
            {
                logger.LogError(exception, "Tool {ToolName} failed", toolName);
                error = $"internal error: {exception.Message}";
                throw new McpException(error, exception);
            }
            finally
            {
                ToolCancellation.Current = default;
                crossProcessMutex.ReleaseMutex();
                activity.ToolFinished(toolName, stopwatch.Elapsed, error, mapMissing);
            }
        }
        finally
        {
            processLock.Exit();
        }
    }

    /// <summary>A tool call: the MCP SDK hands each tool its request's cancellation token.</summary>
    public T Run<T>(string toolName, CancellationToken cancellationToken, Func<EditorSession, T> operation) =>
        Run(toolName, operation, cancellationToken);

    /// <summary>Runs work that returns nothing (e.g. the tray's cache reset) under the same locks.</summary>
    public void Run(string toolName, Action<EditorSession> operation) =>
        Run(toolName, editorSession =>
        {
            operation(editorSession);
            return true;
        });

    private void AcquireCrossProcessMutex()
    {
        try
        {
            if (!crossProcessMutex.WaitOne(CrossProcessWait))
            {
                throw new McpException(new EditorBusyException(CrossProcessWait).Message);
            }
        }
        catch (AbandonedMutexException)
        {
            // Another instance died mid-command; the mutex is now ours.
            logger.LogWarning("Another War3weMcp instance exited while driving the editor");
        }
    }

    public void Dispose() => crossProcessMutex.Dispose();
}
