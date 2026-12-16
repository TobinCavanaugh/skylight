using System;
using System.Collections.Generic;
using Goo;
using Goo.Widgets;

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
    string WarningHex)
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
    public Color OnAccent => Color.Parse(OnAccentHex);
    public Color Win => Color.Parse(WinHex);
    public Color Loss => Color.Parse(LossHex);
    public Color Warning => Color.Parse(WarningHex);
    public Color ReadyGreen => Color.Parse(IsLight ? "#16A34A" : "#22C55E");
    public Color DeployOrange => Color.Parse("#F97316");
    public Color DownloadBlue => Color.Parse("#3B82F6");
}

public static class GooThemeService
{
    public static IReadOnlyList<SkylightThemePalette> BuiltInThemes { get; } = new[]
    {
        new SkylightThemePalette(
            Id: "Midnight",
            DisplayName: "Midnight Slate",
            Subtitle: "Balanced dark slate with Cobalt accents",
            IsLight: false,
            SurfaceHex: "#0E131B",
            RailHex: "#141B26",
            CardHex: "#18202D",
            HeaderHex: "#1F2938",
            RowAltHex: "#131924",
            HoverHex: "#242F42",
            SelectionHex: "#2D4776",
            BorderHex: "#2C394E",
            SubtleBorderHex: "#1E2838",
            InputHex: "#131923",
            ConsoleHex: "#0B0F16",
            TextPrimaryHex: "#E8EEF7",
            TextSecondaryHex: "#9AA8BE",
            CodeForegroundHex: "#A5D8FF",
            AccentHex: "#3B82F6",
            OnAccentHex: "#FFFFFF",
            WinHex: "#4ADE80",
            LossHex: "#FB7185",
            WarningHex: "#FBBF24"),

        new SkylightThemePalette(
            Id: "Obsidian",
            DisplayName: "Obsidian Frost",
            Subtitle: "High-contrast deep obsidian with Skyrim frost blue",
            IsLight: false,
            SurfaceHex: "#080B10",
            RailHex: "#0D1119",
            CardHex: "#111722",
            HeaderHex: "#182130",
            RowAltHex: "#0D121B",
            HoverHex: "#1C2636",
            SelectionHex: "#1D4E6E",
            BorderHex: "#243247",
            SubtleBorderHex: "#182130",
            InputHex: "#0C1017",
            ConsoleHex: "#06080D",
            TextPrimaryHex: "#F1F5F9",
            TextSecondaryHex: "#8FA3BD",
            CodeForegroundHex: "#7DD3FC",
            AccentHex: "#38BDF8",
            OnAccentHex: "#082F49",
            WinHex: "#34D399",
            LossHex: "#FB7185",
            WarningHex: "#FBBF24"),

        new SkylightThemePalette(
            Id: "Daylight",
            DisplayName: "Nordic Daylight",
            Subtitle: "Crisp Windows 11 light workspace",
            IsLight: true,
            SurfaceHex: "#F1F5F9",
            RailHex: "#E6ECF4",
            CardHex: "#FFFFFF",
            HeaderHex: "#E9EFF7",
            RowAltHex: "#F8FAFC",
            HoverHex: "#E2E8F0",
            SelectionHex: "#BFDBFE",
            BorderHex: "#CBD5E1",
            SubtleBorderHex: "#E2E8F0",
            InputHex: "#FFFFFF",
            ConsoleHex: "#F8FAFC",
            TextPrimaryHex: "#0F172A",
            TextSecondaryHex: "#475569",
            CodeForegroundHex: "#1D4ED8",
            AccentHex: "#2563EB",
            OnAccentHex: "#FFFFFF",
            WinHex: "#15803D",
            LossHex: "#BE123C",
            WarningHex: "#B45309"),

        new SkylightThemePalette(
            Id: "Dwemer",
            DisplayName: "Dwemer Brass",
            Subtitle: "Warm bronze-charcoal palette inspired by Markarth",
            IsLight: false,
            SurfaceHex: "#12100E",
            RailHex: "#191512",
            CardHex: "#201B16",
            HeaderHex: "#2B241D",
            RowAltHex: "#181410",
            HoverHex: "#332B22",
            SelectionHex: "#5C4119",
            BorderHex: "#3E3429",
            SubtleBorderHex: "#2A231B",
            InputHex: "#171310",
            ConsoleHex: "#0E0C0A",
            TextPrimaryHex: "#F6EFE6",
            TextSecondaryHex: "#B5A592",
            CodeForegroundHex: "#FCD34D",
            AccentHex: "#F59E0B",
            OnAccentHex: "#1F1606",
            WinHex: "#4ADE80",
            LossHex: "#FB7185",
            WarningHex: "#FBBF24"),

        new SkylightThemePalette(
            Id: "Nightingale",
            DisplayName: "Nightingale Plum",
            Subtitle: "Deep twilight violet with crisp amethyst highlights",
            IsLight: false,
            SurfaceHex: "#100E18",
            RailHex: "#161322",
            CardHex: "#1D192D",
            HeaderHex: "#26203A",
            RowAltHex: "#151221",
            HoverHex: "#2E2646",
            SelectionHex: "#43306E",
            BorderHex: "#362C52",
            SubtleBorderHex: "#241D38",
            InputHex: "#14111F",
            ConsoleHex: "#0B0912",
            TextPrimaryHex: "#F1EEFA",
            TextSecondaryHex: "#A89DC6",
            CodeForegroundHex: "#C4B5FD",
            AccentHex: "#A78BFA",
            OnAccentHex: "#1E1038",
            WinHex: "#4ADE80",
            LossHex: "#FB7185",
            WarningHex: "#FBBF24")
    };

    public static SkylightThemePalette Current { get; private set; } = BuiltInThemes[0];

    public static SkylightThemePalette Resolve(string? themeId)
    {
        if (!string.IsNullOrWhiteSpace(themeId))
        {
            foreach (var t in BuiltInThemes)
            {
                if (string.Equals(t.Id, themeId, StringComparison.OrdinalIgnoreCase))
                    return t;
            }
        }
        return BuiltInThemes[0];
    }

    public static Theme BuildGooTheme(SkylightThemePalette p)
    {
        var t = new Theme
        {
            FrameTheme = p.IsLight ? SystemTheme.Light : SystemTheme.Dark,
            BackgroundColor = p.Surface,
            Color = p.TextPrimary,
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
         .SetMetric("control-radius", 6)
         .SetMetric("panel-radius", 8)
         .SetMetric("border-width", 1)
         .SetMetric("font-size", 13.5)
         .SetMetric("caption-font-size", 11.5)
         .SetMetric("heading-font-size", 19)
         .SetMetric("heading-font-weight", 600);

        return t;
    }

    public static void ApplyToWindow(Window window, string? themeId)
    {
        var palette = Resolve(themeId);
        Current = palette;
        window.FrameTheme = palette.IsLight ? SystemTheme.Light : SystemTheme.Dark;
        window.Background = palette.Surface;
        window.Foreground = palette.TextPrimary;
        window.Theme = BuildGooTheme(palette);
    }

    public static SkylightThemePalette CycleNext(Window window)
    {
        int idx = 0;
        for (int i = 0; i < BuiltInThemes.Count; i++)
        {
            if (string.Equals(BuiltInThemes[i].Id, Current.Id, StringComparison.OrdinalIgnoreCase))
            {
                idx = (i + 1) % BuiltInThemes.Count;
                break;
            }
        }
        var next = BuiltInThemes[idx];
        ApplyToWindow(window, next.Id);
        return next;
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
        BorderRadius = 8,
        Padding = padding ?? new Edges(12),
    };

    public static Style PillBadgeStyle(SkylightThemePalette p) => new()
    {
        BackgroundColor = p.Header,
        BorderColor = p.Border,
        BorderWidth = 1,
        BorderRadius = 12,
        Padding = new Edges(3, 9),
    };

    public static Style ToolbarStyle(SkylightThemePalette p) => new()
    {
        BackgroundColor = p.Card,
        BorderColor = p.Border,
        BorderWidth = 1,
        BorderRadius = 8,
        Padding = new Edges(7, 10),
    };

    public static Style ConsoleBoxStyle(SkylightThemePalette p) => new()
    {
        BackgroundColor = p.Console,
        BorderColor = p.Border,
        BorderWidth = 1,
        BorderRadius = 6,
        Padding = new Edges(8),
        FontFamily = "Consolas",
        FontSize = 12,
        Color = p.CodeForeground,
    };
}
