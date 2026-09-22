using ReLib.Engine.Abstractions.Launch;
using ReLib.Engine.Abstractions.Placeholders;

namespace ReLib.Engine.Placeholders;

/// <summary>Pre-1.6 Minecraft reads window size from options.txt, not --width/--height flags.
/// The merge is a pure function (unit-testable without a filesystem); ApplyTo is the thin
/// I/O wrapper the context builder calls. Existing user settings are preserved: only the
/// width:/height: lines are replaced, appended when missing.</summary>
internal static class LegacyOptionsTxt
{
    /// <summary>Merge window dimensions into existing options.txt lines.
    /// Replaces width:/height: lines in place, appends them when absent.</summary>
    public static IReadOnlyList<string> Merge(
        IReadOnlyList<string> existing,
        int? windowWidth,
        int? windowHeight)
    {
        var lines = new List<string>(existing.Count + 2);
        var foundWidth = false;
        var foundHeight = false;

        foreach (var line in existing)
        {
            if (windowWidth != null && line.StartsWith("width:", StringComparison.Ordinal))
            {
                lines.Add($"width:{windowWidth}");
                foundWidth = true;
            }
            else if (windowHeight != null && line.StartsWith("height:", StringComparison.Ordinal))
            {
                lines.Add($"height:{windowHeight}");
                foundHeight = true;
            }
            else
            {
                lines.Add(line);
            }
        }

        if (windowWidth != null && !foundWidth)
            lines.Add($"width:{windowWidth}");
        if (windowHeight != null && !foundHeight)
            lines.Add($"height:{windowHeight}");

        return lines;
    }

    /// <summary>Write options.txt for a game directory when window dimensions are configured.
    /// No-op when neither dimension is set. Existing files are not overwritten wholesale —
    /// only the dimension lines change.</summary>
    public static void ApplyTo(string gameDir, LaunchOptions? options)
    {
        if (options?.WindowWidth == null && options?.WindowHeight == null)
            return;

        var optionsPath = Path.Combine(gameDir, "options.txt");
        var existing = File.Exists(optionsPath)
            ? (IReadOnlyList<string>)File.ReadAllLines(optionsPath)
            : [];

        var merged = Merge(existing, options.WindowWidth, options.WindowHeight);

        if (!File.Exists(optionsPath))
            Directory.CreateDirectory(gameDir);

        File.WriteAllLines(optionsPath, merged);
    }
}
