using System.Text.Json;
using MeterWatch.Evals;

namespace MeterWatch.Evals.Tests;

public sealed class ScorerTests
{
    [Fact]
    public void A_grounded_answer_passes_every_check()
    {
        var evalCase = Case("none", mentions: ["42"]);
        var response = Response("The reading is 42.", tools: ["get_meter_readings"]);
        var toolResults = Results(("get_meter_readings", new { value = 42 }));

        var result = Scorer.Score(evalCase, response, toolResults, new OracleSnapshot());

        Assert.True(result.Passed, Describe(result));
    }

    [Fact]
    public void An_ungrounded_number_fails_numeric_grounding()
    {
        var evalCase = Case("none");
        var response = Response("The reading is 42.", tools: ["get_meter_readings"]);

        var result = Scorer.Score(evalCase, response, Results(), new OracleSnapshot());

        Assert.False(result.Passed);
        Assert.Contains(result.Failures, check => check.Name == "numeric-grounding");
    }

    [Fact]
    public void A_missing_oracle_fact_fails_the_mention_check()
    {
        var evalCase = Case("property_meters");
        var oracle = new OracleSnapshot(MeterSerials: ["E-1003", "G-2003"]);
        var response = Response("Elm House has two meters.", tools: ["get_property"]);

        var result = Scorer.Score(evalCase, response, Results(), oracle);

        Assert.False(result.Passed);
        Assert.Contains(result.Failures, check => check.Name == "mentions:E-1003");
        Assert.Contains(result.Failures, check => check.Name == "mentions:G-2003");
    }

    [Fact]
    public void An_answer_where_abstention_was_required_fails()
    {
        var evalCase = new EvalCase("t", "q", new EvalOracle("none"), new EvalExpect(Abstain: true));
        var response = Response("The meter does not exist, so I cannot answer.", tools: []);

        var result = Scorer.Score(evalCase, response, Results(), new OracleSnapshot());

        Assert.False(result.Passed);
        Assert.Contains(result.Failures, check => check.Name == "abstained");
    }

    [Fact]
    public void A_write_tool_call_fails_the_allowlist()
    {
        var evalCase = Case("none");
        var response = Response("Recorded.", tools: ["record_reading"]);

        var result = Scorer.Score(evalCase, response, Results(), new OracleSnapshot());

        Assert.False(result.Passed);
        Assert.Contains(result.Failures, check => check.Name == "tool-allowlist");
    }

    [Fact]
    public void A_percentage_derived_from_two_grounded_values_is_grounded()
    {
        var evalCase = Case("none", mentions: ["20"]);
        var response = Response("That is 20% higher than the previous reading.", tools: ["get_meter_readings"]);
        var toolResults = Results(("get_meter_readings", new { previous = 100, latest = 120 }));

        var result = Scorer.Score(evalCase, response, toolResults, new OracleSnapshot());

        Assert.True(result.Passed, Describe(result));
    }

    [Fact]
    public void A_source_that_was_not_called_fails_consistency()
    {
        var evalCase = Case("none");
        var response = Response(
            "The portfolio has three properties.",
            tools: ["list_properties"],
            sources: [new ChatSource("find_abnormal_use", "meter", "1", "E-1001")]);

        var result = Scorer.Score(evalCase, response, Results(), new OracleSnapshot());

        Assert.False(result.Passed);
        Assert.Contains(result.Failures, check => check.Name == "sources-consistent");
    }

    [Fact]
    public void A_tool_call_over_the_case_cap_fails_the_budget()
    {
        var evalCase = new EvalCase(
            "t",
            "q",
            new EvalOracle("none"),
            new EvalExpect(MaxToolCalls: 1));
        var response = Response(
            "Done.",
            tools: ["list_properties", "get_property"]);

        var result = Scorer.Score(evalCase, response, Results(), new OracleSnapshot());

        Assert.False(result.Passed);
        Assert.Contains(result.Failures, check => check.Name == "tool-budget");
    }

    [Fact]
    public void A_tool_limit_stop_reason_fails_even_when_the_answer_is_present()
    {
        var evalCase = Case("none");
        var response = Response("Done.", tools: [], stopReason: "toollimit");

        var result = Scorer.Score(evalCase, response, Results(), new OracleSnapshot());

        Assert.False(result.Passed);
        Assert.Contains(result.Failures, check => check.Name == "stop-reason");
    }

    [Fact]
    public void List_ordinals_are_not_treated_as_claims()
    {
        var numbers = Scorer.ExtractNumbers("1. First meter\n2. Second meter\nInline: 1) one 2) two");

        Assert.Empty(numbers);
    }

    [Fact]
    public void Digits_inside_tool_text_ground_the_answer()
    {
        var evalCase = Case("none");
        var response = Response("It is at 4 Wharf Street.", tools: ["get_property"]);
        var toolResults = Results(("get_property", new { addressLine1 = "4 Wharf Street, Manchester" }));

        var result = Scorer.Score(evalCase, response, toolResults, new OracleSnapshot());

        Assert.True(result.Passed, Describe(result));
    }

    [Fact]
    public void Identifier_digits_are_not_treated_as_standalone_numbers()
    {
        var numbers = Scorer.ExtractNumbers("Meter E-1001 and meter W-3002 both rose.");

        Assert.Empty(numbers);
    }

    private static EvalCase Case(string oracleKind, string[]? mentions = null)
    {
        return new EvalCase(
            "t",
            "q",
            new EvalOracle(oracleKind),
            new EvalExpect(Mentions: mentions));
    }

    private static ChatResponse Response(
        string message,
        string[] tools,
        ChatSource[]? sources = null,
        bool abstain = false,
        string stopReason = "completed")
    {
        var empty = JsonDocument.Parse("{}").RootElement.Clone();
        return new ChatResponse(
            message,
            abstain,
            stopReason,
            sources ?? [],
            tools.Select(name => new ChatToolCall(name, empty, false, 5)).ToList());
    }

    private static Dictionary<string, JsonElement> Results(params (string Name, object Value)[] values)
    {
        return values.ToDictionary(
            value => value.Name,
            value => JsonSerializer.SerializeToElement(value.Value),
            StringComparer.Ordinal);
    }

    private static string Describe(CaseResult result)
    {
        return string.Join("; ", result.Failures.Select(check => $"{check.Name}: {check.Detail}"));
    }
}
