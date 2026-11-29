using System.Text.Json;
using System.Text.Json.Serialization;

namespace RotatingArtLauncher;

internal sealed record ControlPlacement
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Binding { get; set; } = "";
    public double X { get; set; } = .5;
    public double Y { get; set; } = .5;
    public bool Hidden { get; set; }
    public bool Custom { get; set; }
}

internal static class CustomControls
{
    public static List<ControlPlacement> Read(string json)
    {
        try
        {
            var items = JsonSerializer.Deserialize(json, CustomControlsJsonContext.Default.ListControlPlacement);
            return (items ?? []).Where(x => x is not null && !string.IsNullOrWhiteSpace(x.Id))
                .Select(x => x with { X = Clamp(x.X), Y = Clamp(x.Y), Label = x.Label ?? x.Id, Binding = x.Binding ?? "" })
                .GroupBy(x => x.Id, StringComparer.Ordinal).Select(x => x.Last()).ToList();
        }
        catch (JsonException) { return []; }
    }

    public static string Write(IEnumerable<ControlPlacement> items) => JsonSerializer.Serialize(items.ToList(), CustomControlsJsonContext.Default.ListControlPlacement);
    public static double Clamp(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : .5;

    public static (double X, double Y) Center(ControlPlacement item, double left, double top,
        double width, double height, double controlWidth, double controlHeight)
    {
        return (left + controlWidth / 2 + Clamp(item.X) * Math.Max(0, width - controlWidth),
            top + controlHeight / 2 + Clamp(item.Y) * Math.Max(0, height - controlHeight));
    }

    public static (double X, double Y) Normalize(double x, double y, double left, double top,
        double width, double height, double controlWidth, double controlHeight) =>
        (Clamp((x - left - controlWidth / 2) / Math.Max(1, width - controlWidth)),
         Clamp((y - top - controlHeight / 2) / Math.Max(1, height - controlHeight)));
}

internal static class Hotkey
{
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ctrl"] = "Left Ctrl", ["Control"] = "Left Ctrl", ["Shift"] = "Left Shift",
        ["Alt"] = "Left Alt", ["Option"] = "Left Alt", ["Cmd"] = "Left GUI",
        ["Command"] = "Left GUI", ["Win"] = "Left GUI", ["Esc"] = "Escape",
        ["Enter"] = "Return", ["PgUp"] = "PageUp", ["Page Up"] = "PageUp",
        ["PgDn"] = "PageDown", ["Page Down"] = "PageDown", ["Del"] = "Delete",
        ["Ins"] = "Insert", ["Left Arrow"] = "Left", ["Right Arrow"] = "Right",
        ["Up Arrow"] = "Up", ["Down Arrow"] = "Down"
    };

    public static int[] Parse(string text, Func<string, int> parseKey)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new FormatException("Choose a key or hotkey.");
        var keys = new List<int>();
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            if (part.Length == 0) throw new FormatException("Separate keys with +, for example Ctrl+Shift+R. Use Plus for the + key.");
            if (part.Equals("Plus", StringComparison.OrdinalIgnoreCase))
            {
                Add("Left Shift"); Add("=");
            }
            else Add(Aliases.GetValueOrDefault(part, part));
        }
        return keys.Distinct().ToArray();

        void Add(string name)
        {
            var key = parseKey(name);
            if (key == 0) throw new FormatException($"Unknown key: {name}");
            keys.Add(key);
        }
    }
}

[JsonSerializable(typeof(List<ControlPlacement>))]
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
internal partial class CustomControlsJsonContext : JsonSerializerContext { }
