# Getting Started

Install `TestPulse.Reqnroll.Reporting`. It works with Reqnroll projects using NUnit, MSTest, xUnit, or TUnit; no runner-specific reporting package is required. Configure once before the test run.

```csharp
Reporting.Configure(ReportingConfiguration.Create()
    .WithReportTitle("SSR Regression Report")
    .WithReportName("SSR_Regression_Report.html")
    .WithOutputDirectory("TestResults/Reports")
    .WithOverwriteExistingReport(true)
    .WithEnvironment("QA")
    .WithBrowser("Chrome")
    .WithBuildNumber(Environment.GetEnvironmentVariable("BUILD_NUMBER")));
```

Reports are written after `AfterTestRun`; the HTML file is standalone and offline-safe, and the JSON report uses the same base name.

The report opens on an Overview with keyword search, status filters, and a `Features` tree. Feature folder metadata is used to nest folders; Collapse All keeps the `Features` root open so its top-level entries remain visible. Set `Environment.TestSuite` to show the project name above the tree (it defaults to the report title). Selecting a feature displays all its scenarios in the detail pane, separated by divider lines; selecting an individual scenario shows only that scenario. Opening a feature expands its nested scenario-outline groups and scenario titles; selecting an outline shows all its example scenarios in the detail pane. Drag the divider to resize the sidebar; keyboard users can focus it and use the arrow keys. Select a scenario to inspect its feature tags and description, Rule tags and title when present, scenario tags and title, steps, timing, logs, attachments, errors, and aligned, pipe-formatted Examples table. The top navigation provides Overview, Features, Scenarios, Analytics, and Properties; environment details are shown in Properties.

Each Scenario Outline Examples row is recorded as its own scenario execution, with the row values shown in an Examples table and substituted into the step text. This keeps status, timings, errors, and logs specific to each row. Use `MaskSensitiveValues` keyed by Examples column name to redact sensitive values from the report. Scenario card grouping in the Scenarios view can be disabled with `WithFeatureGrouping(false)`; the Overview tree always reflects the feature hierarchy.

Feature titles/descriptions/tags, Rule metadata, scenario titles/descriptions/tags, and executed step text/keywords are read from Reqnroll's runtime contexts. Step keywords use `StepInfo.StepInstance.Keyword` when available and fall back to the scenario block when needed. They are not hard-coded from step-definition method names. Configure their colors and the initial light/dark theme through `BrandingConfiguration`; readers can toggle the theme in the report.

## Configure and generate reports

Call `Reporting.Configure` once before the first scenario, typically from the startup hook you already use to initialize your driver. Put both setup tasks in that one hook; there is no need to create a separate reporting configuration hook. The package's built-in reporting hook captures scenarios and writes HTML and JSON automatically from `[AfterTestRun]`; do not configure separately for every scenario or call the writers manually for the standard integration.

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
            .WithReportName("report.html")
            .WithOutputDirectory("TestResults/Reports")
            .WithOverwriteExistingReport(true));
    }
}
```

The output directory is relative to the test process working directory unless an absolute path is configured. Publish that directory as a CI artifact.

## Plain unit tests

Plain test methods can add entries to the same report by opening a scope. Logs, payloads, and attachments written inside the scope are associated with that test. Mark failures explicitly when catching an exception. In a test project without a Reqnroll run, call `WriteReportAsync` once after all tests finish:

```csharp
using TestPulse.Reqnroll.Reporting;
using TestPulse.Reqnroll.Reporting.Core.Models;

Reporting.Configure(ReportingConfiguration.Create()
    .WithReportName("report.html")
    .WithOutputDirectory("TestResults/Reports"));

using (var test = Reporting.BeginTest("Valid login", suiteName: "Authentication", tags: ["Smoke"]))
{
    try
    {
        Reporting.LogInfo("Submitting valid credentials");
        Reporting.LogPayload("Response", responseBody, "application/json");
        // Run assertions here.
    }
    catch (Exception exception)
    {
        test.Fail(exception);
        throw;
    }
}

await Reporting.WriteReportAsync();
```

For mixed Reqnroll and plain tests in one Reqnroll test run, use `BeginTest` for plain test methods and let the built-in Reqnroll `AfterTestRun` hook write the combined report.

## Request and response payloads

Call these APIs from the step while the request/response body is available:

```csharp
Reporting.LogPayload("Request", requestBody, requestContentType);
Reporting.LogPayload("Response", responseBody, responseContentType);
Reporting.LogJson(requestObject);
Reporting.LogPayload("Plain response", textBody, "text/plain");
```

Object payloads are serialized as JSON. String payloads are detected as JSON or XML and pretty-printed; other strings are shown as text. An optional media type such as `application/problem+json`, `application/xml`, or `text/plain` disambiguates the format. The library does not intercept HTTP clients or discover network traffic by itself; the test or HTTP-client integration must pass the body to these methods.

Step keywords receive a fixed color palette based on the keyword: Given (blue), When (purple), Then (green), and And/But (muted). This is selected dynamically per step; custom colors are not currently configurable.

The generator is stress-tested with 5,000 scenarios and 15,000 simple steps. Full scenario details are emitted once as HTML templates and materialized when selected; the Scenarios view uses compact rows instead of duplicating all steps, logs, and attachments. This reduces initial layout work and report size. The test records .NET generation time and HTML size, but does not guarantee identical browser performance across machines. Large payloads, stack traces, and embedded screenshots can still make reports slow or large; keep evidence concise and test with your actual workload.
