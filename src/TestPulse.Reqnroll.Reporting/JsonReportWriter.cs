using System.Text.Json;
using TestPulse.Reqnroll.Reporting.Core.Models;

namespace TestPulse.Reqnroll.Reporting;

public static class JsonReportWriter
{
    public static async Task WriteAsync(ExecutionReport report, CancellationToken cancellationToken = default)
    {
        if (!report.Configuration.Enabled) return;
        var directory = Path.GetFullPath(report.Configuration.OutputDirectory);
        Directory.CreateDirectory(directory);
        var jsonName = Path.GetFileNameWithoutExtension(report.Configuration.ReportName) + ".json";
        var jsonPath = Path.Combine(directory, jsonName);
        var options = new JsonSerializerOptions { WriteIndented = true };
        await File.WriteAllTextAsync(jsonPath, JsonSerializer.Serialize(report, options), cancellationToken);
    }
}
