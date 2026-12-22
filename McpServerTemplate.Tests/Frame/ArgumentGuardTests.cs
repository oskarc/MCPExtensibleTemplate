using System.Diagnostics;
using System.Text.Json;
using McpServerTemplate.Infrastructure;
using McpServerTemplate.Infrastructure.Frame;
using McpServerTemplate.Providers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;

namespace McpServerTemplate.Tests.Frame;

/// <summary>
/// contract-003 · G-6 — the argument guard itself, without a server: which values a schema lets through, and which
/// schemas the server will not start with. A guard that let a schema stand which it does not enforce would give the
/// provider a limit that is not there, so each such schema is refused at startup, naming the place.
/// </summary>
public class ArgumentGuardTests
{
    // ── Values ──

    [Theory]
    [InlineData("""{"type":"string","maxLength":3}""", "\"abc\"")]
    [InlineData("""{"type":"string","pattern":"^[a-z]+$"}""", "\"abc\"")]
    [InlineData("""{"type":"string","format":"uuid"}""", "\"3f2504e0-4f89-11d3-9a0c-0305e82c3301\"")]
    [InlineData("""{"type":"integer","minimum":1,"maximum":90}""", "90")]
    [InlineData("""{"type":["string","null"],"default":null}""", "null")]
    [InlineData("""{"enum":["a","b"]}""", "\"b\"")]
    [InlineData("""{"type":"array","items":{"type":"integer"},"maxItems":2}""", "[1,2]")]
    [InlineData("true", "{\"anything\":1}")]
    public void A_value_that_fits_is_let_through(string property, string value) =>
        Assert.Null(Guard(property).Check(Arguments(value)));

    [Theory]
    [InlineData("""{"type":"string"}""", "42")]
    [InlineData("""{"type":"string","maxLength":3}""", "\"abcd\"")]
    [InlineData("""{"type":"string","pattern":"^[a-z]+$"}""", "\"abc1\"")]
    [InlineData("""{"type":"string","pattern":"^[a-z]+$"}""", "\"abc\\n\"")]
    [InlineData("""{"type":"string","format":"uuid"}""", "\"not-a-uuid\"")]
    [InlineData("""{"type":"integer"}""", "1.5")]
    [InlineData("""{"type":"number","maximum":90}""", "90.0000000000000000001")]
    [InlineData("""{"type":"string"}""", "null")]
    [InlineData("""{"enum":["a","b"]}""", "\"c\"")]
    [InlineData("""{"type":"array","items":{"type":"integer"},"maxItems":2}""", "[1,2,3]")]
    [InlineData("""{"type":"object","properties":{"a":{"type":"integer"}},"additionalProperties":false}""", "{\"b\":1}")]
    [InlineData("false", "1")]
    public void A_value_that_does_not_fit_is_refused(string property, string value)
    {
        var refusal = Guard(property).Check(Arguments(value));

        Assert.NotNull(refusal);
        Assert.Equal("argument-schema", refusal.Rule);
    }

    [Fact]
    public void The_refusal_names_the_place_and_the_reason()
    {
        var refusal = Guard("""{"type":"object","properties":{"days":{"type":"integer","maximum":7}}}""").Check(Arguments("""{"days":30}"""));

        Assert.NotNull(refusal);
        Assert.Contains("/value/days: ", refusal.Message.ToString(), StringComparison.Ordinal);
        Assert.Contains("7", refusal.Message.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_required_argument_is_refused_by_name()
    {
        var refusal = Guard("""{"type":"string"}""").Check(null);

        Assert.NotNull(refusal);
        Assert.Contains("value", refusal.Message.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"\\ud800\"")]
    [InlineData("[\"\\ud800\"]")]
    public void Half_of_a_surrogate_pair_is_refused(string value)
    {
        // It is no character. JSON can carry it; text encoded for an upstream cannot.
        var refusal = Guard("""{"type":["string","array"],"items":{"type":"string"}}""").Check(Arguments(value));

        Assert.NotNull(refusal);
        Assert.Equal("input_validation_fail", refusal.SecurityEvent);
    }

    [Fact]
    public void A_value_made_to_stall_a_pattern_is_refused_within_its_time()
    {
        // The lookahead and the back-reference keep .NET's backtracking engine, where this value takes hours.
        var guard = Guard("""{"type":"string","pattern":"^(?=(a+)+$)\\1b$"}""");
        var clock = Stopwatch.StartNew();

        var refusal = guard.Check(Arguments($"\"{new string('a', 40)}!\""));

        Assert.NotNull(refusal);
        Assert.Contains("in time", refusal.Message.ToString(), StringComparison.Ordinal);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"it took {clock.Elapsed}");
    }

    [Fact]
    public async Task One_guard_answers_many_calls_at_once()
    {
        // One guard serves every request for its tool.
        var guard = Guard("""{"type":"integer","maximum":100}""");

        await Parallel.ForAsync(0, 5_000, (i, _) =>
        {
            Assert.Equal(i % 200 > 100, guard.Check(Arguments($"{i % 200}")) is not null);
            return ValueTask.CompletedTask;
        });
    }

    [Fact]
    public void Two_schemas_under_one_id_are_two_schemas()
    {
        // The library keeps compiled schemas by name. A second tool must not be checked against the first one's.
        var first = ArgumentGuard.For(Parse("""{"$id":"urn:same","type":"object","properties":{"value":{"type":"string"}}}"""), 100);
        var second = ArgumentGuard.For(Parse("""{"$id":"urn:same","type":"object","properties":{"value":{"type":"integer"}}}"""), 100);

        Assert.Null(first.Check(Arguments("\"a\"")));
        Assert.NotNull(first.Check(Arguments("1")));
        Assert.Null(second.Check(Arguments("1")));
        Assert.NotNull(second.Check(Arguments("\"a\"")));
    }

    // ── Schemas ──

    [Theory]
    [InlineData("""{"type":"object","propertees":{}}""", "/propertees")]
    [InlineData("""{"type":"object","properties":{"s":{"type":"string","maxLenght":5}}}""", "/properties/s/maxLenght")]
    [InlineData("""{"type":"object","properties":{"s":{"items":{"anyOf":[{"minLenght":5}]}}}}""", "/properties/s/items/anyOf/0/minLenght")]
    [InlineData("""{"type":"object","$defs":{"d":{"minLenght":5}}}""", "/$defs/d/minLenght")]
    [InlineData("""{"type":"object","additionalProperties":{"typ":"string"}}""", "/additionalProperties/typ")]
    [InlineData("""{"type":"object","properties":{"s":{"type":"strng"}}}""", "/properties/s/type")]
    [InlineData("""{"type":"object","properties":{"s":{"maxLength":-1}}}""", "/properties/s/maxLength")]
    [InlineData("""{"type":"object","properties":{"s":{"format":"uuidd"}}}""", "/properties/s/format")]
    [InlineData("""{"type":"object","properties":{"s":{"pattern":"("}}}""", "/properties/s/pattern")]
    [InlineData("""{"type":"object","dependencies":{"a":["b"]}}""", "/dependencies")]
    [InlineData("""{"$schema":"http://json-schema.org/draft-07/schema#","type":"object"}""", "/$schema")]
    [InlineData("""{"type":"object","properties":{"s":{"$ref":"#/$defs/none"}}}""", "#/$defs/none")]
    [InlineData("""{"type":"object","properties":{"s":{"$ref":"https://example.com/s.json"}}}""", "https://example.com/s.json")]
    [InlineData("""{"type":"object","properties":{"s":{"$ref":"file:///etc/passwd"}}}""", "file:///etc/passwd")]
    public void A_schema_that_would_not_be_enforced_as_written_is_refused_by_place(string schema, string place)
    {
        var message = Assert.Throws<ConfigurationException>(() => ArgumentGuard.For(Parse(schema), 100)).Message;

        Assert.Contains(place, message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"type":"object","properties":{"maxLenght":{"type":"string"}}}""")] // an argument's name is the tool's own
    [InlineData("""{"type":"object","properties":{"s":{"default":{"maxLenght":5},"enum":[{"q":1}],"examples":[{"y":1}]}}}""")]
    [InlineData("""{"type":"object","properties":{"s":{"type":"string","x-mcp-header":"Region"}}}""")]
    [InlineData("""{"$schema":"https://json-schema.org/draft/2020-12/schema","type":"object","$defs":{"d":{"type":"string"}},"properties":{"s":{"$ref":"#/$defs/d"}}}""")]
    public void A_schema_the_draft_allows_is_accepted(string schema) =>
        Assert.NotNull(ArgumentGuard.For(Parse(schema), 100));

    [Fact]
    public void A_tool_with_a_misspelt_keyword_refuses_startup_naming_the_tool()
    {
        using var provider = FrameHarness.Compose(BuiltInProviders.Create());
        var options = provider.GetRequiredService<IOptions<McpServerOptions>>().Value;
        var tool = provider.GetServices<McpServerTool>().Single(t => t.ProtocolTool.Name == "get_forecast");
        tool.ProtocolTool.InputSchema = Parse("""{"type":"object","properties":{"latitude":{"type":"number","maximun":90},"longitude":{"type":"number"}}}""");

        var message = Assert.Throws<ConfigurationException>(() => PolicyRegistry.Build(
            provider, BuiltInProviders.Create(), FrameHarness.Identity(),
            new ConfigurationBuilder().AddInMemoryCollection(FrameHarness.Settings(BuiltInProviders.Create())).Build(),
            options, confirmationConfigured: true)).Message;

        Assert.Contains("'get_forecast'", message, StringComparison.Ordinal);
        Assert.Contains("/properties/latitude/maximun", message, StringComparison.Ordinal);
    }

    private static ArgumentGuard Guard(string property) =>
        ArgumentGuard.For(Parse($$"""{"type":"object","properties":{"value":{{property}}},"required":["value"]}"""), maxStringLength: 1_000);

    private static Dictionary<string, JsonElement> Arguments(string value) => new() { ["value"] = Parse(value) };

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
