using System.ComponentModel;
using ModelContextProtocol.Server;
using War3weMcp.Shared.Editor;

namespace War3weMcp.Features.Session;

/// <summary>Tools about the connection itself rather than one editor module.</summary>
[McpServerToolType]
internal sealed class SessionTools(EditorGateway gateway)
{
    [McpServerTool(Name = "refresh", Idempotent = true)]
    [Description("Drop cached object/field lookups (after objects were added or renamed by hand).")]
    public string Refresh(CancellationToken cancellationToken = default) =>
        gateway.Run("refresh", cancellationToken, session =>
        {
            session.Reset();
            return "caches cleared";
        });
}
