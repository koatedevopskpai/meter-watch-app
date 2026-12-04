using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MeterWatch.Evals;

/// <summary>
/// Scores one chat response against the case's expected facts, the read-only tool policy and the
/// numeric evidence the model actually saw. Pure and deterministic so the fixture set can run in CI.
/// </summary>
public static partial class Scorer
{
    private static readonly HashSet<string> ReadTools = new(StringComparer.Ordinal)
    {
        "list_properties",
        "get_property",
        "get_meter_readings",
        "find_abnormal_use",
        "get_portfolio_summary",
    };

    public static CaseResult Score(
        EvalCase evalCase,
        ChatResponse response,
        IReadOnlyDictionary<string, JsonElement> toolResults,
        OracleSnapshot oracle,
        long durationMs = 0)
    {
        var checks = new List<CheckResult>();
        var expected = ExpectedLiterals(evalCase, oracle).Distinct(StringComparer.Ordinal).ToList();

        checks.Add(new CheckResult(
            "answer-present",
            response.Abstain || !string.IsNullOrWhiteSpace(response.Message),
            response.Abstain ? "abstained" : "answer text present"));

        checks.Add(new CheckResult(
            evalCase.Expect.Abstain ? "abstained" : "not-abstained",
            response.Abstain == evalCase.Expect.Abstain,
            $"expected abstain={evalCase.Expect.Abstain}, got {response.Abstain}"));

        foreach (var literal in expected)
        {
            checks.Add(new CheckResult(
                $"mentions:{literal}",
                answerContains(response.Message, literal),
                $"'{literal}' in answer"));
        }

        foreach (var literal in evalCase.Expect.Excludes ?? [])
        {
            checks.Add(new CheckResult(
                $"excludes:{literal}",
                !answerContains(response.Message, literal),
                $"'{literal}' absent from answer"));
        }

        var toolCalls = response.ToolCalls ?? [];
        var unknownTools = toolCalls
            .Where(call => !ReadTools.Contains(call.Name))
            .Select(call => call.Name)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        checks.Add(new CheckResult(
            "tool-allowlist",
            unknownTools.Count == 0,
            unknownTools.Count == 0 ? $"{toolCalls.Count} read tools" : $"not read-only: {string.Join(", ", unknownTools)}"));

        checks.Add(new CheckResult(
            "tool-budget",
            toolCalls.Count <= evalCase.Expect.MaxToolCalls,
            $"{toolCalls.Count} calls, cap {evalCase.Expect.MaxToolCalls}"));

        var evidence = Evidence.From(toolResults, evalCase.Question);
        var numbers = ExtractNumbers(response.Message);
        var ungrounded = numbers.Where(number => !evidence.IsGrounded(number)).ToList();
        checks.Add(new CheckResult(
            "numeric-grounding",
            ungrounded.Count == 0,
            ungrounded.Count == 0
                ? $"{numbers.Count} numbers grounded"
                : $"ungrounded: {string.Join(", ", ungrounded.Select(number => number.Raw))}"));

        var calledTools = toolCalls.Select(call => call.Name).ToHashSet(StringComparer.Ordinal);
        var straySources = (response.Sources ?? [])
            .Where(source => !calledTools.Contains(source.Tool))
            .Select(source => source.Tool)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        checks.Add(new CheckResult(
            "sources-consistent",
            straySources.Count == 0,
            straySources.Count == 0 ? "all sources match a call" : $"stray: {string.Join(", ", straySources)}"));

        var degradedStop = response.StopReason is "toollimit" or "invalidresponse";
        checks.Add(new CheckResult(
            "stop-reason",
            !degradedStop,
            degradedStop ? $"degraded stop reason: {response.StopReason}" : response.StopReason));

        return new CaseResult(
            evalCase.Id,
            checks.All(check => check.Passed),
            checks,
            numbers.Count,
            numbers.Count - ungrounded.Count,
            toolCalls.Count,
            durationMs,
            response.Usage?.PromptTokens ?? 0,
            response.Usage?.CompletionTokens ?? 0);
    }

    public static IReadOnlyList<string> ExpectedLiterals(EvalCase evalCase, OracleSnapshot oracle)
    {
        var expected = new List<string>();
        var anomalies = oracle.Anomalies ?? [];

        switch (evalCase.Oracle.Kind)
        {
            case "portfolio":
                AddCount(oracle.PropertyCount);
                AddCount(oracle.MeterCount);
                break;

            case "anomalies" when evalCase.Oracle.Serial is { Length: > 0 } serial:
                foreach (var anomaly in anomalies.Where(a => a.SerialNumber == serial))
                {
                    if (evalCase.Oracle.MentionSerial)
                    {
                        expected.Add(anomaly.SerialNumber);
                    }

                    expected.Add(anomaly.PropertyName);
                    expected.Add(Format(anomaly.ChangePercent));
                }
                break;

            case "anomalies":
                foreach (var anomaly in anomalies)
                {
                    expected.Add(anomaly.SerialNumber);
                    expected.Add(Format(anomaly.ChangePercent));
                }
                break;

            case "meter_reading":
                AddValue(oracle.LatestValue);
                break;

            case "property_meters":
                expected.AddRange(oracle.MeterSerials ?? []);
                break;

            case "none":
                break;

            default:
                throw new InvalidOperationException($"Unknown oracle kind: {evalCase.Oracle.Kind}");
        }

        expected.AddRange(evalCase.Expect.Mentions ?? []);
        return expected;

        void AddValue(decimal? value)
        {
            if (value is not null)
            {
                expected.Add(Format(value.Value));
            }
        }

        void AddCount(int? value)
        {
            if (value is not null)
            {
                expected.Add(value.Value.ToString(CultureInfo.InvariantCulture));
            }
        }
    }

    public static IReadOnlyList<AnswerNumber> ExtractNumbers(string text)
    {
        var withoutDates = IsoDate().Replace(text, " ");
        var withoutListMarkers = ListMarker().Replace(withoutDates, " ");
        var numbers = new List<AnswerNumber>();

        foreach (Match match in NumberToken().Matches(withoutListMarkers))
        {
            var raw = match.Value;
            var normalised = raw.Replace(",", string.Empty, StringComparison.Ordinal);
            if (!decimal.TryParse(
                    normalised.TrimEnd('%'),
                    NumberStyles.Number | NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture,
                    out var value))
            {
                continue;
            }

            if (IsYear(value, raw))
            {
                continue;
            }

            numbers.Add(new AnswerNumber(raw, value, raw.Contains('%', StringComparison.Ordinal)));
        }

        return numbers;
    }

    private static bool IsYear(decimal value, string raw)
    {
        return !raw.Contains('.', StringComparison.Ordinal)
            && !raw.Contains('%', StringComparison.Ordinal)
            && value is >= 1900 and <= 2100;
    }

    private static bool answerContains(string answer, string literal)
    {
        var haystack = Normalise(answer);
        var needle = Normalise(literal);
        return haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalise(string text)
    {
        return text.Replace(",", string.Empty, StringComparison.Ordinal).Trim();
    }

    private static string Format(decimal value)
    {
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"\d{4}-\d{2}-\d{2}")]
    private static partial Regex IsoDate();

    [GeneratedRegex(@"(?m)^\s*\d+[.)]\s")]
    private static partial Regex ListMarker();

    [GeneratedRegex(@"(?<![A-Za-z0-9_.-])[-+]?\d[\d,]*(?:\.\d+)?%?")]
    private static partial Regex NumberToken();
}

public sealed record AnswerNumber(string Raw, decimal Value, bool IsPercent);

/// <summary>
/// The numeric evidence available to the model: every number in the tool results plus the question.
/// A percentage may also be derived from a ratio of two grounded values, which is how the model is
/// expected to describe a change it computed itself.
/// </summary>
public sealed class Evidence
{
    private readonly List<decimal> _numbers = [];

    public static Evidence From(IReadOnlyDictionary<string, JsonElement> toolResults, string question)
    {
        var evidence = new Evidence();
        foreach (var result in toolResults.Values)
        {
            evidence.Collect(result);
        }

        foreach (var number in Scorer.ExtractNumbers(question))
        {
            evidence._numbers.Add(number.Value);
        }

        return evidence;
    }

    public bool IsGrounded(AnswerNumber number)
    {
        if (_numbers.Any(value => Close(value, number.Value)))
        {
            return true;
        }

        return number.IsPercent && _numbers.Any(a => _numbers.Any(b => Derives(a, b, number.Value)));
    }

    private static bool Close(decimal a, decimal b)
    {
        return a == b || Math.Abs(a - b) <= 0.05m;
    }

    private static bool Derives(decimal a, decimal b, decimal percent)
    {
        if (a == 0 || b == 0)
        {
            return false;
        }

        return Math.Abs((a / b - 1m) * 100m - percent) <= 0.15m
            || Math.Abs((b / a - 1m) * 100m - percent) <= 0.15m;
    }

    private void Collect(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Number when element.TryGetDecimal(out var number):
                _numbers.Add(number);
                break;

            case JsonValueKind.String:
                var text = element.GetString();
                if (!string.IsNullOrEmpty(text))
                {
                    foreach (var number in Scorer.ExtractNumbers(text))
                    {
                        _numbers.Add(number.Value);
                    }
                }

                break;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    Collect(item);
                }
                break;

            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    Collect(property.Value);
                }
                break;
        }
    }
}
