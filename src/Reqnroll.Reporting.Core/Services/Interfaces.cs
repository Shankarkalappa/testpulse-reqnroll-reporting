using TestPulse.Reqnroll.Reporting.Core.Models;

namespace TestPulse.Reqnroll.Reporting.Core.Services;

public interface IReportStore
{
    ReportingConfiguration Configuration { get; }
    RunMetadata Run { get; }
    void StartFeature(string title, string? description, string? filePath, IEnumerable<string>? tags);
    void EndFeature(string title);
    ScenarioResult StartScenario(string featureName, string title, string? description, IEnumerable<string>? tags, string? outlineName = null, string? exampleRow = null, IEnumerable<KeyValuePair<string, string>>? exampleValues = null);
    void EndScenario(string scenarioId, ScenarioStatus status, Exception? exception);
    StepResult StartStep(string scenarioId, string keyword, string text);
    void EndStep(string scenarioId, string stepId, StepStatus status, Exception? exception);
    void AddLog(string scenarioId, LogLevel level, string message, Exception? exception = null, bool formatted = false, string? stepId = null, string? jsonPayload = null);
    void AddPayload(string scenarioId, LogLevel level, string message, string payload, string payloadFormat, string? stepId = null)
        => AddLog(scenarioId, level, message, stepId: stepId, jsonPayload: payload);
    void AddAttachment(string scenarioId, string name, string contentType, string filePath, string? stepId = null);
    ExecutionReport Snapshot();
}

public interface IReportWriter
{
    Task WriteAsync(ExecutionReport report, CancellationToken cancellationToken = default);
}
