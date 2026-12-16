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

    public static Blob Spacer() => new Container { DefaultStyle = new Style { Flex = 1, MinWidth = 0 } };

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
                BorderRadius = 8,
                Padding = new Edges(14),
                Width = Length.Percent(100),
                MaxWidth = maxWidth ?? Length.Auto
            },
            Children = [new Column { Gap = 10, Width = Length.Percent(100), Children = children }]
        };
    }
}
