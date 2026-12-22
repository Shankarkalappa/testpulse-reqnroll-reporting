using TestPulse.Reqnroll.Reporting.Core.Models;
using TestPulse.Reqnroll.Reporting.Core.Services;
using TestPulse.Reqnroll.Reporting.Html;
using System.Text.Json;

namespace TestPulse.Reqnroll.Reporting;

/// <summary>Provides the minimal reporting API for bindings and hooks.</summary>
public static class Reporting
{
    private static IReportStore _defaultStore = new ConcurrentReportStore();
    private static readonly AsyncLocal<IReportStore?> StoreScope = new();
    private static readonly AsyncLocal<string?> ScenarioScope = new();
    private static readonly AsyncLocal<string?> StepScope = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    internal static IReportStore Store => StoreScope.Value ?? _defaultStore;
    internal static void SetStore(IReportStore store)
    {
        _defaultStore = store;
        StoreScope.Value = store;
    }
    internal static void SetScenario(string scenarioId) => ScenarioScope.Value = scenarioId;
    internal static void SetStep(string stepId) => StepScope.Value = stepId;
    internal static void ClearStep() => StepScope.Value = null;
    internal static void ClearScenario()
    {
        ScenarioScope.Value = null;
        StepScope.Value = null;
    }
    internal static void RestoreScenario(string? scenarioId, string? stepId)
    {
        ScenarioScope.Value = scenarioId;
        StepScope.Value = stepId;
    }
    internal static string? CurrentScenarioId => ScenarioScope.Value;

    public static void Configure(ReportingConfiguration configuration) => SetStore(new ConcurrentReportStore(configuration));

    /// <summary>Starts a plain unit test entry in the report. Dispose the returned scope when the test ends.</summary>
    public static ReportingTestScope BeginTest(string testName, string? suiteName = null, IEnumerable<string>? tags = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(testName);
        var store = Store;
        var featureName = string.IsNullOrWhiteSpace(suiteName) ? "Unit Tests" : suiteName;
        store.StartFeature(featureName, null, null, tags);
        var scenario = store.StartScenario(featureName, testName, null, tags);
        var previousScenarioId = ScenarioScope.Value;
        var previousStepId = StepScope.Value;
        SetScenario(scenario.Id);
        return new ReportingTestScope(store, scenario, previousScenarioId, previousStepId);
    }

    /// <summary>Writes the current report. Call this after a plain test run that has no Reqnroll AfterTestRun hook.</summary>
    public static async Task WriteReportAsync(CancellationToken cancellationToken = default)
    {
        var store = Store;
        if (!store.Configuration.Enabled) return;
        var report = store.Snapshot();
        if (store.Configuration.GenerateHtml)
            await new HtmlReportWriter().WriteAsync(report, cancellationToken);
        if (store.Configuration.GenerateJson)
            await JsonReportWriter.WriteAsync(report, cancellationToken);
    }

    public static void LogInfo(string message) => AddLog(LogLevel.Info, message);
    public static void LogPass(string message) => AddLog(LogLevel.Pass, message);
    public static void LogWarning(string message) => AddLog(LogLevel.Warning, message);
    public static void LogError(string message) => AddLog(LogLevel.Error, message);
    public static void LogFail(string message) => AddLog(LogLevel.Fail, message);
    public static void LogException(Exception exception) => AddLog(LogLevel.Error, exception.Message, exception);
    public static void LogJson(object? value)
    {
        string payload;
        if (value is string json)
        {
            using var document = JsonDocument.Parse(json);
            payload = JsonSerializer.Serialize(document.RootElement, JsonOptions);
        }
        else
        {
            payload = JsonSerializer.Serialize(value, JsonOptions);
        }
        AddJsonLog("JSON payload", payload);
    }
    public static void LogJson(string title, object? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        AddJsonLog(title, JsonSerializer.Serialize(value, JsonOptions));
    }
    public static void LogJson(string title, string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(json);
        using var document = JsonDocument.Parse(json);
        AddJsonLog(title, JsonSerializer.Serialize(document.RootElement, JsonOptions));
    }
    public static void LogPayload(string title, object? payload, string? contentType = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var formatted = PayloadFormatter.Format(payload, contentType);
        if (ScenarioScope.Value is not null)
            Store.AddPayload(ScenarioScope.Value, LogLevel.Info, $"{title} ({formatted.Format})", formatted.Content, formatted.Format, StepScope.Value);
    }
    public static void LogPayload(object? payload) => LogPayload("Payload", payload);
    public static void LogPayload(object? payload, PayloadContentType contentType) =>
        LogPayload("Payload", payload, GetContentType(contentType));
    public static void LogPayload(string title, object? payload, PayloadContentType contentType) =>
        LogPayload(title, payload, GetContentType(contentType));
    public static void LogFormatted(LogLevel level, string message)
    {
        if (!Store.Configuration.EnableFormattedLogMessages)
            throw new InvalidOperationException("Formatted log messages are disabled. Enable EnableFormattedLogMessages in the reporting configuration.");
        AddLog(level, message, formatted: true);
    }
    public static void AddScreenshot(string filePath)
    {
        if (Store.Configuration.CaptureScreenshots)
            AddAttachment(Path.GetFileName(filePath), "image/png", filePath);
    }
    public static void AddAttachment(string fileName, string contentType) => AddAttachment(fileName, contentType, fileName);
    public static void AddAttachment(string fileName, string contentType, string filePath) =>
        AddAttachmentToCurrentStep(fileName, contentType, filePath);

    private static void AddLog(LogLevel level, string message, Exception? exception = null, bool formatted = false, string? jsonPayload = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (ScenarioScope.Value is not null)
            Store.AddLog(ScenarioScope.Value, level, message, exception, formatted, StepScope.Value, jsonPayload);
    }

    private static void AddJsonLog(string title, string payload)
    {
        if (ScenarioScope.Value is not null)
            Store.AddPayload(ScenarioScope.Value, LogLevel.Info, title, payload, "JSON", StepScope.Value);
    }

    private static void AddAttachmentToCurrentStep(string name, string contentType, string filePath)
    {
        if (ScenarioScope.Value is not null)
            Store.AddAttachment(ScenarioScope.Value, name, contentType, filePath, StepScope.Value);
    }

    private static string? GetContentType(PayloadContentType contentType) => contentType switch
    {
        PayloadContentType.Auto => null,
        PayloadContentType.Json => ReportingContentTypes.Json,
        PayloadContentType.Xml => ReportingContentTypes.Xml,
        PayloadContentType.Text => ReportingContentTypes.Text,
        _ => throw new ArgumentOutOfRangeException(nameof(contentType), contentType, "Unsupported payload content type.")
    };
}
