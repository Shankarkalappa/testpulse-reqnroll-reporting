using Microsoft.Extensions.DependencyInjection;
using TestPulse.Reqnroll.Reporting.Core.Models;
using TestPulse.Reqnroll.Reporting.Core.Services;

namespace TestPulse.Reqnroll.Reporting.DependencyInjection;

public static class ReportingServiceCollectionExtensions
{
    public static IServiceCollection AddTestPulseReporting(this IServiceCollection services, ReportingConfiguration? configuration = null)
    {
        var config = configuration ?? ReportingConfiguration.Create();
        services.AddSingleton(config);
        services.AddSingleton<IReportStore>(new ConcurrentReportStore(config));
        return services;
    }
}
