using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Mosaic.Core;
using Mosaic.Mcp;
using Xunit;

namespace Mosaic.Core.Tests;

/// <summary>The MCP adapter on a server with many callers, each with their own permissions.</summary>
public sealed class McpAdapterTests
{
    private sealed class Caller { public string Name { get; set; } = ""; }

    [Fact]
    public async Task Each_request_runs_with_the_tools_and_permissions_of_its_own_caller()
    {
        var read = new Capability("read");
        var write = new Capability("write");
        var services = new ServiceCollection();
        services.AddScoped<Caller>();
        services.AddMosaicMcpServer(request =>
        {
            var caller = request.GetRequiredService<Caller>();
            var who = new ToolDefinition("who", read, (_, _) => ValueTask.FromResult(JsonSerializer.SerializeToElement(caller.Name))) { IsReadOnly = true };
            var change = new ToolDefinition("change", write, (_, _) => ValueTask.FromResult(JsonSerializer.SerializeToElement(1)));
            return new MosaicProtocolServer(new WorkflowExecutor(new ToolRegistry([who, change])), caller.Name == "owner" ? [read, write] : [read]);
        });
        await using var provider = services.BuildServiceProvider(validateScopes: true);

        async Task<JsonElement> Call(string caller, string tool, bool readOnly)
        {
            await using var request = provider.CreateAsyncScope();
            request.ServiceProvider.GetRequiredService<Caller>().Name = caller;
            var tools = ActivatorUtilities.CreateInstance<MosaicMcpTools>(request.ServiceProvider);
            var plan = JsonDocument.Parse($$$"""{"steps":[{"id":"a","tool":"{{{tool}}}","arguments":{}}],"output":"a"}""").RootElement;
            return JsonDocument.Parse(readOnly ? await tools.ReadAsync(plan, default) : await tools.ExecuteAsync(plan, default)).RootElement;
        }

        Assert.Equal("guest", (await Call("guest", "who", true)).GetProperty("output").GetString());
        Assert.Equal("owner", (await Call("owner", "who", true)).GetProperty("output").GetString());
        Assert.False((await Call("guest", "change", false)).GetProperty("success").GetBoolean());
        Assert.True((await Call("owner", "change", false)).GetProperty("success").GetBoolean());
        Assert.Contains("read-only", (await Call("owner", "change", true)).GetProperty("errorMessage").GetString());
    }
}
