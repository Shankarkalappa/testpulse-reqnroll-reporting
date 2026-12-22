using TestPulse.Reqnroll.Reporting.Core.Models;
using TestPulse.Reqnroll.Reporting.Core.Services;
using TestPulse.Reqnroll.Reporting.Html;

var configuration = ReportingConfiguration.Create()
    .WithReportTitle("NUnit SSR Regression Report")
    .WithReportName("NUnit_Report.html")
    .WithOutputDirectory("TestResults/NUnit")
    .WithEnvironment("QA")
    .WithBrowser("Chrome")
    .WithBuildNumber(Environment.GetEnvironmentVariable("BUILD_NUMBER") ?? "local")
    .WithTheme(ReportTheme.Dark)
    .WithFont(ReportFont.SourceCodePro)
    .WithAnalytics(true)
    .WithFormattedLogMessages(true)
    .WithEmailShareLink(true);
configuration.Environment.BaseUrl = "https://qa.example.test";
configuration.Environment.DotNetVersion = ".NET 10";

var store = new ConcurrentReportStore(configuration);
CreateScenario(store, "Checkout", "Successful payment", ScenarioStatus.Passed, ["Smoke", "Critical"]);
CreateScenario(store, "Checkout", "Payment gateway timeout", ScenarioStatus.Failed, ["Regression", "API"]);
CreateApiEvidenceScenario(store, Path.Combine(AppContext.BaseDirectory, "checkout-confirmation.png"));
CreateScenario(store, "Navigation", "Mobile menu remains skipped", ScenarioStatus.Skipped, ["Mobile"]);
CreateLoginOutline(store, "admin");
CreateLoginOutline(store, "guest");
CreateOrderConfirmations(store);

var report = store.Snapshot();
await new HtmlReportWriter().WriteAsync(report);
await TestPulse.Reqnroll.Reporting.JsonReportWriter.WriteAsync(report);
Console.WriteLine("Generated TestResults/NUnit/NUnit_Report.html");

static void CreateApiEvidenceScenario(IReportStore store, string screenshotPath)
{
    const string feature = "API Checkout";
    store.StartFeature(feature, "Request and response evidence", null, ["API"]);
    var scenario = store.StartScenario(feature, "Checkout request succeeds", "Request payload, response payload, and screenshot evidence", ["API", "Evidence"]);
    var step = store.StartStep(scenario.Id, "When", "the client submits a checkout request");
    store.AddLog(scenario.Id, LogLevel.Info, "POST /api/checkout · Request", stepId: step.Id, jsonPayload: """
        {
          "orderId": "ORD-10428",
          "customerId": "CUS-204",
          "amount": 128.00,
          "currency": "USD",
          "paymentMethod": "card"
        }
        """);
    store.AddLog(scenario.Id, LogLevel.Info, "201 Created · Response", stepId: step.Id, jsonPayload: """
        {
          "status": "succeeded",
          "transactionId": "TXN-983417",
          "orderId": "ORD-10428",
          "amount": 128.00,
          "currency": "USD"
        }
        """);
    store.AddPayload(scenario.Id, LogLevel.Info, "XML response", """
        <response>
          <status>succeeded</status>
          <transactionId>TXN-983417</transactionId>
        </response>
        """, "XML", step.Id);
    store.AddAttachment(scenario.Id, "Checkout confirmation screenshot", "image/png", screenshotPath, step.Id);
    store.EndStep(scenario.Id, step.Id, StepStatus.Passed, null);
    store.EndScenario(scenario.Id, ScenarioStatus.Passed, null);
    store.EndFeature(feature);
}

static void CreateScenario(IReportStore store, string feature, string title, ScenarioStatus status, string[] tags)
{
    store.StartFeature(feature, "Sample feature", null, tags);
    var scenario = store.StartScenario(feature, title, "Demonstration scenario", tags);
    var steps = new[]
    {
        ("Given", "the customer has a valid payment method"),
        ("When", "the customer submits the payment"),
        ("Then", status == ScenarioStatus.Failed ? "the gateway returns HTTP 200" :
            status == ScenarioStatus.Skipped ? "mobile navigation is available" : "the payment is confirmed")
    };
    Exception? exception = status == ScenarioStatus.Failed ? new InvalidOperationException("Expected status 200 but received 504") : null;
    foreach (var (keyword, text) in steps)
    {
        var step = store.StartStep(scenario.Id, keyword, text);
        var stepStatus = status switch
        {
            ScenarioStatus.Passed => StepStatus.Passed,
            ScenarioStatus.Failed when keyword == "Then" => StepStatus.Failed,
            ScenarioStatus.Skipped => StepStatus.Skipped,
            _ => StepStatus.Passed
        };
        store.EndStep(scenario.Id, step.Id, stepStatus, stepStatus == StepStatus.Failed ? exception : null);
    }
    store.AddLog(scenario.Id, status == ScenarioStatus.Passed ? LogLevel.Pass : status == ScenarioStatus.Failed ? LogLevel.Error : LogLevel.Skip,
        status == ScenarioStatus.Passed ? "Payment **approved** with [color=#16a34a]success[/color]" : status.ToString(),
        formatted: status == ScenarioStatus.Passed);
    store.EndScenario(scenario.Id, status, exception);
    store.EndFeature(feature);
}

static void CreateLoginOutline(IReportStore store, string user)
{
    const string feature = "Authentication";
    store.StartFeature(feature, "Scenario Outline examples", null, ["UI"]);
    var scenario = store.StartScenario(
        feature,
        "User <user> logs in",
        "Login behavior with a row-specific user",
        ["Smoke", "UI"],
        outlineName: "User login",
        exampleRow: $"user={user}",
        exampleValues: [new KeyValuePair<string, string>("user", user)]);

    foreach (var (keyword, text) in new[]
             {
                 ("Given", "the user <user> exists"),
                 ("When", "the user <user> submits valid credentials"),
                 ("Then", "the user <user> sees the account page")
             })
    {
        var step = store.StartStep(scenario.Id, keyword, text);
        store.EndStep(scenario.Id, step.Id, StepStatus.Passed, null);
    }

    store.EndScenario(scenario.Id, ScenarioStatus.Passed, null);
    store.EndFeature(feature);
}

static void CreateOrderConfirmations(IReportStore store)
{
    const string feature = "Orders";
    store.StartFeature(
        feature,
        "As a User\nI want to order products from the web application\nSo that I can enjoy my favorite coffee",
        null,
        ["TA-4000", "Products", "BusinessTests"]);

    foreach (var (title, brand, price) in new[]
             {
                 ("Ordering Coffee Confirmation Notification 1", "Santa Rita Cerrado Mineiro", "$99"),
                 ("Ordering Coffee Confirmation Notification 2", "La Soledad Antioquia", "$77")
             })
    {
        var scenario = store.StartScenario(
            feature,
            title,
            null,
            ["TA-4001", "Review"],
            exampleRow: $"Brand={brand}, Price={price}",
            exampleValues:
            [
                new KeyValuePair<string, string>("Brand", brand),
                new KeyValuePair<string, string>("Price", price)
            ]);
        scenario.RuleTitle = "Ordering Confirmation Notification";
        scenario.RuleTags.Add("TR-4001");

        foreach (var (keyword, text) in new[]
                 {
                     ("Given", "I have logged in with valid user credentials"),
                     ("When", $"I add {brand} coffee to the shopping cart"),
                     ("Then", $"I should have {price} in the confirmation notification message")
                 })
        {
            var step = store.StartStep(scenario.Id, keyword, text);
            store.EndStep(scenario.Id, step.Id, StepStatus.Passed, null);
        }

        store.EndScenario(scenario.Id, ScenarioStatus.Passed, null);
    }

    store.EndFeature(feature);
}
