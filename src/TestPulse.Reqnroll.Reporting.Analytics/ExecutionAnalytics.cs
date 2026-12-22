using TestPulse.Reqnroll.Reporting.Core.Models;

namespace TestPulse.Reqnroll.Reporting.Analytics;

public sealed record AnalyticsSummary(
    int Total,
    int Passed,
    int Failed,
    int Skipped,
    double PassPercentage,
    double FailurePercentage,
    TimeSpan AverageScenarioDuration,
    TimeSpan AverageStepDuration,
    int TotalFeatures,
    int TotalSteps);

public sealed record CategoryAnalytics(
    string Category,
    int Total,
    int Passed,
    int Failed,
    int Skipped,
    double PassPercentage,
    double FailurePercentage,
    TimeSpan AverageDuration);

public static class ExecutionAnalytics
{
    public static AnalyticsSummary Calculate(ExecutionReport report)
    {
        var scenarios = report.Scenarios.ToArray();
        var steps = scenarios.SelectMany(x => x.Steps).ToArray();
        var passed = scenarios.Count(x => x.Status == ScenarioStatus.Passed);
        var failed = scenarios.Count(x => x.Status == ScenarioStatus.Failed);
        var skipped = scenarios.Count(x => x.Status == ScenarioStatus.Skipped);
        var averageScenario = scenarios.Length == 0 ? TimeSpan.Zero :
            TimeSpan.FromTicks((long)scenarios.Average(x => (double)x.Duration.Ticks));
        var averageStep = steps.Length == 0 ? TimeSpan.Zero :
            TimeSpan.FromTicks((long)steps.Average(x => (double)x.Duration.Ticks));
        return new AnalyticsSummary(
            scenarios.Length,
            passed,
            failed,
            skipped,
            scenarios.Length == 0 ? 0 : passed * 100d / scenarios.Length,
            scenarios.Length == 0 ? 0 : failed * 100d / scenarios.Length,
            averageScenario,
            averageStep,
            report.Features.Count,
            steps.Length);
    }

    public static IReadOnlyCollection<CategoryAnalytics> ByCategory(ExecutionReport report)
    {
        var categories = report.Scenarios
            .SelectMany(x => x.Categories)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x)
            .ToArray();
        var result = new List<CategoryAnalytics>();
        foreach (var category in categories)
        {
            var scenarios = report.Scenarios.Where(x => x.Categories.Contains(category, StringComparer.OrdinalIgnoreCase)).ToArray();
            if (scenarios.Length == 0) continue;
            var passed = scenarios.Count(x => x.Status == ScenarioStatus.Passed);
            var failed = scenarios.Count(x => x.Status == ScenarioStatus.Failed);
            var skipped = scenarios.Count(x => x.Status == ScenarioStatus.Skipped);
            var average = TimeSpan.FromTicks((long)scenarios.Average(x => (double)x.Duration.Ticks));
            result.Add(new CategoryAnalytics(category, scenarios.Length, passed, failed, skipped,
                passed * 100d / scenarios.Length, failed * 100d / scenarios.Length, average));
        }
        return result;
    }
}
