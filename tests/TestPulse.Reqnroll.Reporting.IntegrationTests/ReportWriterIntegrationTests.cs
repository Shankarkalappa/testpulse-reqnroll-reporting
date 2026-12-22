using TestPulse.Reqnroll.Reporting.Core.Models;
using TestPulse.Reqnroll.Reporting.Core.Services;

namespace TestPulse.Reqnroll.Reporting.IntegrationTests;

public class ReportWriterIntegrationTests
{
    [Fact]
    public void CapturesFailedScenarioAndStepInformation()
    {
        var store = new ConcurrentReportStore();
        store.StartFeature("Payment", "Payment feature", null, ["API"]);
        var scenario = store.StartScenario("Payment", "Gateway failure", null, ["API", "Regression"]);
        var step = store.StartStep(scenario.Id, "Then", "the status is successful");
        var exception = new InvalidOperationException("Expected 200");
        store.EndStep(scenario.Id, step.Id, StepStatus.Failed, exception);
        store.EndScenario(scenario.Id, ScenarioStatus.Failed, exception);

        var report = store.Snapshot();
        var failure = Assert.Single(report.Scenarios);
        Assert.Equal(ScenarioStatus.Failed, failure.Status);
        Assert.Contains("Expected 200", failure.ErrorMessage);
        Assert.Contains("Expected 200", Assert.Single(failure.Steps).ErrorMessage);
    }
}
