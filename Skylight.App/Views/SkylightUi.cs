using Goo;
using Goo.Widgets;
using Skylight.App.Services;

namespace Skylight.App.Views;

internal static class SkylightUi
{
    public static Blob Tip(
        Blob target,
        string tooltip,
        PortalPlacement placement = PortalPlacement.Top,
        Style? wrapperStyle = null,
        double delayMs = 320)
    {
        if (string.IsNullOrWhiteSpace(tooltip))
            return target;

        return new Tooltip
        {
            Text = tooltip,
            Target = target,
            Placement = placement,
            DelayMs = delayMs,
            Style = wrapperStyle
        };
    }

    /// <summary>Style for a list that already sits inside a bordered card.</summary>
    public static Style FramelessList() => new()
    {
        Width = Length.Percent(100),
        Height = Length.Percent(100),
        BorderWidth = 0,
        BackgroundColor = Color.Transparent
    };

    public static string Count(int n, string singular, string? plural = null) =>
        $"{n:N0} {(n == 1 ? singular : plural ?? singular + "s")}";

    /// <summary>Makes a custom clickable container work like a button: Tab reaches it, it shows focus, and screen readers announce it.</summary>
    public static Container Press(Container target, string name, bool? selected = null)
    {
        target.Focusable = true;
        var click = target.OnClick;
        target.OnKeyDown = (Func<KeyEvent, bool>)(e =>
        {
            if (e.Repeat || e.TargetEditsText || e.Key is not (Key.Enter or Key.Space))
                return false;
            click.Invoke();
            return true;
        });
        target.Accessibility = new Accessibility { Role = AccessibilityRole.Button, Name = name, Selected = selected };
        target.FocusStyle = new Style { OutlineColor = GooThemeService.Current.TextPrimary, OutlineWidth = 2, OutlineOffset = -2 };
        return target;
    }

    public static Blob Spacer() => new Container { DefaultStyle = new Style { Flex = 1, MinWidth = 0 } };

    public static Blob ConfirmDialog(GooUiContext ui, SkylightThemePalette p) =>
        new Dialog
        {
            Open = true,
            Preset = ui.ConfirmShowCancel ? DialogPreset.Confirm : DialogPreset.Custom,
            Tone = ui.ConfirmTone,
            Title = ui.ConfirmTitle,
            Content = new Text { Content = ui.ConfirmMessage, TextWrap = TextWrap.Wrap, Color = p.TextPrimary },
            ConfirmText = ui.ConfirmButtonText,
            CancelText = "Cancel",
            Footer = ui.ConfirmShowCancel
                ? null
                : new Row { Children = [SkylightUi.Spacer(), new ActionButton(ui.ConfirmButtonText, (Action)(() => ui.ResolveConfirm(true)), ButtonVariant.Primary)] },
            OnConfirm = (Action)(() => ui.ResolveConfirm(true)),
            OnCancel = (Action)(() => ui.ResolveConfirm(false)),
            OnOpenChange = (Action<bool>)(open => { if (!open) ui.ResolveConfirm(false); })
        };

    public static Blob Divider(SkylightThemePalette p) => new Container
    {
        DefaultStyle = new Style
        {
            Width = 1,
            Height = 22,
            BackgroundColor = p.Border,
            Margin = new Edges(0, 4)
        }
    };

    public static Blob PageHeader(
        SkylightThemePalette p,
        string title,
        string subtitle,
        string? countBadge = null,
        params Blob[] actions)
    {
        var titleChildren = new List<Blob>
        {
            new Text
            {
                Content = title,
                FontSize = 20,
                FontWeight = 600,
                Color = p.TextPrimary
            }
        };

        if (!string.IsNullOrWhiteSpace(countBadge))
        {
            titleChildren.Add(new Container
            {
                DefaultStyle = GooThemeService.PillBadgeStyle(p),
                Children =
                [
                    new Text
                    {
                        Content = countBadge,
                        FontSize = 11.5,
                        FontWeight = 500,
                        Color = p.TextSecondary
                    }
                ]
            });
        }

        return new Row
        {
            Gap = 12,
            AlignItems = AlignItems.Center,
            FlexWrap = FlexWrap.Wrap,
            Width = Length.Percent(100),
            Children =
            [
                new Column
                {
                    Gap = 3,
                    Flex = 1,
                    MinWidth = 220,
                    Children =
                    [
                        new Row
                        {
                            Gap = 10,
                            AlignItems = AlignItems.Center,
                            FlexWrap = FlexWrap.Wrap,
                            Children = titleChildren
                        },
                        new Text
                        {
                            Content = subtitle,
                            FontSize = 12,
                            Color = p.TextSecondary,
                            TextWrap = TextWrap.Wrap
                        }
                    ]
                },
                new Row
                {
                    Gap = 6,
                    AlignItems = AlignItems.Center,
                    FlexWrap = FlexWrap.Wrap,
                    Children = actions
                }
            ]
        };
    }

    public static Blob PanelCard(SkylightThemePalette p, string? title, string? subtitle, Blob content, Blob? headerAction = null, double? maxWidth = null)
    {
        var children = new List<Blob>();
        if (!string.IsNullOrWhiteSpace(title))
        {
            var titleCol = new Column
            {
                Gap = 2,
                Flex = 1,
                MinWidth = 0,
                Children = [new Text { Content = title, FontSize = 15, FontWeight = 600, Color = p.TextPrimary }]
            };
            if (!string.IsNullOrWhiteSpace(subtitle))
            {
                titleCol.Children.Add(new Text
                {
                    Content = subtitle,
                    FontSize = 12,
                    Color = p.TextSecondary,
                    TextWrap = TextWrap.Wrap
                });
            }

            if (headerAction != null)
            {
                children.Add(new Row
                {
                    Gap = 10,
                    AlignItems = AlignItems.Center,
                    FlexWrap = FlexWrap.Wrap,
                    Width = Length.Percent(100),
                    Children = [titleCol, headerAction]
                });
            }
            else
            {
                children.Add(titleCol);
            }
        }

        children.Add(content);

        return new Container
        {
            DefaultStyle = new Style
            {
                BackgroundColor = p.Card,
                BorderColor = p.Border,
                BorderWidth = 1,
                BorderRadius = p.Radius(8),
                Padding = new Edges(14),
                Width = Length.Percent(100),
                MaxWidth = maxWidth.HasValue ? maxWidth.Value : (Length?)null
            },
            Children = [new Column { Gap = 10, Width = Length.Percent(100), Children = children }]
        };
    }
}
