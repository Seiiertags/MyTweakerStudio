using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WinTweakStudio.Controls;

public static class AppIcons
{
    public static Path Create(
        string geometryKey,
        double size = 14,
        string? brushKey = null,
        double strokeThickness = 1.65,
        bool filled = false)
    {
        var path = new Path
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            StrokeThickness = strokeThickness,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            IsHitTestVisible = false
        };

        if (Application.Current?.TryFindResource(geometryKey) is Geometry geo)
        {
            path.Data = geo;
        }
        else
        {
            path.SetResourceReference(Path.DataProperty, geometryKey);
        }

        if (Application.Current?.TryFindResource("VecIcon") is Style vecStyle && brushKey == null)
        {
            path.Style = vecStyle;
        }
        else if (brushKey != null)
        {
            path.SetResourceReference(Shape.StrokeProperty, brushKey);
        }
        else
        {
            path.SetResourceReference(Shape.StrokeProperty, "TextBrush");
        }

        if (filled)
        {
            if (brushKey != null) path.SetResourceReference(Shape.FillProperty, brushKey);
            else path.SetBinding(Shape.FillProperty, new System.Windows.Data.Binding("(TextElement.Foreground)") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.Self) });
        }
        else
        {
            path.Fill = Brushes.Transparent;
        }

        return path;
    }

    public static StackPanel MakeIconText(
        string geometryKey,
        string text,
        double iconSize = 14,
        double gap = 7,
        string? iconBrushKey = null,
        bool iconAfter = false)
    {
        var sp = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var icon = Create(geometryKey, iconSize, iconBrushKey);
        var tb = new TextBlock
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (iconAfter)
        {
            icon.Margin = new Thickness(gap, 0, 0, 0);
            sp.Children.Add(tb);
            sp.Children.Add(icon);
        }
        else
        {
            icon.Margin = new Thickness(0, 0, gap, 0);
            sp.Children.Add(icon);
            sp.Children.Add(tb);
        }
        return sp;
    }

    public static void SetButtonContent(
        ButtonBase button,
        string geometryKey,
        string text,
        double iconSize = 13.5,
        double gap = 7,
        bool iconAfter = false)
    {
        button.Content = MakeIconText(geometryKey, text, iconSize, gap, iconAfter: iconAfter);
        AutomationProperties.SetName(button, text);
    }

    public static void SetCheckContent(
        ToggleButton toggle,
        string geometryKey,
        string text,
        double iconSize = 13.5,
        double gap = 6)
    {
        toggle.Content = MakeIconText(geometryKey, text, iconSize, gap);
        AutomationProperties.SetName(toggle, text);
    }

    public static string IconKeyForCategory(string categoryKey) => categoryKey switch
    {
        "Appearance" => "IconSpark",
        "Taskbar" => "IconTaskbar",
        "Explorer" => "IconSearch",
        "Performance" => "IconBolt",
        "Memory" => "IconMemory",
        "Privacy" => "IconShield",
        "Network" => "IconGlobe",
        "Services" => "IconGear",
        "Custom" => "IconStar",
        _ => "IconSliders"
    };

    public static string IconKeyForPreset(string? presetId, string? rawIcon)
    {
        var id = presetId ?? string.Empty;
        if (id.Contains("game", StringComparison.OrdinalIgnoreCase) || rawIcon == "🎮") return "IconGamepad";
        if (id.Contains("privacy", StringComparison.OrdinalIgnoreCase) || rawIcon is "🛡" or "🛡️") return "IconShield";
        if (id.Contains("memory", StringComparison.OrdinalIgnoreCase) || rawIcon == "🧠") return "IconMemory";
        if (id.Contains("driver", StringComparison.OrdinalIgnoreCase) || rawIcon == "🚀") return "IconRocket";
        if (id.Contains("net", StringComparison.OrdinalIgnoreCase) || rawIcon == "🌐") return "IconGlobe";
        if (id.Contains("stream", StringComparison.OrdinalIgnoreCase) || rawIcon is "🎙" or "🎙️") return "IconMic";
        if (id.Contains("silent", StringComparison.OrdinalIgnoreCase) || rawIcon == "🤫") return "IconSilent";
        if (rawIcon == "★") return "IconStar";
        return "IconBolt";
    }
}
