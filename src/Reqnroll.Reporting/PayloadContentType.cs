namespace TestPulse.Reqnroll.Reporting;

public enum PayloadContentType
{
    Auto,
    Json,
    Xml,
    Text
}

public static class ReportingContentTypes
{
    public const string Json = "application/json";
    public const string Xml = "application/xml";
    public const string Text = "text/plain";
}
