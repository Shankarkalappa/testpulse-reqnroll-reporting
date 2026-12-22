using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using TestPulse.Reqnroll.Reporting.Core.Models;

namespace TestPulse.Reqnroll.Reporting.Html;

public sealed class HtmlReportGenerator
{
    private static readonly Regex FormattingTokens = new(
        @"\*\*(?<bold>.+?)\*\*|\*(?<italic>[^*]+?)\*|\[color=(?<color>#[0-9a-fA-F]{6})\](?<colored>.+?)\[/color\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex JsonTokens = new(
        @"(?<string>""(?:\\.|[^""\\])*"")(?<colon>\s*:)?|(?<literal>-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?|true|false|null)|(?<punct>[{}\[\],:])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex XmlTokens = new(
        @"<!--.*?-->|<!\[CDATA\[.*?\]\]>|<\?.*?\?>|</?[A-Za-z_][A-Za-z0-9_.:-]*(?:\s+[^<>]*?)?/?>|&(?:#\d+|#x[0-9A-Fa-f]+|[A-Za-z][A-Za-z0-9]+);",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    public string Generate(ExecutionReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var configuration = report.Configuration;
        var scenarios = report.Scenarios.ToArray();
        var steps = scenarios.SelectMany(x => x.Steps).ToArray();
        var scenariosByFeature = scenarios
            .GroupBy(x => x.FeatureName, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.ToArray(), StringComparer.Ordinal);
        var counts = CountStatuses(scenarios.Select(x => x.Status));
        var stepCounts = CountStatuses(steps.Select(x => (ScenarioStatus)x.Status));
        var featureCounts = FeatureStatusCounts(report.Features, scenariosByFeature);
        var html = new StringBuilder(Math.Max(4096, scenarios.Length * 1800));

        html.AppendLine("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        html.Append("<title>").Append(E(configuration.ReportTitle)).AppendLine("</title>");
        AppendStyles(html, configuration.Branding);
        var theme = configuration.Branding.Theme == ReportTheme.Dark ? "dark" : "light";
        html.Append("</head><body data-theme=\"").Append(theme).AppendLine("\">");
        AppendIconDefinitions(html);
        html.AppendLine("<header class=\"topbar\"><div class=\"report-heading\">");
        if (!string.IsNullOrWhiteSpace(configuration.Branding.LogoPath))
            AppendLogo(html, configuration.Branding.LogoPath);
        html.Append("<div><span class=\"top-title\">").Append(E(configuration.ReportTitle)).Append("</span>");
        if (!string.IsNullOrWhiteSpace(configuration.ReportSubtitle))
            html.Append("<span class=\"report-subtitle\">").Append(E(configuration.ReportSubtitle)).Append("</span>");
        html.Append("</div></div><div class=\"top-meta\">");
        if (configuration.ShowHeaderMetadata)
        {
            AppendMetadata(html, configuration.Branding.CompanyName);
            AppendMetadata(html, configuration.ProjectName);
            AppendMetadata(html, configuration.Environment.TestSuite);
            AppendMetadata(html, configuration.ExecutionName);
            AppendMetadata(html, configuration.Environment.EnvironmentName);
            AppendMetadata(html, configuration.Environment.BuildNumber);
            AppendMetadata(html, FormatTime(report.Run.ReportGeneratedTime, configuration));
        }
        html.Append("<button class=\"theme-toggle\" id=\"themeToggle\" type=\"button\" aria-label=\"Switch to ")
            .Append(theme == "dark" ? "light" : "dark").Append(" theme\" aria-pressed=\"")
            .Append(theme == "dark" ? "true" : "false").Append("\" onclick=\"toggleTheme()\">")
            .Append(theme == "dark" ? "Light mode" : "Dark mode").Append("</button>");
        html.AppendLine("<button class=\"print-report\" type=\"button\" onclick=\"preparePrintReport();window.print()\" aria-label=\"Print report or save as PDF\">Print / Save PDF</button>");
        if (configuration.EnableEmailShareLink)
        {
            html.Append("<button class=\"share-report\" id=\"shareReportButton\" type=\"button\" onclick=\"shareReport()\" data-report-name=\"")
                .Append(E(configuration.ReportName)).Append("\" data-report-title=\"").Append(E(configuration.ReportTitle))
                .Append("\" aria-label=\"Share report by email\">Share by email</button>");
        }
        html.AppendLine("</div></header>");

        AppendReportNavigation(html, configuration);
        html.AppendLine("<main class=\"page\">");
        if (configuration.ShowOverview) AppendOverview(html, report, scenarios, scenariosByFeature, counts);
        if (configuration.ShowFeatures) AppendFeaturesView(html, scenarios);
        if (configuration.ShowScenarios) AppendResults(html, report, scenarios, counts);
        if (configuration.EnableAnalytics)
            AppendAnalytics(html, report, scenarios, steps, counts, stepCounts, featureCounts);
        if (configuration.ShowProperties) AppendPropertiesView(html, report);

        if (configuration.ShowFooter)
        {
            html.Append("<footer class=\"footer\">").Append(E(configuration.Branding.FooterText));
            if (!string.IsNullOrWhiteSpace(configuration.Branding.CopyrightText)) html.Append(" <span>").Append(E(configuration.Branding.CopyrightText)).Append("</span>");
            html.Append(" <span>Run ").Append(E(report.Run.RunId)).Append("</span> <span>Generated ")
                .Append(E(FormatTime(report.Run.ReportGeneratedTime, configuration))).Append("</span>");
            if (configuration.EnableEmailShareLink)
                html.Append("<span>Standalone report: attach this HTML file to an email and open it in a browser for interactive details.</span>");
            html.AppendLine("</footer>");
        }
        html.AppendLine("</main>");
        AppendPayloadDialog(html);
        html.AppendLine("<section class=\"print-scenario-host\" id=\"printScenarioHost\" aria-label=\"All scenario details for printing\"></section>");
        AppendScript(html);
        var initialView = configuration.ShowOverview ? "overview" : configuration.ShowFeatures ? "features" : configuration.ShowScenarios ? "scenarios" : configuration.EnableAnalytics ? "analytics" : "properties";
        html.Append("<script>showView('").Append(initialView).AppendLine("')</script>");
        html.AppendLine("</body></html>");
        return html.ToString();
    }

    private static void AppendReportNavigation(StringBuilder html, ReportingConfiguration configuration)
    {
        html.AppendLine("<nav class=\"report-tabs\" aria-label=\"Report sections\" role=\"tablist\">");
        var first = true;
        if (configuration.ShowOverview) { AppendReportTab(html, "overview", "Overview", first); first = false; }
        if (configuration.ShowFeatures) { AppendReportTab(html, "features", "Features", first); first = false; }
        if (configuration.ShowScenarios) { AppendReportTab(html, "scenarios", "Scenarios", first); first = false; }
        if (configuration.EnableAnalytics)
        {
            AppendReportTab(html, "analytics", "Analytics", first); first = false;
        }
        if (configuration.ShowProperties) AppendReportTab(html, "properties", "Properties", first);
        html.AppendLine("</nav>");
    }

    private static void AppendMetadata(StringBuilder html, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) html.Append("<span>").Append(E(value)).Append("</span>");
    }

    private static void AppendLogo(StringBuilder html, string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            var mime = Path.GetExtension(path).ToLowerInvariant() switch { ".svg" => "image/svg+xml", ".jpg" or ".jpeg" => "image/jpeg", ".gif" => "image/gif", _ => "image/png" };
            html.Append("<img class=\"report-logo\" alt=\"Report logo\" src=\"data:").Append(mime).Append(";base64,")
                .Append(Convert.ToBase64String(File.ReadAllBytes(path))).Append("\">");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void AppendReportTab(StringBuilder html, string view, string title, bool active = false)
    {
        html.Append("<button class=\"report-tab").Append(active ? " active" : string.Empty)
            .Append("\" type=\"button\" role=\"tab\" aria-selected=\"").Append(active ? "true" : "false")
            .Append("\" data-view=\"").Append(E(view)).Append("\" onclick=\"showView('").Append(E(view))
            .Append("')\">").Append(E(title)).AppendLine("</button>");
    }

    private static void AppendOverview(
        StringBuilder html,
        ExecutionReport report,
        ScenarioResult[] scenarios,
        IReadOnlyDictionary<string, ScenarioResult[]> scenariosByFeature,
        StatusCounts counts)
    {
        html.AppendLine("<section class=\"report-view active\" id=\"view-overview\" role=\"tabpanel\"><div class=\"overview-layout\">");
        html.AppendLine("<aside class=\"overview-sidebar\"><div class=\"overview-sidebar-heading\"><h2>Overview</h2><div class=\"tree-filters\" aria-label=\"Filter scenarios by status\">");
        AppendTreeFilter(html, "Passed", "Passed");
        AppendTreeFilter(html, "Incomplete", "Other");
        AppendTreeFilter(html, "Failed", "Failed");
        AppendTreeFilter(html, "Skipped", "Skipped");
        html.AppendLine("<button class=\"clear-filter\" type=\"button\" onclick=\"clearTreeFilters()\">Clear</button></div></div><label class=\"tree-search\"><span class=\"sr-only\">Filter by keywords</span>");
        AppendIcon(html, "icon-search", "filter-icon");
        html.AppendLine("<input id=\"treeSearch\" type=\"search\" placeholder=\"Filter by Keywords\" oninput=\"filterTree()\"></label>");
        var featuresByTitle = report.Features
            .GroupBy(x => x.Title, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.Ordinal);
        var tree = new TreeFolderNode();
        foreach (var feature in scenariosByFeature.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            var folders = featuresByTitle.TryGetValue(feature.Key, out var featureResult)
                ? GetFeatureFolderSegments(featureResult.FilePath)
                : Array.Empty<string>();
            if (folders.Length > 0 && string.Equals(folders[^1], feature.Key, StringComparison.OrdinalIgnoreCase))
                folders = folders[..^1];
            var node = tree;
            foreach (var folder in folders)
            {
                if (!node.Folders.TryGetValue(folder, out var child))
                    node.Folders.Add(folder, child = new TreeFolderNode());
                node = child;
            }
            node.Features.Add(feature);
        }
        html.Append("<div class=\"tree-project-heading\"><span class=\"tree-project-name\">")
            .Append(E(report.Environment.TestSuite ?? report.Configuration.ReportTitle))
            .AppendLine("</span><div class=\"tree-actions\"><button class=\"tree-action\" type=\"button\" aria-label=\"Expand all features\" title=\"Expand all\" onclick=\"setTreeExpansion(true)\">");
        AppendIcon(html, "icon-chevron", "tree-action-expand");
        html.AppendLine("</button><button class=\"tree-action\" type=\"button\" aria-label=\"Collapse all features\" title=\"Collapse all\" onclick=\"setTreeExpansion(false)\">");
        AppendIcon(html, "icon-chevron", "tree-action-collapse");
        html.AppendLine("</button></div></div><div class=\"feature-tree\" id=\"featureTree\">");
        html.Append("<details class=\"tree-root\" open><summary><span class=\"tree-caret\">");
        AppendIcon(html, "icon-chevron", "tree-caret-icon");
        html.Append("</span><span class=\"tree-folder\">");
        AppendIcon(html, "icon-folder");
        html.AppendLine("</span><span class=\"tree-feature-name\">Features</span></summary><div class=\"tree-root-children\">");
        AppendTreeFolderContents(html, tree, report.Configuration, []);
        html.AppendLine("</div></details>");
        html.AppendLine("</div>");
        if (scenarios.Length == 0) html.AppendLine("<p class=\"empty\">No scenarios were captured for this run.</p>");
        else html.AppendLine("<p class=\"empty\" id=\"scenarioFilterEmpty\" hidden>No scenarios match the selected filters.</p>");
        html.AppendLine("</aside>");
        html.AppendLine("<div class=\"sidebar-resizer\" id=\"sidebarResizer\" role=\"separator\" tabindex=\"0\" aria-orientation=\"vertical\" aria-label=\"Resize feature tree\" aria-controls=\"featureTree\" aria-valuemin=\"280\" aria-valuenow=\"480\" onpointerdown=\"startSidebarResize(event)\" onkeydown=\"resizeSidebarByKeyboard(event)\"></div>");
        html.AppendLine("<section class=\"overview-detail\" aria-live=\"polite\">");
        if (report.Configuration.EnableAnalytics)
        {
            html.AppendLine("<div class=\"overview-analytics\" id=\"overview-analytics\"><h2>Analytics</h2>");
            AppendDonutCard(html, "Scenarios", counts, scenarios.Length);
            html.Append("<p class=\"overview-hint\">Select a scenario to inspect its steps, timing, logs, attachments, and errors.</p>")
                .Append("<p class=\"overview-run-time\"><span>Run duration</span><strong>")
                .Append(E(FormatDuration(report.Run.Duration))).Append("</strong></p></div>");
        }
        html.AppendLine("<div id=\"scenarioDetailHost\"></div>");

        var outlineGroupIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var outline in scenarios
                     .Where(x => !string.IsNullOrWhiteSpace(x.ScenarioOutlineName))
                     .GroupBy(x => (x.FeatureName, OutlineName: x.ScenarioOutlineName!.ToUpperInvariant())))
        {
            var firstScenarioId = outline.OrderBy(x => x.StartTime).First().Id;
            foreach (var scenario in outline) outlineGroupIds[scenario.Id] = firstScenarioId;
        }
        var featureStatuses = scenariosByFeature.ToDictionary(
            feature => feature.Key,
            feature => GetFeatureStatus(feature.Value),
            StringComparer.Ordinal);

        var printOrder = scenarios.OrderBy(x => x.StartTime).ToArray();
        for (var index = 0; index < printOrder.Length; index++)
        {
            var scenario = printOrder[index];
            featuresByTitle.TryGetValue(scenario.FeatureName, out var feature);
            outlineGroupIds.TryGetValue(scenario.Id, out var outlineGroupId);
            var detailMarkup = new StringBuilder(2048);
            AppendScenarioDetail(detailMarkup, scenario, feature, featureStatuses[scenario.FeatureName], outlineGroupId, report.Configuration);
            html.Append("<script class=\"scenario-detail-data\" id=\"scenario-data-").Append(E(scenario.Id))
                .Append("\" data-print-order=\"").Append(index.ToString(CultureInfo.InvariantCulture))
                .Append("\" type=\"application/json\">").Append(JsonSerializer.Serialize(detailMarkup.ToString())).AppendLine("</script>");
        }
        html.AppendLine("</section></div></section>");
    }

    private static void AppendTreeFolderContents(
        StringBuilder html,
        TreeFolderNode node,
        ReportingConfiguration configuration,
        string[] parentPath)
    {
        foreach (var folder in node.Folders.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            html.Append("<details class=\"tree-folder-group\" open><summary><span class=\"tree-caret\">");
            AppendIcon(html, "icon-chevron", "tree-caret-icon");
            html.Append("</span><span class=\"tree-folder\">");
            AppendIcon(html, "icon-folder");
            html.Append("</span><span class=\"tree-folder-name\">").Append(E(folder.Key))
                .AppendLine("</span></summary><div class=\"tree-folder-children\">");
            AppendTreeFolderContents(html, folder.Value, configuration, [.. parentPath, folder.Key]);
            html.AppendLine("</div></details>");
        }

        foreach (var feature in node.Features.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            AppendTreeFeature(html, feature, configuration, parentPath);
    }

    private static void AppendTreeFeature(
        StringBuilder html,
        KeyValuePair<string, ScenarioResult[]> feature,
        ReportingConfiguration configuration,
        string[] folderPath)
    {
        var featureScenarios = feature.Value.OrderBy(x => x.StartTime).ToArray();
        var featureId = featureScenarios[0].Id;
        html.Append("<details class=\"tree-feature\" data-feature-id=\"").Append(E(featureId))
            .Append("\" open><summary><span class=\"tree-caret\">");
        AppendIcon(html, "icon-chevron", "tree-caret-icon");
        html.Append("</span><span class=\"tree-folder\">");
        AppendIcon(html, "icon-folder");
        html.Append("</span><span class=\"tree-feature-name\" onclick=\"event.preventDefault();event.stopPropagation();selectFeature('")
            .Append(E(featureId)).Append("')\">").Append(E(feature.Key))
            .AppendLine("</span></summary><div class=\"tree-children\">");
        var handledOutlines = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var outlines = featureScenarios
            .Where(x => !string.IsNullOrWhiteSpace(x.ScenarioOutlineName))
            .GroupBy(x => x.ScenarioOutlineName!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.ToArray(), StringComparer.OrdinalIgnoreCase);
        foreach (var scenario in featureScenarios)
        {
            var outlineName = scenario.ScenarioOutlineName;
            if (string.IsNullOrWhiteSpace(outlineName))
            {
                AppendTreeScenario(html, scenario, configuration, folderPath);
                continue;
            }

            if (!handledOutlines.Add(outlineName)) continue;
            var outlineScenarios = outlines[outlineName];
            if (outlineScenarios.Length > 1)
            {
                html.Append("<details class=\"tree-outline\" open><summary onclick=\"selectOutline('").Append(E(outlineScenarios[0].Id)).Append("')\"><span class=\"tree-caret\">");
                AppendIcon(html, "icon-chevron", "tree-caret-icon");
                html.Append("</span><span class=\"tree-outline-name\">").Append(E(outlineName))
                    .Append("</span><small>").Append(outlineScenarios.Length).AppendLine(" examples</small></summary><div>");
                foreach (var outlineScenario in outlineScenarios)
                    AppendTreeScenario(html, outlineScenario, configuration, folderPath);
                html.AppendLine("</div></details>");
            }
            else
            {
                AppendTreeScenario(html, outlineScenarios[0], configuration, folderPath);
            }
        }
        html.AppendLine("</div></details>");
    }

    private static string[] GetFeatureFolderSegments(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return [];
        var segments = folderPath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)
            .Where(x => x is not "." and not "..")
            .ToArray();
        var featuresIndex = Array.FindLastIndex(segments, x => string.Equals(x, "Features", StringComparison.OrdinalIgnoreCase));
        if (featuresIndex >= 0) return segments[(featuresIndex + 1)..];
        return Path.IsPathRooted(folderPath) ? segments.TakeLast(1).ToArray() : segments;
    }

    private static void AppendTreeFilter(StringBuilder html, string label, string status)
    {
        html.Append("<button type=\"button\" class=\"tree-filter\" data-tree-status=\"").Append(E(status)).Append("\" onclick=\"setTreeStatus('").Append(E(status))
            .Append("')\">");
        if (status == "Other") AppendIcon(html, "status-incomplete", "tree-filter-icon");
        else AppendStatusIcon(html, status, "tree-filter-icon");
        html.Append("<span>").Append(E(label)).AppendLine("</span></button>");
    }

    private static void AppendTreeScenario(
        StringBuilder html,
        ScenarioResult scenario,
        ReportingConfiguration configuration,
        IEnumerable<string>? searchContext = null)
    {
        var title = VisibleText(scenario.Title, scenario, configuration);
        var searchText = string.Join(" ", new[] { scenario.FeatureName, title, scenario.ScenarioOutlineName }
            .Concat(scenario.Tags)
            .Concat(scenario.Steps.Select(x => VisibleText(x.Text, scenario, configuration)))
            .Concat(searchContext ?? [])
            .Concat((scenario.ExampleValues ?? []).Select(x => VisibleExampleValue(x.Key, x.Value, configuration))));
        html.Append("<button type=\"button\" class=\"tree-scenario\" data-scenario-id=\"").Append(E(scenario.Id))
            .Append("\" data-status=\"").Append(E(scenario.Status.ToString())).Append("\" data-search=\"")
            .Append(E(searchText)).Append("\" onclick=\"selectScenario('").Append(E(scenario.Id)).Append("')\">");
        AppendStatusIcon(html, scenario.Status.ToString(), "tree-status-icon");
        html.Append("<span class=\"tree-scenario-title\">").Append(E(title)).Append("</span>");
        if (scenario.ExampleValues is { Count: > 0 } values)
            html.Append("<small class=\"tree-example\">").Append(E(string.Join(", ", values.Select(x => VisibleExampleValue(x.Key, x.Value, configuration))))).Append("</small>");
        html.AppendLine("</button>");
    }

    private static void AppendScenarioDetail(
        StringBuilder html,
        ScenarioResult scenario,
        FeatureResult? feature,
        ScenarioStatus featureStatus,
        string? outlineGroupId,
        ReportingConfiguration configuration)
    {
        html.Append("<section class=\"scenario-detail\" id=\"scenario-detail-").Append(E(scenario.Id)).Append("\"");
        if (outlineGroupId is not null) html.Append(" data-outline-id=\"").Append(E(outlineGroupId)).Append("\"");
        html.AppendLine(">");
        html.AppendLine("<div class=\"feature-context\">");
        AppendTags(html, feature?.Tags);
        html.Append("<h3 class=\"gherkin-heading\"><span class=\"gherkin-status\">");
        AppendStatusIcon(html, featureStatus.ToString());
        html.Append("</span>Feature: ").Append(E(feature?.Title ?? scenario.FeatureName)).AppendLine("</h3>");
        AppendGherkinDescription(html, feature?.Description, "feature-description");
        html.AppendLine("</div>");

        if (!string.IsNullOrWhiteSpace(scenario.RuleTitle))
        {
            html.AppendLine("<div class=\"rule-context\">");
            AppendTags(html, scenario.RuleTags);
            html.Append("<h4 class=\"rule-heading\">Rule: ").Append(E(scenario.RuleTitle)).AppendLine("</h4>");
            AppendGherkinDescription(html, scenario.RuleDescription, "rule-description");
            html.AppendLine("</div>");
        }

        AppendTags(html, scenario.Tags);
        html.Append("<div class=\"selected-scenario-heading\"><h3><span class=\"gherkin-status\">");
        AppendStatusIcon(html, scenario.Status.ToString());
        html.Append("</span>Scenario: ").Append(E(VisibleText(scenario.Title, scenario, configuration)))
            .Append("</h3><span class=\"summary-duration\">").Append(E(FormatDuration(scenario.Duration))).AppendLine("</span></div>");
        if (!string.IsNullOrWhiteSpace(scenario.Description))
            AppendGherkinDescription(html, VisibleText(scenario.Description, scenario, configuration), "scenario-description");
        html.Append("<div class=\"time-grid\"><span><b>Started</b>").Append(E(FormatTime(scenario.StartTime, configuration)))
            .Append("</span><span><b>Ended</b>").Append(E(scenario.EndTime is null ? "In progress" : FormatTime(scenario.EndTime.Value, configuration)))
            .Append("</span><span><b>Duration</b>").Append(E(FormatDuration(scenario.Duration))).AppendLine("</span></div>");
        AppendExamplesTable(html, scenario, configuration);
        foreach (var step in scenario.Steps) AppendStep(html, step, configuration, scenario);
        if (configuration.ShowAttachments) foreach (var attachment in scenario.Attachments) AppendAttachment(html, attachment, configuration);
        if (configuration.ShowLogs) foreach (var log in scenario.Logs) AppendLog(html, log, configuration);
        var hasStepException = scenario.Steps.Any(x => !string.IsNullOrWhiteSpace(x.ErrorMessage) || !string.IsNullOrWhiteSpace(x.StackTrace));
        if (!hasStepException && (!string.IsNullOrWhiteSpace(scenario.ErrorMessage) || !string.IsNullOrWhiteSpace(scenario.StackTrace)))
            AppendException(html, scenario.ErrorMessage, scenario.ExceptionType, scenario.StackTrace);
        html.AppendLine("</section>");
    }

    private static void AppendTags(StringBuilder html, IEnumerable<string>? tags)
    {
        var values = tags?.ToArray() ?? [];
        if (values.Length == 0) return;
        html.AppendLine("<div class=\"tag-list\">");
        foreach (var tag in values) html.Append("<span class=\"tag\">@").Append(E(tag.TrimStart('@'))).Append("</span>");
        html.AppendLine("</div>");
    }

    private static void AppendGherkinDescription(StringBuilder html, string? description, string cssClass)
    {
        if (string.IsNullOrWhiteSpace(description)) return;
        html.Append("<div class=\"gherkin-description ").Append(E(cssClass)).AppendLine("\">");
        foreach (var line in description.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            html.Append("<p>").Append(E(line)).AppendLine("</p>");
        html.AppendLine("</div>");
    }

    private static ScenarioStatus GetFeatureStatus(ScenarioResult[] scenarios)
    {
        if (scenarios.Any(x => x.Status == ScenarioStatus.Failed)) return ScenarioStatus.Failed;
        if (scenarios.Any(x => x.Status is ScenarioStatus.Pending or ScenarioStatus.Undefined)) return ScenarioStatus.Pending;
        if (scenarios.Length > 0 && scenarios.All(x => x.Status == ScenarioStatus.Skipped)) return ScenarioStatus.Skipped;
        return ScenarioStatus.Passed;
    }

    private static void AppendFeaturesView(StringBuilder html, ScenarioResult[] scenarios)
    {
        html.AppendLine("<section class=\"report-view\" id=\"view-features\" role=\"tabpanel\"><h1>Features</h1>");
        AppendFeatureAnalytics(html, scenarios);
        html.AppendLine("</section>");
    }

    private static void AppendPropertiesView(StringBuilder html, ExecutionReport report)
    {
        html.AppendLine("<section class=\"report-view\" id=\"view-properties\" role=\"tabpanel\"><h1>Properties</h1>");
        AppendEnvironmentTable(html, report);
        html.AppendLine("</section>");
    }

    private static void AppendResults(StringBuilder html, ExecutionReport report, ScenarioResult[] scenarios, StatusCounts counts)
    {
        html.AppendLine("<section class=\"report-view\" id=\"view-scenarios\" role=\"tabpanel\"><h1>Scenarios</h1><div class=\"summary-grid\">");
        SummaryCard(html, "Total Scenarios", scenarios.Length.ToString(CultureInfo.InvariantCulture), $"{counts.Passed} passed · {counts.Failed} failed · {counts.Skipped} skipped");
        SummaryCard(html, "Passed", counts.Passed.ToString(CultureInfo.InvariantCulture), Percent(counts.Passed, scenarios.Length));
        SummaryCard(html, "Failed", counts.Failed.ToString(CultureInfo.InvariantCulture), Percent(counts.Failed, scenarios.Length));
        SummaryCard(html, "Start", FormatTime(report.Run.StartTime, report.Configuration), "Test execution");
        SummaryCard(html, "Time Taken", FormatDuration(report.Run.Duration), $"Ended {FormatTime(report.Run.EndTime ?? report.Run.ReportGeneratedTime, report.Configuration)}");
        html.AppendLine("</div><div class=\"filter-bar\"><label class=\"search-filter\">");
        AppendIcon(html, "icon-search", "filter-icon");
        html.AppendLine("<input id=\"search\" type=\"search\" aria-label=\"Search scenarios, steps, tags\" placeholder=\"Search scenarios, steps, tags\" oninput=\"filterScenarios()\"></label><label class=\"status-filter\">");
        html.Append("<span id=\"statusFilterIcon\" class=\"filter-icon\" aria-hidden=\"true\">");
        AppendIcon(html, "filter", "filter-icon");
        html.AppendLine("</span><select id=\"statusFilter\" aria-label=\"Filter by status\" onchange=\"filterScenarios();updateStatusFilterIcon()\"><option value=\"\">All statuses</option><option>Passed</option><option>Failed</option><option>Skipped</option><option>Pending</option><option>Undefined</option></select></label></div>");
        if (report.Configuration.GroupScenariosByFeature)
        {
            foreach (var feature in scenarios.GroupBy(x => x.FeatureName).OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                html.Append("<details class=\"feature-group\" open><summary><strong>").Append(E(feature.Key))
                    .Append("</strong><span data-visible-count>").Append(feature.Count()).Append(" scenarios</span></summary><div>");
                foreach (var scenario in feature.OrderBy(x => x.StartTime))
                    AppendScenario(html, scenario, report.Configuration);
                html.AppendLine("</div></details>");
            }
        }
        else
        {
            foreach (var scenario in scenarios.OrderBy(x => x.StartTime))
                AppendScenario(html, scenario, report.Configuration);
        }
        if (scenarios.Length == 0) html.AppendLine("<p class=\"empty\">No scenarios were captured for this run.</p>");
        html.AppendLine("</section>");
    }

    private static void AppendScenario(StringBuilder html, ScenarioResult scenario, ReportingConfiguration configuration)
    {
        var exampleValues = scenario.ExampleValues ?? [];
        var searchText = string.Join(" ",
            new[] { scenario.FeatureName, VisibleText(scenario.Title, scenario, configuration), VisibleText(scenario.Description, scenario, configuration) }
                .Concat(scenario.Tags)
                .Concat(scenario.Steps.Select(x => VisibleText(x.Text, scenario, configuration)))
                .Concat(exampleValues.Select(x => VisibleExampleValue(x.Key, x.Value, configuration))));
        html.Append("<article class=\"scenario-card\" data-scenario-id=\"").Append(E(scenario.Id)).Append("\" data-status=\"").Append(E(scenario.Status.ToString())).Append("\" data-search=\"")
            .Append(E(searchText)).Append("\"><button class=\"scenario-summary\" type=\"button\" aria-expanded=\"false\" aria-controls=\"scenario-inline-")
            .Append(E(scenario.Id)).Append("\" aria-label=\"View steps and logs for ").Append(E(VisibleText(scenario.Title, scenario, configuration)))
            .Append("\" onclick=\"selectScenarioInResults('").Append(E(scenario.Id)).Append("',this)\"><span class=\"scenario-heading\"><strong>").Append(E(VisibleText(scenario.Title, scenario, configuration)))
            .Append("</strong><small>").Append(E(scenario.FeatureName)).Append("</small></span>");
        AppendStatusBadge(html, "status-pill", scenario.Status.ToString());
        html.Append("<span class=\"summary-duration\">").Append(E(FormatDuration(scenario.Duration)))
            .Append("</span><span class=\"scenario-toggle\" aria-hidden=\"true\">");
        AppendIcon(html, "icon-chevron", "scenario-toggle-icon");
        html.Append("</span></button><div class=\"scenario-inline-detail\" id=\"scenario-inline-").Append(E(scenario.Id)).AppendLine("\" hidden></div></article>");
    }

    private static void AppendExamplesTable(StringBuilder html, ScenarioResult scenario, ReportingConfiguration configuration)
    {
        if (scenario.ExampleValues is not { Count: > 0 } values) return;
        var headers = values.Keys.ToArray();
        var row = values.Select(entry => VisibleExampleValue(entry.Key, entry.Value, configuration)).ToArray();
        var widths = headers.Select((header, index) => Math.Max(header.Length, row[index].Length)).ToArray();
        html.AppendLine("<div class=\"examples-section\"><strong>Examples:</strong><pre class=\"examples-table\" aria-label=\"Examples table\">");
        html.Append(E(FormatExamplesRow(headers, widths))).AppendLine();
        html.Append(E(FormatExamplesRow(row, widths))).AppendLine();
        html.AppendLine("</pre></div>");
    }

    private static string FormatExamplesRow(IReadOnlyList<string> values, IReadOnlyList<int> widths)
    {
        var row = new StringBuilder("|");
        for (var index = 0; index < values.Count; index++)
            row.Append(' ').Append(values[index].PadRight(widths[index])).Append(" |");
        return row.ToString();
    }

    private static string? VisibleText(string? text, ScenarioResult scenario, ReportingConfiguration configuration)
    {
        if (text is null || scenario.ExampleValues is null) return text;
        foreach (var (key, value) in scenario.ExampleValues)
        {
            var display = VisibleExampleValue(key, value, configuration);
            text = text.Replace($"<{key}>", display, StringComparison.Ordinal);
            if (!string.Equals(value, display, StringComparison.Ordinal) && value.Length > 0)
                text = text.Replace(value, display, StringComparison.Ordinal);
        }
        return text;
    }

    private static string VisibleExampleValue(string key, string value, ReportingConfiguration configuration)
        => configuration.MaskSensitiveValues.TryGetValue(key, out var replacement) ? replacement : value;

    private static void AppendEnvironmentTable(StringBuilder html, ExecutionReport report)
    {
        var environment = report.Environment;
        var rows = new List<KeyValuePair<string, string>>();
        AddEnvironmentRow(rows, "Project", report.Configuration.ProjectName);
        AddEnvironmentRow(rows, "Execution", report.Configuration.ExecutionName);
        AddEnvironmentRow(rows, "Execution date", FormatTime(report.Run.ReportGeneratedTime, report.Configuration));
        AddEnvironmentRow(rows, "Environment", environment.EnvironmentName);
        AddEnvironmentRow(rows, "Base URL", environment.BaseUrl ?? environment.ApplicationUrl);
        AddEnvironmentRow(rows, "Browser", environment.Browser);
        AddEnvironmentRow(rows, "Browser version", environment.BrowserVersion);
        AddEnvironmentRow(rows, "Operating system", environment.OperatingSystem ?? RuntimeInformation.OSDescription);
        AddEnvironmentRow(rows, ".NET runtime", environment.DotNetVersion ?? RuntimeInformation.FrameworkDescription);
        AddEnvironmentRow(rows, ".NET version", System.Environment.Version.ToString());
        AddEnvironmentRow(rows, "Build number", environment.BuildNumber);
        AddEnvironmentRow(rows, "Branch", environment.Branch);
        AddEnvironmentRow(rows, "Test suite", environment.TestSuite);
        AddEnvironmentRow(rows, "Execution machine", environment.ExecutionMachine ?? System.Environment.MachineName);
        AddEnvironmentRow(rows, "Tester", environment.Tester);
        foreach (var (key, value) in environment.Custom) AddEnvironmentRow(rows, key, value);

        html.AppendLine("<article class=\"wide-card environment-card\"><h2>Environment details</h2><div class=\"table-scroll\"><table><tbody>");
        foreach (var (key, value) in rows)
            html.Append("<tr><th>").Append(E(key)).Append("</th><td>").Append(E(value)).AppendLine("</td></tr>");
        html.AppendLine("</tbody></table></div></article>");
    }

    private static void AddEnvironmentRow(List<KeyValuePair<string, string>> rows, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) rows.Add(new KeyValuePair<string, string>(key, value));
    }

    private static void AppendStep(StringBuilder html, StepResult step, ReportingConfiguration configuration, ScenarioResult scenario)
    {
        var text = VisibleText(step.Text, scenario, configuration);
        html.Append("<details class=\"step-block ").Append(step.Status).Append("\"><summary class=\"step-topline\"><span class=\"step-status-icon\" role=\"img\" aria-label=\"")
            .Append(E(step.Status.ToString())).Append("\" title=\"").Append(E(step.Status.ToString())).Append("\">");
        AppendStatusIcon(html, step.Status.ToString());
        html.Append("</span><span class=\"step-keyword ").Append(StepKeywordClass(step.Keyword)).Append("\">").Append(E(step.Keyword))
            .Append("</span><span class=\"step-text\" title=\"").Append(E(text)).Append("\">").Append(E(text))
            .Append("</span><span class=\"step-duration\">").Append(E(FormatDuration(step.Duration)))
            .Append("</span>");
        html.Append("<span class=\"step-toggle\" aria-hidden=\"true\">");
        AppendIcon(html, "icon-chevron", "step-toggle-icon");
        html.Append("</span></summary><div class=\"step-details\">");
        if (configuration.ShowStepTimestamps)
            html.Append("<div class=\"step-times\"><span>Start: ").Append(E(FormatTime(step.StartTime, configuration))).Append("</span><span>End: ")
                .Append(E(step.EndTime is null ? "In progress" : FormatTime(step.EndTime.Value, configuration))).Append("</span></div>");
        if (!string.IsNullOrWhiteSpace(step.ErrorMessage) || !string.IsNullOrWhiteSpace(step.StackTrace))
        {
            html.Append("<div class=\"step-error\"><strong>").Append(E(step.ExceptionType ?? "Exception")).Append("</strong>");
            if (!string.IsNullOrWhiteSpace(step.ErrorMessage)) html.Append("<p>").Append(E(step.ErrorMessage)).Append("</p>");
            if (!string.IsNullOrWhiteSpace(step.StackTrace)) html.Append("<pre>").Append(E(step.StackTrace)).Append("</pre>");
            html.Append("</div>");
        }
        if (configuration.ShowLogs) foreach (var log in step.Logs) AppendLog(html, log, configuration);
        if (configuration.ShowAttachments) foreach (var attachment in step.Attachments) AppendAttachment(html, attachment, configuration);
        html.AppendLine("</div></details>");
    }

    private static string StepKeywordClass(string keyword) => keyword.Trim().ToLowerInvariant() switch
    {
        "given" => "gherkin-given",
        "when" => "gherkin-when",
        "then" => "gherkin-then",
        "and" or "but" => "gherkin-and",
        _ => "gherkin-other"
    };

    private static void AppendAnalytics(
        StringBuilder html,
        ExecutionReport report,
        ScenarioResult[] scenarios,
        StepResult[] steps,
        StatusCounts scenarioCounts,
        StatusCounts stepCounts,
        StatusCounts featureCounts)
    {
        var total = scenarios.Length;
        html.AppendLine("<section class=\"report-view\" id=\"view-analytics\" role=\"tabpanel\"><h1>Analytics</h1><div class=\"summary-grid analytics-summary\">");
        SummaryCard(html, "Features", report.Features.Count.ToString(CultureInfo.InvariantCulture), $"{featureCounts.Passed} passed · {featureCounts.Failed} failed · {featureCounts.Skipped} skipped");
        SummaryCard(html, "Scenarios", total.ToString(CultureInfo.InvariantCulture), $"{scenarioCounts.Passed} passed · {scenarioCounts.Failed} failed · {scenarioCounts.Skipped} skipped");
        SummaryCard(html, "Start", FormatTime(report.Run.StartTime, report.Configuration), "Test execution");
        SummaryCard(html, "Time Taken", FormatDuration(report.Run.Duration), $"Pass rate {Percent(scenarioCounts.Passed, total)}");
        html.AppendLine("</div>");
        html.AppendLine("<div class=\"chart-grid\">");
        AppendDonutCard(html, "Features", featureCounts, report.Features.Count);
        AppendDonutCard(html, "Scenarios", scenarioCounts, total);
        AppendDonutCard(html, "Steps", stepCounts, steps.Length);
        html.AppendLine("</div>");
        AppendTimeline(html, scenarios);
        AppendTagAnalytics(html, scenarios);
        AppendFeatureAnalytics(html, scenarios);
        AppendSlowTests(html, scenarios, report.Configuration);
        html.AppendLine("</section>");
    }

    private static void AppendDonutCard(StringBuilder html, string title, StatusCounts counts, int total)
    {
        html.Append("<article class=\"chart-card\"><h2>").Append(E(title)).Append("</h2><div class=\"donut-row\"><div class=\"donut\" role=\"img\" aria-label=\"")
            .Append(E($"{title}: {counts.Passed} passed, {counts.Failed} failed, {counts.Skipped} skipped, {counts.Other} other"))
            .Append("\" style=\"--passed:").Append(PercentNumber(counts.Passed, total)).Append("%;--failed:")
            .Append(PercentNumber(counts.Failed, total)).Append("%;--skipped:").Append(PercentNumber(counts.Skipped, total))
            .Append("%\"><span>").Append(total).Append("</span></div><div class=\"legend\">");
        Legend(html, "Passed", counts.Passed, "Passed");
        Legend(html, "Failed", counts.Failed, "Failed");
        Legend(html, "Skipped", counts.Skipped, "Skipped");
        if (counts.Other > 0) Legend(html, "Pending / undefined", counts.Other, "Undefined");
        html.Append("</div><div class=\"chart-rate\">");
        AppendStatusIcon(html, "Failed");
        html.Append("<strong>").Append(E(Percent(counts.Failed, total))).Append("</strong><small>failed</small></div></div><p class=\"chart-foot\">")
            .Append(counts.Passed).Append(" passed, ").Append(counts.Failed).Append(" failed and ").Append(counts.Skipped).Append(" skipped</p></article>");
    }

    private static void AppendTimeline(StringBuilder html, ScenarioResult[] scenarios)
    {
        html.AppendLine("<article class=\"wide-card timeline-card\"><h2>Timeline</h2>");
        if (scenarios.Length == 0)
        {
            html.AppendLine("<p class=\"empty\">No scenario durations recorded.</p></article>");
            return;
        }
        var max = Math.Max(1, scenarios.Max(x => x.Duration.TotalMilliseconds));
        html.AppendLine("<div class=\"timeline-list\">");
        foreach (var scenario in scenarios.OrderBy(x => x.StartTime))
        {
            var width = Math.Clamp(scenario.Duration.TotalMilliseconds / max * 100, 1, 100);
            html.Append("<div class=\"timeline-row\"><span class=\"timeline-label\" title=\"").Append(E(scenario.Title)).Append("\">");
            AppendStatusIcon(html, scenario.Status.ToString());
            html.Append("<span>").Append(E(Shorten(scenario.Title, 28)))
                .Append("</span></span><div class=\"timeline-track\"><div class=\"timeline-segment ").Append(scenario.Status).Append("\" style=\"width:")
                .Append(width.ToString("0.##", CultureInfo.InvariantCulture)).Append("%\" title=\"").Append(E(FormatDuration(scenario.Duration))).Append("\"></div></div><small>")
                .Append(E(FormatDuration(scenario.Duration))).Append("</small></div>");
        }
        html.AppendLine("</div></article>");
    }

    private static void AppendTagAnalytics(StringBuilder html, ScenarioResult[] scenarios)
    {
        var groups = scenarios.SelectMany(s => s.Tags.Select(tag => (tag, Scenario: s)))
            .GroupBy(x => x.tag, StringComparer.OrdinalIgnoreCase).OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase);
        html.AppendLine("<article class=\"wide-card\"><h2>Tags</h2><div class=\"table-scroll\"><table><thead><tr><th>Tag</th><th>Total</th>");
        AppendStatusHeading(html, "Passed");
        AppendStatusHeading(html, "Failed");
        html.Append("<th>Other</th><th>Pass rate</th></tr></thead><tbody>");
        foreach (var group in groups)
        {
            var tagged = group.Select(x => x.Scenario).ToArray();
            var passed = tagged.Count(x => x.Status == ScenarioStatus.Passed);
            var failed = tagged.Count(x => x.Status == ScenarioStatus.Failed);
            var other = tagged.Length - passed - failed;
            html.Append("<tr><td>@").Append(E(group.Key)).Append("</td><td>").Append(tagged.Length).Append("</td><td>")
                .Append(passed).Append("</td><td>").Append(failed).Append("</td><td>").Append(other).Append("</td><td>")
                .Append(E(Percent(passed, tagged.Length))).Append("</td></tr>");
        }
        html.AppendLine("</tbody></table></div></article>");
    }

    private static void AppendFeatureAnalytics(StringBuilder html, ScenarioResult[] scenarios)
    {
        html.AppendLine("<article class=\"wide-card\"><h2>Feature results</h2><div class=\"table-scroll\"><table><thead><tr><th>Feature</th><th>Scenarios</th>");
        AppendStatusHeading(html, "Passed");
        AppendStatusHeading(html, "Failed");
        AppendStatusHeading(html, "Skipped");
        html.Append("<th>Avg duration</th></tr></thead><tbody>");
        foreach (var group in scenarios.GroupBy(x => x.FeatureName).OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            var items = group.ToArray();
            html.Append("<tr><td>").Append(E(group.Key)).Append("</td><td>").Append(items.Length).Append("</td><td>")
                .Append(items.Count(x => x.Status == ScenarioStatus.Passed)).Append("</td><td>")
                .Append(items.Count(x => x.Status == ScenarioStatus.Failed)).Append("</td><td>")
                .Append(items.Count(x => x.Status == ScenarioStatus.Skipped)).Append("</td><td>")
                .Append(E(FormatDuration(Average(items.Select(x => x.Duration))))).Append("</td></tr>");
        }
        html.AppendLine("</tbody></table></div></article>");
    }

    private static void AppendSlowTests(StringBuilder html, ScenarioResult[] scenarios, ReportingConfiguration configuration)
    {
        html.AppendLine("<div class=\"slow-grid\"><article class=\"wide-card\"><h2>Slowest scenarios</h2><ol>");
        foreach (var scenario in scenarios.OrderByDescending(x => x.Duration).Take(5))
            html.Append("<li><span>").Append(E(VisibleText(scenario.Title, scenario, configuration))).Append("</span><strong>").Append(E(FormatDuration(scenario.Duration))).Append("</strong></li>");
        html.AppendLine("</ol></article><article class=\"wide-card\"><h2>Slowest steps</h2><ol>");
        foreach (var entry in scenarios.SelectMany(scenario => scenario.Steps.Select(step => (Scenario: scenario, Step: step)))
                     .OrderByDescending(x => x.Step.Duration).Take(5))
            html.Append("<li><span>").Append(E(entry.Step.Keyword + " " + VisibleText(entry.Step.Text, entry.Scenario, configuration))).Append("</span><strong>").Append(E(FormatDuration(entry.Step.Duration))).Append("</strong></li>");
        html.AppendLine("</ol></article></div>");
    }

    private static void AppendAttachment(StringBuilder html, ReportAttachment attachment, ReportingConfiguration configuration)
    {
        html.Append("<div class=\"attachment\"><span>Attachment: ").Append(E(attachment.Name)).Append("</span>");
        if (!configuration.EmbedAttachmentsForSharing)
        {
            html.Append("<small>Not embedded in the shareable HTML.</small></div>");
            return;
        }
        if (!File.Exists(attachment.FilePath))
        {
            html.Append("<small>Attachment file is missing and could not be embedded.</small></div>");
            return;
        }
        var info = new FileInfo(attachment.FilePath);
        if (info.Length > configuration.MaxEmbeddedAttachmentBytes)
        {
            html.Append("<small>Attachment exceeds the configured embedding limit (")
                .Append(configuration.MaxEmbeddedAttachmentBytes.ToString(CultureInfo.InvariantCulture)).Append(" bytes).</small></div>");
            return;
        }
        var data = Convert.ToBase64String(File.ReadAllBytes(attachment.FilePath));
        var imageType = attachment.ContentType.ToLowerInvariant() is "image/png" or "image/jpeg" or "image/gif" or "image/webp";
        var embeddedType = imageType ? attachment.ContentType.ToLowerInvariant() : "application/octet-stream";
        var dataUri = $"data:{embeddedType};base64,{data}";
        if (imageType)
            html.Append("<a href=\"").Append(dataUri).Append("\" target=\"_blank\" rel=\"noopener\" onclick=\"openEmbeddedImage(event,this)\"><img class=\"attachment-image\" alt=\"")
                .Append(E(attachment.Name)).Append("\" src=\"").Append(dataUri).Append("\"></a>");
        else
            html.Append("<a download=\"").Append(E(Path.GetFileName(attachment.Name))).Append("\" href=\"").Append(dataUri).Append("\">Download embedded attachment</a>");
        html.AppendLine("</div>");
    }

    private static void AppendException(StringBuilder html, string? message, string? type, string? stackTrace)
    {
        html.Append("<details class=\"scenario-exception\"><summary>");
        AppendStatusIcon(html, "Warning");
        html.Append(" Scenario exception details</summary><div class=\"exception-content\"><strong>")
            .Append(E(type ?? "Exception")).Append("</strong><p>").Append(E(message ?? "")).Append("</p>");
        if (!string.IsNullOrWhiteSpace(stackTrace)) html.Append("<pre>").Append(E(stackTrace)).Append("</pre>");
        html.AppendLine("</div></details>");
    }

    private static void AppendLog(StringBuilder html, ReportLog log, ReportingConfiguration configuration)
    {
        var level = log.Level.ToString();
        if (log.JsonPayload is not null)
        {
            var format = log.PayloadFormat ?? "JSON";
            html.Append("<div class=\"log-line log-payload-line\"><div class=\"log-json\" data-payload-format=\"").Append(E(format))
                .Append("\"><div class=\"payload-heading\"><div class=\"payload-meta\"><time>").Append(E(FormatTime(log.Timestamp, configuration)))
                .Append("</time><span class=\"log-level ").Append(E(level)).Append("\" title=\"").Append(E(level))
                .Append("\" role=\"img\" aria-label=\"").Append(E(level)).Append("\">");
            AppendStatusIcon(html, level);
            html.Append("</span><strong>").Append(E(log.Message)).Append("</strong></div><div class=\"payload-actions\">")
                .Append("<button class=\"payload-action copy-payload\" type=\"button\" onclick=\"copyPayload(this)\" aria-label=\"Copy ").Append(E(format)).Append(" payload\" title=\"Copy payload\"><svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><rect x=\"8\" y=\"8\" width=\"12\" height=\"12\" rx=\"2\"/><path d=\"M16 8V5a2 2 0 0 0-2-2H5a2 2 0 0 0-2 2v9a2 2 0 0 0 2 2h3\"/></svg></button>")
                .Append("<button class=\"payload-action expand-payload\" type=\"button\" onclick=\"expandPayload(this)\" aria-label=\"Expand ").Append(E(format)).Append(" payload\" title=\"Expand payload\"><svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"M8 3H5a2 2 0 0 0-2 2v3m13-5h3a2 2 0 0 1 2 2v3M3 16v3a2 2 0 0 0 2 2h3m13-5v3a2 2 0 0 1-2 2h-3\"/></svg></button></div></div><pre><code>");
            AppendHighlightedPayload(html, log.JsonPayload, format);
            html.AppendLine("</code></pre></div></div>");
            return;
        }

        html.Append("<div class=\"log-line\"><time>").Append(E(FormatTime(log.Timestamp, configuration))).Append("</time><span class=\"log-level ")
            .Append(E(level)).Append("\" title=\"").Append(E(level)).Append("\" role=\"img\" aria-label=\"").Append(E(level)).Append("\">");
        AppendStatusIcon(html, level);
        html.Append("</span><span class=\"log-content\">");
        html.Append(configuration.EnableFormattedLogMessages && log.Formatted ? FormatMessage(log.Message) : E(log.Message));
        html.AppendLine("</span></div>");
    }

    private static void AppendPayloadDialog(StringBuilder html)
    {
        html.AppendLine("<dialog class=\"payload-dialog\" id=\"payloadDialog\" aria-labelledby=\"payloadDialogTitle\"><div class=\"payload-dialog-heading\"><strong id=\"payloadDialogTitle\">Payload</strong><div class=\"payload-actions\"><button class=\"payload-action\" type=\"button\" onclick=\"copyExpandedPayload(this)\" aria-label=\"Copy expanded payload\" title=\"Copy payload\"><svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><rect x=\"8\" y=\"8\" width=\"12\" height=\"12\" rx=\"2\"/><path d=\"M16 8V5a2 2 0 0 0-2-2H5a2 2 0 0 0-2 2v9a2 2 0 0 0 2 2h3\"/></svg></button><button class=\"payload-action\" type=\"button\" onclick=\"closePayload()\" aria-label=\"Close expanded payload\" title=\"Close\">×</button></div></div><pre><code id=\"payloadDialogCode\"></code></pre></dialog>");
    }

    private static void AppendHighlightedPayload(StringBuilder html, string content, string? format)
    {
        var tokens = string.Equals(format, "JSON", StringComparison.OrdinalIgnoreCase)
            ? JsonTokens
            : string.Equals(format, "XML", StringComparison.OrdinalIgnoreCase) ? XmlTokens : null;
        if (tokens is null)
        {
            html.Append(E(content));
            return;
        }

        var position = 0;
        foreach (Match match in tokens.Matches(content))
        {
            html.Append(E(content[position..match.Index]));
            if (string.Equals(format, "JSON", StringComparison.OrdinalIgnoreCase))
            {
                var token = match.Groups["string"];
                if (token.Success)
                {
                    var className = match.Groups["colon"].Success ? "json-key" : "json-string";
                    html.Append("<span class=\"").Append(className).Append("\">").Append(E(token.Value)).Append("</span>");
                    if (match.Groups["colon"].Success) html.Append(E(match.Groups["colon"].Value));
                }
                else if (match.Groups["literal"].Success)
                {
                    var value = match.Groups["literal"].Value;
                    var className = value is "true" or "false" ? "json-boolean" : value == "null" ? "json-null" : "json-number";
                    html.Append("<span class=\"").Append(className).Append("\">").Append(E(value)).Append("</span>");
                }
                else html.Append(E(match.Value));
            }
            else
            {
                var isEntity = match.Value.StartsWith('&');
                html.Append("<span class=\"").Append(isEntity ? "xml-entity" : "xml-tag")
                    .Append("\">").Append(E(match.Value)).Append("</span>");
            }
            position = match.Index + match.Length;
        }
        html.Append(E(content[position..]));
    }

    private static string FormatMessage(string value)
    {
        var html = new StringBuilder(value.Length + 32);
        var position = 0;
        foreach (Match match in FormattingTokens.Matches(value))
        {
            html.Append(E(value[position..match.Index]));
            if (match.Groups["bold"].Success)
                html.Append("<strong>").Append(E(match.Groups["bold"].Value)).Append("</strong>");
            else if (match.Groups["italic"].Success)
                html.Append("<em>").Append(E(match.Groups["italic"].Value)).Append("</em>");
            else
                html.Append("<span style=\"color:").Append(match.Groups["color"].Value).Append("\">")
                    .Append(E(match.Groups["colored"].Value)).Append("</span>");
            position = match.Index + match.Length;
        }
        html.Append(E(value[position..]));
        return html.ToString();
    }

    private static void AppendIconDefinitions(StringBuilder html)
    {
        html.AppendLine("""
            <svg class="icon-definitions" aria-hidden="true" focusable="false">
              <symbol id="status-passed" viewBox="0 0 24 24"><circle cx="12" cy="12" r="11" fill="#16a36a"/><path d="m6.5 12.5 3.7 3.7 7.5-8" fill="none" stroke="#fff" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"/></symbol>
              <symbol id="status-failed" viewBox="0 0 24 24"><circle cx="12" cy="12" r="11" fill="#e23d51"/><path d="m8 8 8 8m0-8-8 8" fill="none" stroke="#fff" stroke-width="2.4" stroke-linecap="round"/></symbol>
              <symbol id="status-skipped" viewBox="0 0 24 24"><circle cx="12" cy="12" r="11" fill="#9ca3af"/><path d="M6.5 12h11" stroke="#fff" stroke-width="2.4" stroke-linecap="round"/></symbol>
              <symbol id="status-warning" viewBox="0 0 24 24"><path d="M12 1.8 23 21H1z" fill="#eab308" stroke="#c58b05" stroke-width="1.2" stroke-linejoin="round"/><path d="M12 8v6" stroke="#fff" stroke-width="2.2" stroke-linecap="round"/><circle cx="12" cy="17.4" r="1.2" fill="#fff"/></symbol>
              <symbol id="status-incomplete" viewBox="0 0 24 24"><circle cx="12" cy="12" r="11" fill="#f5b400"/><path d="M12 6.5v7" stroke="#fff" stroke-width="2.2" stroke-linecap="round"/><circle cx="12" cy="17" r="1.2" fill="#fff"/></symbol>
              <symbol id="status-pending" viewBox="0 0 24 24"><circle cx="12" cy="12" r="11" fill="#eab308"/><circle cx="12" cy="12" r="6.8" fill="none" stroke="#fff" stroke-width="1.8"/><path d="M12 8v4l2.8 1.8" fill="none" stroke="#fff" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/></symbol>
              <symbol id="status-danger" viewBox="0 0 24 24"><path d="M7 1.5h10L22.5 7v10L17 22.5H7L1.5 17V7z" fill="#b42332"/><path d="M12 6.5v7" stroke="#fff" stroke-width="2.2" stroke-linecap="round"/><circle cx="12" cy="17" r="1.3" fill="#fff"/></symbol>
              <symbol id="status-info" viewBox="0 0 24 24"><circle cx="12" cy="12" r="11" fill="#2584d8"/><circle cx="12" cy="7.3" r="1.3" fill="#fff"/><path d="M12 10.5v7" stroke="#fff" stroke-width="2.2" stroke-linecap="round"/></symbol>
              <symbol id="status-debug" viewBox="0 0 24 24"><circle cx="10.5" cy="10.5" r="6.5" fill="none" stroke="#64748b" stroke-width="2.2"/><path d="m15.5 15.5 5 5" stroke="#64748b" stroke-width="2.2" stroke-linecap="round"/></symbol>
              <symbol id="nav-results" viewBox="0 0 24 24"><rect x="3.5" y="3.5" width="17" height="17" rx="2.5" fill="none" stroke="currentColor" stroke-width="1.8"/><path d="M8 8h9M8 12h9M8 16h6" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"/></symbol>
              <symbol id="nav-analytics" viewBox="0 0 24 24"><path d="M4 20V12h4v8zm6 0V5h4v15zm6 0V9h4v11z" fill="currentColor"/></symbol>
              <symbol id="icon-chevron" viewBox="0 0 24 24"><path d="m6 9 6 6 6-6" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></symbol>
              <symbol id="metric-total" viewBox="0 0 24 24"><rect x="3" y="3" width="18" height="18" rx="4" fill="none" stroke="#3b82f6" stroke-width="2"/><path d="M8 8h8M8 12h8M8 16h5" stroke="#3b82f6" stroke-width="2" stroke-linecap="round"/></symbol>
              <symbol id="metric-clock" viewBox="0 0 24 24"><circle cx="12" cy="12" r="9" fill="none" stroke="#7c5ce7" stroke-width="2"/><path d="M12 7v5l3 2" fill="none" stroke="#7c5ce7" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></symbol>
              <symbol id="metric-duration" viewBox="0 0 24 24"><circle cx="12" cy="13" r="8" fill="none" stroke="#e99a21" stroke-width="2"/><path d="M9 2h6m-3 2v2m6.5 1.5 1.5-1.5M12 9v4l3 2" fill="none" stroke="#e99a21" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></symbol>
              <symbol id="metric-file" viewBox="0 0 24 24"><path d="M5 2.8h9l5 5V21H5z" fill="none" stroke="#0d9caa" stroke-width="1.8" stroke-linejoin="round"/><path d="M14 3v5h5M8 13h8M8 17h8" stroke="#0d9caa" stroke-width="1.8" stroke-linecap="round"/></symbol>
              <symbol id="metric-scenarios" viewBox="0 0 24 24"><rect x="4" y="4" width="16" height="16" rx="3" fill="none" stroke="#3b82f6" stroke-width="1.8"/><path d="m8 12 2.5 2.5L16 9" fill="none" stroke="#3b82f6" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></symbol>
              <symbol id="filter" viewBox="0 0 24 24"><path d="M3 5h18l-7 8v5l-4 2v-7z" fill="none" stroke="#64748b" stroke-width="1.8" stroke-linejoin="round"/></symbol>
              <symbol id="icon-search" viewBox="0 0 24 24"><circle cx="10.8" cy="10.8" r="6.8" fill="none" stroke="#64748b" stroke-width="1.8"/><path d="m16 16 5 5" stroke="#64748b" stroke-width="1.8" stroke-linecap="round"/></symbol>
              <symbol id="icon-folder" viewBox="0 0 24 24"><path d="M2.5 6.5a2 2 0 0 1 2-2h5l2 2h8a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2h-15a2 2 0 0 1-2-2z" fill="#f3bd55" stroke="#d89a2b" stroke-width="1.4" stroke-linejoin="round"/><path d="M2.8 9h18.4" stroke="#d89a2b" stroke-width="1.2"/></symbol>
            </svg>
            """);
    }

    private static void AppendIcon(StringBuilder html, string symbol, string cssClass = "ui-icon")
    {
        html.Append("<svg class=\"ui-icon");
        if (cssClass != "ui-icon") html.Append(' ').Append(cssClass);
        html.Append("\" aria-hidden=\"true\" focusable=\"false\"><use href=\"#").Append(symbol).Append("\"></use></svg>");
    }

    private static void AppendStatusIcon(StringBuilder html, string status, string cssClass = "ui-icon")
    {
        var symbol = status switch
        {
            "Passed" or "Pass" => "status-passed",
            "Failed" or "Fail" or "Error" => "status-failed",
            "Fatal" => "status-danger",
            "Skipped" or "Skip" => "status-skipped",
            "Pending" => "status-pending",
            "Undefined" or "Warning" => "status-warning",
            "Debug" => "status-debug",
            _ => "status-info"
        };
        AppendIcon(html, symbol, cssClass);
    }

    private static void AppendStatusBadge(StringBuilder html, string cssClass, string status)
    {
        html.Append("<span class=\"").Append(cssClass).Append(' ').Append(E(status)).Append("\" role=\"img\" aria-label=\"")
            .Append(E(status)).Append("\" title=\"").Append(E(status)).Append("\">");
        AppendStatusIcon(html, status);
        html.Append("</span>");
    }

    private static void AppendStatusHeading(StringBuilder html, string status)
    {
        html.Append("<th class=\"status-heading\">");
        AppendStatusIcon(html, status);
        html.Append(E(status)).Append("</th>");
    }

    private static void SummaryCard(StringBuilder html, string title, string value, string note)
    {
        var (modifier, icon) = title switch
        {
            "Total Scenarios" => ("metric-total", "metric-total"),
            "Passed" => ("metric-passed", "status-passed"),
            "Failed" => ("metric-failed", "status-failed"),
            "Start" => ("metric-start", "metric-clock"),
            "Time Taken" => ("metric-duration", "metric-duration"),
            "Features" => ("metric-features", "metric-file"),
            "Scenarios" => ("metric-scenarios", "metric-scenarios"),
            _ => ("metric-default", "metric-total")
        };
        html.Append("<article class=\"summary-card ").Append(modifier).Append("\"><span class=\"metric-icon\" aria-hidden=\"true\">");
        AppendIcon(html, icon, "metric-svg");
        html.Append("</span><span class=\"summary-label\">").Append(E(title)).Append("</span><strong>")
            .Append(E(value)).Append("</strong><small>").Append(E(note)).AppendLine("</small></article>");
    }

    private static void Legend(StringBuilder html, string label, int value, string status)
    {
        html.Append("<div class=\"legend-item\"><span class=\"legend-icon\">");
        AppendStatusIcon(html, status);
        html.Append("</span>").Append(E(label)).Append(" <strong>").Append(value).AppendLine("</strong></div>");
    }

    private static StatusCounts CountStatuses(IEnumerable<ScenarioStatus> statuses)
    {
        var values = statuses.ToArray();
        return new StatusCounts(
            values.Count(x => x == ScenarioStatus.Passed),
            values.Count(x => x == ScenarioStatus.Failed),
            values.Count(x => x == ScenarioStatus.Skipped),
            values.Count(x => x is ScenarioStatus.Pending or ScenarioStatus.Undefined));
    }

    private static StatusCounts FeatureStatusCounts(
        IReadOnlyCollection<FeatureResult> features,
        IReadOnlyDictionary<string, ScenarioResult[]> scenariosByFeature)
    {
        var statuses = features.Select(feature =>
        {
            if (!scenariosByFeature.TryGetValue(feature.Title, out var featureScenarios) || featureScenarios.Length == 0)
                return ScenarioStatus.Passed;
            if (featureScenarios.Any(x => x.Status == ScenarioStatus.Failed)) return ScenarioStatus.Failed;
            if (featureScenarios.All(x => x.Status == ScenarioStatus.Skipped)) return ScenarioStatus.Skipped;
            if (featureScenarios.Any(x => x.Status is ScenarioStatus.Pending or ScenarioStatus.Undefined)) return ScenarioStatus.Pending;
            return ScenarioStatus.Passed;
        });
        return CountStatuses(statuses);
    }

    private static string Percent(int value, int total) => PercentNumber(value, total).ToString("0.0", CultureInfo.InvariantCulture) + "%";
    private static double PercentNumber(int value, int total) => total == 0 ? 0 : Math.Clamp(value * 100d / total, 0, 100);
    private static TimeSpan Average(IEnumerable<TimeSpan> values)
    {
        var durations = values.ToArray();
        return durations.Length == 0 ? TimeSpan.Zero : TimeSpan.FromTicks((long)durations.Average(x => (double)x.Ticks));
    }
    private static string FormatDuration(TimeSpan duration) => duration.TotalSeconds < 1
        ? $"{duration.TotalMilliseconds:0.##} ms"
        : duration.ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);
    private static string FormatTime(DateTimeOffset time, ReportingConfiguration configuration)
    {
        var value = configuration.DisplayTimeZone.Equals("Utc", StringComparison.OrdinalIgnoreCase) ? time.ToUniversalTime() :
            configuration.DisplayTimeZone.Equals("Local", StringComparison.OrdinalIgnoreCase) ? time.ToLocalTime() : time;
        return value.ToString(configuration.DateTimeFormat, CultureInfo.CurrentCulture);
    }
    private static string Shorten(string value, int maxLength) => value.Length <= maxLength ? value : value[..(maxLength - 1)] + "…";
    private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
    private static string SafeColor(string? color, string fallback)
        => Regex.IsMatch(color ?? string.Empty, "^#[0-9a-fA-F]{6}$", RegexOptions.CultureInvariant) ? color! : fallback;

    private static void AppendStyles(StringBuilder html, BrandingConfiguration branding)
    {
        html.AppendLine("<style>");
        var safeAccent = SafeColor(branding.AccentColor, "#4F46E5");
        html.AppendLine(":root{--accent:" + safeAccent + ";--ink:#334155;--muted:#94a3b8;--line:#e2e8f0;--surface:#fff;--background:#f1f5f9;--green:#16b979;--red:#f04452;--orange:#f7a94b;--blue:#4197f7;--nav:#18212d}*{box-sizing:border-box}body{margin:0;background:var(--background);color:var(--ink);font:14px/1.5 Segoe UI,Arial,sans-serif}.rail{position:fixed;inset:0 auto 0 0;width:72px;background:var(--nav);display:flex;align-items:center;flex-direction:column;gap:12px;padding:12px 0;z-index:5}.brand-mark{background:#2186d3;border-radius:6px;color:white;font-size:13px;font-weight:800;width:38px;height:30px;text-align:center;padding-top:5px;margin-bottom:8px}.rail-link{border:0;background:transparent;color:#9aa8b8;border-radius:6px;width:44px;height:42px;font-size:21px;cursor:pointer}.rail-link:hover,.rail-link.active{color:#fff;background:#263648}.topbar{height:52px;position:fixed;z-index:4;left:72px;right:0;top:0;background:#fff;border-bottom:1px solid #e5e7eb;display:flex;align-items:center;justify-content:space-between;padding:0 20px}.top-title{font-size:16px;color:#64748b}.top-meta{display:flex;align-items:center;gap:22px;color:#64748b;font-size:12px}.email-link{color:#2563eb;text-decoration:none}.page{margin-left:72px;padding:52px 26px 28px}.tabs{display:flex;gap:8px;background:#fff;padding:10px 12px;border-bottom:1px solid var(--line);margin:0 -26px 24px}.tab{border:0;background:transparent;color:#64748b;padding:10px 16px;cursor:pointer;font:inherit;border-bottom:2px solid transparent}.tab.active{color:var(--accent);border-bottom-color:var(--accent);font-weight:600}.panel{display:none}.panel.active{display:block}.summary-grid{display:grid;grid-template-columns:repeat(5,minmax(150px,1fr));gap:18px;margin:0 0 20px}.summary-card,.chart-card,.wide-card,.scenario-card{background:var(--surface);border:1px solid #e6eaf0;border-radius:3px;box-shadow:0 1px 2px #0f172a0b}.summary-card{padding:15px 16px;min-height:110px}.summary-label{display:block;color:#9aa8b8;font-size:12px;margin-bottom:10px}.summary-card strong{display:block;text-align:center;color:#64748b;font-size:19px;font-weight:500;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}.summary-card small{display:block;margin-top:8px;color:#94a3b8;font-size:11px}.filter-bar{display:flex;justify-content:flex-end;gap:8px;margin:8px 0 20px}.filter-bar input,.filter-bar select{background:#fff;border:1px solid var(--line);padding:9px 12px;color:var(--ink);border-radius:4px;min-width:170px}.section-title{font-size:16px;font-weight:600;color:#526174;margin:22px 0 9px}.scenario-card{margin:9px 0;overflow:hidden}.scenario-summary{display:flex;align-items:center;gap:12px;padding:13px 15px;cursor:pointer;list-style:none}.scenario-summary::-webkit-details-marker{display:none}.status-dot{width:9px;height:9px;border-radius:50%;background:#aab4c0}.status-dot.Passed{background:var(--green)}.status-dot.Failed{background:var(--red)}.status-dot.Skipped,.status-dot.Pending,.status-dot.Undefined{background:var(--orange)}.scenario-heading{display:flex;flex-direction:column;flex:1}.scenario-heading small{color:#94a3b8}.status-pill,.step-status{border-radius:10px;padding:2px 9px;font-size:11px;background:#edf2f7;color:#64748b}.status-pill.Passed,.step-status.Passed{color:#078452;background:#e6f8ef}.status-pill.Failed,.step-status.Failed{color:#d6293e;background:#fff0f1}.status-pill.Skipped,.status-pill.Pending,.status-pill.Undefined,.step-status.Skipped,.step-status.Pending,.step-status.Undefined{color:#a46b10;background:#fff7e6}.summary-duration{color:#718096;font-variant-numeric:tabular-nums}.scenario-body{padding:0 16px 16px;border-top:1px solid #edf0f4}.scenario-description{color:#64748b}.time-grid{display:flex;flex-wrap:wrap;gap:20px;margin:10px 0 12px;color:#64748b;font-size:12px}.time-grid span{display:flex;gap:7px}.time-grid b{color:#334155}.tag-list{display:flex;gap:5px;margin:8px 0}.tag{border-radius:10px;background:#edf2f7;color:#64748b;padding:2px 8px;font-size:11px}.step-block{position:relative;margin:10px 0;border:1px solid #e6eaf0;border-left:3px solid #aeb8c4;background:#fff;padding:11px 13px}.step-block.Passed{border-left-color:var(--green)}.step-block.Failed{border-left-color:var(--red)}.step-block.Skipped,.step-block.Pending,.step-block.Undefined{border-left-color:var(--orange)}.step-topline{display:flex;align-items:center;gap:9px;min-width:0}.step-keyword{font-weight:700;color:#41546a;min-width:48px}.step-status{font-weight:600}.step-duration{margin-left:auto;color:#718096;font-size:12px;font-variant-numeric:tabular-nums}.step-text{margin:0;color:#334155;flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.step-times{display:flex;gap:22px;color:#98a3b3;font-size:11px;font-variant-numeric:tabular-nums}.exception-details{position:relative}.exception-details>summary,.scenario-exception>summary{list-style:none;cursor:pointer}.exception-details>summary::-webkit-details-marker,.scenario-exception>summary::-webkit-details-marker{display:none}.exception-details>summary span,.scenario-exception>summary span{display:inline-flex;align-items:center;justify-content:center;width:19px;height:19px;background:#fff0f1;color:#e33848;border:1px solid #ffc8ce;border-radius:50%;font-weight:700;font-size:12px}.exception-content{padding:10px;margin-top:8px;background:#fff7f7;border:1px solid #ffd7da;color:#6b2830;font-size:12px;overflow-wrap:anywhere}.exception-content pre{white-space:pre-wrap;max-height:300px;overflow:auto}.scenario-exception{margin:12px 0}.scenario-exception>summary{color:#cb3342;font-weight:600}.log-line{display:flex;gap:9px;margin:5px 0;color:#526174;font-size:12px;overflow-wrap:anywhere}.log-line time{color:#94a3b8;font-variant-numeric:tabular-nums}.log-level{font-weight:700;min-width:48px}.log-level.Fail,.log-level.Error,.log-level.Fatal{color:var(--red)}.log-level.Pass{color:var(--green)}.attachment{margin:8px 0;font-size:12px}.attachment small{display:block;color:#b45309}.attachment-image{display:block;max-width:min(100%,520px);max-height:360px;margin:8px 0;border:1px solid var(--line)}.chart-grid{display:grid;grid-template-columns:repeat(3,minmax(260px,1fr));gap:20px;margin-bottom:20px}.chart-card{padding:14px}.chart-card h2,.wide-card h2,.timeline-card h2{margin:0 0 14px;font-size:15px;font-weight:500;color:#53657a}.donut-row{display:flex;align-items:center;justify-content:center;gap:20px;min-height:105px}.donut{width:76px;height:76px;position:relative;border-radius:50%;background:conic-gradient(var(--green) 0 var(--passed),var(--red) var(--passed) calc(var(--passed) + var(--failed)),var(--orange) calc(var(--passed) + var(--failed)) calc(var(--passed) + var(--failed) + var(--skipped)),var(--blue) calc(var(--passed) + var(--failed) + var(--skipped)) 100%);display:grid;place-items:center;flex:none}.donut:before{content:\"\";position:absolute;inset:11px;background:#fff;border-radius:50%}.donut span{position:relative;z-index:1;font-size:14px;color:#64748b}.legend{min-width:100px;font-size:11px;color:#718096}.legend-item{display:flex;align-items:center;gap:6px;margin:3px 0}.legend-item strong{margin-left:auto}.legend-swatch{width:8px;height:8px;display:inline-block}.legend-swatch.green{background:var(--green)}.legend-swatch.red{background:var(--red)}.legend-swatch.orange{background:var(--orange)}.legend-swatch.blue{background:var(--blue)}.chart-rate{display:flex;align-items:center;gap:5px;color:#94a3b8;font-size:12px}.chart-rate strong{color:#dc3545}.chart-foot{color:#94a3b8;font-size:11px;margin:13px 0 0}.wide-card{padding:15px 16px;margin:16px 0}.timeline-list{display:grid;gap:9px}.timeline-row{display:grid;grid-template-columns:minmax(110px,210px) 1fr 85px;align-items:center;gap:12px;font-size:11px;color:#64748b}.timeline-row>span{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.timeline-track{height:13px;background:#eef2f6;border-radius:2px;overflow:hidden}.timeline-segment{height:100%;min-width:4px;background:var(--blue)}.timeline-segment.Passed{background:var(--green)}.timeline-segment.Failed{background:var(--red)}.timeline-segment.Skipped,.timeline-segment.Pending,.timeline-segment.Undefined{background:var(--orange)}.timeline-row small{text-align:right;font-variant-numeric:tabular-nums}.table-scroll{overflow:auto}table{width:100%;border-collapse:collapse;font-size:12px}th,td{text-align:left;padding:10px;border-bottom:1px solid #edf0f4}th{color:#64748b;font-weight:600}td{color:#526174}.slow-grid{display:grid;grid-template-columns:1fr 1fr;gap:16px}.wide-card ol{margin:0;padding-left:22px}.wide-card li{padding:7px 0;border-bottom:1px solid #edf0f4;display:flex;justify-content:space-between;gap:12px}.wide-card li span{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.wide-card li strong{white-space:nowrap;color:#526174}.failure-heading{display:flex;align-items:center;justify-content:space-between}.failure-heading span{color:#dc3545}.footer{display:flex;flex-wrap:wrap;justify-content:space-between;gap:8px;border-top:1px solid var(--line);padding:20px 2px;color:#94a3b8;font-size:11px}.empty{padding:20px;text-align:center;color:#94a3b8}@media(max-width:1000px){.summary-grid{grid-template-columns:repeat(3,minmax(140px,1fr))}.chart-grid{grid-template-columns:1fr}.donut-row{justify-content:flex-start}.chart-rate{margin-left:auto}}@media(max-width:620px){.rail{width:52px}.topbar{left:52px;padding:0 10px}.top-meta{gap:8px}.top-meta span:first-child{display:none}.page{margin-left:52px;padding-left:12px;padding-right:12px}.tabs{margin-left:-12px;margin-right:-12px}.summary-grid{grid-template-columns:repeat(2,minmax(120px,1fr));gap:8px}.summary-card{padding:10px;min-height:95px}.summary-card strong{font-size:15px}.chart-grid,.slow-grid{grid-template-columns:1fr}.timeline-row{grid-template-columns:95px 1fr 65px;gap:6px}.step-times{flex-direction:column;gap:2px}.scenario-summary{gap:7px;padding:11px}.status-pill{display:none}.email-link{font-size:11px}}");
        html.AppendLine(".summary-card strong{font-size:clamp(12px,1vw,16px)}");
        html.AppendLine(".summary-card{--card-accent:var(--accent);--card-tint:#eef2ff;position:relative;isolation:isolate;overflow:hidden;border-radius:11px;padding:17px 18px;background:linear-gradient(145deg,#fff 55%,#fbfcff);box-shadow:0 3px 10px rgba(15,23,42,.06);transition:transform .18s ease,box-shadow .18s ease,border-color .18s ease}.summary-card:before{content:\"\";position:absolute;inset:0 auto 0 0;width:4px;background:var(--card-accent)}.summary-card:after{content:\"\";position:absolute;z-index:-1;right:-25px;top:-34px;width:104px;height:104px;border-radius:50%;background:var(--card-tint);transition:transform .2s ease}.summary-card:hover{transform:translateY(-5px);border-color:color-mix(in srgb,var(--card-accent) 32%,#e6eaf0);box-shadow:0 12px 24px rgba(15,23,42,.13)}.summary-card:hover:after{transform:scale(1.24)}.summary-card .summary-label,.summary-card strong,.summary-card small{position:relative;z-index:1}.summary-card .summary-label{font-weight:600;color:#64748b}.summary-card strong{font-size:clamp(16px,1.4vw,22px);font-weight:650;color:#334155}.summary-card small{color:#77869a}.metric-icon{position:absolute;z-index:2;right:13px;top:13px;display:grid;place-items:center;width:29px;height:29px;border-radius:9px;background:var(--card-tint);color:var(--card-accent);font-weight:700;font-size:15px}.metric-passed{--card-accent:#16a36a;--card-tint:#e6f8ef}.metric-failed{--card-accent:#e23d51;--card-tint:#fff0f1}.metric-total,.metric-scenarios{--card-accent:#3b82f6;--card-tint:#eaf2ff}.metric-start{--card-accent:#7c5ce7;--card-tint:#f0edff}.metric-duration{--card-accent:#e99a21;--card-tint:#fff5df}.metric-features{--card-accent:#0d9caa;--card-tint:#e4f8fa}@media(prefers-reduced-motion:reduce){.summary-card,.summary-card:after{transition:none}.summary-card:hover{transform:none}}");
        html.AppendLine("body,button,input,select,textarea{font-family:'Aptos Narrow','Segoe UI',Arial,sans-serif}.feature-group{background:#fff;border:1px solid #e6eaf0;margin:12px 0}.feature-group>summary{display:flex;justify-content:space-between;align-items:center;padding:12px 15px;cursor:pointer;list-style:none;color:#526174}.feature-group>summary::-webkit-details-marker{display:none}.feature-group>summary span{font-size:12px;color:#94a3b8}.feature-group>div{padding:0 12px 8px}.examples-section{margin:12px 0;padding:10px 12px;background:#f8fafc;border:1px solid #e2e8f0}.examples-section>strong{display:block;color:#526174;margin-bottom:5px}.step-block.Passed{border-color:#b7ebd0;border-left-color:#16b979}.step-block.Failed{border-color:#ffc8ce;border-left-color:#ef4444}.step-block.Skipped{border-color:#ffd79b;border-left-color:#f59e0b}.step-block.Pending,.step-block.Undefined{border-color:#ffe8b2;border-left-color:#eab308}.step-status{white-space:nowrap}.log-line{align-items:flex-start}.log-content{white-space:pre-wrap;overflow-wrap:anywhere;min-width:0;flex:1}.log-json pre{margin:8px 0 2px;padding:12px;background:#17212e;color:#e5edf7;border-radius:6px;max-height:420px;overflow:auto;white-space:pre;tab-size:2;font:12px/1.5 Consolas,monospace}.step-block>summary{list-style:none;cursor:pointer}.step-block>summary::-webkit-details-marker{display:none}.step-toggle{flex:none;color:#94a3b8;transition:transform .15s ease}.step-block[open]>.step-topline .step-toggle{transform:rotate(180deg)}.step-details{padding-top:8px}.step-error{margin:8px 0;padding:10px 12px;background:#fff2f2;border:1px solid #ffc8ce;border-left:3px solid #e23d51;border-radius:4px;color:#6b2830}.step-error strong{font-size:12px}.step-error p{margin:5px 0}.step-error pre{margin:8px 0 0;white-space:pre-wrap;overflow-wrap:anywhere;max-height:300px;overflow:auto}.log-json strong{display:block;color:#334155}.rail-link:focus-visible{outline:2px solid #7dd3fc;outline-offset:2px}");
        html.AppendLine("html{font-family:'Aptos Narrow','Segoe UI',Arial,sans-serif}body,body *{font-family:inherit}.log-json pre{font-family:inherit}");
        html.AppendLine(".icon-definitions{position:absolute;width:0;height:0;overflow:hidden}.ui-icon{display:inline-block;width:18px;height:18px;flex:none;vertical-align:middle}.rail-icon{width:23px;height:23px}.metric-svg{width:28px;height:28px}.scenario-summary{gap:12px}.status-pill,.step-status{display:inline-flex;align-items:center;justify-content:center;padding:3px;flex:none}.status-pill{width:31px;height:31px;border-radius:10px}.step-status{width:23px;height:23px;border-radius:50%}.status-pill .ui-icon{width:23px;height:23px}.step-status .ui-icon{width:18px;height:18px}.log-level{display:inline-flex;align-items:center;justify-content:center;width:22px;min-width:22px;height:22px;border-radius:50%;padding:0}.log-level .ui-icon{width:19px;height:19px}.legend-icon{display:inline-flex;align-items:center;justify-content:center;width:18px;height:18px}.legend-icon .ui-icon{width:17px;height:17px}.filter-bar{align-items:center}.search-filter,.status-filter{display:flex;align-items:center;gap:7px}.search-filter{padding:3px 9px;background:#fff;border:1px solid var(--line);border-radius:4px}.search-filter input{min-width:190px;padding:6px 2px;border:0;background:transparent;outline:0}.status-filter select{min-width:155px}.filter-icon{display:flex;align-items:center;justify-content:center}.filter-icon .ui-icon{width:17px;height:17px}.status-heading{white-space:nowrap}.status-heading .ui-icon{width:16px;height:16px;margin-right:4px}.timeline-label{display:flex;align-items:center;gap:7px;min-width:0}.timeline-label>.ui-icon{width:16px;height:16px}.timeline-label>span{min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.chart-rate>.ui-icon{width:16px;height:16px}.failure-heading>span{display:inline-flex;align-items:center;gap:6px}.sr-only{position:absolute;width:1px;height:1px;padding:0;margin:-1px;overflow:hidden;clip:rect(0,0,0,0);white-space:nowrap;border:0}");
        html.AppendLine(".topbar{position:relative;inset:auto;height:auto;min-height:76px;padding:15px 22px;align-items:flex-start;border-bottom:0}.top-title{font-size:22px;font-weight:650;color:#334155}.top-meta{flex-wrap:wrap;justify-content:flex-end}.report-tabs{position:sticky;top:0;z-index:4;display:flex;gap:22px;overflow-x:auto;background:#fff;border-bottom:1px solid var(--line);padding:0 22px}.report-tab{flex:none;border:0;border-bottom:3px solid transparent;background:transparent;color:#64748b;padding:13px 2px 11px;font:inherit;font-size:15px;cursor:pointer;white-space:nowrap}.report-tab:hover,.report-tab.active{color:#334155}.report-tab.active{border-bottom-color:var(--accent);font-weight:650}.report-tab:focus-visible,.tree-filter:focus-visible,.tree-scenario:focus-visible,.clear-filter:focus-visible{outline:2px solid #7dd3fc;outline-offset:2px}.page{margin:0;padding:0 0 24px}.report-view{display:none;padding:22px 24px}.report-view.active{display:block}.report-view>h1{margin:0 0 18px;font-size:22px;font-weight:650;color:#334155}.report-view#view-overview{padding:0}.overview-layout{display:grid;grid-template-columns:minmax(320px,.98fr) minmax(0,1.02fr);min-height:calc(100vh - 140px);background:#fff}.overview-sidebar{min-width:0;max-height:calc(100vh - 140px);overflow:auto;border-right:1px solid var(--line);padding:16px 18px 22px}.overview-sidebar-heading{display:flex;align-items:center;justify-content:space-between;gap:12px}.overview-sidebar-heading h2,.overview-detail h2{margin:0;font-size:21px;font-weight:600;color:#334155}.clear-filter{border:1px solid var(--line);border-radius:6px;background:#fff;color:#64748b;padding:5px 10px;font:inherit;cursor:pointer}.tree-filters{display:flex;flex-wrap:wrap;gap:6px;margin:12px 0}.tree-filter{display:inline-flex;align-items:center;gap:5px;border:1px solid var(--line);border-radius:8px;background:#fff;color:#64748b;padding:5px 8px;font:inherit;cursor:pointer}.tree-filter.active{border-color:#b8c5d6;background:#f1f5f9;color:#334155}.tree-filter small{font-size:11px;color:#94a3b8}.tree-filter-icon{width:16px;height:16px}.tree-search{display:flex;align-items:center;gap:8px;margin:12px 0;padding:9px 11px;border:1px solid var(--line);border-radius:24px;color:#64748b}.tree-search .ui-icon{width:17px;height:17px}.tree-search input{width:100%;min-width:0;border:0;outline:0;background:transparent;color:var(--ink);font:inherit}.feature-tree{border-top:1px solid #edf0f4}.tree-feature{border-bottom:1px solid #edf0f4}.tree-feature>summary,.tree-outline>summary{display:flex;align-items:center;gap:9px;min-height:42px;padding:6px 7px;cursor:pointer;list-style:none;color:#64748b}.tree-feature>summary::-webkit-details-marker,.tree-outline>summary::-webkit-details-marker{display:none}.tree-feature>summary:before,.tree-outline>summary:before{content:'›';display:inline-block;width:13px;color:#94a3b8;transition:transform .15s ease}.tree-feature[open]>summary:before,.tree-outline[open]>summary:before{transform:rotate(90deg)}.tree-folder{display:flex;color:#d89a2b}.tree-folder .ui-icon{width:20px;height:20px}.tree-feature-name{flex:1;font-weight:600}.tree-feature>summary small,.tree-outline>summary small{color:#94a3b8;font-size:11px}.tree-children{padding:0 0 5px 18px}.tree-outline{border-top:1px solid #f1f3f6}.tree-outline>summary{min-height:36px;padding-left:4px}.tree-outline>summary span{flex:1}.tree-outline>div{padding-left:12px}.tree-scenario{display:grid;width:100%;grid-template-columns:20px minmax(0,1fr);align-items:start;gap:7px;border:0;border-top:1px solid #f1f3f6;background:transparent;text-align:left;color:#526174;padding:8px 7px;font:inherit;cursor:pointer}.tree-scenario:hover,.tree-scenario.selected{background:#f1f5f9}.tree-status-icon{width:19px;height:19px}.tree-scenario-title{overflow:hidden;text-overflow:ellipsis;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;line-height:1.35}.tree-example{grid-column:2;color:#94a3b8;font-size:11px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.overview-detail{min-width:0;max-height:calc(100vh - 140px);overflow:auto;padding:20px}.overview-analytics>.chart-card{margin-top:14px}.overview-hint{margin:18px 0;color:#7a8796}.overview-run-time{display:flex;justify-content:space-between;border-top:1px solid var(--line);padding-top:12px;color:#64748b}.overview-run-time strong{color:#334155}.scenario-detail[hidden],.tree-scenario[hidden],.tree-outline[hidden],.tree-feature[hidden]{display:none!important}.selected-scenario-heading{display:flex;align-items:center;justify-content:space-between;gap:16px;border-bottom:1px solid var(--line);padding-bottom:14px;margin-bottom:12px}.selected-scenario-heading h2{margin:4px 0 0;font-size:20px;line-height:1.35;overflow-wrap:anywhere}.selected-feature{color:#64748b;font-size:13px}.scenario-detail>.step-block{margin:10px 0}.table-scenario-link{border:0;background:transparent;padding:0;color:#2563eb;text-align:left;font:inherit;cursor:pointer}.table-scenario-link:hover{text-decoration:underline}.table-status-icon{width:18px;height:18px}.report-view .failure-heading{margin-bottom:16px}.footer{margin:0 24px}@media(max-width:850px){.overview-layout{grid-template-columns:minmax(280px,.8fr) minmax(0,1.2fr)}.overview-sidebar{padding:14px}.overview-detail{padding:16px}}@media(max-width:620px){.topbar{padding:12px 14px;min-height:0;flex-direction:column;gap:6px}.top-title{font-size:18px}.top-meta{justify-content:flex-start;font-size:11px;gap:10px}.report-tabs{gap:16px;padding:0 14px}.report-tab{font-size:14px;padding-top:11px}.overview-layout{display:flex;flex-direction:column;min-height:0}.overview-sidebar{max-height:45vh;border-right:0;border-bottom:1px solid var(--line)}.overview-detail{max-height:none;min-height:45vh}.report-view{padding:16px 12px}.footer{margin:0 12px}.tree-filters{gap:4px}.tree-filter{padding:4px 6px;font-size:12px}}");
        html.AppendLine(".gherkin-heading{display:flex;align-items:center;gap:8px;margin:8px 0 4px;font-size:18px;font-weight:600;color:#334155}.gherkin-status{display:inline-flex;align-items:center}.gherkin-status .ui-icon{width:21px;height:21px}.gherkin-description{margin:4px 0 16px 28px;color:#718096;font-style:italic}.gherkin-description p{margin:3px 0}.rule-heading{margin:10px 0 18px;font-size:17px;font-weight:600;color:#334155}.rule-description{margin-bottom:14px}.selected-scenario-heading{align-items:center;margin:8px 0 10px;padding:0;border:0}.selected-scenario-heading h3{display:flex;align-items:center;gap:8px;min-width:0;margin:0;font-size:17px;font-weight:600;line-height:1.4;overflow-wrap:anywhere}.selected-scenario-heading .summary-duration{white-space:nowrap}.scenario-description{margin-left:28px}");
        html.AppendLine(".tree-root{border-top:1px solid #edf0f4;border-bottom:1px solid #edf0f4}.tree-root>summary{display:flex;align-items:center;gap:9px;min-height:42px;padding:6px 7px;cursor:pointer;list-style:none;color:#526174;font-weight:650}.tree-root>summary::-webkit-details-marker{display:none}.tree-root>summary:before{content:'›';display:inline-block;width:13px;color:#94a3b8;transition:transform .15s ease}.tree-root[open]>summary:before{transform:rotate(90deg)}.tree-root-children{padding-left:12px}.tree-root[hidden]{display:none!important}.examples-section{margin:10px 0 14px;padding:0;border:0;background:transparent}.examples-section>strong{display:block;margin-bottom:3px;color:#64748b;font-weight:500}.examples-table{width:max-content;max-width:100%;table-layout:auto;border-collapse:collapse;border-spacing:0;font-size:14px}.examples-table th,.examples-table td{border:0!important;padding:3px 4px;background:transparent;color:#64748b;font-weight:400;text-align:left;white-space:nowrap}.examples-table th:first-child:before,.examples-table td:first-child:before{content:'|';padding-right:8px;color:#64748b}.examples-table th:after,.examples-table td:after{content:'|';padding-left:8px;color:#64748b}.examples-table tbody tr:last-child td{border:0}.step-block{margin:5px 0;border:0!important;background:transparent;padding:4px 0}.step-block.Passed,.step-block.Failed,.step-block.Skipped,.step-block.Pending,.step-block.Undefined{border:0!important}.step-topline{min-height:28px;cursor:pointer}.step-status-icon{display:inline-flex;align-items:center;justify-content:center;flex:none;width:20px;height:20px}.step-status-icon .ui-icon{width:18px;height:18px}.step-block .step-keyword{min-width:0;font-weight:600;white-space:nowrap}.step-block .step-duration{margin-left:auto;white-space:nowrap}.step-block .step-details{margin-left:27px;padding-top:5px}");
        html.AppendLine(".examples-table{display:block;width:max-content;max-width:100%;margin:0;overflow-x:auto;white-space:pre;color:#64748b;font:14px/1.55 Consolas,'Courier New',monospace}");
        html.AppendLine(".tree-root>summary:before,.tree-feature>summary:before,.tree-outline>summary:before{content:none;display:none}.tree-caret{display:flex;align-items:center;justify-content:center;flex:none;width:13px;height:20px}.tree-caret-icon{width:14px;height:14px;transform:rotate(-90deg);transition:transform .15s ease}.tree-root[open]>summary .tree-caret-icon,.tree-feature[open]>summary .tree-caret-icon,.tree-outline[open]>summary .tree-caret-icon{transform:rotate(0)}.tree-outline>summary .tree-caret{flex:none}.tree-outline>summary .tree-outline-name{flex:1}.overview-layout{grid-template-columns:minmax(320px,.98fr) 28px minmax(0,1.02fr);position:relative}.overview-sidebar{grid-column:1;grid-row:1}.sidebar-toggle{grid-column:2;grid-row:1;align-self:start;justify-self:center;position:sticky;top:165px;z-index:2;display:grid;place-items:center;width:25px;height:40px;margin-top:18px;padding:0;border:1px solid var(--line);border-radius:7px;background:#fff;color:#64748b;cursor:pointer}.sidebar-toggle:hover{background:#f1f5f9;color:#334155}.sidebar-toggle:focus-visible{outline:2px solid #7dd3fc;outline-offset:2px}.sidebar-toggle-icon{width:18px;height:18px;transition:transform .15s ease}.overview-detail{grid-column:3;grid-row:1}.sidebar-collapsed.overview-layout{grid-template-columns:0 28px minmax(0,1fr)}.sidebar-collapsed .overview-sidebar{min-width:0;padding:0;border:0;visibility:hidden;overflow:hidden}.sidebar-collapsed .sidebar-toggle-icon{transform:rotate(180deg)}.feature-context[hidden],.rule-context[hidden]{display:none!important}@media(max-width:850px) and (min-width:621px){.overview-layout{grid-template-columns:minmax(250px,.8fr) 28px minmax(0,1.2fr)}.sidebar-collapsed.overview-layout{grid-template-columns:0 28px minmax(0,1fr)}}@media(max-width:620px){.overview-layout{display:flex;flex-direction:column}.overview-sidebar{max-height:45vh}.sidebar-toggle{position:relative;top:auto;align-self:flex-start;justify-self:auto;margin:4px 12px}.sidebar-collapsed .overview-sidebar{display:none}.overview-detail{max-height:none;min-height:45vh}}");
        html.AppendLine(".overview-layout{--sidebar-width:48%;grid-template-columns:minmax(280px,var(--sidebar-width)) 12px minmax(0,1fr)}.sidebar-resizer{grid-column:2;grid-row:1;align-self:stretch;justify-self:center;position:relative;z-index:2;width:12px;padding:0;border:0;background:transparent;cursor:col-resize;touch-action:none}.sidebar-resizer:before{content:'';position:absolute;left:4px;top:50%;width:3px;height:36px;border-left:1px solid #cbd5e1;border-right:1px solid #cbd5e1;transform:translateY(-50%);transition:border-color .15s}.sidebar-resizer:hover:before,.sidebar-resizer:focus-visible:before{border-color:var(--accent)}.sidebar-resizer:focus-visible{outline:2px solid #7dd3fc;outline-offset:-2px}.overview-detail{grid-column:3;grid-row:1}@media(max-width:850px) and (min-width:621px){.overview-layout{grid-template-columns:minmax(260px,var(--sidebar-width,42%)) 12px minmax(0,1fr)}}@media(max-width:620px){.overview-layout{display:flex;flex-direction:column}.overview-sidebar{flex:0 0 var(--sidebar-height,45vh);height:var(--sidebar-height,45vh);max-height:70vh}.sidebar-resizer{flex:none;align-self:stretch;width:100%;height:12px;cursor:row-resize}.sidebar-resizer:before{left:50%;top:4px;width:36px;height:3px;border:0;border-top:1px solid #cbd5e1;border-bottom:1px solid #cbd5e1;transform:translateX(-50%)}.sidebar-resizer:hover:before,.sidebar-resizer:focus-visible:before{border-color:var(--accent)}.overview-detail{max-height:none;min-height:45vh}}");
        html.AppendLine(".overview-sidebar-heading{flex-wrap:wrap}.tree-filters{flex:1;justify-content:flex-end;margin:0}.tree-filter{gap:6px;padding:6px 9px;border-radius:11px;color:#64748b;font-size:15px;white-space:nowrap}.tree-filter.active{border-color:#b8c5d6;background:#f1f5f9}.tree-filter-icon{width:20px;height:20px}.clear-filter{padding:6px 10px;border-radius:10px;font-size:15px;white-space:nowrap}.tree-search{margin:12px 0 14px;padding:12px 14px}.tree-search input{font-size:16px}.tree-project-heading{display:flex;align-items:center;justify-content:space-between;gap:12px;min-height:40px;padding:0 4px 8px;border-bottom:1px solid #edf0f4;color:#64748b}.tree-project-name{min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;font-size:16px}.tree-actions{display:flex;gap:5px;flex:none}.tree-action{display:grid;place-items:center;width:32px;height:32px;padding:0;border:1px solid #d5dbe3;border-radius:10px;background:#fff;color:#64748b;cursor:pointer}.tree-action:hover{background:#f1f5f9;color:#334155}.tree-action:focus-visible{outline:2px solid #7dd3fc;outline-offset:2px}.tree-action .ui-icon{width:19px;height:19px}.tree-action-collapse{transform:rotate(180deg)}.tree-folder-group{border-bottom:1px solid #edf0f4}.tree-folder-group>summary{display:flex;align-items:center;gap:9px;min-height:42px;padding:6px 7px;cursor:pointer;list-style:none;color:#64748b}.tree-folder-group>summary::-webkit-details-marker{display:none}.tree-folder-group>summary:before{content:none;display:none}.tree-folder-name{flex:1;font-weight:600}.tree-folder-children{padding:0 0 5px 18px}.tree-folder-group[open]>summary .tree-caret-icon{transform:rotate(0)}.tree-folder-group[hidden]{display:none!important}.tree-root-children{padding-left:12px}.tree-feature>summary{gap:9px}.tree-feature>summary:before{content:none;display:none}.tree-root>summary:before{content:none;display:none}.tree-feature>summary small,.tree-root>summary small{display:none}@media(max-width:620px){.overview-sidebar-heading{align-items:flex-start}.tree-filters{flex-basis:100%;justify-content:flex-start;flex-wrap:wrap}.tree-filter{padding:5px 7px;font-size:13px}.clear-filter{padding:5px 8px;font-size:13px}.tree-project-name{font-size:14px}}");
        html.AppendLine(".overview-sidebar{container-type:inline-size}.overview-sidebar-heading{flex-wrap:nowrap}.tree-filters{flex:1 1 auto;flex-wrap:nowrap;gap:4px}.tree-filter{gap:4px;padding:5px 6px;font-size:14px}.tree-filter-icon{width:18px;height:18px}.clear-filter{padding:5px 8px;font-size:14px}@container(max-width:560px){.overview-sidebar-heading{flex-wrap:wrap}.tree-filters{flex:1 1 100%;justify-content:flex-start}}@container(max-width:420px){.tree-filters{flex-wrap:wrap}}");
        html.AppendLine(".scenario-divider{border-top:1px solid #dfe5ec;margin-top:22px;padding-top:20px}.tree-feature.selected>summary{background:#f1f5f9}");
        html.AppendLine(".tree-search{padding-top:8px;padding-bottom:8px}");
        html.AppendLine(".overview-sidebar{padding-top:24px}.overview-sidebar-heading{row-gap:2px}");
        html.AppendLine(".overview-sidebar-heading{justify-content:flex-start;column-gap:24px}.overview-sidebar-heading h2{font-size:28px}.tree-filters{flex:1 1 auto;justify-content:flex-start;gap:6px}.tree-filter{font-size:15px;padding:5px 8px}.tree-filter-icon{width:18px;height:18px}.clear-filter{font-size:14px;padding:5px 8px}.tree-search{margin-top:6px}@container(max-width:560px){.overview-sidebar-heading{justify-content:flex-start}.overview-sidebar-heading h2{font-size:21px}.tree-filters{flex:1 1 100%;justify-content:flex-start}.tree-filter{font-size:13px;padding:5px 7px}.tree-filter-icon{width:18px;height:18px}.clear-filter{font-size:13px;padding:5px 8px}}");
        html.AppendLine(".step-keyword.gherkin-given{color:#2563eb}.step-keyword.gherkin-when{color:#7c3aed}.step-keyword.gherkin-then{color:#16a34a}.step-keyword.gherkin-and{color:#64748b}.step-keyword.gherkin-other{color:#475569}");
        html.AppendLine($":root{{--accent:{safeAccent};--report-title-background:{SafeColor(branding.ReportTitleBackgroundColor, "#E8EEFF")};--report-title-color:{SafeColor(branding.ReportTitleTextColor, "#334155")};--report-font-size:{Math.Clamp(branding.BaseFontSizePx, 12, 20)}px;--report-title-font-size:{Math.Clamp(branding.ReportTitleFontSizePx, 18, 32)}px;--step-keyword-font-size:{Math.Clamp(branding.StepKeywordFontSizePx, 12, 20)}px;--gherkin-given:{SafeColor(branding.GivenColor, "#2563EB")};--gherkin-when:{SafeColor(branding.WhenColor, "#7C3AED")};--gherkin-then:{SafeColor(branding.ThenColor, "#16A34A")};--gherkin-and:{SafeColor(branding.AndColor, "#64748B")};--gherkin-other:{SafeColor(branding.OtherKeywordColor, "#475569")}}}");
        html.AppendLine("body{font-size:var(--report-font-size)}.top-title{display:inline-flex;align-items:center;padding:6px 12px;border-radius:8px;background:var(--report-title-background);color:var(--report-title-color);font-size:var(--report-title-font-size)}.step-keyword{font-size:var(--step-keyword-font-size)}.step-keyword.gherkin-given{color:var(--gherkin-given)}.step-keyword.gherkin-when{color:var(--gherkin-when)}.step-keyword.gherkin-then{color:var(--gherkin-then)}.step-keyword.gherkin-and{color:var(--gherkin-and)}.step-keyword.gherkin-other{color:var(--gherkin-other)}.scenario-summary{width:100%;border:0;background:transparent;text-align:left;color:inherit;font:inherit;cursor:pointer}.theme-toggle{border:1px solid var(--line);border-radius:7px;background:var(--surface);color:var(--ink);padding:5px 9px;font:inherit;cursor:pointer}.theme-toggle:focus-visible{outline:2px solid #7dd3fc;outline-offset:2px}");
        html.AppendLine("body[data-theme='dark']{--ink:#e2e8f0;--muted:#94a3b8;--line:#334155;--surface:#1e293b;--background:#0b1220;--nav:#020617}");
        html.AppendLine("body[data-theme='dark'] .topbar,body[data-theme='dark'] .report-tabs,body[data-theme='dark'] .overview-layout,body[data-theme='dark'] .overview-sidebar,body[data-theme='dark'] .overview-detail,body[data-theme='dark'] .feature-group,body[data-theme='dark'] .tree-action,body[data-theme='dark'] .tree-filter,body[data-theme='dark'] .clear-filter,body[data-theme='dark'] .tree-search,body[data-theme='dark'] .filter-bar input,body[data-theme='dark'] .filter-bar select,body[data-theme='dark'] .search-filter{background:#1e293b;color:#e2e8f0;border-color:#334155}");
        html.AppendLine("body[data-theme='dark'] .summary-card,body[data-theme='dark'] .chart-card,body[data-theme='dark'] .wide-card,body[data-theme='dark'] .scenario-card,body[data-theme='dark'] .step-block{background:#172235;color:#e2e8f0;border-color:#334155;box-shadow:none}");
        html.AppendLine("body[data-theme='dark'] .tree-scenario,body[data-theme='dark'] .tree-feature>summary,body[data-theme='dark'] .tree-outline>summary,body[data-theme='dark'] .tree-folder-group>summary,body[data-theme='dark'] .tree-project-heading,body[data-theme='dark'] .scenario-heading strong,body[data-theme='dark'] .summary-card strong,body[data-theme='dark'] .summary-card .summary-label,body[data-theme='dark'] .overview-sidebar-heading h2,body[data-theme='dark'] .overview-detail h2,body[data-theme='dark'] .report-view>h1,body[data-theme='dark'] .selected-scenario-heading h2,body[data-theme='dark'] .gherkin-heading,body[data-theme='dark'] .rule-heading,body[data-theme='dark'] th,body[data-theme='dark'] td,body[data-theme='dark'] .time-grid b{color:#e2e8f0}");
        html.AppendLine("body[data-theme='dark'] .tree-scenario:hover,body[data-theme='dark'] .tree-scenario.selected,body[data-theme='dark'] .tree-feature.selected>summary,body[data-theme='dark'] .tree-filter.active,body[data-theme='dark'] .tree-action:hover,body[data-theme='dark'] .clear-filter:hover{background:#263449;color:#f8fafc}");
        html.AppendLine("body[data-theme='dark'] .examples-section,body[data-theme='dark'] .step-error,body[data-theme='dark'] .exception-content{background:#202b3c;color:#e2e8f0;border-color:#475569}");
        html.AppendLine(".log-json pre code{font:inherit}.json-key{color:#93c5fd}.json-string{color:#86efac}.json-number{color:#fca5a5}.json-boolean{color:#c4b5fd}.json-null{color:#94a3b8}.xml-tag{color:#93c5fd}.xml-entity{color:#fca5a5}");
        var fontStack = branding.Font switch
        {
            ReportFont.AptosNarrow => "'Aptos Narrow','Aptos','Segoe UI',Arial,sans-serif",
            ReportFont.Aptos => "'Aptos','Segoe UI',Arial,sans-serif",
            ReportFont.SegoeUI => "'Segoe UI',Arial,sans-serif",
            ReportFont.Arial => "Arial,sans-serif",
            _ => "'Source Code Pro','Aptos','Segoe UI',Arial,sans-serif"
        };
        html.AppendLine("html,body,body *{font-family:" + fontStack + "!important}.payload-heading{display:flex;align-items:center;justify-content:space-between;gap:12px}.copy-payload{flex:none;border:1px solid #475569;border-radius:5px;padding:4px 9px;background:#263449;color:#e2e8f0;font:inherit;font-size:12px;cursor:pointer}.copy-payload:hover{background:#334155}.copy-payload:focus-visible{outline:2px solid #7dd3fc;outline-offset:2px}.theme-toggle,.print-report{border:1px solid var(--accent);border-radius:7px;padding:7px 12px;background:var(--surface);color:var(--accent);font:inherit;font-size:13px;font-weight:600;cursor:pointer;transition:background-color .18s ease,color .18s ease,border-color .18s ease,box-shadow .18s ease,transform .18s ease}.theme-toggle:hover{background:var(--accent);border-color:var(--accent);color:#fff;box-shadow:0 3px 9px #0f172a30;transform:translateY(-1px)}.print-report{background:var(--accent);color:#fff}.print-report:hover{background:#3730a3;border-color:#3730a3;box-shadow:0 3px 9px #0f172a40;transform:translateY(-1px)}.theme-toggle:active,.print-report:active{transform:translateY(0);box-shadow:0 1px 3px #0f172a30}.theme-toggle:focus-visible,.print-report:focus-visible{outline:2px solid #7dd3fc;outline-offset:2px}body[data-theme='dark'] .theme-toggle{background:#263449;color:#e2e8f0;border-color:#64748b}body[data-theme='dark'] .theme-toggle:hover{background:var(--accent);border-color:var(--accent);color:#fff}body[data-theme='dark'] .log-json strong,body[data-theme='dark'] .step-keyword,body[data-theme='dark'] .step-text,body[data-theme='dark'] .scenario-description,body[data-theme='dark'] .time-grid,body[data-theme='dark'] .section-title,body[data-theme='dark'] .chart-card h2,body[data-theme='dark'] .wide-card h2,body[data-theme='dark'] .timeline-card h2,body[data-theme='dark'] .tree-project-heading,body[data-theme='dark'] .tree-scenario,body[data-theme='dark'] .tree-folder-group>summary,body[data-theme='dark'] .examples-table th,body[data-theme='dark'] .examples-table td{color:#e2e8f0}body[data-theme='dark'] .tag{background:#334155;color:#f1f5f9}body[data-theme='dark'] .top-meta,body[data-theme='dark'] .scenario-heading small,body[data-theme='dark'] .summary-duration,body[data-theme='dark'] .time-grid span,body[data-theme='dark'] .step-duration,body[data-theme='dark'] .step-times,body[data-theme='dark'] .log-line,body[data-theme='dark'] .log-line time,body[data-theme='dark'] .legend,body[data-theme='dark'] .chart-foot,body[data-theme='dark'] .timeline-row,body[data-theme='dark'] .footer,body[data-theme='dark'] .empty{color:#cbd5e1}body[data-theme='dark'] .log-json pre{background:#111827;color:#f1f5f9}@media(prefers-reduced-motion:reduce){.theme-toggle,.print-report{transition:none}}");
        html.AppendLine(":root{--theme-action-bg:#e0e7ff;--theme-action-ink:#3730a3;--print-action-bg:#0f766e;--export-action-bg:#6d28d9;--share-action-bg:#be123c}body[data-theme='dark']{--theme-action-bg:#312e81;--theme-action-ink:#e0e7ff;--print-action-bg:#0e7490;--export-action-bg:#7c3aed;--share-action-bg:#be185d}.topbar{gap:18px;background:color-mix(in srgb,var(--accent) 7%,var(--surface));border-color:var(--line)}.top-title{flex:1;min-width:0;margin:0;padding:5px 0;background:transparent;color:var(--ink);font-size:var(--report-title-font-size);line-height:1.2;overflow-wrap:anywhere}.top-meta{flex-wrap:wrap;justify-content:flex-end;gap:8px 10px}.theme-toggle{background:var(--theme-action-bg);border-color:color-mix(in srgb,var(--theme-action-ink) 35%,transparent);color:var(--theme-action-ink)}.theme-toggle:hover{background:var(--theme-action-ink);border-color:var(--theme-action-ink);color:#fff}.print-report,.export-report,.share-report{border:1px solid transparent;border-radius:7px;padding:7px 12px;color:#fff;font:inherit;font-size:13px;font-weight:650;white-space:nowrap;cursor:pointer;transition:background-color .18s ease,border-color .18s ease,box-shadow .18s ease,transform .18s ease}.print-report{background:var(--print-action-bg);border-color:var(--print-action-bg)}.print-report:hover{background:color-mix(in srgb,var(--print-action-bg) 78%,#000);border-color:color-mix(in srgb,var(--print-action-bg) 78%,#000);box-shadow:0 4px 12px #0f172a38;transform:translateY(-1px)}.export-report{background:var(--export-action-bg);border-color:var(--export-action-bg)}.export-report:hover{background:color-mix(in srgb,var(--export-action-bg) 78%,#000);border-color:color-mix(in srgb,var(--export-action-bg) 78%,#000);box-shadow:0 4px 12px #0f172a38;transform:translateY(-1px)}.share-report{background:var(--share-action-bg);border-color:var(--share-action-bg)}.share-report:hover{background:color-mix(in srgb,var(--share-action-bg) 78%,#000);border-color:color-mix(in srgb,var(--share-action-bg) 78%,#000);box-shadow:0 4px 12px #0f172a38;transform:translateY(-1px)}.print-report:active,.export-report:active,.share-report:active{transform:translateY(0);box-shadow:none}.print-report:focus-visible,.export-report:focus-visible,.share-report:focus-visible,.theme-toggle:focus-visible{outline:2px solid #38bdf8;outline-offset:2px}.copy-payload{font-size:0}.copy-payload svg{width:18px;height:18px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}.copy-payload span{font-size:17px;font-weight:700}.payload-dialog-heading .payload-action{font-size:20px}@media(max-width:900px){.topbar{height:auto;min-height:52px;padding:8px 14px}.top-meta{gap:6px}.top-title{font-size:clamp(18px,var(--report-title-font-size),26px)}}@media(prefers-reduced-motion:reduce){.theme-toggle,.print-report,.export-report,.share-report{transition:none}}@media print{.export-report,.share-report{display:none!important}}");
        html.AppendLine(".log-line{color:#1f2937}.log-line time{color:#475569}.log-content{color:#1f2937}.log-json{width:100%;min-width:0}.log-payload-line{display:block;width:100%;color:#1f2937}.payload-heading{width:100%;margin:0 0 5px}.payload-meta,.payload-actions{display:flex;align-items:center;gap:9px;min-width:0}.payload-meta strong{color:#1f2937}.payload-actions{flex:none}.payload-action{display:grid;place-items:center;width:34px;height:32px;padding:0;border:1px solid #cbd5e1;border-radius:6px;background:#fff;color:#334155;cursor:pointer}.payload-action:hover{background:#f1f5f9}.payload-action:focus-visible{outline:2px solid #2563eb;outline-offset:2px}.payload-action svg{width:18px;height:18px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}.log-payload-line pre{width:100%;max-height:420px;overflow:auto}.payload-dialog{width:min(96vw,1500px);height:min(92vh,1100px);max-width:none;max-height:none;padding:18px;border:1px solid #94a3b8;border-radius:10px;background:#fff;color:#1f2937;box-shadow:0 20px 60px #0005}.payload-dialog::backdrop{background:#0f172a99}.payload-dialog-heading{display:flex;align-items:center;justify-content:space-between;gap:12px;margin-bottom:10px}.payload-dialog pre{height:calc(100% - 52px);max-height:none;margin:0;overflow:auto;white-space:pre-wrap;overflow-wrap:anywhere;background:#111827;color:#f1f5f9;padding:16px;border-radius:7px}.payload-dialog code{font:inherit}body[data-theme='dark'] .log-line,body[data-theme='dark'] .log-content,body[data-theme='dark'] .log-payload-line,body[data-theme='dark'] .payload-meta strong{color:#f1f5f9}body[data-theme='dark'] .payload-meta time{color:#cbd5e1}body[data-theme='dark'] .payload-action{background:#263449;color:#f1f5f9;border-color:#475569}body[data-theme='dark'] .payload-action:hover{background:#334155}@media print{@page{margin:12mm}body{background:#fff!important;color:#111827!important}body,.page{margin:0!important;padding:0!important}.topbar{position:static;left:auto;right:auto;height:auto;padding:0 0 10px;border:0;background:#fff}.top-meta,.rail,.report-tabs,.filter-bar,.tree-actions,.sidebar-resizer,.payload-actions,.theme-toggle,.print-report,.email-link{display:none!important}.report-view{display:block!important;page-break-before:always;padding:12px 0!important}.report-view:first-of-type{page-break-before:auto}.overview-layout{display:block!important}.overview-sidebar{display:none!important}.overview-detail{display:block!important;max-height:none!important;overflow:visible!important}.scenario-card,.wide-card,.chart-card,.summary-card,.step-block{break-inside:avoid;box-shadow:none!important}.log-payload-line pre{max-height:none;overflow:visible;white-space:pre-wrap;overflow-wrap:anywhere}.payload-dialog{display:none!important}details{display:block!important}details>*{display:block!important}a{color:#111827;text-decoration:none}}");
        html.AppendLine(".print-scenario-host{display:none}@media print{#view-overview{display:none!important}#view-features{page-break-before:auto!important}.overview-detail{display:none!important}.print-scenario-host{display:block!important}.print-scenario-host .scenario-detail,.print-scenario-host .scenario-detail[hidden]{display:block!important;page-break-before:auto}.print-scenario-host .feature-context{display:block!important}.print-scenario-host .payload-actions{display:none!important}.print-scenario-host .log-line,.print-scenario-host .log-content,.print-scenario-host .log-json,.print-scenario-host .log-payload-line{display:block!important;visibility:visible!important;color:#111827!important}.print-scenario-host .log-json pre{display:block!important;max-height:none!important;overflow:visible!important;white-space:pre-wrap!important;overflow-wrap:anywhere!important;background:#fff!important;color:#111827!important;border:1px solid #cbd5e1}.print-scenario-host .json-key{color:#1d4ed8!important}.print-scenario-host .json-string{color:#15803d!important}.print-scenario-host .json-number{color:#b91c1c!important}.print-scenario-host .json-boolean{color:#6d28d9!important}.print-scenario-host .json-null{color:#475569!important}.print-scenario-host .xml-tag{color:#1d4ed8!important}.print-scenario-host .xml-entity{color:#b91c1c!important}.print-scenario-host .log-json strong,.print-scenario-host .payload-meta time,.print-scenario-host .log-line time{color:#111827!important}.print-scenario-host .log-content{white-space:pre-wrap!important}.export-report,.share-report{display:none!important}}");
        html.AppendLine("@media print{.print-scenario-host .step-block[open]>.step-details,.print-scenario-host .step-details,.print-scenario-host .log-line,.print-scenario-host .log-content,.print-scenario-host .log-json,.print-scenario-host .log-json pre{display:block!important;visibility:visible!important;position:static!important;height:auto!important;max-height:none!important;min-height:0!important;overflow:visible!important;clip:auto!important;opacity:1!important}.print-scenario-host .log-json pre{white-space:pre-wrap!important;overflow-wrap:anywhere!important;background:#fff!important;color:#111827!important}.print-scenario-host .scenario-detail{break-inside:auto!important}.print-scenario-host .step-block,.print-scenario-host .log-line{break-inside:avoid!important}.print-scenario-host .payload-actions{display:none!important}}");
        html.AppendLine("@media print{@page{margin:8mm}body{font-size:10pt!important;line-height:1.32!important}.topbar{display:flex!important;align-items:center!important;gap:10mm!important;min-height:0!important;margin:0 0 4mm!important;padding:0 0 3mm!important;border-bottom:1px solid #94a3b8!important}.top-title{flex:1!important;font-size:18pt!important;line-height:1.15!important}.top-meta{display:flex!important;gap:2mm 5mm!important;margin:0!important;color:#334155!important;font-size:8pt!important}.top-meta span{display:inline!important}.top-meta button,.top-meta a{display:none!important}.report-view{display:block!important;page-break-before:auto!important;break-before:auto!important;padding:3mm 0!important}.report-view#view-overview{display:none!important}.report-view>h1{margin:0 0 3mm!important;font-size:15pt!important;break-after:avoid!important}.wide-card,.chart-card,.summary-card,.scenario-card{margin:2mm 0!important;padding:2.5mm!important;break-inside:auto!important;box-shadow:none!important}.summary-grid,.chart-grid,.slow-grid{gap:2mm!important;margin-bottom:2mm!important}.summary-card{min-height:0!important}.summary-card strong{font-size:12pt!important}.feature-group{margin:2mm 0!important}.feature-group>summary{padding:2mm 3mm!important}.feature-group>div{padding:0 2mm!important}.scenario-detail{margin:0 0 5mm!important;padding:0!important;break-before:auto!important;break-inside:auto!important}.scenario-detail .selected-scenario-heading{margin:0 0 2mm!important;padding:0 0 2mm!important;break-after:avoid!important}.scenario-detail .time-grid{gap:2mm 5mm!important;margin:2mm 0!important}.step-block{margin:1.5mm 0!important;padding:1mm 0!important;break-inside:auto!important}.step-details{padding-top:1mm!important}.step-times{gap:3mm!important}.log-line{margin:1mm 0!important;font-size:9pt!important;break-inside:auto!important}.log-payload-line{margin:2mm 0!important;break-inside:auto!important}.payload-heading{margin-bottom:1mm!important}.log-payload-line pre{margin:1mm 0!important;padding:2mm!important;font-size:8pt!important;line-height:1.2!important;break-inside:auto!important}.attachment{margin:2mm 0!important}.attachment-image{max-width:100%!important;max-height:70mm!important}.print-scenario-host .scenario-detail:not(:first-child){border-top:1px solid #cbd5e1!important;padding-top:3mm!important}.print-scenario-host .step-block,.print-scenario-host .log-line{break-inside:auto!important}details{break-inside:auto!important}details>*{display:block!important}a{color:#111827!important;text-decoration:none!important}}");
        html.AppendLine("@media print{.page{display:block!important}.report-view,#view-overview{display:block!important;page-break-before:auto!important;break-before:auto!important}.overview-sidebar{display:none!important}.overview-detail{display:block!important;max-height:none!important;overflow:visible!important}.overview-layout{display:block!important;min-height:0!important}.print-scenario-host{display:block!important}}");
        html.AppendLine($":root{{--report-font-family:{fontStack};--light-background:{SafeColor(branding.LightBackgroundColor, "#F1F5F9")};--light-surface:{SafeColor(branding.LightSurfaceColor, "#FFFFFF")};--light-ink:{SafeColor(branding.LightTextColor, "#334155")};--light-muted:{SafeColor(branding.LightMutedTextColor, "#64748B")};--light-line:{SafeColor(branding.LightBorderColor, "#E2E8F0")};--dark-background:{SafeColor(branding.DarkBackgroundColor, "#0B1220")};--dark-surface:{SafeColor(branding.DarkSurfaceColor, "#1E293B")};--dark-ink:{SafeColor(branding.DarkTextColor, "#E2E8F0")};--dark-muted:{SafeColor(branding.DarkMutedTextColor, "#CBD5E1")};--dark-line:{SafeColor(branding.DarkBorderColor, "#334155")};--step-border:{SafeColor(branding.StepBorderColor, "#E2E8F0")};--scenario-border:{SafeColor(branding.ScenarioBorderColor, "#D7DEE8")};--status-passed:{SafeColor(branding.PassedColor, "#16B979")};--status-failed:{SafeColor(branding.FailedColor, "#F04452")};--status-skipped:{SafeColor(branding.SkippedColor, "#F7A94B")};--status-pending:{SafeColor(branding.PendingColor, "#EAB308")};--step-border-width:{Math.Clamp(branding.StepBorderWidthPx, 0, 4)}px;--scenario-border-width:{Math.Clamp(branding.ScenarioBorderWidthPx, 0, 4)}px;--step-spacing:{Math.Clamp(branding.StepSpacingPx, 0, 32)}px;--scenario-spacing:{Math.Clamp(branding.ScenarioSpacingPx, 0, 48)}px}}html,body,body *{{font-family:var(--report-font-family)!important}}.report-heading{{display:flex;align-items:center;gap:12px;min-width:0}}.report-heading>div{{display:flex;flex-direction:column;min-width:0}}.top-title{{background:var(--report-title-background);color:var(--report-title-color)}}.report-subtitle{{color:var(--muted);font-size:12px;line-height:1.3}}.report-logo{{max-width:42px;max-height:38px;object-fit:contain}}body:not([data-theme='dark']){{--background:var(--light-background);--surface:var(--light-surface);--ink:var(--light-ink);--muted:var(--light-muted);--line:var(--light-line)}}body[data-theme='dark']{{--background:var(--dark-background);--surface:var(--dark-surface);--ink:var(--dark-ink);--muted:var(--dark-muted);--line:var(--dark-line)}}.step-block{{margin:var(--step-spacing) 0!important;border:var(--step-border-width) solid var(--step-border)!important;border-left-width:3px!important;border-radius:6px!important;padding:11px 13px!important;background:var(--surface)!important}}.step-block.Passed,.step-block.Failed,.step-block.Skipped,.step-block.Pending,.step-block.Undefined{{border-width:var(--step-border-width)!important;border-style:solid!important;border-color:var(--step-border)!important;border-left-width:3px!important}}.step-block.Passed{{border-left-color:var(--status-passed)!important}}.step-block.Failed{{border-left-color:var(--status-failed)!important}}.step-block.Skipped{{border-left-color:var(--status-skipped)!important}}.step-block.Pending,.step-block.Undefined{{border-left-color:var(--status-pending)!important}}.scenario-inline-detail{{padding:14px 16px;border-top:1px solid var(--line);background:color-mix(in srgb,var(--surface) 88%,var(--background))}}.scenario-inline-detail[hidden]{{display:none!important}}.scenario-inline-detail .scenario-detail{{margin:0!important;padding:0!important;border:0!important}}.scenario-toggle{{display:grid;place-items:center;width:28px;height:28px;flex:none;border:1px solid var(--line);border-radius:6px;color:var(--muted);transition:transform .16s ease,color .16s ease,background-color .16s ease}}.scenario-toggle-icon{{width:16px;height:16px}}.scenario-card.expanded .scenario-toggle{{color:var(--accent);background:color-mix(in srgb,var(--accent) 10%,var(--surface));transform:rotate(180deg)}}.scenario-summary:hover .scenario-toggle{{color:var(--accent);border-color:var(--accent)}}.feature-group[hidden]{{display:none!important}}.feature-group>summary span[data-visible-count]{{color:var(--muted)}}.scenario-card[hidden]{{display:none!important}}" );
        html.AppendLine(".status-dot.Passed{background:var(--status-passed)}.status-dot.Failed{background:var(--status-failed)}.status-dot.Skipped,.status-dot.Pending,.status-dot.Undefined{background:var(--status-skipped)}.status-pill.Passed,.step-status.Passed{color:var(--status-passed);background:color-mix(in srgb,var(--status-passed) 13%,var(--surface))}.status-pill.Failed,.step-status.Failed{color:var(--status-failed);background:color-mix(in srgb,var(--status-failed) 13%,var(--surface))}.status-pill.Skipped,.status-pill.Pending,.status-pill.Undefined,.step-status.Skipped,.step-status.Pending,.step-status.Undefined{color:var(--status-skipped);background:color-mix(in srgb,var(--status-skipped) 16%,var(--surface))}.scenario-detail{border-bottom:var(--scenario-border-width) solid var(--scenario-border);padding-bottom:var(--scenario-spacing)}");
        html.AppendLine("</style>");
    }

    private static void AppendScript(StringBuilder html)
    {
        html.AppendLine("""
            <script>
            function toggleTheme(){
              const dark=document.body.dataset.theme!=='dark';
              document.body.dataset.theme=dark?'dark':'light';
              const button=document.querySelector('#themeToggle');
              button.textContent=dark?'Light mode':'Dark mode';
              button.setAttribute('aria-label','Switch to '+(dark?'light':'dark')+' theme');
              button.setAttribute('aria-pressed',dark?'true':'false')
            }
            async function copyText(text){
              try{if(navigator.clipboard&&window.isSecureContext){await navigator.clipboard.writeText(text);return true}}catch{}
              const field=document.createElement('textarea');field.value=text;field.style.position='fixed';field.style.opacity='0';document.body.appendChild(field);field.focus();field.select();
              let copied=false;try{copied=document.execCommand('copy')}catch{}field.remove();return copied
            }
            async function showCopyResult(button,text){
              const originalMarkup=button.innerHTML,originalLabel=button.getAttribute('aria-label'),originalTitle=button.title;
              const copied=await copyText(text);
              button.innerHTML=copied?'<svg viewBox="0 0 24 24" aria-hidden="true"><path d="m5 12 4 4L19 6"/></svg>':'<span aria-hidden="true">!</span>';
              button.setAttribute('aria-label',copied?'Copied to clipboard':'Copy failed');button.title=copied?'Copied to clipboard':'Copy failed';
              setTimeout(()=>{button.innerHTML=originalMarkup;button.setAttribute('aria-label',originalLabel);button.title=originalTitle},1800)
            }
            async function copyPayload(button){await showCopyResult(button,button.closest('.log-json').querySelector('pre code').innerText)}
            async function copyExpandedPayload(button){await showCopyResult(button,document.querySelector('#payloadDialogCode').textContent)}
            function expandPayload(button){
              const payload=button.closest('.log-json'),dialog=document.querySelector('#payloadDialog');
              document.querySelector('#payloadDialogTitle').textContent=payload.querySelector('.payload-meta strong').textContent+' · '+payload.dataset.payloadFormat;
              document.querySelector('#payloadDialogCode').textContent=payload.querySelector('pre code').innerText;
              dialog.showModal()
            }
            function closePayload(){document.querySelector('#payloadDialog').close()}
            function preparePrintReport(){
              const analytics=document.querySelector('#overview-analytics');if(analytics)analytics.hidden=false;
              const host=document.querySelector('#printScenarioHost');host.replaceChildren();
              Array.from(document.querySelectorAll('.scenario-detail-data')).sort((a,b)=>Number(a.dataset.printOrder)-Number(b.dataset.printOrder)).forEach(data=>{
                const template=document.createElement('template');template.innerHTML=JSON.parse(data.textContent);host.append(template.content.cloneNode(true))
              });
              host.querySelectorAll('details').forEach(detail=>detail.open=true)
            }
            function clearPrintReport(){document.querySelector('#printScenarioHost').replaceChildren()}
            window.addEventListener('beforeprint',preparePrintReport);
            window.addEventListener('afterprint',clearPrintReport);
            function openEmbeddedImage(event,link){
              event.preventDefault();const image=link.querySelector('img'),preview=window.open('about:blank','_blank');
              if(!preview)return;preview.document.title=image.alt||'Report attachment';
              const fullImage=preview.document.createElement('img');fullImage.src=image.src;fullImage.alt=image.alt;
              fullImage.style.cssText='display:block;max-width:100%;max-height:100vh;margin:auto;object-fit:contain';
              preview.document.body.style.cssText='margin:0;min-height:100vh;display:grid;place-items:center;background:#111827';preview.document.body.appendChild(fullImage)
            }
            function createReportFile(){
              const button=document.querySelector('#shareReportButton'),configuredName=button?.dataset.reportName||'report.html';
              const fileName=configuredName.toLowerCase().endsWith('.html')?configuredName:configuredName+'.html';
              return new File([document.documentElement.outerHTML],fileName,{type:'text/html'})
            }
            function exportReport(file=createReportFile()){
              const url=URL.createObjectURL(file),link=document.createElement('a');link.href=url;link.download=file.name;document.body.appendChild(link);link.click();link.remove();setTimeout(()=>URL.revokeObjectURL(url),1000)
            }
            async function shareReport(){
              const file=createReportFile(),button=document.querySelector('#shareReportButton'),title=button?.dataset.reportTitle||document.title;
              try{if(navigator.canShare&&navigator.canShare({files:[file]})){await navigator.share({files:[file],title,text:'Test report attached.'});return}}catch(error){if(error.name==='AbortError')return}
              exportReport(file);
              const subject=encodeURIComponent(title),body=encodeURIComponent('The HTML report was downloaded as '+file.name+'. Please attach that file to this email.');
              window.location.href='mailto:?subject='+subject+'&body='+body
            }
            function showView(view){
              document.querySelectorAll('.report-view').forEach(section=>section.classList.toggle('active',section.id==='view-'+view));
              document.querySelectorAll('.report-tab').forEach(tab=>{const active=tab.dataset.view===view;tab.classList.toggle('active',active);tab.setAttribute('aria-selected',active?'true':'false')});
              window.scrollTo(0,0)
            }
            function filterScenarios(){
              const q=document.querySelector('#search').value.toLowerCase(),status=document.querySelector('#statusFilter').value;
              const view=document.querySelector('#view-scenarios');if(!view)return;
              view.querySelectorAll('.scenario-card').forEach(card=>{card.hidden=(!q||card.dataset.search.toLowerCase().includes(q))&&(!status||card.dataset.status===status)?false:true});
              view.querySelectorAll('.feature-group').forEach(group=>{
                const cards=Array.from(group.querySelectorAll('.scenario-card')),visible=cards.filter(card=>!card.hidden).length;
                group.hidden=visible===0;
                const count=group.querySelector('[data-visible-count]');if(count)count.textContent=visible+' '+(visible===1?'scenario':'scenarios')
              });
              const visible=Array.from(view.querySelectorAll('.scenario-card')).some(card=>!card.hidden),empty=view.querySelector('#scenarioFilterEmpty');if(empty)empty.hidden=visible;
              view.querySelectorAll('.scenario-card[hidden]').forEach(card=>{
                card.classList.remove('expanded');
                const button=card.querySelector('.scenario-summary'),detail=card.querySelector('.scenario-inline-detail');
                if(button)button.setAttribute('aria-expanded','false');if(detail)detail.hidden=true
              });
            }
            function updateStatusFilterIcon(){
              const status=document.querySelector('#statusFilter').value,icons={Passed:'status-passed',Failed:'status-failed',Skipped:'status-skipped',Pending:'status-pending',Undefined:'status-warning'};
              document.querySelector('#statusFilterIcon use').setAttribute('href','#'+(icons[status]||'filter'))
            }
            function setTreeExpansion(expanded){
              document.querySelectorAll('#featureTree details').forEach(group=>group.open=expanded||group.classList.contains('tree-root'))
            }
            function resizeSidebarTo(size){
              const layout=document.querySelector('.overview-layout'),separator=document.querySelector('#sidebarResizer');
              const stacked=window.matchMedia('(max-width:620px)').matches,bounds=layout.getBoundingClientRect();
              const total=stacked?bounds.height:bounds.width,min=stacked?180:280,max=Math.max(min,total*.9);
              const next=Math.max(min,Math.min(max,size));
              layout.style.setProperty(stacked?'--sidebar-height':'--sidebar-width',next+'px');
              separator.setAttribute('aria-valuemin',min);
              separator.setAttribute('aria-orientation',stacked?'horizontal':'vertical');
              separator.setAttribute('aria-valuenow',Math.round(next));
              separator.setAttribute('aria-valuemax',Math.round(max));
              separator.setAttribute('aria-valuetext',Math.round(next)+' pixels')
            }
            function startSidebarResize(event){
              event.preventDefault();
              const separator=event.currentTarget,layout=document.querySelector('.overview-layout'),stacked=window.matchMedia('(max-width:620px)').matches;
              separator.setPointerCapture(event.pointerId);
              const move=pointerEvent=>resizeSidebarTo(stacked?pointerEvent.clientY-layout.getBoundingClientRect().top:pointerEvent.clientX-layout.getBoundingClientRect().left);
              const stop=()=>{separator.removeEventListener('pointermove',move);separator.removeEventListener('pointerup',stop);separator.removeEventListener('pointercancel',stop)};
              separator.addEventListener('pointermove',move);
              separator.addEventListener('pointerup',stop);
              separator.addEventListener('pointercancel',stop)
            }
            function resizeSidebarByKeyboard(event){
              const stacked=window.matchMedia('(max-width:620px)').matches;
              const decreasing=stacked?event.key==='ArrowUp':event.key==='ArrowLeft';
              const increasing=stacked?event.key==='ArrowDown':event.key==='ArrowRight';
              if(!decreasing&&!increasing)return;
              event.preventDefault();
              const sidebar=document.querySelector('.overview-sidebar'),size=stacked?sidebar.getBoundingClientRect().height:sidebar.getBoundingClientRect().width;
              resizeSidebarTo(size+(increasing?1:-1)*(event.shiftKey?40:16))
            }
            function syncSidebarResizer(){
              const sidebar=document.querySelector('.overview-sidebar'),stacked=window.matchMedia('(max-width:620px)').matches;
              resizeSidebarTo(stacked?sidebar.getBoundingClientRect().height:sidebar.getBoundingClientRect().width)
            }
            window.addEventListener('resize',syncSidebarResizer);
            syncSidebarResizer();
            function setTreeStatus(status){
              document.querySelectorAll('.tree-filter').forEach(button=>button.classList.toggle('active',status!==''&&button.dataset.treeStatus===status));
              filterTree()
            }
            function filterTree(){
              const query=document.querySelector('#treeSearch').value.toLowerCase();
              const status=document.querySelector('.tree-filter.active')?.dataset.treeStatus||'';
              document.querySelectorAll('.tree-scenario').forEach(item=>{
                const statusMatch=!status||(status==='Other'?['Pending','Undefined'].includes(item.dataset.status):item.dataset.status===status);
                item.hidden=!(statusMatch&&(!query||item.dataset.search.toLowerCase().includes(query)))
              });
              document.querySelectorAll('.tree-outline').forEach(group=>group.hidden=!Array.from(group.querySelectorAll('.tree-scenario')).some(item=>!item.hidden));
              document.querySelectorAll('.tree-feature').forEach(group=>group.hidden=!Array.from(group.querySelectorAll('.tree-scenario')).some(item=>!item.hidden));
              document.querySelectorAll('.tree-folder-group').forEach(group=>group.hidden=!Array.from(group.querySelectorAll('.tree-scenario')).some(item=>!item.hidden));
              const root=document.querySelector('.tree-root');
              if(root)root.hidden=!Array.from(root.querySelectorAll('.tree-scenario')).some(item=>!item.hidden)
            }
            function clearTreeFilters(){
              document.querySelector('#treeSearch').value='';
              setTreeStatus('');
              document.querySelector('#scenarioDetailHost').replaceChildren();
              document.querySelectorAll('.tree-feature').forEach(feature=>feature.classList.remove('selected'));
              const analytics=document.querySelector('#overview-analytics');if(analytics)analytics.hidden=false;
              document.querySelectorAll('.tree-scenario').forEach(item=>item.classList.remove('selected'))
            }
            function renderScenarioIds(ids,hostId='scenarioDetailHost'){
              const host=document.querySelector('#'+hostId);if(!host)return;
              host.innerHTML=ids.map(id=>{
                const data=document.getElementById('scenario-data-'+id);
                return data?JSON.parse(data.textContent):''
              }).join('');
              host.querySelectorAll('.scenario-detail').forEach((detail,index)=>{
                detail.classList.toggle('scenario-divider',index>0);
                const feature=detail.querySelector('.feature-context'),rule=detail.querySelector('.rule-context');
                if(feature)feature.hidden=index>0;
                if(rule)rule.hidden=false;
              })
            }
            function renderScenarioPages(ids){
              const pageSize=50;
              const host=document.querySelector('#scenarioDetailHost');
              const renderPage=(page)=>{
                const start=page*pageSize;
                renderScenarioIds(ids.slice(start,start+pageSize));
                if(ids.length<=pageSize)return;
                const nav=document.createElement('div');nav.className='scenario-page-nav';
                const label=document.createElement('span');label.textContent=`Scenarios ${start+1}–${Math.min(start+pageSize,ids.length)} of ${ids.length}`;
                const previous=document.createElement('button');previous.type='button';previous.textContent='Previous';previous.disabled=page===0;previous.onclick=()=>renderPage(page-1);
                const next=document.createElement('button');next.type='button';next.textContent='Next';next.disabled=start+pageSize>=ids.length;next.onclick=()=>renderPage(page+1);
                nav.append(previous,label,next);host.prepend(nav);
              };
              renderPage(0);
            }
            function selectFeature(id){
              const feature=Array.from(document.querySelectorAll('.tree-feature')).find(group=>group.dataset.featureId===id);
              if(!feature)return;
              feature.open=true;
              const ids=Array.from(feature.querySelectorAll('.tree-scenario:not([hidden])')).map(item=>item.dataset.scenarioId);
              if(!ids.length)return;
              renderScenarioPages(ids);
              document.querySelectorAll('.tree-feature').forEach(group=>group.classList.toggle('selected',group===feature));
              const analytics=document.querySelector('#overview-analytics');if(analytics)analytics.hidden=true;
              document.querySelectorAll('.tree-scenario').forEach(item=>item.classList.remove('selected'));
              document.querySelector('.overview-detail').scrollTop=0;
              showView('overview')
            }
            function selectOutline(id){
              const firstScenario=Array.from(document.querySelectorAll('.tree-scenario')).find(item=>item.dataset.scenarioId===id);
              const outline=firstScenario?.closest('.tree-outline');
              if(!outline)return;
              const ids=Array.from(outline.querySelectorAll('.tree-scenario')).map(item=>item.dataset.scenarioId);
              if(!ids.length)return;
              renderScenarioPages(ids);
              document.querySelectorAll('.tree-feature').forEach(feature=>feature.classList.remove('selected'));
              const analytics=document.querySelector('#overview-analytics');if(analytics)analytics.hidden=true;
              document.querySelectorAll('.tree-scenario').forEach(item=>item.classList.remove('selected'));
              document.querySelector('.overview-detail').scrollTop=0;
              showView('overview')
            }
            function selectScenario(id){
              const data=document.getElementById('scenario-data-'+id);
              if(!data)return;
              renderScenarioIds([id]);
              document.querySelectorAll('.tree-feature').forEach(feature=>feature.classList.remove('selected'));
              const analytics=document.querySelector('#overview-analytics');if(analytics)analytics.hidden=true;
              document.querySelectorAll('.tree-scenario').forEach(item=>item.classList.toggle('selected',item.dataset.scenarioId===id));
              document.querySelector('.overview-detail').scrollTop=0;
              showView('overview')
            }
            function selectScenarioInResults(id,button){
              const card=Array.from(document.querySelectorAll('#view-scenarios .scenario-card')).find(item=>item.dataset.scenarioId===id);
              if(!card||card.hidden)return;
              button=button||card.querySelector('.scenario-summary');const host=card.querySelector('.scenario-inline-detail');
              const opening=host.hidden;
              host.hidden=!opening;card.classList.toggle('expanded',opening);button.setAttribute('aria-expanded',opening?'true':'false');
              button.setAttribute('aria-label',(opening?'Hide':'View')+' steps and logs for '+card.querySelector('.scenario-heading strong').textContent);
              if(opening)renderScenarioIds([id],host.id);
            }
            </script>
            """);
    }

    private sealed class TreeFolderNode
    {
        public Dictionary<string, TreeFolderNode> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<KeyValuePair<string, ScenarioResult[]>> Features { get; } = [];
    }

    private readonly record struct StatusCounts(int Passed, int Failed, int Skipped, int Other);
}
