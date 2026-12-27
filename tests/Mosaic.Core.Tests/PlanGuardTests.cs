using System.Text;
using System.Text.Json;
using Mosaic.Core;
using Xunit;

namespace Mosaic.Core.Tests;

/// <summary>Paths into results, and everything that must be refused before a tool runs or memory fills up.</summary>
public sealed class PlanGuardTests
{
    private static readonly Capability Read = new("data.read");
    private static readonly Capability Write = new("data.write");
    private readonly List<string> _ran = [];

    private WorkflowExecutor Executor(WorkflowLimits? limits = null)
    {
        ToolDefinition Tool(string name, Capability capability, Func<JsonElement, object?> run, string? schema = null, bool readOnly = true) =>
            new(name, capability, (arguments, _) =>
            {
                _ran.Add($"{name} {arguments.GetRawText()}");
                return ValueTask.FromResult(JsonSerializer.SerializeToElement(run(arguments)));
            }, "", schema is null ? null : JsonDocument.Parse(schema).RootElement) { IsReadOnly = readOnly };

        return new WorkflowExecutor(new ToolRegistry(
        [
            Tool("list", Read, _ => new { items = new[] { new { id = "a/1", on = true }, new { id = "b", on = false } }, any = true }),
            Tool("get", Read, a => a.GetProperty("id").GetString(), """{"type":"object","properties":{"id":{"type":"string"},"count":{"type":"integer"},"kind":{"enum":["x","y"]},"tags":{"type":"array","items":{"type":"string"}}},"required":["id"],"additionalProperties":false}"""),
            Tool("echo", Read, a => a),
            Tool("big", Read, _ => new string('x', 5000)),
            Tool("change", Write, _ => 1, readOnly: false)
        ]), limits);
    }

    private async Task<JsonElement> Run(string plan, WorkflowLimits? limits = null, bool readOnly = false, params Capability[] grants) =>
        (await Executor(limits).ExecuteAsync(Encoding.UTF8.GetBytes(plan), new HashSet<Capability>(grants.Length == 0 ? [Read, Write] : grants), readOnly)).Output;

    private async Task<string> Refused(string plan, WorkflowLimits? limits = null, bool readOnly = false, params Capability[] grants) =>
        (await Assert.ThrowsAsync<WorkflowRejectedException>(() => Run(plan, limits, readOnly, grants))).Message;

    private static string Plan(string output, params string[] steps) => $$$"""{"steps":[{{{string.Join(',', steps)}}}],"output":"{{{output}}}"}""";

    private const string List = """{"id":"list","tool":"list","arguments":{}}""";

    [Fact]
    public async Task A_loop_over_a_list_inside_a_result_passes_one_field_of_each_item()
    {
        var output = await Run(Plan("each", List, """{"id":"each","forEach":{"items":{"$ref":"list","path":"/items"},"tool":"get","arguments":{"id":{"$item":true,"path":"/id"}}}}"""));

        Assert.Equal(["a/1", "b"], output.EnumerateArray().Select(value => value.GetString()));
    }

    [Theory]
    [InlineData("/items/0/id", "\"a/1\"")]
    [InlineData("/items/1/on", "false")]
    [InlineData("", null)] // the whole result
    public async Task A_path_selects_one_value(string path, string? expected)
    {
        var output = await Run(Plan("e", List, $$$$"""{"id":"e","tool":"echo","arguments":{"v":{"$ref":"list","path":"{{{{path}}}}"}}}"""));

        var value = output.GetProperty("v");
        if (expected is null) Assert.True(value.TryGetProperty("items", out _));
        else Assert.Equal(expected, value.GetRawText());
    }

    [Theory]
    [InlineData("/nothing")]
    [InlineData("/items/2")]
    [InlineData("/items/00")]
    [InlineData("/items/-1")]
    [InlineData("/any/deeper")]
    public async Task A_path_to_nothing_is_refused(string path) =>
        Assert.Contains("nothing at path", await Refused(Plan("e", List, $$$$"""{"id":"e","tool":"echo","arguments":{"v":{"$ref":"list","path":"{{{{path}}}}"}}}""")));

    [Fact]
    public async Task A_condition_can_use_a_path_and_a_skipped_step_gives_null()
    {
        var output = await Run(Plan("e", List, """{"id":"e","tool":"echo","arguments":{},"when":{"$ref":"list","path":"/items/1/on"}}"""));

        Assert.Equal(JsonValueKind.Null, output.ValueKind);
        Assert.Single(_ran);
    }

    [Theory]
    [InlineData("""{"id":"b","tool":"unknown","arguments":{}}""", "not registered")]
    [InlineData("""{"id":"b","tool":"echo","arguments":{"v":[{"$ref":"later"}]}}""", "earlier steps")]
    [InlineData("""{"id":"b","tool":"echo","arguments":{"v":{"$ref":"b"}}}""", "earlier steps")]
    [InlineData("""{"id":"b","tool":"echo","arguments":{"v":{"$item":true}}}""", "$item")]
    [InlineData("""{"id":"b","tool":"echo","arguments":{"v":{"$ref":"a","path":"id"}}}""", "start with")]
    public async Task A_plan_that_cannot_finish_never_starts(string badStep, string reason)
    {
        Assert.Contains(reason, await Refused(Plan("b", """{"id":"a","tool":"change","arguments":{}}""", badStep)));
        Assert.Empty(_ran);
    }

    [Fact]
    public async Task A_missing_permission_is_found_before_the_first_tool_runs()
    {
        Assert.Contains("not granted", await Refused(Plan("b", List, """{"id":"b","tool":"change","arguments":{}}"""), null, false, Read));
        Assert.Empty(_ran);
    }

    [Fact]
    public async Task A_read_only_plan_refuses_a_tool_that_changes_something_even_when_it_is_granted()
    {
        Assert.Contains("not read-only", await Refused(Plan("b", List, """{"id":"b","tool":"change","arguments":{}}"""), readOnly: true));
        Assert.Empty(_ran);
        await Run(Plan("list", List), readOnly: true);
    }

    [Theory]
    [InlineData("{}", "arguments.id is required")]
    [InlineData("""{"id":7}""", "arguments.id must be \"string\"")]
    [InlineData("""{"id":"a","count":1.5}""", "arguments.count must be \"integer\"")]
    [InlineData("""{"id":"a","kind":"z"}""", "arguments.kind must be one of")]
    [InlineData("""{"id":"a","tags":["t",1]}""", "arguments.tags[1] must be \"string\"")]
    [InlineData("""{"id":"a","more":1}""", "arguments.more is not known")]
    public async Task Arguments_that_break_the_tools_schema_never_reach_the_tool(string arguments, string reason)
    {
        Assert.Contains(reason, await Refused(Plan("g", $$$"""{"id":"g","tool":"get","arguments":{{{arguments}}}}""")));
        Assert.Empty(_ran);
    }

    [Fact]
    public async Task A_small_plan_cannot_grow_a_result_without_end()
    {
        var refs = (int step) => string.Join(',', Enumerable.Repeat($$$"""{"$ref":"s{{{step}}}"}""", 20));
        var steps = Enumerable.Range(1, 8).Select(i => $$$"""{"id":"s{{{i}}}","tool":"echo","arguments":{"v":[{{{refs(i - 1)}}}]}}""").Prepend("""{"id":"s0","tool":"echo","arguments":{"v":"0123456789"}}""");

        Assert.Contains("arguments exceed", await Refused(Plan("s0", [.. steps])));
        Assert.All(_ran, call => Assert.True(call.Length < 1_100_000));
    }

    [Fact]
    public async Task One_result_and_all_results_together_have_a_limit()
    {
        var big = (string id) => $$$"""{"id":"{{{id}}}","tool":"big","arguments":{}}""";

        Assert.Contains("result of tool 'big'", await Refused(Plan("a", big("a")), new WorkflowLimits { MaximumStepResultBytes = 4000 }));
        Assert.Contains("total byte limit", await Refused(Plan("a", big("a"), big("b"), big("c")), new WorkflowLimits { MaximumTotalResultBytes = 12_000 }));
    }

    [Fact]
    public async Task A_loop_counts_every_call_and_stops_at_the_limit()
    {
        var plan = Plan("each", List, """{"id":"each","forEach":{"items":{"$ref":"list","path":"/items"},"tool":"echo","arguments":{}}}""");

        Assert.Contains("tool-call limit", await Refused(plan, new WorkflowLimits(MaximumSteps: 2)));
        Assert.Contains("iteration limit", await Refused(plan, new WorkflowLimits(MaximumLoopIterations: 1)));
    }
}
