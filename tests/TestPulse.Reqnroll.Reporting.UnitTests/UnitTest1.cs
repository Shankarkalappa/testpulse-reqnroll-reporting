using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TestPulse.Reqnroll.Reporting.Core.Models;
using TestPulse.Reqnroll.Reporting.Core.Services;
using TestPulse.Reqnroll.Reporting.Html;
using Xunit.Abstractions;

namespace TestPulse.Reqnroll.Reporting.UnitTests;

public class ReportingTests
{
    private readonly ITestOutputHelper _output;

    public ReportingTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void ConcurrentStoreCapturesAndIsolatesScenarios()
    {
        var store = new ConcurrentReportStore();
        var first = store.StartScenario("Feature", "First", null, ["Smoke"]);
        var second = store.StartScenario("Feature", "Second", null, ["Regression"]);

        var firstStep = store.StartStep(first.Id, "Given", "a condition");
        store.StartStep(second.Id, "Then", "a result");
        store.AddLog(first.Id, LogLevel.Info, "first-only", stepId: firstStep.Id);
        store.AddLog(second.Id, LogLevel.Warning, "second-only");
        store.EndScenario(first.Id, ScenarioStatus.Passed, null);
        store.EndScenario(second.Id, ScenarioStatus.Failed, new InvalidOperationException("failure"));

        var report = store.Snapshot();
        Assert.Equal(2, report.Scenarios.Count);
        Assert.Contains(report.Scenarios, x => x.Id == first.Id && x.Steps.Single().Logs.Single().Message == "first-only");
        Assert.Contains(report.Scenarios, x => x.Id == second.Id && x.Status == ScenarioStatus.Failed);
    }

    [Fact]
    public void AggregatorCombinesWorkerReportsAndMergesFeatures()
    {
        var firstStore = new ConcurrentReportStore();
        firstStore.StartFeature("Shared feature", "feature description", null, ["Smoke"]);
        var firstScenario = firstStore.StartScenario("Shared feature", "Worker one", null, ["Smoke"]);
        firstStore.EndScenario(firstScenario.Id, ScenarioStatus.Passed, null);
        var secondStore = new ConcurrentReportStore();
        secondStore.StartFeature("Shared feature", "feature description", null, ["Regression"]);
        var secondScenario = secondStore.StartScenario("Shared feature", "Worker two", null, ["Regression"]);
        secondStore.EndScenario(secondScenario.Id, ScenarioStatus.Failed, new InvalidOperationException("failed"));

        var combined = ExecutionReportAggregator.Aggregate([firstStore.Snapshot(), secondStore.Snapshot()]);

        Assert.Single(combined.Features);
        Assert.Equal(new[] { "Regression", "Smoke" }, combined.Features.Single().Tags.Order());
        Assert.Equal(new[] { "Worker one", "Worker two" }, combined.Scenarios.Select(x => x.Title).Order());
        Assert.Equal(ScenarioStatus.Failed, combined.Scenarios.Single(x => x.Title == "Worker two").Status);
    }

    [Fact]
    public async Task PlainUnitTestScopeWritesReportWithoutReqnrollHooks()
    {
        var outputDirectory = Path.Combine(Path.GetTempPath(), $"TestPulse-plain-tests-{Guid.NewGuid():N}");
        var configuration = ReportingConfiguration.Create()
            .WithReportName("plain-tests.html")
            .WithOutputDirectory(outputDirectory)
            .WithEmailShareLink(false);
        try
        {
            Reporting.Configure(configuration);
            using (var test = Reporting.BeginTest("Calculates checkout total", suiteName: "Checkout unit tests", tags: ["Unit", "Checkout"]))
            {
                Reporting.LogInfo("Calculating the total for two items");
                Reporting.LogPayload("Calculation response", new { subtotal = 25.00m, total = 27.00m });
                test.Fail(new InvalidOperationException("Expected total 26.00 but received 27.00."));
            }

            await Reporting.WriteReportAsync();

            var html = await File.ReadAllTextAsync(Path.Combine(outputDirectory, "plain-tests.html"));
            Assert.Contains("Calculates checkout total", html);
            Assert.Contains("Expected total 26.00 but received 27.00.", html);
            Assert.True(File.Exists(Path.Combine(outputDirectory, "plain-tests.json")));
        }
        finally
        {
            Reporting.Configure(ReportingConfiguration.Create());
            if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, recursive: true);
        }
    }

    [Fact]
    public void LogPayloadDetectsJsonXmlAndPlainTextForCurrentStep()
    {
        Reporting.Configure(ReportingConfiguration.Create());
        var store = Reporting.Store;
        store.StartFeature("Payloads", null, null, null);
        var scenario = store.StartScenario("Payloads", "Payload formats", null, null);
        var step = store.StartStep(scenario.Id, "When", "the API is called");
        Reporting.SetScenario(scenario.Id);
        Reporting.SetStep(step.Id);

        try
        {
            Reporting.LogJson(new { orderId = 42 });
            Reporting.LogPayload("Response", """<response><status>ok</status></response>""");
            Reporting.LogJson("""{"success":true}""");
            Reporting.LogPayload("Explicit XML", """<reply><accepted>true</accepted></reply>""", "application/xml; charset=utf-8");
            Reporting.LogPayload("Plain response", "accepted", "text/plain");
        }
        finally
        {
            Reporting.ClearScenario();
        }

        store.EndStep(scenario.Id, step.Id, StepStatus.Passed, null);
        store.EndScenario(scenario.Id, ScenarioStatus.Passed, null);
        var report = store.Snapshot();
        Assert.Equal(new[] { "JSON", "XML", "JSON", "XML", "Text" }, report.Scenarios.Single().Steps.Single().Logs.Select(log => log.PayloadFormat));
        var html = new HtmlReportGenerator().Generate(report);
        var details = RenderedScenarioDetails(html);

        Assert.Contains("<strong>JSON payload</strong>", details);
        Assert.Contains("data-payload-format=\"JSON\"", details);
        Assert.Contains("<span class=\"json-key\">&quot;orderId&quot;</span>: <span class=\"json-number\">42</span>", details);
        Assert.Contains("<strong>Response (XML)</strong>", details);
        Assert.Contains("data-payload-format=\"XML\"", details);
        Assert.Contains("<span class=\"xml-tag\">&lt;response&gt;</span>", details);
        Assert.Contains("<span class=\"json-key\">&quot;success&quot;</span>: <span class=\"json-boolean\">true</span>", details);
        Assert.Contains("<strong>Explicit XML (XML)</strong>", details);
        Assert.Contains("<strong>Plain response (Text)</strong>", details);
        Assert.Contains("<pre><code>accepted</code></pre>", details);
    }

    [Fact]
    public void HtmlGeneratorHandlesFiveThousandScenariosWithoutDuplicatingDetails()
    {
        var store = new ConcurrentReportStore();
        store.StartFeature("Load test", null, null, null);
        for (var index = 0; index < 5_000; index++)
        {
            var scenario = store.StartScenario("Load test", $"Scenario {index}", "Generated load-test scenario", ["Regression"]);
            foreach (var (keyword, text) in new[]
                     {
                         ("Given", "a generated precondition"),
                         ("When", "the generated action runs"),
                         ("Then", "the generated result is recorded")
                     })
            {
                var step = store.StartStep(scenario.Id, keyword, text);
                store.EndStep(scenario.Id, step.Id, StepStatus.Passed, null);
            }
            store.EndScenario(scenario.Id, ScenarioStatus.Passed, null);
        }

        var stopwatch = Stopwatch.StartNew();
        var html = new HtmlReportGenerator().Generate(store.Snapshot());
        stopwatch.Stop();

        Assert.Equal(5_000, Count(html, "<script class=\"scenario-detail-data\""));
        Assert.Equal(5_000, Count(html, "class=\"scenario-card\""));
        var details = RenderedScenarioDetails(html);
        Assert.Equal(5_000, Count(details, "class=\"scenario-detail\""));
        Assert.Equal(15_000, Count(details, "class=\"step-block Passed\""));
        Assert.Contains("Scenario 4999", html);
        _output.WriteLine("Generated 5,000 scenarios and 15,000 steps in {0:N0} ms ({1:N1} MiB HTML).",
            stopwatch.Elapsed.TotalMilliseconds, Encoding.UTF8.GetByteCount(html) / (1024d * 1024d));
    }

    [Fact]
    public void HtmlGeneratorAppliesConfiguredThemeTitleAndGherkinStyles()
    {
        var configuration = ReportingConfiguration.Create().WithTheme(ReportTheme.Dark);
        configuration.Branding.ReportTitleBackgroundColor = "#123456";
        configuration.Branding.ReportTitleTextColor = "#FFFFFF";
        configuration.Branding.GivenColor = "#ABCDEF";
        configuration.Branding.BaseFontSizePx = 16;
        configuration.Branding.ReportTitleFontSizePx = 26;
        var store = new ConcurrentReportStore(configuration);
        store.StartFeature("Runtime feature", "Runtime feature description", null, ["FeatureTag"]);
        var scenario = store.StartScenario("Runtime feature", "Runtime scenario", null, ["ScenarioTag"]);
        var step = store.StartStep(scenario.Id, "But", "runtime Gherkin step");
        store.EndStep(scenario.Id, step.Id, StepStatus.Passed, null);
        store.EndScenario(scenario.Id, ScenarioStatus.Passed, null);

        var html = new HtmlReportGenerator().Generate(store.Snapshot());
        var details = RenderedScenarioDetails(html);

        Assert.Contains("<body data-theme=\"dark\">", html);
        Assert.Contains("--report-title-background:#123456", html);
        Assert.Contains("--report-title-color:#FFFFFF", html);
        Assert.Contains("--report-font-size:16px", html);
        Assert.Contains("--report-title-font-size:26px", html);
        Assert.Contains("--gherkin-given:#ABCDEF", html);
        Assert.Contains("onclick=\"toggleTheme()\"", html);
        Assert.Contains("Runtime feature", html);
        Assert.Contains("Runtime scenario", html);
        Assert.Contains("@FeatureTag", html);
        Assert.Contains("@ScenarioTag", html);
        Assert.Contains("<span class=\"step-keyword gherkin-and\">But</span>", details);
    }

    [Fact]
    public void HtmlGeneratorCreatesLivingDocStyleSectionsAndCustomTitle()
    {
        var store = new ConcurrentReportStore(ReportingConfiguration.Create()
            .WithReportTitle("Payment Gateway Report"));
        store.StartFeature("Checkout", null, null, null);
        var scenario = store.StartScenario("Checkout", "Successful payment", null, ["Smoke"]);
        var step = store.StartStep(scenario.Id, "Given", "a configured gateway");
        store.EndStep(scenario.Id, step.Id, StepStatus.Passed, null);
        store.EndScenario(scenario.Id, ScenarioStatus.Passed, null);

        var html = new HtmlReportGenerator().Generate(store.Snapshot());

        Assert.Contains("Payment Gateway Report", html);
        Assert.Equal(5, Count(html, "<button class=\"report-tab"));
        Assert.Contains("id=\"view-overview\"", html);
        Assert.Contains("id=\"featureTree\"", html);
        Assert.DoesNotMatch("</div>\\s*</div>\\s*</aside>", html);
        Assert.True(html.IndexOf("<div class=\"sidebar-resizer\"", StringComparison.Ordinal)
                    < html.IndexOf("<section class=\"overview-detail\"", StringComparison.Ordinal));
        Assert.Contains("class=\"tree-root\" open", html);
        Assert.Contains(">Features</span>", html);
        Assert.Contains("id=\"view-features\"", html);
        Assert.Contains("id=\"view-scenarios\"", html);
        Assert.Contains("id=\"view-analytics\"", html);
        Assert.Contains("id=\"view-properties\"", html);
        Assert.DoesNotContain("id=\"view-steps\"", html);
        Assert.DoesNotContain("id=\"view-failures\"", html);
        Assert.Contains("function selectScenario(id)", html);
        Assert.Contains("function selectOutline(id)", html);
        Assert.Contains("function startSidebarResize(event)", html);
        Assert.Contains("function resizeSidebarByKeyboard(event)", html);
        Assert.Contains("role=\"separator\" tabindex=\"0\"", html);
        Assert.DoesNotContain("function toggleSidebar()", html);
        Assert.Contains("<symbol id=\"status-passed\"", html);
        Assert.Contains("<symbol id=\"status-failed\"", html);
        Assert.Contains("<symbol id=\"icon-search\"", html);
        Assert.Contains("id=\"statusFilterIcon\"", html);
        Assert.Contains("function updateStatusFilterIcon()", html);
        Assert.Contains("<span class=\"status-pill Passed\" role=\"img\" aria-label=\"Passed\" title=\"Passed\"><svg class=\"ui-icon\"", html);
        Assert.Contains(".summary-card:hover", html);
        Assert.Contains("metric-passed", html);
        Assert.Contains("metric-failed", html);
        Assert.DoesNotContain("report.html2", html);
    }

    [Fact]
    public void OverviewTreeMatchesLivingDocControlsAndUsesFeatureFolderHierarchy()
    {
        var configuration = ReportingConfiguration.Create();
        configuration.Environment.TestSuite = "Shop.Web.API.Tests";
        var store = new ConcurrentReportStore(configuration);
        store.StartFeature("Notifications", null, @"E:\Shop\Features\Products\Notifications", null);
        var scenario = store.StartScenario("Notifications", "Orders", null, null);
        store.EndScenario(scenario.Id, ScenarioStatus.Passed, null);

        var html = new HtmlReportGenerator().Generate(store.Snapshot());

        Assert.Contains("tree-project-name\">Shop.Web.API.Tests</span>", html);
        Assert.Contains("aria-label=\"Expand all features\"", html);
        Assert.Contains("aria-label=\"Collapse all features\"", html);
        Assert.Contains("function setTreeExpansion(expanded)", html);
        Assert.Contains("group.open=expanded||group.classList.contains('tree-root')", html);
        Assert.Contains("tree-folder-name\">Products</span>", html);
        Assert.Equal(1, Count(html, ">Notifications</span>"));
        Assert.Contains("tree-scenario-title\">Orders</span>", html);
        Assert.Contains("data-tree-status=\"Passed\"", html);
        Assert.Contains("data-tree-status=\"Other\"", html);
        Assert.DoesNotContain("data-tree-status=\"\"", html);
    }

    [Fact]
    public void HtmlUsesExpandableStepExceptionsAndDisplaysStepTimes()
    {
        var store = new ConcurrentReportStore();
        store.StartFeature("Checkout", null, null, null);
        var scenario = store.StartScenario("Checkout", "Declined payment", null, null);
        var exception = new InvalidOperationException("Gateway timed out");
        var step = store.StartStep(scenario.Id, "When", "the gateway receives a payment");
        store.EndStep(scenario.Id, step.Id, StepStatus.Failed, exception);
        store.EndScenario(scenario.Id, ScenarioStatus.Failed, exception);

        var html = new HtmlReportGenerator().Generate(store.Snapshot());
        var details = RenderedScenarioDetails(html);

        Assert.Contains("<details class=\"step-block Failed\"", details);
        Assert.Contains("<summary class=\"step-topline\"", details);
        Assert.Contains("<span class=\"step-status-icon\" role=\"img\" aria-label=\"Failed\" title=\"Failed\"><svg class=\"ui-icon\"", details);
        Assert.Contains("<div class=\"step-error\"><strong>System.InvalidOperationException</strong><p>Gateway timed out</p>", details);
        Assert.DoesNotContain("class=\"scenario-exception\"", details);
        Assert.DoesNotContain("class=\"exception-details\"", details);
        Assert.Contains("Start:", details);
        Assert.Contains("End:", details);
        Assert.Contains("Gateway timed out", html);
    }

    [Fact]
    public void FormattedLogRenderingEscapesUserMarkup()
    {
        var configuration = ReportingConfiguration.Create().WithFormattedLogMessages(true);
        var store = new ConcurrentReportStore(configuration);
        store.StartFeature("Feature", null, null, null);
        var scenario = store.StartScenario("Feature", "Formatted logs", null, null);
        store.AddLog(scenario.Id, LogLevel.Info, "Payment **approved** <script>alert(1)</script> [color=#ff0000]urgent[/color]", formatted: true);

        var html = new HtmlReportGenerator().Generate(store.Snapshot());
        var details = RenderedScenarioDetails(html);

        Assert.Contains("<strong>approved</strong>", details);
        Assert.Contains("<span style=\"color:#ff0000\">urgent</span>", details);
        Assert.DoesNotContain("<script>alert(1)</script>", html);
    }

    [Fact]
    public void StandaloneReportIncludesEmailShareLinkAndEmbedsSmallImages()
    {
        var imagePath = Path.Combine(Path.GetTempPath(), $"TestPulse-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(imagePath, [1, 2, 3]);
        try
        {
            var store = new ConcurrentReportStore();
            store.StartFeature("Feature", null, null, null);
            var scenario = store.StartScenario("Feature", "Attached image", null, null);
            store.AddAttachment(scenario.Id, "evidence.png", "image/png", imagePath);
            var html = new HtmlReportGenerator().Generate(store.Snapshot());

            Assert.Contains("mailto:?subject=", html);
            Assert.Contains("data:image/png;base64,AQID", html);
            Assert.Contains("Share by email", html);
            Assert.DoesNotContain("https://cdn", html);
        }
        finally
        {
            File.Delete(imagePath);
        }
    }

    [Fact]
    public void StepLogsRenderExpandableJsonAndInlineScreenshot()
    {
        var imagePath = Path.Combine(Path.GetTempPath(), $"TestPulse-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(imagePath, [1, 2, 3]);
        try
        {
            var store = new ConcurrentReportStore();
            store.StartFeature("Feature", null, null, null);
            var scenario = store.StartScenario("Feature", "Request details", null, null);
            var step = store.StartStep(scenario.Id, "When", "the API is called");
            store.AddLog(scenario.Id, LogLevel.Info, "Request payload", stepId: step.Id, jsonPayload: "{\n  \"amount\": 42\n}");
            store.AddAttachment(scenario.Id, "response.png", "image/png", imagePath, step.Id);
            store.EndStep(scenario.Id, step.Id, StepStatus.Passed, null);
            store.EndScenario(scenario.Id, ScenarioStatus.Passed, null);

            var html = new HtmlReportGenerator().Generate(store.Snapshot());
            var details = RenderedScenarioDetails(html);
            var stepStart = details.IndexOf("<details class=\"step-block Passed\"", StringComparison.Ordinal);
            var stepEnd = details.IndexOf("</details>", stepStart, StringComparison.Ordinal);
            var stepHtml = details[stepStart..stepEnd];
            Assert.Contains("<div class=\"log-json\" data-payload-format=\"JSON\"><div class=\"payload-heading\">", stepHtml);
            Assert.Contains("<strong>Request payload</strong>", stepHtml);
            Assert.Contains("<pre><code>{", stepHtml);
            Assert.Contains("<span class=\"json-key\">&quot;amount&quot;</span>: <span class=\"json-number\">42</span>", stepHtml);
            Assert.Contains("data:image/png;base64,AQID", stepHtml);
            Assert.Contains("white-space:pre-wrap", html);
            Assert.DoesNotContain("<details class=\"log-json\"", stepHtml);
        }
        finally
        {
            File.Delete(imagePath);
        }
    }

    [Fact]
    public void AppSettingsConfigurationLoadsBrandingSharingAndEnvironment()
    {
        var path = Path.Combine(Path.GetTempPath(), $"TestPulse-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {
              "ReqnrollReporting": {
                "ReportTitle": "QA run",
                "EnableFormattedLogMessages": true,
                "EnableEmailShareLink": false,
                "Environment": { "EnvironmentName": "QA", "Browser": "Chrome" },
                "Branding": {
                  "CompanyName": "Example Co",
                  "AccentColor": "#123456",
                  "Theme": "Dark",
                  "ReportTitleBackgroundColor": "#234567",
                  "GivenColor": "#ABCDEF",
                  "BaseFontSizePx": 16
                }
              }
            }
            """);
        try
        {
            var configuration = ReportingConfigurationJson.Load(path);

            Assert.Equal("QA run", configuration.ReportTitle);
            Assert.True(configuration.EnableFormattedLogMessages);
            Assert.False(configuration.EnableEmailShareLink);
            Assert.Equal("QA", configuration.Environment.EnvironmentName);
            Assert.Equal("Example Co", configuration.Branding.CompanyName);
            Assert.Equal(ReportTheme.Dark, configuration.Branding.Theme);
            Assert.Equal("#234567", configuration.Branding.ReportTitleBackgroundColor);
            Assert.Equal("#ABCDEF", configuration.Branding.GivenColor);
            Assert.Equal(16, configuration.Branding.BaseFontSizePx);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ScenarioOutlineRendersExpandedExamplesAndConfiguredEnvironment()
    {
        var configuration = ReportingConfiguration.Create();
        configuration.Environment.EnvironmentName = "QA";
        configuration.Environment.BaseUrl = "https://qa.example.test";
        configuration.Environment.DotNetVersion = ".NET 10";
        var store = new ConcurrentReportStore(configuration);
        store.StartFeature("Login", null, null, null);
        var scenario = store.StartScenario(
            "Login",
            "Login as admin",
            null,
            ["Smoke"],
            outlineName: "User login",
            exampleRow: "user=admin",
            exampleValues: [new KeyValuePair<string, string>("user", "admin")]);
        var step = store.StartStep(scenario.Id, "Given", "User <user> logs in");
        store.EndStep(scenario.Id, step.Id, StepStatus.Passed, null);
        store.EndScenario(scenario.Id, ScenarioStatus.Passed, null);
        var guestScenario = store.StartScenario(
            "Login",
            "Login as guest",
            null,
            ["Smoke"],
            outlineName: "User login",
            exampleRow: "user=guest",
            exampleValues: [new KeyValuePair<string, string>("user", "guest")]);
        var guestStep = store.StartStep(guestScenario.Id, "Given", "User <user> logs in");
        store.EndStep(guestScenario.Id, guestStep.Id, StepStatus.Passed, null);
        store.EndScenario(guestScenario.Id, ScenarioStatus.Passed, null);

        var html = new HtmlReportGenerator().Generate(store.Snapshot());
        var details = RenderedScenarioDetails(html);

        Assert.Contains("Examples:", html);
        Assert.Contains("<pre class=\"examples-table\" aria-label=\"Examples table\">", details);
        Assert.Equal(2, Count(details, "<pre class=\"examples-table\""));
        Assert.Contains("| user  |", html);
        Assert.Contains("| admin |", html);
        Assert.Contains("| guest |", html);
        Assert.Contains("User admin logs in", html);
        Assert.Contains("User guest logs in", html);
        Assert.Contains($"data-outline-id=\"{scenario.Id}\"", details);
        Assert.Equal(2, Count(details, $"data-outline-id=\"{scenario.Id}\""));
        Assert.Contains($"selectOutline('{scenario.Id}')", html);
        Assert.DoesNotContain("User &lt;user&gt; logs in", html);
        Assert.Contains("<span class=\"step-keyword gherkin-given\">Given</span><span class=\"step-text\" title=\"User admin logs in\">User admin logs in</span>", details);
        Assert.Contains("Base URL", html);
        Assert.Contains("https://qa.example.test", html);
        Assert.Contains(".NET 10", html);
        var analyticsStart = html.IndexOf("id=\"view-analytics\"", StringComparison.Ordinal);
        var propertiesStart = html.IndexOf("id=\"view-properties\"", StringComparison.Ordinal);
        Assert.DoesNotContain("Environment details", html[analyticsStart..propertiesStart]);
        Assert.Contains("Environment details", html[propertiesStart..]);
        Assert.Contains("Source Code Pro", html);
        Assert.Contains("font-family:'Source Code Pro','Aptos','Segoe UI',Arial,sans-serif!important", html);
        Assert.Contains("body,body *{font-family:inherit}", html);
        Assert.Contains(".log-json pre{font-family:inherit}", html);
        Assert.DoesNotContain("Arial Narrow", html);
    }

    [Fact]
    public void SelectedScenarioDetailsRenderFeatureRuleAndScenarioHierarchy()
    {
        var store = new ConcurrentReportStore();
        store.StartFeature(
            "Orders",
            "As a User\nI want to order products from the web application\nSo that I can enjoy my favorite coffee",
            null,
            ["TA-4000", "Products", "BusinessTests"]);
        var scenario = store.StartScenario(
            "Orders",
            "Ordering Coffee Confirmation Notification 1",
            null,
            ["TA-4001", "Review"],
            exampleRow: "Brand=Santa Rita Cerrado Mineiro, Price=$99",
            exampleValues:
            [
                new KeyValuePair<string, string>("Brand", "Santa Rita Cerrado Mineiro"),
                new KeyValuePair<string, string>("Price", "$99")
            ]);
        scenario.RuleTitle = "Ordering Confirmation Notification";
        scenario.RuleTags.Add("TR-4001");
        var step = store.StartStep(scenario.Id, "Given", "I have logged in with valid user credentials");
        store.EndStep(scenario.Id, step.Id, StepStatus.Passed, null);
        store.EndScenario(scenario.Id, ScenarioStatus.Passed, null);

        var html = new HtmlReportGenerator().Generate(store.Snapshot());
        var details = RenderedScenarioDetails(html);
        var detailStart = details.IndexOf($"id=\"scenario-detail-{scenario.Id}\"", StringComparison.Ordinal);
        var featureIndex = details.IndexOf("Feature: Orders", detailStart, StringComparison.Ordinal);
        var ruleIndex = details.IndexOf("Rule: Ordering Confirmation Notification", detailStart, StringComparison.Ordinal);
        var scenarioIndex = details.IndexOf("Scenario: Ordering Coffee Confirmation Notification 1", detailStart, StringComparison.Ordinal);

        Assert.True(detailStart >= 0 && featureIndex < ruleIndex && ruleIndex < scenarioIndex);
        Assert.Contains("@TA-4000", details);
        Assert.Contains("@Products", details);
        Assert.Contains("@BusinessTests", details);
        Assert.Contains("@TR-4001", details);
        Assert.Contains("@TA-4001", details);
        Assert.Contains("@Review", details);
        Assert.Contains("<p>As a User</p>", details);
        Assert.Contains("| Brand", details);
        Assert.Contains("| Price |", details);
        Assert.Contains("| Santa Rita Cerrado Mineiro | $99   |", details);
    }

    [Fact]
    public void FeatureGroupingCanBeDisabled()
    {
        var configuration = ReportingConfiguration.Create().WithFeatureGrouping(false);
        var store = new ConcurrentReportStore(configuration);
        store.StartFeature("Checkout", null, null, null);
        var scenario = store.StartScenario("Checkout", "Payment", null, null);
        store.EndScenario(scenario.Id, ScenarioStatus.Passed, null);

        var html = new HtmlReportGenerator().Generate(store.Snapshot());

        Assert.DoesNotContain("class=\"feature-group\"", html);
        Assert.Contains("Payment", html);
    }

    [Fact]
    public void MultipleScenariosRemainGroupedUnderTheirFeature()
    {
        var store = new ConcurrentReportStore();
        store.StartFeature("Orders", null, null, null);
        var scenarioIds = new List<string>();
        foreach (var title in new[] { "Create order", "Cancel order" })
        {
            var scenario = store.StartScenario("Orders", title, null, null);
            scenarioIds.Add(scenario.Id);
            store.EndScenario(scenario.Id, ScenarioStatus.Passed, null);
        }

        var html = new HtmlReportGenerator().Generate(store.Snapshot());

        Assert.Equal(1, Count(html, "<details class=\"feature-group\" open>"));
        Assert.Contains("2 scenarios", html);
        Assert.Contains($"data-feature-id=\"{scenarioIds[0]}\"", html);
        Assert.Contains($"selectFeature('{scenarioIds[0]}')", html);
        Assert.Contains("function selectFeature(id)", html);
        Assert.Contains("detail.classList.toggle('scenario-divider',index>0)", html);
        Assert.Contains(".scenario-divider{border-top:1px solid", html);
    }

    [Fact]
    public void StepExceptionIsNotRepeatedOutsideItsStep()
    {
        var store = new ConcurrentReportStore();
        store.StartFeature("Checkout", null, null, null);
        var scenario = store.StartScenario("Checkout", "Declined payment", null, null);
        var step = store.StartStep(scenario.Id, "Then", "the gateway rejects the payment");
        var exception = new InvalidOperationException("Gateway rejected request");
        store.EndStep(scenario.Id, step.Id, StepStatus.Failed, exception);
        store.EndScenario(scenario.Id, ScenarioStatus.Failed, exception);

        var html = new HtmlReportGenerator().Generate(store.Snapshot());

        var details = RenderedScenarioDetails(html);
        Assert.DoesNotContain("<details class=\"scenario-exception\"", details);
        Assert.Contains("class=\"step-error\"", details);
        Assert.DoesNotContain("class=\"exception-details\"", details);
        Assert.Contains("Gateway rejected request", details);
    }

    [Fact]
    public async Task ReportOverwriteUsesConfiguredName()
    {
        var temp = Path.Combine(Path.GetTempPath(), "TestPulse-" + Guid.NewGuid().ToString("N"));
        var configuration = ReportingConfiguration.Create()
            .WithOutputDirectory(temp)
            .WithReportName("automation.html");
        Directory.CreateDirectory(temp);
        var expected = Path.Combine(temp, "automation.html");

        await File.WriteAllTextAsync(expected, "old");
        var store = new ConcurrentReportStore(configuration);
        await new HtmlReportWriter().WriteAsync(store.Snapshot());

        Assert.True(File.Exists(expected));
        Assert.Contains("Automation Execution Report", await File.ReadAllTextAsync(expected));
        Directory.Delete(temp, true);
    }

    private static string RenderedScenarioDetails(string html)
        => string.Join(Environment.NewLine, Regex.Matches(
                html,
                "<script class=\"scenario-detail-data\"[^>]*>(?<json>.*?)</script>",
                RegexOptions.Singleline)
            .Cast<Match>()
            .Select(match => JsonSerializer.Deserialize<string>(match.Groups["json"].Value) ?? string.Empty));

    private static int Count(string value, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = value.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }
}
