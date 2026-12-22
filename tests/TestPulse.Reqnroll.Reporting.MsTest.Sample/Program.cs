using TestPulse.Reqnroll.Reporting.Core.Models;
using TestPulse.Reqnroll.Reporting.Core.Services;
using TestPulse.Reqnroll.Reporting.Html;
using TestPulse.Reqnroll.Reporting;

var configuration = ReportingConfiguration.Create()
    .WithReportTitle("MSTest Login Report")
    .WithReportName("MSTest_Report.html")
    .WithOutputDirectory("TestResults/MSTest")
    .WithEnvironment("UAT")
    .WithBrowser("Edge")
    .WithBuildNumber(Environment.GetEnvironmentVariable("BUILD_NUMBER") ?? "local")
    .WithTheme(ReportTheme.Dark)
    .WithAnalytics(true);
configuration.Environment.BaseUrl = "https://uat.example.test";
configuration.Environment.DotNetVersion = ".NET 10";

var store = new ConcurrentReportStore(configuration);
store.StartFeature("Authentication", "Login scenarios", null, ["Smoke"]);

var passed = store.StartScenario("Authentication", "Valid login", null, ["Smoke", "UI"]);
var passedStep = store.StartStep(passed.Id, "Given", "a valid user exists");
store.EndStep(passed.Id, passedStep.Id, StepStatus.Passed, null);
store.AddLog(passed.Id, LogLevel.Pass, "Login completed");
store.EndScenario(passed.Id, ScenarioStatus.Passed, null);

var failed = store.StartScenario("Authentication", "Invalid password", null, ["Sanity", "UI"]);
var failedStep = store.StartStep(failed.Id, "Then", "the user receives an authentication error");
var exception = new UnauthorizedAccessException("Authentication failed");
store.EndStep(failed.Id, failedStep.Id, StepStatus.Failed, exception);
store.AddLog(failed.Id, LogLevel.Error, "Authentication validation failed", exception);
store.EndScenario(failed.Id, ScenarioStatus.Failed, exception);

store.EndFeature("Authentication");
var report = store.Snapshot();
await new HtmlReportWriter().WriteAsync(report);
await JsonReportWriter.WriteAsync(report);
Console.WriteLine("Generated TestResults/MSTest/MSTest_Report.html");
