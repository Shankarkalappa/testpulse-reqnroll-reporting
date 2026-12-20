# Customization

Set report title, report name, environment values, theme, accent color, footer text, company name, and logo path through configuration. The report title is displayed on a configurable colored badge in the header.

Choose the initial theme with `WithTheme("Light")` or `WithTheme("Dark")`. The generated report also includes a theme toggle, so readers can switch themes without rebuilding the report. `BrandingConfiguration` exposes title badge colors, the base/title/step-keyword font sizes, and per-keyword `GivenColor`, `WhenColor`, `ThenColor`, `AndColor`, and `OtherKeywordColor`. Colors must be `#RRGGBB`; invalid values use the built-in fallback. Font sizes are bounded to readable ranges when rendered.

```csharp
var configuration = ReportingConfiguration.Create().WithTheme("Light");
configuration.Branding.AccentColor = "#2563EB";
configuration.Branding.ReportTitleBackgroundColor = "#DBEAFE";
configuration.Branding.ReportTitleTextColor = "#1E3A8A";
configuration.Branding.GivenColor = "#1D4ED8";
configuration.Branding.BaseFontSizePx = 15;
configuration.Branding.ReportTitleFontSizePx = 24;
```

Logo paths are resolved from the configured report environment. Base64 logos can be supplied by setting the branding logo path to a `data:image/...;base64,...` value.

Enable `EnableFormattedLogMessages` to allow `Reporting.LogFormatted` to render `**bold**`, `*italic*`, and `[color=#RRGGBB]colored[/color]` fragments. User text is escaped and only these limited formatting markers are rendered.

Step cards expand or collapse when their header is clicked. Expanded steps show timestamps, errors, logs, JSON payloads, and attachments together. Logs created during a step (for example, `Reporting.LogInfo`) appear under that step. Use `Reporting.LogJson("Request", requestObject)` or `Reporting.LogJson("Response", responseJson)` to add a timestamped, pretty-printed JSON payload. Raw JSON strings passed to the string overload are validated and formatted. Use `Reporting.AddScreenshot(path)` or `Reporting.AddAttachment(name, contentType, path)` during a step to attach evidence directly to it; image attachments render inline when embedding is enabled and within the configured size limit.

For JSON payloads, use `Reporting.LogJson(payload)` or the titled `Reporting.LogJson(title, payload)` overload. For dynamic payload formatting, `Reporting.LogPayload(payload)` uses the default title `Payload` and detects JSON, XML, or text. Choose a format with `Reporting.LogPayload(payload, PayloadContentType.Xml)`, or supply a title and a MIME constant such as `Reporting.LogPayload("Response", payload, ReportingContentTypes.Json)`. These calls log data supplied by your step; they do not capture HTTP traffic automatically.

The reporting hooks capture the actual feature and scenario titles, tags, Rule metadata, and executed step text from Reqnroll's runtime contexts. Step keywords come from `StepInfo.StepInstance.Keyword` when available, with the current scenario block used as a fallback. The report uses that runtime keyword and text; it does not infer steps from the binding method name.

Gherkin keyword colors are configurable through the `Branding` settings described above. The default palette remains Given (blue), When (purple), Then (green), and And/But (muted).

`EnableEmailShareLink` adds a prefilled `mailto:` link. The HTML has no remote dependencies, and attachments are embedded for portability up to `MaxEmbeddedAttachmentBytes`. Email clients commonly block scripts; share the HTML as an attachment and open it in a browser to use tabs and expandable exception details.
