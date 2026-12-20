namespace TestPulse.Reqnroll.Reporting.NUnit.Adapters;

/// <summary>Marker adapter for NUnit consumers. Reqnroll lifecycle hooks are provided by TestPulse.Reqnroll.Reporting.</summary>
public sealed class NUnitReportingAdapter
{
    public string Runner => "NUnit";
}
