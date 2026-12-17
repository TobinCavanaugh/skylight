using Goo;

namespace Skylight.App.Services;

public static class SkylightIcons
{
    private static Shape Icon(string pathData, Color color, double size = 16, bool filled = false)
    {
        var vp = VectorPath.Parse(pathData, 24, 24);
        return new Shape
        {
            Path = vp,
            Fill = filled ? color : null,
            Stroke = filled ? null : Stroke.Solid(color, 1.8, StrokeCap.Round, StrokeJoin.Round),
            DefaultStyle = new Style { Width = size, Height = size, FlexShrink = 0 }
        };
    }

    public static Blob Mods(Color c, double s = 16) =>
        Icon("M3 6h18M3 12h18M3 18h18", c, s);

    public static Blob Graph(Color c, double s = 16) =>
        Icon("M5 6h5v4H5z M14 4h5v4h-5z M14 15h5v4h-5z M10 8 C12 8 12 6 14 6 M10 8 C12 8 12 17 14 17", c, s);

    public static Blob Plugins(Color c, double s = 16) =>
        Icon("M7 4v16M7 4l-3 3M7 4l3 3M17 20V4M17 20l-3-3M17 20l3-3", c, s);

    public static Blob History(Color c, double s = 16) =>
        Icon("M3 12a9 9 0 1 0 3-6.7L3 8M3 3v5h5M12 7v5l3 2", c, s);

    public static Blob Logs(Color c, double s = 16) =>
        Icon("M6 3h9l4 4v14H6z M15 3v4h4 M9 12h6 M9 16h6", c, s);

    public static Blob Cloud(Color c, double s = 16) =>
        Icon("M7 18a4 4 0 0 1-.4-8A5.5 5.5 0 0 1 17 8.5a4 4 0 0 1 1 7.8M12 12v7M9.5 16.5L12 19l2.5-2.5", c, s);

    public static Blob ImportExport(Color c, double s = 16) =>
        Icon("M4 9h14l-3.5-3.5M20 15H6l3.5 3.5", c, s);

    public static Blob Settings(Color c, double s = 16) =>
        Icon("M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 0 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 0 1-4 0v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 0 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 0 1 0-4h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 0 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33H9a1.65 1.65 0 0 0 1-1.51V3a2 2 0 0 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 0 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9a1.65 1.65 0 0 0 1.51 1H21a2 2 0 0 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z", c, s);

    public static Blob Play(Color c, double s = 14) =>
        Icon("M6 4l13 8-13 8z", c, s, filled: true);

    public static Blob Collapse(Color c, double s = 15) =>
        Icon("M4 6h16M4 12h16M4 18h16", c, s);

    public static Blob Palette(Color c, double s = 15) =>
        Icon("M12 3a9 9 0 0 0 0 18h1.5a2.5 2.5 0 0 0 0-5H12a2 2 0 0 1 0-4h4a5 5 0 0 0 5-5c0-2.2-4-4-9-4z", c, s);

    public static Blob ArrowUp(Color c, double s = 14) =>
        Icon("M12 19V5M6 11l6-6 6 6", c, s);

    public static Blob ArrowDown(Color c, double s = 14) =>
        Icon("M12 5v14M6 13l6 6 6-6", c, s);

    public static Blob Folder(Color c, double s = 14) =>
        Icon("M3 6h6l2 2h10v11H3z", c, s);

    public static Blob Remove(Color c, double s = 14) =>
        Icon("M6 6l12 12M18 6L6 18", c, s);

    public static Blob Tag(Color c, double s = 14) =>
        Icon("M3 11V4h7l10 10-7 7z M7.5 8.5a1 1 0 1 0 0-2 1 1 0 0 0 0 2z", c, s);

    public static Blob Profile(Color c, double s = 15) =>
        Icon("M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8z M4 20c0-3.3 3.6-5.5 8-5.5s8 2.2 8 5.5", c, s);

    public static Blob Plus(Color c, double s = 14) =>
        Icon("M12 5v14M5 12h14", c, s);

    public static Blob Window(Color c, double s = 15) =>
        Icon("M3 5h18v14H3z M3 9h18 M7 7h.01", c, s);

    public static Blob Pencil(Color c, double s = 15) =>
        Icon("M4 20h4L20 8l-4-4L4 16z M13 7l4 4", c, s);

    public static Blob Box(Color c, double s = 15) =>
        Icon("M3 7h18v13H3z M3 11h18 M8 7V4h8v3", c, s);

    public static Blob Git(Color c, double s = 15) =>
        Icon("M6 7a2 2 0 1 0 0-4 2 2 0 0 0 0 4z M6 21a2 2 0 1 0 0-4 2 2 0 0 0 0 4z M18 10a2 2 0 1 0 0-4 2 2 0 0 0 0 4z M6 7v10 M18 10c0 4.5-6 2.5-6 7", c, s);

    public static Blob Filter(Color c, double s = 14) =>
        Icon("M3 5h18l-7 8v6l-4-2v-4z", c, s);

    public static Blob ChevronDown(Color c, double s = 13) =>
        Icon("M6 9l6 6 6-6", c, s);

    public static Blob Download(Color c, double s = 14) =>
        Icon("M12 4v12M7 11l5 5 5-5M4 20h16", c, s);

    public static Blob Clock(Color c, double s = 13) =>
        Icon("M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z M12 7v5l3 2", c, s);

    public static Blob Purge(Color c, double s = 15) =>
        Icon("M4 20h16M6.5 16.5L15 8a2 2 0 0 1 2.8 0l2.2 2.2a2 2 0 0 1 0 2.8l-7 7H9.5z M12.5 10.5l5 5", c, s);

    public static Blob Bolt(Color c, double s = 14) =>
        Icon("M13 2L4 14h6l-1 8 9-12h-6z", c, s, filled: true);

    public static Blob External(Color c, double s = 14) =>
        Icon("M14 4h6v6M20 4l-9 9M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5", c, s);

    public static Blob Refresh(Color c, double s = 14) =>
        Icon("M21 12a9 9 0 1 1-2.6-6.4M21 3v6h-6", c, s);

    public static Blob Info(Color c, double s = 14) =>
        Icon("M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z M12 11v5M12 8h.01", c, s);

    public static Blob Shield(Color c, double s = 14) =>
        Icon("M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z", c, s);
}
