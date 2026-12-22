using TestPulse.Reqnroll.Reporting.Core.Models;
using TestPulse.Reqnroll.Reporting.Core.Services;

namespace TestPulse.Reqnroll.Reporting.ParallelTests;

public class ParallelReportTests
{
    [Fact]
    public async Task Captures500ConcurrentScenariosExactlyOnce()
    {
        var store = new ConcurrentReportStore();
        var scenarios = await Task.WhenAll(Enumerable.Range(0, 500).Select(async i =>
        {
            await Task.Yield();
            var scenario = store.StartScenario("ParallelFeature", $"Scenario {i}", null, ["Regression"]);
            var step = store.StartStep(scenario.Id, "Given", $"condition {i}");
            store.EndStep(scenario.Id, step.Id, StepStatus.Passed, null);
            store.EndScenario(scenario.Id, ScenarioStatus.Passed, null);
            return scenario.Id;
        }));

        var report = store.Snapshot();
        Assert.Equal(500, report.Scenarios.Count);
        Assert.Equal(500, scenarios.Distinct(StringComparer.Ordinal).Count());
        Assert.All(report.Scenarios, x => Assert.Equal(ScenarioStatus.Passed, x.Status));
    }
}
