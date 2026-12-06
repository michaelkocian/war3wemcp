using System.IO.Pipes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using War3weMcp.Shared.Editor;

namespace War3weMcp.Hosting;

/// <summary>
/// Serves one MCP session per relay connection, all sharing this process's services (and so the
/// editor gateway, which runs their tools one at a time in arrival order). Stops the host once no
/// client has been connected for <see cref="IdleTimeout"/>, long enough to survive a client reconnect.
/// </summary>
internal sealed class McpPipeHost(
    NamedPipeServerStream firstInstance,
    ServerActivity activity,
    IOptionsFactory<McpServerOptions> optionsFactory,
    ILoggerFactory loggerFactory,
    IServiceProvider services,
    IHostApplicationLifetime lifetime,
    ILogger<McpPipeHost> logger) : BackgroundService
{
    private const string ServerName = "w3we";
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan IdleCheckInterval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var idleWatch = StopWhenIdleAsync(stoppingToken);
        var sessions = new List<Task>();
        var listening = firstInstance;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await listening.WaitForConnectionAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException exception)
            {
                // The relay hung up before the connection completed; listen again.
                logger.LogDebug(exception, "Relay disconnected while connecting");
                await listening.DisposeAsync();
                listening = PipeEndpoint.CreateServer(firstInstance: false);
                continue;
            }
            var connected = listening;
            listening = PipeEndpoint.CreateServer(firstInstance: false);   // keep one instance listening
            sessions.RemoveAll(session => session.IsCompleted);
            sessions.Add(ServeAsync(connected, stoppingToken));
        }
        await listening.DisposeAsync();
        await Task.WhenAll(sessions);
        await idleWatch;
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stoppingToken)
    {
        activity.ClientConnected();
        try
        {
            await using var transport = new StreamServerTransport(pipe, pipe, ServerName, loggerFactory);
            await using var server = McpServer.Create(transport, optionsFactory.Create(Options.DefaultName), loggerFactory, services);
            await server.RunAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "MCP session ended with an error");
        }
        finally
        {
            await pipe.DisposeAsync();
            activity.ClientDisconnected();
        }
    }

    private async Task StopWhenIdleAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(IdleCheckInterval);
        var idleSince = DateTime.UtcNow;
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (activity.ClientCount > 0)
                {
                    idleSince = DateTime.UtcNow;
                }
                else if (DateTime.UtcNow - idleSince >= IdleTimeout)
                {
                    lifetime.StopApplication();
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
