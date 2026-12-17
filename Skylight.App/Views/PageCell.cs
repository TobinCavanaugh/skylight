using Goo;
using Skylight.App.Services;

namespace Skylight.App.Views;

/// <summary>
/// Base for the main pages. Goo skips rebuilding a mounted cell whose props are the same object, so without
/// this a page keeps showing old data after a background scan, deploy, or MCP change.
/// </summary>
public abstract class PageCell : Cell<GooUiContext>
{
    protected override void Mounted()
    {
        base.Mounted();
        Props.RootChanged += Rebuild;
    }

    protected override void Unmounting()
    {
        Props.RootChanged -= Rebuild;
        base.Unmounting();
    }
}
