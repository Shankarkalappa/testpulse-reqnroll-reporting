using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace TestPulse.Reqnroll.Reporting;

internal static class PayloadFormatter
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static (string Format, string Content) Format(object? payload, string? contentType)
    {
        if (payload is not string text)
            return ("JSON", JsonSerializer.Serialize(payload, JsonOptions));

        var mediaType = contentType?.Split(';', 2)[0].Trim();
        if (IsJson(mediaType))
            return TryFormatJson(text, out var json) ? ("JSON", json) : ("Text", text);
        if (IsXml(mediaType))
            return TryFormatXml(text, out var xml) ? ("XML", xml) : ("Text", text);
        if (mediaType?.StartsWith("text/", StringComparison.OrdinalIgnoreCase) == true)
            return ("Text", text);
        if (TryFormatJson(text, out var detectedJson))
            return ("JSON", detectedJson);
        if (TryFormatXml(text, out var detectedXml))
            return ("XML", detectedXml);
        return ("Text", text);
    }

    private static bool IsJson(string? mediaType)
        => string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase)
           || mediaType?.EndsWith("+json", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsXml(string? mediaType)
        => string.Equals(mediaType, "application/xml", StringComparison.OrdinalIgnoreCase)
           || string.Equals(mediaType, "text/xml", StringComparison.OrdinalIgnoreCase)
           || mediaType?.EndsWith("+xml", StringComparison.OrdinalIgnoreCase) == true;

    private static bool TryFormatJson(string content, out string formatted)
    {
        try
        {
            using var document = JsonDocument.Parse(content);
            formatted = JsonSerializer.Serialize(document.RootElement, JsonOptions);
            return true;
        }
        catch (JsonException)
        {
            formatted = content;
            return false;
        }
    }

    private static bool TryFormatXml(string content, out string formatted)
    {
        try
        {
            formatted = XDocument.Parse(content).ToString();
            return true;
        }
        catch (XmlException)
        {
            formatted = content;
            return false;
        }
    }
}
