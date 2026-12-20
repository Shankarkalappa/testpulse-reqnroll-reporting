# TestPulse.Reqnroll.Reporting

Production-oriented standalone HTML and JSON reporting for Reqnroll BDD tests on .NET 10.

## Installation

```powershell
dotnet add package TestPulse.Reqnroll.Reporting
# NUnit
dotnet add package TestPulse.Reqnroll.Reporting.NUnit
# MSTest
dotnet add package TestPulse.Reqnroll.Reporting.MsTest
```

## Minimal setup

Configure the shared reporting store in test assembly startup:

```csharp
using TestPulse.Reqnroll.Reporting;
using TestPulse.Reqnroll.Reporting.Core.Models;

Reporting.Configure(ReportingConfiguration.Create()
    .WithReportTitle("Automation Execution Report")
    .WithReportName("report.html")
    .WithOutputDirectory("TestResults/BDDReport")
    .WithOverwriteExistingReport(true)
    .WithEnvironment("QA")
    .WithTheme("Dark")
    .WithAnalytics(true));
```

The included Reqnroll hook automatically captures test-run, feature, scenario, step, and exception lifecycle events.

```csharp
Reporting.LogInfo("Navigated to login");
Reporting.LogPass("Login successful");
Reporting.AddScreenshot("login-failure.png");
Reporting.AddAttachment("request.json", "application/json");
```

### Formatted log messages and sharing

The report is a self-contained HTML file with inline CSS/JavaScript and can be emailed as an attachment. Use the `Share by email` link to open a prefilled email draft; email clients do not allow a report to attach itself automatically. Open the attachment in a browser for interactive tabs and expandable exceptions. Attachments are embedded by default up to `MaxEmbeddedAttachmentBytes`.

Formatted fragments are opt-in. When enabled, `Reporting.LogFormatted` recognizes `**bold**`, `*italic*`, and `[color=#RRGGBB]colored text[/color]`; all other content is HTML-escaped:

```csharp
var configuration = ReportingConfiguration.Create()
    .WithFormattedLogMessages(true)
    .WithEmailShareLink(true);

Reporting.LogFormatted(LogLevel.Info, "Payment **approved**; [color=#16a34a]confirmed[/color]");
```
