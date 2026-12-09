using System.Globalization;
using RotatingArtLauncher;
foreach (var culture in new[] { "en-US", "fr-FR" })
{
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
    foreach (var (input, expected) in new[] { ("0.5", 0.5), ("1", 1.0), ("1.5", 1.5), ("1,25", 1.25), ("3", 3.0), (" 2.75 ", 2.75), ("1.2345", 1.2345) })
    {
        if (!RenderScaleSettings.TryParseInput(input, out var value) || value != expected)
            throw new Exception($"Invalid parsing: {culture}/{input}");
        if (!RenderScaleSettings.TryRead(RenderScaleSettings.Store(value), out var saved) || saved != value)
            throw new Exception($"Setting did not round-trip: {culture}/{input}");
    }
    foreach (var input in new[] { "", "0", "0.49", "3.01", "NaN", "Infinity", "1e0", "1,000.5", "-1", "1x" })
        if (RenderScaleSettings.TryParseInput(input, out _)) throw new Exception($"Accepted invalid input: {input}");
    foreach (var preset in new[] { "Automatic", "50%", "75%", "Native" })
        if (RenderScaleSettings.TryRead(preset, out _) || RenderScaleSettings.Display(preset) != preset)
            throw new Exception($"Changed an existing preset: {preset}");
    if (RenderScaleSettings.DisplayOnScreen("50%", 3) != $"50% · {1.5.ToString("0.###")}×" ||
        RenderScaleSettings.DisplayOnScreen("50%", 2) != "50% · 1×" ||
        RenderScaleSettings.DisplayOnScreen("Custom: 0.5", 3) != RenderScaleSettings.Display("Custom: 0.5"))
        throw new Exception("Scale labels do not match native percentages and absolute custom values.");
}
Console.WriteLine("PASS: custom scale bounds, localized decimals, persistence and existing presets.");
