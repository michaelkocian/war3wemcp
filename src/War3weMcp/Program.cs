using System.IO.Pipes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using War3weMcp.Features.ObjectEditor;
using War3weMcp.Features.TriggerEditor;
using War3weMcp.Hosting;
using War3weMcp.Shared.Editor;
using War3weMcp.Shared.Interop;
using War3weMcp.Tray;

namespace War3weMcp;

/// <summary>
/// MCP server for the running Warcraft III World Editor. An MCP client starts it with stdin/stdout
/// as the protocol pipes; that process is only a relay to one shared host process (started on
/// demand), which drives the editor for every client and lives in the tray until the last client
/// has been gone for a while or Exit is chosen.
/// </summary>
internal static class Program
{
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(3);

    [STAThread]
    private static int Main(string[] arguments)
    {
        ApplicationConfiguration.Initialize();
        if (arguments is [StdioRelay.HostArgument])
        {
            return RunHost();
        }
        if (arguments is [StdioRelay.LaunchHostArgument])
        {
            StdioRelay.LaunchHost();
            return 0;
        }
        if (!IsStartedByMcpClient())
        {
            ExplainRegistration();
            return 1;
        }
        return StdioRelay.RunAsync().GetAwaiter().GetResult();
    }

    private static int RunHost()
    {
        NamedPipeServerStream firstInstance;
        try
        {
            firstInstance = PipeEndpoint.CreateServer(firstInstance: true);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            return 0;   // another host already serves this version
        }

        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddFilter("ModelContextProtocol", LogLevel.Critical);   // editor errors are expected results; the gateway logs real failures
        builder.Services
            .AddSingleton<EditorSession>()
            .AddSingleton<ServerActivity>()
            .AddSingleton<EditorGateway>()
            .AddSingleton<ObjectEditorSession>()
            .AddSingleton<TriggerEditorSession>()
            .AddSingleton(firstInstance)
            .AddHostedService<McpPipeHost>();
        builder.Services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new() { Name = "w3we", Version = Application.ProductVersion.Split('+')[0] };
                // a relay tells its client the tools changed after it restarted the host (a new build may add or change tools)
                options.Capabilities = new() { Tools = new() { ListChanged = true } };
            })
            .WithToolsFromAssembly();

        using var host = builder.Build();
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        using var tray = new TrayApplicationContext(host.Services.GetRequiredService<ServerActivity>(), lifetime.StopApplication);
        lifetime.ApplicationStopping.Register(tray.CloseFromAnyThread);   // idle, or Exit was chosen
        host.Start();
        Application.Run(tray);

        lifetime.StopApplication();
        host.StopAsync().Wait(ShutdownTimeout);
        return 0;
    }

    /// <summary>True when stdin is a pipe or file, as an MCP client provides; false when started from Explorer.</summary>
    private static bool IsStartedByMcpClient()
    {
        var input = NativeMethods.GetStdHandle(StandardHandle.Input);
        if (input == IntPtr.Zero || input == new IntPtr(-1))
        {
            return false;
        }
        return NativeMethods.GetFileType(input) is FileType.Pipe or FileType.Disk;
    }

    private static void ExplainRegistration()
    {
        var command = $"claude mcp add w3we -- \"{Environment.ProcessPath}\"";
        var answer = MessageBox.Show(
            "War3weMcp is an MCP server: an MCP client (e.g. Claude Code) starts it and talks to it, "
            + "and it then shows its status in the tray.\n\n"
            + $"Register it with Claude Code:\n\n{command}\n\n"
            + "Copy this command to the clipboard?",
            "War3weMcp", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (answer == DialogResult.Yes)
        {
            Clipboard.SetText(command);
        }
    }
}
