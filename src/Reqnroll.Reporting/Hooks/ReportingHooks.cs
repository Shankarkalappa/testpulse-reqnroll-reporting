using Reqnroll;
using TestPulse.Reqnroll.Reporting.Core.Models;
using TestPulse.Reqnroll.Reporting.Core.Services;
using TestPulse.Reqnroll.Reporting.Html;
using System.Collections;
using System.Text.RegularExpressions;

namespace TestPulse.Reqnroll.Reporting.Hooks;

/// <summary>Automatic Reqnroll lifecycle hooks for TestPulse reporting.</summary>
[Binding]
public sealed class ReportingHooks
{
    private static IReportStore Store => Reporting.Store;
    private static readonly AsyncLocal<ScenarioResult?> _scenario = new();
    private static readonly AsyncLocal<StepResult?> _step = new();
    private static readonly AsyncLocal<string?> _feature = new();
    private static readonly AsyncLocal<KeyValuePair<string, string>[]> _rawExamples = new();

    [AfterTestRun]
    public static async Task AfterTestRunAsync()
    {
        if (!Store.Configuration.Enabled) return;
        var report = Store.Snapshot();
        if (Store.Configuration.GenerateHtml)
        {
            var writer = new HtmlReportWriter();
            await writer.WriteAsync(report);
        }
        if (Store.Configuration.GenerateJson)
            await JsonReportWriter.WriteAsync(report);
    }

    [BeforeFeature]
    public static void BeforeFeature(FeatureInfo featureInfo)
    {
        _feature.Value = featureInfo.Title;
        Store.StartFeature(featureInfo.Title, featureInfo.Description, featureInfo.FolderPath, featureInfo.Tags);
    }

    [AfterFeature]
    public static void AfterFeature()
    {
        if (_feature.Value is not null) Store.EndFeature(_feature.Value);
        _feature.Value = null;
    }

    [BeforeScenario]
    public void BeforeScenario(ScenarioContext scenarioContext, FeatureContext featureContext)
    {
        var info = scenarioContext.ScenarioInfo;
        var featureName = featureContext.FeatureInfo.Title;
        var rawExampleValues = info.Arguments.Cast<DictionaryEntry>()
            .Select(entry => new KeyValuePair<string, string>(entry.Key.ToString() ?? string.Empty, entry.Value?.ToString() ?? string.Empty))
            .Where(entry => entry.Key.Length > 0)
            .ToArray();
        _rawExamples.Value = rawExampleValues;
        var exampleValues = rawExampleValues.Select(entry =>
            new KeyValuePair<string, string>(entry.Key, MaskExampleValue(entry.Key, entry.Value, Store.Configuration))).ToArray();
        Store.StartFeature(featureName, featureContext.FeatureInfo.Description, featureContext.FeatureInfo.FolderPath, featureContext.FeatureInfo.Tags);
        var scenario = Store.StartScenario(
            featureName,
            MaskExampleText(ExpandExamples(info.Title, rawExampleValues), rawExampleValues, Store.Configuration)!,
            MaskExampleText(ExpandExamples(info.Description, rawExampleValues), rawExampleValues, Store.Configuration),
            info.Tags,
            exampleRow: exampleValues.Length == 0 ? null : string.Join(", ", exampleValues.Select(x => $"{x.Key}={x.Value}")),
            exampleValues: exampleValues);
        if (scenarioContext.RuleInfo is { } rule)
        {
            scenario.RuleTitle = rule.Title;
            scenario.RuleDescription = rule.Description;
            scenario.RuleTags.AddRange(rule.Tags.Select(tag => tag.TrimStart('@')));
        }
        _scenario.Value = scenario;
        Reporting.SetScenario(scenario.Id);
    }

    [AfterScenario]
    public void AfterScenario(ScenarioContext scenarioContext)
    {
        if (_scenario.Value is null) return;
        var status = scenarioContext.ScenarioExecutionStatus switch
        {
            ScenarioExecutionStatus.TestError => ScenarioStatus.Failed,
            ScenarioExecutionStatus.BindingError => ScenarioStatus.Failed,
            ScenarioExecutionStatus.UndefinedStep => ScenarioStatus.Undefined,
            ScenarioExecutionStatus.StepDefinitionPending => ScenarioStatus.Pending,
            ScenarioExecutionStatus.Skipped => ScenarioStatus.Skipped,
            _ => ScenarioStatus.Passed
        };
        Store.EndScenario(_scenario.Value.Id, status, scenarioContext.TestError);
        Reporting.ClearScenario();
        _scenario.Value = null;
        _rawExamples.Value = [];
    }

    [BeforeStep]
    public void BeforeStep(ScenarioContext scenarioContext)
    {
        if (_scenario.Value is null) return;
        var info = scenarioContext.StepContext.StepInfo;
        var keyword = info.StepInstance?.Keyword?.Trim();
        if (string.IsNullOrWhiteSpace(keyword))
        {
            keyword = scenarioContext.CurrentScenarioBlock switch
            {
                ScenarioBlock.Given => "Given",
                ScenarioBlock.When => "When",
                ScenarioBlock.Then => "Then",
                _ => "And"
            };
        }
        var rawExamples = _rawExamples.Value ?? [];
        var expandedText = MaskExampleText(ExpandExamples(info.Text, rawExamples), rawExamples, Store.Configuration) ?? info.Text;
        _step.Value = Store.StartStep(_scenario.Value.Id, keyword, expandedText);
        Reporting.SetStep(_step.Value.Id);
    }

    [AfterStep]
    public void AfterStep(ScenarioContext scenarioContext)
    {
        if (_scenario.Value is null || _step.Value is null) return;
        var status = scenarioContext.StepContext.Status switch
        {
            ScenarioExecutionStatus.TestError => StepStatus.Failed,
            ScenarioExecutionStatus.BindingError => StepStatus.Failed,
            ScenarioExecutionStatus.UndefinedStep => StepStatus.Undefined,
            ScenarioExecutionStatus.StepDefinitionPending => StepStatus.Pending,
            ScenarioExecutionStatus.Skipped => StepStatus.Skipped,
            _ => StepStatus.Passed
        };
        Store.EndStep(_scenario.Value.Id, _step.Value.Id, status,
            scenarioContext.StepContext.StepError ?? scenarioContext.StepContext.TestError);
        _step.Value = null;
        Reporting.ClearStep();
    }

    private static string? ExpandExamples(string? text, IEnumerable<KeyValuePair<string, string>> values)
    {
        if (text is null) return null;
        foreach (var (key, value) in values)
            text = Regex.Replace(text, $"<{Regex.Escape(key)}>", _ => value, RegexOptions.CultureInvariant);
        return text;
    }

    private static string? MaskExampleText(string? text, IEnumerable<KeyValuePair<string, string>> values, ReportingConfiguration configuration)
    {
        if (text is null) return null;
        foreach (var (key, value) in values)
        {
            if (value.Length == 0 || !configuration.MaskSensitiveValues.TryGetValue(key, out var replacement)) continue;
            text = text.Replace(value, replacement, StringComparison.Ordinal);
        }
        return text;
    }

    private static string MaskExampleValue(string key, string value, ReportingConfiguration configuration)
        => configuration.MaskSensitiveValues.TryGetValue(key, out var replacement) ? replacement : value;
}
