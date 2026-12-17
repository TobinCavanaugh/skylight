using Goo;
using Goo.Widgets;
using Skylight.App.Services;

namespace Skylight.App.Views;

/// <summary>Header, status bar, and dialogs drawn around the native WebView2 surface.</summary>
public sealed class MiniBrowserCell(GooUiContext ui, MiniBrowserHost browser) : Cell
{
    private bool _hooked;

    protected override Blob Build()
    {
        if (!_hooked)
        {
            _hooked = true;
            ui.RootChanged += Rebuild;
            browser.Changed += Rebuild;
        }

        var p = GooThemeService.Current;

        var layers = new List<Blob>
        {
            new Column
            {
                Width = Length.Percent(100),
                Height = Length.Percent(100),
                Children =
                [
                    BuildHeader(p),
                    new Container
                    {
                        Handle = browser.Viewport,
                        DefaultStyle = new Style
                        {
                            Flex = 1,
                            MinHeight = 0,
                            Width = Length.Percent(100),
                            BackgroundColor = p.Surface,
                            AlignItems = AlignItems.Center,
                            JustifyContent = JustifyContent.Center
                        },
                        Children = [new Text { Content = browser.PlaceholderText, FontSize = 13, Color = p.TextSecondary, TextWrap = TextWrap.Wrap }]
                    },
                    BuildStatusBar(p)
                ]
            }
        };

        if (ui.FomodModalOpen && ui.ActiveFomodPackage != null && ui.ActiveFomodEnv != null)
            layers.Add(Cell.Mount<GooUiContext, FomodWizardModalCell>(ui, "modal-fomod"));
        if (ui.ConfirmOpen)
            layers.Add(SkylightUi.ConfirmDialog(ui, p));

        return new Container
        {
            DefaultStyle = new Style { Width = Length.Percent(100), Height = Length.Percent(100), BackgroundColor = p.Surface },
            Children = layers
        };
    }

    private Blob BuildHeader(SkylightThemePalette p)
    {
        var actions = new List<Blob>
        {
            new ActionButton("Back", (Action)browser.GoBack, ButtonVariant.Outline) { Density = Density.Compact },
            new ActionButton("Reload", (Action)browser.Reload, ButtonVariant.Outline)
            {
                Leading = SkylightIcons.Refresh(p.TextPrimary, 13),
                Density = Density.Compact
            }
        };
        if (browser.IsQueueMode)
        {
            actions.Add(new ActionButton("Skip Mod", (Action)(() => _ = browser.SkipAsync()), ButtonVariant.Outline)
            {
                Density = Density.Compact,
                Disabled = !browser.CanSkip
            });
        }

        return new Row
        {
            Gap = 12,
            Width = Length.Percent(100),
            Padding = new Edges(10, 14),
            BackgroundColor = p.Rail,
            AlignItems = AlignItems.Center,
            FlexShrink = 0,
            Children =
            [
                new Column
                {
                    Gap = 2,
                    Flex = 1,
                    MinWidth = 0,
                    Children =
                    [
                        new Text { Content = browser.Title, FontSize = 15, FontWeight = 600, Color = p.TextPrimary, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
                        new Text
                        {
                            Content = "Sign in to Nexus Mods once, then click Mod Manager Download or Slow Download. Skylight installs it for you.",
                            FontSize = 12,
                            Color = p.TextSecondary,
                            TextWrap = TextWrap.NoWrap,
                            TextMaxLines = 1,
                            TextTrimming = TextTrimming.Ellipsis
                        }
                    ]
                },
                new Row { Gap = 6, AlignItems = AlignItems.Center, FlexShrink = 0, Children = actions }
            ]
        };
    }

    private Blob BuildStatusBar(SkylightThemePalette p) => new Row
    {
        Gap = 12,
        Width = Length.Percent(100),
        Height = 38,
        Padding = new Edges(0, 14),
        BackgroundColor = p.Rail,
        AlignItems = AlignItems.Center,
        FlexShrink = 0,
        Children =
        [
            new Text { Content = browser.Status, FontSize = 12, Color = p.TextPrimary, Flex = 1, MinWidth = 0, TextWrap = TextWrap.NoWrap, TextMaxLines = 1, TextTrimming = TextTrimming.Ellipsis },
            new ProgressBar
            {
                Value = browser.Progress,
                Tone = Tone.Info,
                FillStyle = new Style { BackgroundColor = p.DownloadBlue },
                Style = new Style { Width = 200, Height = 6 }
            }
        ]
    };
}
