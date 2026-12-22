# Configuration

Configure `appsettings.json` under `ReqnrollReporting`, or use `ReportingConfiguration.Create()` and its fluent methods.

When `OverwriteExistingReport` is true, `report.html` is overwritten. When false, a timestamp suffix is added to the configured report name.

The default output directory is `TestResults/BDDReport`, and the default HTML name is `report.html`.

Set `Enabled` to `false` to disable report collection and output. `GenerateHtml` and `GenerateJson` independently control which files are written. `CaptureStepLogs` disables logs and payloads attached to a step; scenario-level logs remain available. `CaptureAttachments` disables all attachments, while `CaptureScreenshots` controls calls to `Reporting.AddScreenshot`. `EnableAnalytics` removes the Analytics tab and its overview panel. The library handles concurrent scenarios within one process; test-runner parallel scheduling is controlled by the runner, not by reporting configuration.

Sharing and formatting can be configured in the fluent API or JSON:

```csharp
var configuration = ReportingConfiguration.Create()
    .WithEmailShareLink(true)
    .WithFormattedLogMessages(true);
```

Email sharing adds a prefilled `mailto:` link. It cannot attach the current file automatically; attach the generated standalone HTML. `EmbedAttachmentsForSharing` embeds eligible small image and download attachments (up to `MaxEmbeddedAttachmentBytes`) so the report does not rely on paths from the test machine.

`Environment` accepts `BaseUrl` (or `ApplicationUrl`), `DotNetVersion`, browser, build, and other metadata. Missing OS, runtime, .NET version, and machine values are filled from the current process when rendering the dashboard. The results panel groups multiple scenarios under their feature by default; set `GroupScenariosByFeature` to false for a flat scenario list.

`Branding.Theme` selects the initial `Light` or `Dark` theme. Readers can also switch themes using the button in the generated report. The title badge, Gherkin keyword colors, accent color, and font sizes are configurable:

```csharp
var configuration = ReportingConfiguration.Create().WithTheme(ReportTheme.Dark);
configuration.Branding.ReportTitleBackgroundColor = "#1E3A8A";
configuration.Branding.ReportTitleTextColor = "#FFFFFF";
configuration.Branding.GivenColor = "#60A5FA";
configuration.Branding.WhenColor = "#C4B5FD";
configuration.Branding.ThenColor = "#4ADE80";
configuration.Branding.AndColor = "#CBD5E1";
configuration.Branding.BaseFontSizePx = 15;
configuration.Branding.ReportTitleFontSizePx = 24;
configuration.Branding.StepKeywordFontSizePx = 15;
```

In `appsettings.json`, these values belong under `ReqnrollReporting.Branding`. Colors must be `#RRGGBB`; invalid colors fall back to defaults. Rendered font sizes are clamped to readable ranges.

Header metadata and footer text use `ReportSubtitle`, `ProjectName`, `ExecutionName`, `Environment`, `BuildNumber`, `Branding.CompanyName`, `Branding.LogoPath`, `Branding.FooterText`, and `Branding.CopyrightText`. Set `ShowHeaderMetadata`, `ShowFooter`, `ShowOverview`, `ShowFeatures`, `ShowScenarios`, `EnableAnalytics`, or `ShowProperties` to control visible report sections. `ShowStepTimestamps`, `ShowLogs`, and `ShowAttachments` control scenario detail content.
