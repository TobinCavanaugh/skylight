using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Skylight.App.Services;

public sealed record SkylightThemeDefinition(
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
    string WinHex,
    string LossHex,
    string WarningHex);

public static class ThemeManager
{
    public static IReadOnlyList<SkylightThemeDefinition> BuiltInThemes { get; } = new[]
    {
        new SkylightThemeDefinition(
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
            WinHex: "#4ADE80",
            LossHex: "#FB7185",
            WarningHex: "#FBBF24"),

        new SkylightThemeDefinition(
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
            WinHex: "#34D399",
            LossHex: "#FB7185",
            WarningHex: "#FBBF24"),

        new SkylightThemeDefinition(
            Id: "Daylight",
            DisplayName: "Nordic Daylight",
            Subtitle: "Crisp Windows 11 light workspace for bright rooms",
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
            WinHex: "#15803D",
            LossHex: "#BE123C",
            WarningHex: "#B45309"),

        new SkylightThemeDefinition(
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
            WinHex: "#4ADE80",
            LossHex: "#FB7185",
            WarningHex: "#FBBF24"),

        new SkylightThemeDefinition(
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
            WinHex: "#4ADE80",
            LossHex: "#FB7185",
            WarningHex: "#FBBF24")
    };

    public static SkylightThemeDefinition CurrentTheme { get; private set; } = BuiltInThemes[0];

    public static event Action<SkylightThemeDefinition>? ThemeChanged;

    public static SkylightThemeDefinition Resolve(string? themeId)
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

    public static void ApplyTheme(string? themeId)
    {
        var def = Resolve(themeId);
        CurrentTheme = def;

        var appTheme = def.IsLight ? ApplicationTheme.Light : ApplicationTheme.Dark;
        var accent = ParseColor(def.AccentHex);

        ApplicationThemeManager.Apply(appTheme, WindowBackdropType.Mica, updateAccent: true);
        ApplicationAccentColorManager.Apply(accent, appTheme);

        if (Application.Current is { } app)
        {
            var res = app.Resources;
            SetBrush(res, "SkylightSurfaceBrush", def.SurfaceHex);
            SetBrush(res, "SkylightRailBrush", def.RailHex);
            SetBrush(res, "SkylightCardBrush", def.CardHex);
            SetBrush(res, "SkylightHeaderBrush", def.HeaderHex);
            SetBrush(res, "SkylightRowAltBrush", def.RowAltHex);
            SetBrush(res, "SkylightHoverBrush", def.HoverHex);
            SetBrush(res, "SkylightSelectionBrush", def.SelectionHex);
            SetBrush(res, "SkylightBorderBrush", def.BorderHex);
            SetBrush(res, "SkylightSubtleBorderBrush", def.SubtleBorderHex);
            SetBrush(res, "SkylightInputBrush", def.InputHex);
            SetBrush(res, "SkylightConsoleBrush", def.ConsoleHex);
            SetBrush(res, "SkylightTextPrimaryBrush", def.TextPrimaryHex);
            SetBrush(res, "SkylightTextSecondaryBrush", def.TextSecondaryHex);
            SetBrush(res, "SkylightCodeForegroundBrush", def.CodeForegroundHex);
            SetBrush(res, "SkylightAccentBrush", def.AccentHex);
            SetBrush(res, "SkylightWinBrush", def.WinHex);
            SetBrush(res, "SkylightLossBrush", def.LossHex);
            SetBrush(res, "SkylightWarningBrush", def.WarningHex);

            SetBrush(res, "SkylightBarTrackBrush", def.IsLight ? "#CBD5E1" : "#1F2937");
            SetBrush(res, "SkylightReadyBrush", def.IsLight ? "#16A34A" : "#22C55E");
            SetBrush(res, "SkylightDeployBrush", "#F97316");
            SetBrush(res, "SkylightDownloadBrush", "#3B82F6");

            SetBrush(res, "SkylightLegendWinBgBrush", def.IsLight ? "#DCFCE7" : "#1B4D2E");
            SetBrush(res, "SkylightLegendWinFgBrush", def.IsLight ? "#166534" : "#8CE99A");
            SetBrush(res, "SkylightLegendMixBgBrush", def.IsLight ? "#FEF3C7" : "#5C4410");
            SetBrush(res, "SkylightLegendMixFgBrush", def.IsLight ? "#92400E" : "#FFE066");
            SetBrush(res, "SkylightLegendLossBgBrush", def.IsLight ? "#FFE4E6" : "#5C1D24");
            SetBrush(res, "SkylightLegendLossFgBrush", def.IsLight ? "#9F1239" : "#FFA8B2");
        }

        ThemeChanged?.Invoke(def);
    }

    public static SkylightThemeDefinition CycleNextTheme()
    {
        int idx = 0;
        for (int i = 0; i < BuiltInThemes.Count; i++)
        {
            if (string.Equals(BuiltInThemes[i].Id, CurrentTheme.Id, StringComparison.OrdinalIgnoreCase))
            {
                idx = (i + 1) % BuiltInThemes.Count;
                break;
            }
        }

        var next = BuiltInThemes[idx];
        ApplyTheme(next.Id);
        return next;
    }

    public static Color ParseColor(string hex)
    {
        return ColorConverter.ConvertFromString(hex) is Color c ? c : Color.FromRgb(59, 130, 246);
    }

    private static void SetBrush(ResourceDictionary res, string key, string hex)
    {
        var brush = new SolidColorBrush(ParseColor(hex));
        brush.Freeze();
        res[key] = brush;
    }
}
