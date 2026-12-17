using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Goo;
using Goo.Widgets;
using Skylight.Core.Services;

namespace Skylight.App.Services;

public sealed record SkylightThemePalette(
    string Id,
    string DisplayName,
    string Subtitle,
    bool IsLight,
    string SurfaceHex,
    string RailHex,
    string CardHex,
    string HeaderHex,
    string RowAltHex,
    string HoverHex,
    string SelectionHex,
    string BorderHex,
    string SubtleBorderHex,
    string InputHex,
    string ConsoleHex,
    string TextPrimaryHex,
    string TextSecondaryHex,
    string CodeForegroundHex,
    string AccentHex,
    string OnAccentHex,
    string WinHex,
    string LossHex,
    string WarningHex,
    double CornerRadius = 8,
    bool DisableRounding = false,
    string? SourceFile = null)
{
    public Color Surface => Color.Parse(SurfaceHex);
    public Color Rail => Color.Parse(RailHex);
    public Color Card => Color.Parse(CardHex);
    public Color Header => Color.Parse(HeaderHex);
    public Color RowAlt => Color.Parse(RowAltHex);
    public Color Hover => Color.Parse(HoverHex);
    public Color Selection => Color.Parse(SelectionHex);
    public Color Border => Color.Parse(BorderHex);
    public Color SubtleBorder => Color.Parse(SubtleBorderHex);
    public Color Input => Color.Parse(InputHex);
    public Color Console => Color.Parse(ConsoleHex);
    public Color TextPrimary => Color.Parse(TextPrimaryHex);
    public Color TextSecondary => Color.Parse(TextSecondaryHex);
    public Color CodeForeground => Color.Parse(CodeForegroundHex);
    public Color Accent => Color.Parse(AccentHex);
    /// <summary>The accent, lightened on dark themes so small accent text stays readable.</summary>
    public Color AccentText => IsLight ? Accent : Color.Lerp(Accent, Color.White, 0.35);
    public Color OnAccent => Color.Parse(OnAccentHex);
    public Color Win => Color.Parse(WinHex);
    public Color Loss => Color.Parse(LossHex);
    public Color Warning => Color.Parse(WarningHex);
    public Color ReadyGreen => Color.Parse(IsLight ? "#16A34A" : "#22C55E");
    public Color DeployOrange => Color.Parse("#F97316");
    public Color DownloadBlue => Color.Parse("#3B82F6");

    /// <summary>Returns the corner radius for the requested shape, scaled by the theme and set to 0 when rounding is disabled.</summary>
    public double Radius(double desired)
    {
        if (DisableRounding || CornerRadius <= 0)
            return 0;
        return Math.Round(desired * (CornerRadius / 8.0));
    }
}

public static class GooThemeService
{
    public const string DefaultThemeId = "Midnight";

    private static readonly object _lock = new();
    private static bool _loaded;
    private static bool _disableRounding;

    public static string ThemesDirectory { get; } = Path.Combine(PathDetector.DefaultWorkspaceRoot, "themes");

    public static string BundledThemesDirectory => Path.Combine(AppContext.BaseDirectory, "Themes");

    private static List<SkylightThemePalette> _themes = new();
    public static IReadOnlyList<SkylightThemePalette> Themes
    {
        get
        {
            EnsureLoaded();
            return _themes;
        }
    }

    /// <summary>Kept as an alias so older call sites keep working.</summary>
    public static IReadOnlyList<SkylightThemePalette> BuiltInThemes => Themes;

    public static List<string> LastLoadErrors { get; private set; } = new();
    public static int LastLoadedFileCount { get; private set; }

    public static SkylightThemePalette Current { get; private set; } = CreateFallbackThemes()[0];

    public static bool IsRoundingDisabled => _disableRounding;

    private sealed class ThemeFile
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public bool Light { get; set; }
        public string? Rounding { get; set; }
        public double? CornerRadius { get; set; }
        public ThemeColors? Colors { get; set; }
    }

    private sealed class ThemeColors
    {
        public string? Surface { get; set; }
        public string? Rail { get; set; }
        public string? Card { get; set; }
        public string? Header { get; set; }
        public string? RowAlt { get; set; }
        public string? Hover { get; set; }
        public string? Selection { get; set; }
        public string? Border { get; set; }
        public string? SubtleBorder { get; set; }
        public string? Input { get; set; }
        public string? Console { get; set; }
        public string? Text { get; set; }
        public string? MutedText { get; set; }
        public string? Code { get; set; }
        public string? Accent { get; set; }
        public string? OnAccent { get; set; }
        public string? Win { get; set; }
        public string? Loss { get; set; }
        public string? Warning { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    private static IReadOnlyList<SkylightThemePalette> CreateFallbackThemes() => new[]
    {
        new SkylightThemePalette(
            Id: "Midnight", DisplayName: "Midnight Slate", Subtitle: "Balanced dark slate with cobalt accents", IsLight: false,
            SurfaceHex: "#0E131B", RailHex: "#141B26", CardHex: "#18202D", HeaderHex: "#1F2938", RowAltHex: "#131924",
            HoverHex: "#242F42", SelectionHex: "#2D4776", BorderHex: "#2C394E", SubtleBorderHex: "#1E2838", InputHex: "#131923",
            ConsoleHex: "#0B0F16", TextPrimaryHex: "#E8EEF7", TextSecondaryHex: "#9AA8BE", CodeForegroundHex: "#A5D8FF",
            AccentHex: "#2F6FE4", OnAccentHex: "#FFFFFF", WinHex: "#4ADE80", LossHex: "#FB7185", WarningHex: "#FBBF24",
            CornerRadius: 8),
        new SkylightThemePalette(
            Id: "Obsidian", DisplayName: "Obsidian Frost", Subtitle: "High-contrast deep obsidian with Skyrim frost blue", IsLight: false,
            SurfaceHex: "#080B10", RailHex: "#0D1119", CardHex: "#111722", HeaderHex: "#182130", RowAltHex: "#0D121B",
            HoverHex: "#1C2636", SelectionHex: "#1D4E6E", BorderHex: "#243247", SubtleBorderHex: "#182130", InputHex: "#0C1017",
            ConsoleHex: "#06080D", TextPrimaryHex: "#F1F5F9", TextSecondaryHex: "#8FA3BD", CodeForegroundHex: "#7DD3FC",
            AccentHex: "#38BDF8", OnAccentHex: "#082F49", WinHex: "#34D399", LossHex: "#FB7185", WarningHex: "#FBBF24",
            CornerRadius: 8),
        new SkylightThemePalette(
            Id: "Daylight", DisplayName: "Nordic Daylight", Subtitle: "Crisp Windows 11 light workspace", IsLight: true,
            SurfaceHex: "#F1F5F9", RailHex: "#E6ECF4", CardHex: "#FFFFFF", HeaderHex: "#E9EFF7", RowAltHex: "#F8FAFC",
            HoverHex: "#E2E8F0", SelectionHex: "#BFDBFE", BorderHex: "#CBD5E1", SubtleBorderHex: "#E2E8F0", InputHex: "#FFFFFF",
            ConsoleHex: "#F8FAFC", TextPrimaryHex: "#0F172A", TextSecondaryHex: "#475569", CodeForegroundHex: "#1D4ED8",
            AccentHex: "#2563EB", OnAccentHex: "#FFFFFF", WinHex: "#15803D", LossHex: "#BE123C", WarningHex: "#B45309",
            CornerRadius: 8),
        new SkylightThemePalette(
            Id: "Dwemer", DisplayName: "Dwemer Brass", Subtitle: "Warm bronze-charcoal palette inspired by Markarth", IsLight: false,
            SurfaceHex: "#12100E", RailHex: "#191512", CardHex: "#201B16", HeaderHex: "#2B241D", RowAltHex: "#181410",
            HoverHex: "#332B22", SelectionHex: "#5C4119", BorderHex: "#3E3429", SubtleBorderHex: "#2A231B", InputHex: "#171310",
            ConsoleHex: "#0E0C0A", TextPrimaryHex: "#F6EFE6", TextSecondaryHex: "#B5A592", CodeForegroundHex: "#FCD34D",
            AccentHex: "#F59E0B", OnAccentHex: "#1F1606", WinHex: "#4ADE80", LossHex: "#FB7185", WarningHex: "#FBBF24",
            CornerRadius: 8),
        new SkylightThemePalette(
            Id: "Nightingale", DisplayName: "Nightingale Plum", Subtitle: "Deep twilight violet with crisp amethyst highlights", IsLight: false,
            SurfaceHex: "#100E18", RailHex: "#161322", CardHex: "#1D192D", HeaderHex: "#26203A", RowAltHex: "#151221",
            HoverHex: "#2E2646", SelectionHex: "#43306E", BorderHex: "#362C52", SubtleBorderHex: "#241D38", InputHex: "#14111F",
            ConsoleHex: "#0B0912", TextPrimaryHex: "#F1EEFA", TextSecondaryHex: "#A89DC6", CodeForegroundHex: "#C4B5FD",
            AccentHex: "#A78BFA", OnAccentHex: "#1E1038", WinHex: "#4ADE80", LossHex: "#FB7185", WarningHex: "#FBBF24",
            CornerRadius: 8)
    };

    /// <summary>Writes the built-in themes as JSON files to the workspace themes folder when they are missing.</summary>
    public static void SeedThemesFolder()
    {
        try
        {
            Directory.CreateDirectory(ThemesDirectory);
            var fallback = CreateFallbackThemes();
            foreach (var t in fallback)
            {
                var path = Path.Combine(ThemesDirectory, t.Id.ToLowerInvariant() + ".json");
                if (File.Exists(path))
                    continue;

                // Prefer the bundled JSON file when it exists; otherwise serialize the fallback palette.
                var bundled = Path.Combine(BundledThemesDirectory, t.Id.ToLowerInvariant() + ".json");
                if (File.Exists(bundled))
                    File.Copy(bundled, path, overwrite: false);
                else
                    File.WriteAllText(path, SerializeTheme(t));
            }
        }
        catch
        {
            // Seeding is best-effort; the in-code fallback themes still work.
        }
    }

    /// <summary>Reloads all *.json theme files from the workspace themes folder. Invalid files are skipped and reported.</summary>
    public static void ReloadThemes()
    {
        lock (_lock)
        {
            SeedThemesFolder();
            var errors = new List<string>();
            var parsed = new List<SkylightThemePalette>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                if (Directory.Exists(ThemesDirectory))
                {
                    foreach (var path in Directory.EnumerateFiles(ThemesDirectory, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                    {
                        try
                        {
                            var json = File.ReadAllText(path);
                            var file = JsonSerializer.Deserialize<ThemeFile>(json, JsonOptions);
                            if (file == null || file.Colors == null)
                            {
                                errors.Add($"{Path.GetFileName(path)}: missing 'colors' block");
                                continue;
                            }

                            var id = string.IsNullOrWhiteSpace(file.Id)
                                ? Path.GetFileNameWithoutExtension(path)
                                : file.Id!.Trim();
                            if (!seen.Add(id))
                            {
                                errors.Add($"{Path.GetFileName(path)}: duplicate theme id '{id}'");
                                continue;
                            }

                            var c = file.Colors;
                            var fallback = CreateFallbackThemes().FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
                            SkylightThemePalette palette = new(
                                Id: id,
                                DisplayName: string.IsNullOrWhiteSpace(file.Name) ? id : file.Name!.Trim(),
                                Subtitle: string.IsNullOrWhiteSpace(file.Description) ? "Custom JSON theme" : file.Description!.Trim(),
                                IsLight: file.Light,
                                SurfaceHex: Pick(c.Surface, fallback?.SurfaceHex, "#0E131B"),
                                RailHex: Pick(c.Rail, fallback?.RailHex, "#141B26"),
                                CardHex: Pick(c.Card, fallback?.CardHex, "#18202D"),
                                HeaderHex: Pick(c.Header, fallback?.HeaderHex, "#1F2938"),
                                RowAltHex: Pick(c.RowAlt, fallback?.RowAltHex, "#131924"),
                                HoverHex: Pick(c.Hover, fallback?.HoverHex, "#242F42"),
                                SelectionHex: Pick(c.Selection, fallback?.SelectionHex, "#2D4776"),
                                BorderHex: Pick(c.Border, fallback?.BorderHex, "#2C394E"),
                                SubtleBorderHex: Pick(c.SubtleBorder, fallback?.SubtleBorderHex, "#1E2838"),
                                InputHex: Pick(c.Input, fallback?.InputHex, "#131923"),
                                ConsoleHex: Pick(c.Console, fallback?.ConsoleHex, "#0B0F16"),
                                TextPrimaryHex: Pick(c.Text, fallback?.TextPrimaryHex, "#E8EEF7"),
                                TextSecondaryHex: Pick(c.MutedText, fallback?.TextSecondaryHex, "#9AA8BE"),
                                CodeForegroundHex: Pick(c.Code, fallback?.CodeForegroundHex, "#A5D8FF"),
                                AccentHex: Pick(IsOldMidnightAccent(id, c) ? null : c.Accent, fallback?.AccentHex, "#2F6FE4"),
                                OnAccentHex: Pick(c.OnAccent, fallback?.OnAccentHex, "#FFFFFF"),
                                WinHex: Pick(c.Win, fallback?.WinHex, "#4ADE80"),
                                LossHex: Pick(c.Loss, fallback?.LossHex, "#FB7185"),
                                WarningHex: Pick(c.Warning, fallback?.WarningHex, "#FBBF24"),
                                CornerRadius: Math.Clamp(file.CornerRadius ?? fallback?.CornerRadius ?? 8, 0, 24),
                                DisableRounding: string.Equals(file.Rounding, "none", StringComparison.OrdinalIgnoreCase),
                                SourceFile: path);
                            parsed.Add(palette);
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"{Path.GetFileName(path)}: {ex.Message}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
            }

            if (parsed.Count == 0)
            {
                parsed.AddRange(CreateFallbackThemes());
                LastLoadedFileCount = 0;
            }
            else
            {
                LastLoadedFileCount = parsed.Count;
            }

            // Keep built-in order first, then custom themes alphabetically.
            var order = new[] { "Midnight", "Obsidian", "Daylight", "Dwemer", "Nightingale" };
            parsed = parsed
                .OrderBy(t => Array.FindIndex(order, o => string.Equals(o, t.Id, StringComparison.OrdinalIgnoreCase)) is var idx && idx >= 0 ? idx : order.Length)
                .ThenBy(t => t.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            _themes = parsed;
            LastLoadErrors = errors;
            _loaded = true;
            Current = _themes[0];
        }
    }

    private static void EnsureLoaded()
    {
        if (!_loaded)
            ReloadThemes();
    }

    // Theme files are copied to the workspace once, so older installs still hold Midnight's first accent,
    // which was too light for white button text. Files with any other color are left alone.
    private static bool IsOldMidnightAccent(string id, ThemeColors c) =>
        string.Equals(id, "Midnight", StringComparison.OrdinalIgnoreCase)
        && string.Equals(c.Accent?.Trim(), "#3B82F6", StringComparison.OrdinalIgnoreCase)
        && string.Equals(c.OnAccent?.Trim(), "#FFFFFF", StringComparison.OrdinalIgnoreCase);

    private static string Pick(string? value, string? fallback, string hardDefault) =>
        !string.IsNullOrWhiteSpace(value) ? value!.Trim() : (!string.IsNullOrWhiteSpace(fallback) ? fallback! : hardDefault);

    private static string SerializeTheme(SkylightThemePalette t) =>
        JsonSerializer.Serialize(new
        {
            id = t.Id,
            name = t.DisplayName,
            description = t.Subtitle,
            light = t.IsLight,
            rounding = t.DisableRounding ? "none" : "default",
            cornerRadius = t.CornerRadius,
            colors = new
            {
                surface = t.SurfaceHex,
                rail = t.RailHex,
                card = t.CardHex,
                header = t.HeaderHex,
                rowAlt = t.RowAltHex,
                hover = t.HoverHex,
                selection = t.SelectionHex,
                border = t.BorderHex,
                subtleBorder = t.SubtleBorderHex,
                input = t.InputHex,
                console = t.ConsoleHex,
                text = t.TextPrimaryHex,
                mutedText = t.TextSecondaryHex,
                code = t.CodeForegroundHex,
                accent = t.AccentHex,
                onAccent = t.OnAccentHex,
                win = t.WinHex,
                loss = t.LossHex,
                warning = t.WarningHex
            }
        }, new JsonSerializerOptions { WriteIndented = true });

    public static SkylightThemePalette Resolve(string? themeId, bool? disableRounding = null)
    {
        EnsureLoaded();
        bool sharp = disableRounding ?? _disableRounding;
        SkylightThemePalette? match = null;
        if (!string.IsNullOrWhiteSpace(themeId))
            match = _themes.FirstOrDefault(t => string.Equals(t.Id, themeId, StringComparison.OrdinalIgnoreCase));
        match ??= _themes[0];
        return match with { DisableRounding = sharp || match.DisableRounding };
    }

    public static Theme BuildGooTheme(SkylightThemePalette p)
    {
        var t = new Theme
        {
            FrameTheme = p.IsLight ? SystemTheme.Light : SystemTheme.Dark,
            BackgroundColor = p.Surface,
            Color = p.TextPrimary,
            FontFamily = "Segoe UI",
            FontSize = 13.5,
        };

        t.SetColor("canvas", p.Surface)
         .SetColor("panel", p.Card)
         .SetColor("raised", p.Header)
         .SetColor("overlay", p.Card)
         .SetColor("field", p.Input)
         .SetColor("sunken", p.Console)
         .SetColor("hover", p.Hover)
         .SetColor("pressed", p.Selection)
         .SetColor("active", p.Selection)
         .SetColor("border", p.Border)
         .SetColor("input-border", p.Border)
         .SetColor("text", p.TextPrimary)
         .SetColor("muted-text", p.TextSecondary)
         .SetColor("disabled-text", p.TextSecondary.WithAlpha(0.5))
         .SetColor("accent", p.Accent)
         .SetColor("on-accent", p.OnAccent)
         .SetColor("accent-hover", Color.Lerp(p.Accent, Color.White, 0.14))
         .SetColor("accent-pressed", Color.Lerp(p.Accent, Color.Black, 0.16))
         .SetColor("focus", p.Accent)
         .SetColor("link", p.Accent)
         .SetColor("info", p.DownloadBlue)
         .SetColor("info-fill", p.DownloadBlue.WithAlpha(0.18))
         .SetColor("success", p.ReadyGreen)
         .SetColor("success-fill", p.ReadyGreen.WithAlpha(0.18))
         .SetColor("warning", p.Warning)
         .SetColor("warning-fill", p.Warning.WithAlpha(0.18))
         .SetColor("danger", p.Loss)
         .SetColor("danger-fill", p.Loss.WithAlpha(0.18));

        t.SetMetric("spacing", 4)
         .SetMetric("control-height", 32)
         .SetMetric("control-padding", 10)
         .SetMetric("control-gap", 6)
         .SetMetric("panel-padding", 12)
         .SetMetric("control-radius", p.Radius(6))
         .SetMetric("panel-radius", p.Radius(8))
         .SetMetric("border-width", 1)
         .SetMetric("font-size", 13.5)
         .SetMetric("caption-font-size", 11.5)
         .SetMetric("heading-font-size", 19)
         .SetMetric("heading-font-weight", 600);

        return t;
    }

    public static void ApplyToWindow(Window window, string? themeId, bool disableRounding = false)
    {
        _disableRounding = disableRounding;
        var palette = Resolve(themeId, disableRounding);
        Current = palette;
        window.FrameTheme = palette.IsLight ? SystemTheme.Light : SystemTheme.Dark;
        window.Background = palette.Surface;
        window.Foreground = palette.TextPrimary;
        window.BackdropFallbackColor = palette.Surface;
        window.Theme = BuildGooTheme(palette);
    }

    public static SkylightThemePalette CycleNext(Window window, bool disableRounding = false)
    {
        var themes = Themes;
        int idx = 0;
        for (int i = 0; i < themes.Count; i++)
        {
            if (string.Equals(themes[i].Id, Current.Id, StringComparison.OrdinalIgnoreCase))
            {
                idx = (i + 1) % themes.Count;
                break;
            }
        }
        var next = themes[idx];
        ApplyToWindow(window, next.Id, disableRounding);
        return Current;
    }

    public static Color ParseHex(string? hex, Color fallback)
    {
        if (!string.IsNullOrWhiteSpace(hex) && Color.TryParse(hex.Trim(), out var parsed))
            return parsed;
        return fallback;
    }

    public static Style CardStyle(SkylightThemePalette p, Edges? padding = null) => new()
    {
        BackgroundColor = p.Card,
        BorderColor = p.Border,
        BorderWidth = 1,
        BorderRadius = p.Radius(12),
        Padding = padding ?? new Edges(12),
    };

    public static Style PillBadgeStyle(SkylightThemePalette p) => new()
    {
        BackgroundColor = p.Header,
        BorderColor = p.Border,
        BorderWidth = 1,
        BorderRadius = p.Radius(12),
        Padding = new Edges(3, 9),
    };

    public static Style ToolbarStyle(SkylightThemePalette p) => new()
    {
        BackgroundColor = p.Card,
        BorderColor = p.Border,
        BorderWidth = 1,
        BorderRadius = p.Radius(11),
        Padding = new Edges(7, 10),
    };

    public static Style ConsoleBoxStyle(SkylightThemePalette p) => new()
    {
        BackgroundColor = p.Console,
        BorderColor = p.Border,
        BorderWidth = 1,
        BorderRadius = p.Radius(9),
        Padding = new Edges(8),
        FontFamily = "Consolas",
        FontSize = 12,
        Color = p.CodeForeground,
    };
}
