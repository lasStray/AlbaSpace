using System;
using Avalonia;
using Avalonia.Media;

namespace AlbaSpace.Themes;

public enum ThemePreset
{
    MoonlitClassic,
    Glimmer
}

public static class ThemeManager
{
    public static void SetPreset(Application application, ThemePreset preset)
    {
        global::System.ArgumentNullException.ThrowIfNull(application);

        var palette = preset switch
        {
            ThemePreset.MoonlitClassic => new Palette(
                "#11141B", "#E61A1F29", "#F2232937", "#E0222835", "#2EC9D3E6",
                "#2E8E9AC4", "#4D8E9AC4", "#E6E9F2", "#9AA3B5", "#A99BE6",
                "#33A99BE6", "#C9BFFF"),
            ThemePreset.Glimmer => new Palette(
                "#0F171C", "#E6182429", "#F2202E35", "#E01F2C33", "#2EC4DCE0",
                "#2E8FB5BE", "#4D8FB5BE", "#E3ECEE", "#97A9AE", "#8FC7D2",
                "#338FC7D2", "#B5E3EB"),
            _ => throw new global::System.ArgumentOutOfRangeException(nameof(preset), preset, "Unknown theme preset."),
        };

        SetBrush(application, "Theme.BackgroundBrush", palette.Background);
        SetBrush(application, "Theme.SurfaceBrush", palette.Surface);
        SetBrush(application, "Theme.SurfaceRaisedBrush", palette.SurfaceRaised);
        SetBrush(application, "Theme.ControlSurfaceBrush", palette.ControlSurface);
        SetBrush(application, "Theme.BorderBrush", palette.Border);
        SetBrush(application, "Theme.HoverBrush", palette.Hover);
        SetBrush(application, "Theme.PressedBrush", palette.Pressed);
        SetBrush(application, "Theme.ForegroundBrush", palette.Foreground);
        SetBrush(application, "Theme.MutedForegroundBrush", palette.MutedForeground);
        SetBrush(application, "Theme.AccentBrush", palette.Accent);
        SetBrush(application, "Theme.AccentSoftBrush", palette.AccentSoft);
        SetBrush(application, "Theme.FocusBrush", palette.Focus);
        SetBrush(application, "Theme.InfoBrush", "#9CC7E4");
        SetBrush(application, "Theme.WarnBrush", "#E3BE86");
        SetBrush(application, "Theme.DangerBrush", "#E3A09C");
        SetBrush(application, "Theme.DangerSoftBrush", "#33C06A66");
        var borderColor = Color.Parse(palette.Border);
        application.Resources["Theme.DividerBrush"] = new SolidColorBrush(Color.FromArgb(0x28, borderColor.R, borderColor.G, borderColor.B));
        application.Resources["Theme.BackgroundColor"] = Color.Parse(palette.Background);
        application.Resources["Theme.AccentStartColor"] = Color.Parse(palette.Accent);
        application.Resources["Theme.AccentEndColor"] = Color.Parse(palette.Focus);
        var accent = Color.Parse(palette.Accent);
        var fg = Color.Parse(palette.Foreground);
        var bg = Color.Parse(palette.Background);
        application.Resources["SystemAccentColor"] = accent;
        application.Resources["SystemAccentColorLight1"] = Color.Parse(palette.Focus);
        application.Resources["SystemAccentColorLight2"] = Color.Parse(palette.Focus);
        application.Resources["SystemAccentColorLight3"] = Color.Parse(palette.Focus);
        application.Resources["SystemAccentColorDark1"] = accent;
        application.Resources["SystemAccentColorDark2"] = accent;
        application.Resources["SystemAccentColorDark3"] = accent;
        application.Resources["Theme.OnAccentBrush"] = new SolidColorBrush(bg);
        application.Resources["TextControlBackground"] = application.Resources["Theme.ControlSurfaceBrush"];
        application.Resources["TextControlBackgroundPointerOver"] = application.Resources["Theme.HoverBrush"];
        application.Resources["TextControlBackgroundFocused"] = application.Resources["Theme.ControlSurfaceBrush"];
        application.Resources["TextControlBorderBrush"] = application.Resources["Theme.BorderBrush"];
        application.Resources["TextControlBorderBrushPointerOver"] = application.Resources["Theme.BorderBrush"];
        application.Resources["TextControlBorderBrushFocused"] = application.Resources["Theme.FocusBrush"];
        application.Resources["TextControlForeground"] = application.Resources["Theme.ForegroundBrush"];
        application.Resources["TextControlForegroundPointerOver"] = application.Resources["Theme.ForegroundBrush"];
        application.Resources["TextControlForegroundFocused"] = application.Resources["Theme.ForegroundBrush"];
        application.Resources["TextControlPlaceholderForeground"] = new SolidColorBrush(Color.FromArgb(0x80, fg.R, fg.G, fg.B));
        application.Resources["TextControlSelectionHighlightColor"] = Color.FromArgb(0x66, accent.R, accent.G, accent.B);
        application.Resources["ComboBoxDropDownBackground"] = application.Resources["Theme.SurfaceRaisedBrush"];
        application.Resources["ComboBoxBackground"] = application.Resources["Theme.ControlSurfaceBrush"];
        application.Resources["ComboBoxBackgroundPointerOver"] = application.Resources["Theme.HoverBrush"];
        application.Resources["ComboBoxBackgroundPressed"] = application.Resources["Theme.PressedBrush"];
        application.Resources["ComboBoxBorderBrush"] = application.Resources["Theme.BorderBrush"];
        application.Resources["ComboBoxBorderBrushPointerOver"] = application.Resources["Theme.BorderBrush"];
        application.Resources["ComboBoxDropDownBorderBrush"] = application.Resources["Theme.BorderBrush"];
        application.Resources["ComboBoxItemBackgroundPointerOver"] = application.Resources["Theme.HoverBrush"];
        application.Resources["ComboBoxItemBackgroundSelected"] = application.Resources["Theme.AccentSoftBrush"];
        application.Resources["ComboBoxItemBackgroundSelectedPointerOver"] = application.Resources["Theme.AccentSoftBrush"];
        application.Resources["MenuFlyoutPresenterBackground"] = application.Resources["Theme.SurfaceRaisedBrush"];
        application.Resources["MenuFlyoutPresenterBorderBrush"] = application.Resources["Theme.BorderBrush"];
        application.Resources["ScrollBarThumbFill"] = application.Resources["Theme.MutedForegroundBrush"];
        application.Resources["ScrollBarThumbFillPointerOver"] = application.Resources["Theme.ForegroundBrush"];
        application.Resources["ScrollBarThumbFillPressed"] = application.Resources["Theme.AccentBrush"];
        application.Resources["Theme.WindowBrush"] = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(bg, 0),
                new GradientStop(Color.FromRgb((byte)Math.Min(255, bg.R + 10), (byte)Math.Min(255, bg.G + 12), (byte)Math.Min(255, bg.B + 16)), 1),
            },
        };
        application.Resources["Theme.FontFamily"] = new FontFamily("Inter");
        application.Resources["Theme.FontSize"] = 13d;
        application.Resources["Theme.HairlineThickness"] = new Thickness(1);
        application.Resources["Theme.DisabledOpacity"] = 0.48d;
        application.Resources["Theme.ScrollbarOpacity"] = 0.58d;
        application.Resources["Theme.ScrollbarHoverOpacity"] = 0.92d;
        application.Resources["Theme.Shadow"] = BoxShadows.Parse("0 10 28 0 #55000000");
    }

    public static void SetBorderRadius(Application application, double radius)
    {
        global::System.ArgumentNullException.ThrowIfNull(application);
        if (radius < 0 || double.IsNaN(radius) || double.IsInfinity(radius))
            throw new global::System.ArgumentOutOfRangeException(nameof(radius), "Radius must be a finite non-negative value.");

        application.Resources["Theme.BorderRadius"] = new CornerRadius(radius);
        application.Resources["Theme.PillRadius"] = new CornerRadius(radius >= 12 ? 999 : radius);
    }

    private static void SetBrush(Application application, string key, string color)
    {
        application.Resources[key] = new SolidColorBrush(Color.Parse(color));
    }

    private sealed record Palette(
        string Background,
        string Surface,
        string SurfaceRaised,
        string ControlSurface,
        string Border,
        string Hover,
        string Pressed,
        string Foreground,
        string MutedForeground,
        string Accent,
        string AccentSoft,
        string Focus);
}
