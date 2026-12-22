using TestPulse.Reqnroll.Reporting.Core.Models;
using TestPulse.Reqnroll.Reporting.Core.Services;

namespace TestPulse.Reqnroll.Reporting.Html;

public sealed class HtmlReportWriter : IReportWriter
{
    public async Task WriteAsync(ExecutionReport report, CancellationToken cancellationToken = default)
    {
        if (!report.Configuration.Enabled) return;
        var output = ResolveOutputPath(report.Configuration);
        Directory.CreateDirectory(output.DirectoryName!);
        var html = new HtmlReportGenerator().Generate(report);
        await File.WriteAllTextAsync(output.FullName, html, cancellationToken);
    }

    public static string ResolveReportName(ReportingConfiguration configuration)
    {
        var fullOutputDirectory = Path.GetFullPath(configuration.OutputDirectory);
        var reportName = string.IsNullOrWhiteSpace(configuration.ReportName) ? "index.html" : configuration.ReportName;
        var safeName = Path.GetFileName(reportName);
        if (!configuration.OverwriteExistingReport)
        {
            var path = Path.Combine(fullOutputDirectory, safeName);
            if (File.Exists(path))
                safeName = Path.GetFileNameWithoutExtension(safeName) + "_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss") + Path.GetExtension(safeName);
        }
        return Path.Combine(fullOutputDirectory, safeName);
    }

    private static FileInfo ResolveOutputPath(ReportingConfiguration configuration) => new(ResolveReportName(configuration));
}
