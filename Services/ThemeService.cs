using System.Windows;
using System.Windows.Media;

namespace ShortDramaCN.Services;

public static class ThemeService
{
    public static bool IsDark { get; private set; } = true;
    private static readonly (string Key, string Dark, string Light)[] Palette =
    [
        ("Bg", "#121212", "#F4F4F7"),
        ("Panel", "#202127", "#FFFFFF"),
        ("Panel2", "#282932", "#E7E8ED"),
        ("Line", "#34353F", "#D0D2DA"),
        ("Text", "#F4F4F7", "#1D1E26"),
        ("Muted", "#A5A6B1", "#626574"),
        ("Accent", "#FF4D82", "#D72F68"),
        ("Sidebar", "#101114", "#EDEEF2"),
        ("Input", "#191A20", "#FAFAFC"),
        ("Control", "#252529", "#F2F2F5"),
        ("Hover", "#39393E", "#DFE1E8"),
        ("Selected", "#55303F", "#FCE4ED"),
        ("SelectedLine", "#694154", "#D392A9"),
        ("Teal", "#6DE1DB", "#087E86"),
        ("WarningPanel", "#30291D", "#FFF0CC"),
        ("WarningText", "#EDD39C", "#755214"),
        ("ScrollTrack", "#1A1A1F", "#ECECF1"),
        ("ScrollThumb", "#50505B", "#A4A6B3"),
        ("ScrollThumbHover", "#777783", "#797C8A"),
        ("Overlay", "#E6121212", "#F2F4F4F7")
    ];

    /// <summary>Apply to existing windows and future dialogs through dynamic resources.</summary>
    public static void Apply(bool dark)
    {
        IsDark = dark;
        var application = Application.Current;
        if (application is null) return;
        if (!application.Dispatcher.CheckAccess())
        {
            application.Dispatcher.Invoke(() => Apply(dark));
            return;
        }
        foreach (var (key, darkColor, lightColor) in Palette)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? darkColor : lightColor));
            brush.Freeze();
            application.Resources[key] = brush;
        }
    }
}
