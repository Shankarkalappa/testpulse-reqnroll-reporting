using TestPulse.Reqnroll.Reporting.Core.Models;

namespace TestPulse.Reqnroll.Reporting.Core.Services;

/// <summary>Combines reports produced by independent test processes into one report.</summary>
public static class ExecutionReportAggregator
{
    public static ExecutionReport Aggregate(IEnumerable<ExecutionReport> reports)
    {
        ArgumentNullException.ThrowIfNull(reports);
        var inputs = reports.ToArray();
        if (inputs.Length == 0) throw new ArgumentException("At least one report is required.", nameof(reports));
        if (inputs.Any(report => report is null)) throw new ArgumentException("Reports cannot contain null entries.", nameof(reports));

        var configuration = inputs[0].Configuration;
        var features = inputs.SelectMany(report => report.Features)
            .GroupBy(feature => feature.Title, StringComparer.Ordinal)
            .Select(group => new FeatureResult
            {
                Title = group.Key,
                Description = group.Select(x => x.Description).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)),
                FilePath = group.Select(x => x.FilePath).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)),
                StartTime = group.Min(x => x.StartTime),
                EndTime = group.Where(x => x.EndTime.HasValue).Select(x => x.EndTime).Max(),
                Duration = group.Aggregate(TimeSpan.Zero, (total, feature) => total + feature.Duration)
            }).ToArray();
        foreach (var (feature, group) in features.Zip(inputs.SelectMany(x => x.Features).GroupBy(x => x.Title, StringComparer.Ordinal)))
            feature.Tags.AddRange(group.SelectMany(x => x.Tags).Distinct(StringComparer.Ordinal));

        var scenarios = inputs.SelectMany(report => report.Scenarios).ToArray();
        if (scenarios.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != scenarios.Length)
            throw new InvalidOperationException("Input reports contain duplicate scenario IDs. Re-run workers with unique report data before aggregation.");

        var start = inputs.Min(x => x.Run.StartTime);
        var end = inputs.Where(x => x.Run.EndTime.HasValue).Select(x => x.Run.EndTime).Max();
        var generated = DateTimeOffset.UtcNow;
        return new ExecutionReport
        {
            Configuration = configuration,
            Environment = configuration.Environment,
            Features = features,
            Scenarios = scenarios,
            Run = new RunMetadata { EndTime = end, ReportGeneratedTime = generated, Duration = (end ?? generated) - start }
        };
    }
}
