# TestPulse.Reqnroll.Reporting

Production-oriented standalone HTML and JSON reporting for Reqnroll BDD tests on .NET 10.

## Installation

```powershell
dotnet add package TestPulse.Reqnroll.Reporting
```

The same reporting package works with Reqnroll projects using NUnit, MSTest, xUnit, or TUnit. Your test project still needs its normal Reqnroll runner and framework packages; no separate reporting adapter package is needed.

## Minimal setup

Add the reporting configuration to the startup hook you already use for your test setup. If that hook initializes the WebDriver, configure reporting there too; you do not need a second hook class. The package's built-in reporting hook captures scenarios and writes the report when the run finishes.

```csharp
using Reqnroll;
using TestPulse.Reqnroll.Reporting;
using TestPulse.Reqnroll.Reporting.Core.Models;

[Binding]
public sealed class TestHooks
{
    [BeforeTestRun]
    public static void Initialize()
    {
        // Keep your existing driver initialization here.
        Reporting.Configure(ReportingConfiguration.Create()
            .WithReportTitle("Automation Execution Report")
            .WithReportName("report.html")
            .WithOutputDirectory("TestResults/BDDReport")
            .WithOverwriteExistingReport(true)
            .WithEnvironment("QA")
            .WithTheme("Dark")
            .WithAnalytics(true));
    }
}
```

The included Reqnroll hook automatically captures test-run, feature, scenario, step, and exception lifecycle events.

```csharp
Reporting.LogInfo("Navigated to login");
Reporting.LogPass("Login successful");
Reporting.AddScreenshot("login-failure.png");
Reporting.LogWarning("");
Reporting.LogFail("");
Reporting.LogJson("jsonPayload");
Reporting.AddAttachment("request.json", "application/json");
```

### Formatted log messages and sharing

The report is a self-contained HTML file with inline CSS/JavaScript and can be emailed as an attachment. Use the `Share by email` link to open a prefilled email draft; email clients do not allow a report to attach itself automatically. Open the attachment in a browser for interactive tabs and expandable exceptions. Attachments are embedded by default up to `MaxEmbeddedAttachmentBytes`.

Formatted fragments are opt-in. When enabled, `Reporting.LogFormatted` recognizes `**bold**`, `*italic*`, and `[color=#RRGGBB]colored text[/color]`; all other content is HTML-escaped:

```csharp
var configuration = ReportingConfiguration.Create()
    .WithFormattedLogMessages(true)
    .WithEmailShareLink(true);
    configuration.GenerateJson = false;
    Reporting.Configure(configuration);
Reporting.LogFormatted(LogLevel.Info, "Payment **approved**; [color=#16a34a]confirmed[/color]");
```
