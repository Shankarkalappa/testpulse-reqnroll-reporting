namespace TestPulse.Reqnroll.Reporting.MsTest.Adapters;

/// <summary>Marker adapter for MSTest consumers. Reqnroll lifecycle hooks are provided by TestPulse.Reqnroll.Reporting.</summary>
public sealed class MsTestReportingAdapter
{
    public string Runner => "MSTest";
}
