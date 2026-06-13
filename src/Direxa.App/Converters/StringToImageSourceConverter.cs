using System;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Direxa.App.Converters;

/// <summary>
/// Converts a cached icon file path (string) into an ImageSource. Returns null
/// for empty/missing paths so the XAML can fall back to a placeholder glyph
/// rendered behind the Image. Cheap and synchronous: a BitmapImage with a
/// UriSource decodes lazily when rendered.
/// </summary>
public sealed class StringToImageSourceConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is string path && !string.IsNullOrWhiteSpace(path))
        {
            try { return new BitmapImage(new Uri(path)); }
            catch { return null; }
        }
        return null;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}
