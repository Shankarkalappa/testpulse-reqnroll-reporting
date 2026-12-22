using System.Collections.Concurrent;
using TestPulse.Reqnroll.Reporting.Core.Models;

namespace TestPulse.Reqnroll.Reporting.Core.Services;

public sealed class ConcurrentReportStore : IReportStore
{
    private readonly ConcurrentDictionary<string, FeatureResult> _features = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ScenarioResult> _scenarios = new(StringComparer.Ordinal);

    public ConcurrentReportStore(ReportingConfiguration? configuration = null)
    {
        Configuration = configuration ?? ReportingConfiguration.Create();
        Run = new RunMetadata();
    }

    public ReportingConfiguration Configuration { get; }
    public RunMetadata Run { get; }

    public void StartFeature(string title, string? description, string? filePath, IEnumerable<string>? tags)
    {
        if (!Configuration.Enabled) return;
        var feature = new FeatureResult { Title = title, Description = description, FilePath = filePath, StartTime = DateTimeOffset.UtcNow };
        if (tags is not null) foreach (var tag in tags) feature.Tags.Add(tag.TrimStart('@'));
        _features.TryAdd(title, feature);
    }

    public void EndFeature(string title)
    {
        if (!Configuration.Enabled) return;
        if (!_features.TryGetValue(title, out var feature)) return;
        feature.EndTime = DateTimeOffset.UtcNow;
        feature.Duration = feature.EndTime.Value - feature.StartTime;
    }

    public ScenarioResult StartScenario(string featureName, string title, string? description, IEnumerable<string>? tags, string? outlineName = null, string? exampleRow = null, IEnumerable<KeyValuePair<string, string>>? exampleValues = null)
    {
        var scenario = new ScenarioResult
        {
            FeatureName = featureName,
            Title = title,
            Description = description,
            ScenarioOutlineName = outlineName,
            ExampleRow = exampleRow,
            StartTime = DateTimeOffset.UtcNow
        };
        if (exampleValues is not null)
            foreach (var (key, value) in exampleValues)
                scenario.ExampleValues[key] = value;
        if (tags is not null)
        {
            foreach (var tag in tags)
            {
                var normalized = tag.TrimStart('@');
                scenario.Tags.Add(normalized);
                if (Configuration.CategoriesByTag.TryGetValue(normalized, out var categories))
                    foreach (var category in categories) if (!scenario.Categories.Contains(category)) scenario.Categories.Add(category);
            }
        }
        if (Configuration.Enabled) _scenarios[scenario.Id] = scenario;
        return scenario;
    }

    public void EndScenario(string scenarioId, ScenarioStatus status, Exception? exception)
    {
        if (!Configuration.Enabled) return;
        if (!_scenarios.TryGetValue(scenarioId, out var scenario)) return;
        lock (scenario.SyncRoot)
        {
            scenario.Status = status;
            scenario.EndTime = DateTimeOffset.UtcNow;
            scenario.Duration = scenario.EndTime.Value - scenario.StartTime;
            if (exception is not null) { scenario.ErrorMessage = exception.Message; scenario.ExceptionType = exception.GetType().FullName; scenario.StackTrace = exception.StackTrace; }
        }
    }

    public StepResult StartStep(string scenarioId, string keyword, string text)
    {
        var step = new StepResult { Keyword = keyword, Text = text, StartTime = DateTimeOffset.UtcNow };
        if (Configuration.Enabled && _scenarios.TryGetValue(scenarioId, out var scenario)) lock (scenario.SyncRoot) scenario.Steps.Add(step);
        return step;
    }

    public void EndStep(string scenarioId, string stepId, StepStatus status, Exception? exception)
    {
        if (!Configuration.Enabled) return;
        if (!_scenarios.TryGetValue(scenarioId, out var scenario)) return;
        lock (scenario.SyncRoot)
        {
            var step = scenario.Steps.FirstOrDefault(x => x.Id == stepId);
            if (step is null) return;
            step.Status = status;
            step.EndTime = DateTimeOffset.UtcNow;
            step.Duration = step.EndTime.Value - step.StartTime;
            if (exception is not null) { step.ErrorMessage = exception.Message; step.ExceptionType = exception.GetType().FullName; step.StackTrace = exception.StackTrace; }
        }
    }

    public void AddLog(string scenarioId, LogLevel level, string message, Exception? exception = null, bool formatted = false, string? stepId = null, string? jsonPayload = null)
        => AddLogCore(scenarioId, level, message, exception, formatted, stepId, jsonPayload, null);

    public void AddPayload(string scenarioId, LogLevel level, string message, string payload, string payloadFormat, string? stepId = null)
        => AddLogCore(scenarioId, level, message, null, false, stepId, payload, payloadFormat);

    private void AddLogCore(string scenarioId, LogLevel level, string message, Exception? exception, bool formatted, string? stepId, string? payload, string? payloadFormat)
    {
        if (!Configuration.Enabled || (stepId is not null && !Configuration.CaptureStepLogs)) return;
        var log = new ReportLog(DateTimeOffset.UtcNow, level, message, exception?.GetType().FullName, exception?.ToString(), formatted, payload)
        {
            PayloadFormat = payloadFormat
        };
        if (!_scenarios.TryGetValue(scenarioId, out var scenario)) return;
        lock (scenario.SyncRoot)
        {
            if (stepId is not null) { var step = scenario.Steps.FirstOrDefault(x => x.Id == stepId); if (step is not null) step.Logs.Add(log); return; }
            scenario.Logs.Add(log);
        }
    }

    public void AddAttachment(string scenarioId, string name, string contentType, string filePath, string? stepId = null)
    {
        if (!Configuration.Enabled || !Configuration.CaptureAttachments) return;
        var attachment = new ReportAttachment(name, contentType, filePath, DateTimeOffset.UtcNow);
        if (!_scenarios.TryGetValue(scenarioId, out var scenario)) return;
        lock (scenario.SyncRoot)
        {
            if (stepId is not null) { var step = scenario.Steps.FirstOrDefault(x => x.Id == stepId); step?.Attachments.Add(attachment); }
            else scenario.Attachments.Add(attachment);
        }
    }

    public ExecutionReport Snapshot()
    {
        Run.EndTime = DateTimeOffset.UtcNow;
        Run.ReportGeneratedTime = DateTimeOffset.UtcNow;
        Run.Duration = Run.EndTime.Value - Run.StartTime;
        return new ExecutionReport
        {
            Run = Run,
            Configuration = Configuration,
            Environment = Configuration.Environment,
            Features = _features.Values.OrderBy(x => x.StartTime).ToArray(),
            Scenarios = _scenarios.Values.OrderBy(x => x.StartTime).ToArray()
        };
    }
}
