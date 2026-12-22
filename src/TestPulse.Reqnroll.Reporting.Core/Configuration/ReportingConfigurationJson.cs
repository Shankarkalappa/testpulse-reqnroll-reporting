using System.Text.Json;
using System.Text.Json.Serialization;

namespace TestPulse.Reqnroll.Reporting.Core.Models;

public sealed class ReqnrollReportingJson
{
    public ReportingConfiguration ReqnrollReporting { get; set; } = ReportingConfiguration.Create();
}

public static class ReportingConfigurationJson
{
    public static ReportingConfiguration Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Reporting configuration file was not found.", path);
        using var stream = File.OpenRead(path);
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        options.Converters.Add(new JsonStringEnumConverter());
        var root = JsonSerializer.Deserialize<ReqnrollReportingJson>(stream, options)
            ?? throw new InvalidDataException("The reporting configuration JSON could not be deserialized.");
        return root.ReqnrollReporting;
    }

    public static ReportingConfiguration LoadAppSettings(string appSettingsPath = "appsettings.json")
        => Load(appSettingsPath);
}
