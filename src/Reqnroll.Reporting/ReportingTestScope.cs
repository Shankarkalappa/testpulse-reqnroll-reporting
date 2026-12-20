using TestPulse.Reqnroll.Reporting.Core.Models;
using TestPulse.Reqnroll.Reporting.Core.Services;

namespace TestPulse.Reqnroll.Reporting;

/// <summary>Tracks one plain unit test in a report.</summary>
public sealed class ReportingTestScope : IDisposable
{
    private readonly IReportStore _store;
    private readonly ScenarioResult _scenario;
    private readonly string? _previousScenarioId;
    private readonly string? _previousStepId;
    private ScenarioStatus _status = ScenarioStatus.Passed;
    private Exception? _exception;
    private int _completed;

    internal ReportingTestScope(IReportStore store, ScenarioResult scenario, string? previousScenarioId, string? previousStepId)
    {
        _store = store;
        _scenario = scenario;
        _previousScenarioId = previousScenarioId;
        _previousStepId = previousStepId;
    }

    public void Fail(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        _status = ScenarioStatus.Failed;
        _exception = exception;
    }

    public void Skip() => _status = ScenarioStatus.Skipped;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _completed, 1) != 0) return;
        _store.EndScenario(_scenario.Id, _status, _exception);
        Reporting.RestoreScenario(_previousScenarioId, _previousStepId);
    }
}
