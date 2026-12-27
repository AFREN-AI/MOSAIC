using Microsoft.Extensions.DependencyInjection;
using Mosaic.Core;
using ModelContextProtocol.Server;

namespace Mosaic.Mcp;

/// <summary>Registers the MOSAIC MCP tool adapter with a host service collection.</summary>
public static class MosaicMcpServiceCollectionExtensions
{
    /// <summary>Adds the MCP SDK server services and the MOSAIC execution tool.</summary>
    public static IMcpServerBuilder AddMosaicMcpServer(
        this IServiceCollection services,
        MosaicProtocolServer protocolServer)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(protocolServer);
        services.AddSingleton(protocolServer);
        return services.AddMcpServer().WithTools<MosaicMcpTools>();
    }

    /// <summary>
    /// Adds the MCP SDK server services and the MOSAIC tools for a server with many callers. The factory runs once per request,
    /// so it can register only the tools, and grant only the capabilities, of the caller behind that request.
    /// </summary>
    public static IMcpServerBuilder AddMosaicMcpServer(
        this IServiceCollection services,
        Func<IServiceProvider, MosaicProtocolServer> protocolServerFactory)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(protocolServerFactory);
        services.AddScoped(protocolServerFactory);
        return services.AddMcpServer().WithTools<MosaicMcpTools>();
    }
}
