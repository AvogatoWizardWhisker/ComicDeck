using System;
using System.Text;
using System.Collections.Generic;
using Windows.Foundation.Collections;
using Windows.Storage;

namespace ComicDeck.Services;

public enum TextColumnWidth
{
    Narrow = 560,
    Medium = 720,
    Wide = 920
}

public enum TextReaderTheme
{
    App = 0,
    Light = 1,
    Sepia = 2,
    Dark = 3
}

/// <summary>Typography and theme settings for the native text EPUB reader.</summary>
public sealed class TextReaderSettings
{
    public const double MinFontSize = 12.0;
    public const double MaxFontSize = 36.0;
    public const double DefaultFontSize = 18.0;
    public const string DefaultFontFamily = "Georgia";
    public const double DefaultLineHeightMultiplier = 1.6;

    public static readonly IReadOnlyList<string> FontFamilies =
    (string[])[
        "Georgia",
        "Segoe UI",
        "Constantia",
        "Cambria",
        "Cascadia Mono"
    ];

    public static readonly IReadOnlyList<double> LineHeightPresets = (double[])[1.3, 1.5, 1.6, 1.8, 2.0];

    private readonly IPropertySet _values = ApplicationData.Current.LocalSettings.Values;

    public double FontSize
    {
        get => _values.TryGetValue($"Text_{nameof(FontSize)}", out var v) && v is double d
            ? Math.Clamp(d, MinFontSize, MaxFontSize)
            : DefaultFontSize;
        set => _values[$"Text_{nameof(FontSize)}"] = Math.Clamp(value, MinFontSize, MaxFontSize);
    }

    public string FontFamily
    {
        get => _values.TryGetValue($"Text_{nameof(FontFamily)}", out var v) && v is string s && !string.IsNullOrWhiteSpace(s)
            ? s
            : DefaultFontFamily;
        set => _values[$"Text_{nameof(FontFamily)}"] = string.IsNullOrWhiteSpace(value) ? DefaultFontFamily : value;
    }

    public double LineHeightMultiplier
    {
        get => _values.TryGetValue($"Text_{nameof(LineHeightMultiplier)}", out var v) && v is double d && d is >= 1.1 and <= 3.0
            ? d
            : DefaultLineHeightMultiplier;
        set => _values[$"Text_{nameof(LineHeightMultiplier)}"] = Math.Clamp(value, 1.1, 3.0);
    }

    public TextColumnWidth ColumnWidth
    {
        get => _values.TryGetValue($"Text_{nameof(ColumnWidth)}", out var v) && v is int i && Enum.IsDefined((TextColumnWidth)i)
            ? (TextColumnWidth)i
            : TextColumnWidth.Medium;
        set => _values[$"Text_{nameof(ColumnWidth)}"] = (int)value;
    }

    public TextReaderTheme Theme
    {
        get => _values.TryGetValue($"Text_{nameof(Theme)}", out var v) && v is int i && Enum.IsDefined((TextReaderTheme)i)
            ? (TextReaderTheme)i
            : TextReaderTheme.App;
        set => _values[$"Text_{nameof(Theme)}"] = (int)value;
    }
}
