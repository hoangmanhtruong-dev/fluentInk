using System.Text.Json;
using System.Text.RegularExpressions;
using FluentInk.Core;

namespace FluentInk.UI.Services;

public sealed record AiBoardAction(
    string Type,
    string? Text = null,
    string? Latex = null,
    string? Shape = null,
    double FontSize = 20
);

public static class AiAgentActionParser
{
    private static readonly Regex ActionBlockRegex = new(
        @"```fluentink-actions\s*([\s\S]*?)\s*```",
        RegexOptions.IgnoreCase | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250)
    );

    private static readonly HashSet<string> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "add_text",
        "add_latex",
        "add_shape",
        "new_page",
    };

    public static List<AiBoardAction> ParseActions(
        string? assistantText,
        int maxActions = AiAgentGuard.MaxStepsPerTurn
    )
    {
        var actions = new List<AiBoardAction>();
        if (string.IsNullOrWhiteSpace(assistantText) || maxActions <= 0)
            return actions;

        var match = ActionBlockRegex.Match(assistantText);
        if (!match.Success)
            return actions;

        string json = match.Groups[1].Value.Trim();
        if (json.Length == 0)
            return actions;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return actions;

            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                if (actions.Count >= maxActions)
                    break;
                if (elem.ValueKind != JsonValueKind.Object)
                    continue;

                string type = TryGetString(elem, "type")?.Trim().ToLowerInvariant() ?? "";
                if (!AllowedTypes.Contains(type) || AiAgentGuard.IsForbiddenAction(type))
                    continue;

                string? text = Truncate(TryGetString(elem, "text"), CanvasObject.MaxTextLength);
                string? latex = Truncate(TryGetString(elem, "latex"), CanvasObject.MaxTextLength);
                string? shape = Truncate(TryGetString(elem, "shape"), 64);
                double fontSize = elem.TryGetProperty("fontSize", out var fs) && fs.TryGetDouble(out var d) && double.IsFinite(d)
                    ? Math.Clamp(d, 12, 48)
                    : 20;

                switch (type)
                {
                    case "add_text" when !string.IsNullOrWhiteSpace(text):
                        actions.Add(new(type, Text: text.Trim(), FontSize: fontSize));
                        break;
                    case "add_latex" when !string.IsNullOrWhiteSpace(latex):
                        actions.Add(new(type, Latex: latex.Trim(), FontSize: Math.Clamp(fontSize, 16, 48)));
                        break;
                    case "add_shape" when !string.IsNullOrWhiteSpace(shape):
                        actions.Add(new(type, Shape: shape.Trim()));
                        break;
                    case "new_page":
                        actions.Add(new(type, Text: text));
                        break;
                }
            }
        }
        catch
        {
        }

        return actions;
    }

    public static string StripActionBlocks(string? assistantText)
    {
        if (string.IsNullOrWhiteSpace(assistantText))
            return string.Empty;
        return ActionBlockRegex.Replace(assistantText, "").Trim();
    }

    private static string? TryGetString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString()
            : null;

    private static string? Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return value.Length <= maxLen ? value : value[..maxLen];
    }
}
