namespace TestPulse.Reqnroll.Reporting.Core.Models;

public sealed class ExecutionReport
{
    public required RunMetadata Run { get; init; }
    public required ReportingConfiguration Configuration { get; init; }
    public required EnvironmentConfiguration Environment { get; init; }
    public required IReadOnlyCollection<FeatureResult> Features { get; init; }
    public required IReadOnlyCollection<ScenarioResult> Scenarios { get; init; }
}
