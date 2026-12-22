# TestPulse.Reqnroll.Reporting

Production-oriented standalone HTML and JSON reporting for Reqnroll BDD tests on .NET 10.

See the [release notes](CHANGELOG.md) for the 1.0.4 changes.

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
            .WithTheme(ReportTheme.Dark)
            .WithFont(ReportFont.SourceCodePro)
            .WithAnalytics(true));
    }
}
```

Set the application base URL in the same configuration before calling `Reporting.Configure`. It appears in the report's **Properties** tab under **Base URL**:

```csharp
var configuration = ReportingConfiguration.Create()
    .WithReportTitle("Automation Execution Report");
configuration.Environment.BaseUrl = "https://qa.example.test";
Reporting.Configure(configuration);
```

With `appsettings.json`, use `ReqnrollReporting.Environment.BaseUrl`. If `BaseUrl` is empty, the Properties tab uses `Environment.ApplicationUrl` instead.

Use **Print / Save PDF** in the report header to open the browser print dialog, then choose **Save as PDF**. The print view includes every report section and scenario detail, including collapsed step and exception details. This keeps PDF generation inside the browser and needs no PDF package or server process.

`ReportTheme` supports `Light` and `Dark`. `ReportFont` supports `SourceCodePro` (the default), `AptosNarrow`, `Aptos`, `SegoeUI`, and `Arial`. The chosen font is applied across the report, including examples and payloads.

Report branding and display options can be set through the public configuration model. Existing defaults preserve the current report layout:

```csharp
var configuration = ReportingConfiguration.Create()
    .WithReportTitle("Checkout regression")
    .WithReportSubtitle("Release candidate validation")
    .WithProjectName("Storefront")
    .WithExecutionName("Build 4821")
    .WithEnvironment("QA")
    .WithBuildNumber("4821")
    .WithTheme(ReportTheme.Dark)
    .WithFont(ReportFont.SourceCodePro)
    .WithFooterText("Internal quality report")
    .WithLogo("assets/company-logo.png");

configuration.Branding.DarkBackgroundColor = "#101827";
configuration.Branding.DarkSurfaceColor = "#1B2738";
configuration.Branding.DarkTextColor = "#F1F5F9";
configuration.Branding.StepBorderColor = "#3B4B61";
configuration.Branding.ScenarioBorderColor = "#40516A";
configuration.Branding.FailedColor = "#FB7185";
configuration.Branding.StepSpacingPx = 7;
configuration.Branding.ScenarioSpacingPx = 12;
configuration.ShowHeaderMetadata = true;
configuration.ShowFooter = true;
configuration.ShowStepTimestamps = false;
configuration.ShowLogs = true;
configuration.ShowAttachments = true;
configuration.WithReportSections(overview: true, features: true, scenarios: true, analytics: true, properties: true);
Reporting.Configure(configuration);
```

The header can show the title, subtitle, logo, company, project, execution name, environment, build number, and generated date. Set `ShowHeaderMetadata` or `ShowFooter` to hide those areas; `ShowOverview`, `ShowFeatures`, `ShowScenarios`, `EnableAnalytics`, and `ShowProperties` control report tabs. `BrandingConfiguration` exposes theme palettes, status colors, title colors, Gherkin keyword colors, font sizes, and step/scenario borders and spacing. `LogoPath` is embedded in the standalone HTML when the image exists.

For automatic Reqnroll hooks, place `reqnroll.json` at the root of the Reqnroll test project and list the package assembly as an external binding assembly. The `$schema` entry is optional and only enables editor hints; this is the minimal file:

```json
{
  "bindingAssemblies": [
    { "assembly": "TestPulse.Reqnroll.Reporting" }
  ]
}
```

The included Reqnroll hook automatically captures test-run, feature, scenario, step, and exception lifecycle events.

## Plain unit tests without Reqnroll

The same package can report ordinary NUnit, MSTest, xUnit, or TUnit tests. In a test project that does not run Reqnroll, configure reporting once in the runner's suite or assembly setup, wrap each test with `Reporting.BeginTest`, and call `Reporting.WriteReportAsync` once after the test run. No `reqnroll.json` is needed for this path.

```csharp
using NUnit.Framework;
using TestPulse.Reqnroll.Reporting;
using TestPulse.Reqnroll.Reporting.Core.Models;

[SetUpFixture]
public sealed class ReportingLifecycle
{
    [OneTimeSetUp]
    public void Start() => Reporting.Configure(ReportingConfiguration.Create()
        .WithReportTitle("Checkout unit test report")
        .WithOutputDirectory("TestResults/UnitTests"));

    [OneTimeTearDown]
    public Task Finish() => Reporting.WriteReportAsync();
}

[TestFixture]
public sealed class CheckoutTests
{
    [Test]
    public void Calculates_total()
    {
        using var report = Reporting.BeginTest("Calculates total", suiteName: "Checkout", tags: ["Unit"]);
        try
        {
            Reporting.LogInfo("Calculating two item prices");
            var total = 12.50m + 8.25m;
            Assert.That(total, Is.EqualTo(20.75m));
            Reporting.LogPass("Total matched");
        }
        catch (Exception exception)
        {
            report.Fail(exception);
            throw;
        }
    }
}
```

For a project containing both Reqnroll scenarios and plain tests, configure once in the Reqnroll `[BeforeTestRun]` hook. Use `Reporting.BeginTest` in ordinary tests and let the reporting `[AfterTestRun]` hook write the combined report; do not call `WriteReportAsync` separately in that mixed setup. See [Getting Started](docs/GettingStarted.md) for both lifecycle patterns.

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
