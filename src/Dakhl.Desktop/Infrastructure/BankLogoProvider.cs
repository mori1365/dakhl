using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dakhl.Desktop.Infrastructure;

/// <summary>
/// Loads bundled bank logos from pack resources once and caches the frozen
/// bitmaps so lists and pickers can share the same image instances.
/// </summary>
public static class BankLogoProvider
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    public static ImageSource? Get(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var key = code.Trim();

        lock (Gate)
            if (Cache.TryGetValue(key, out var cached))
                return cached;

        var image = Load(key);

        lock (Gate)
            Cache[key] = image;
        return image;
    }

    private static ImageSource? Load(string code)
    {
        try
        {
            var uri = new Uri(
                $"pack://application:,,,/Dakhl.Desktop;component/Assets/banks/{code}.png",
                UriKind.Absolute);
            var stream = System.Windows.Application.GetResourceStream(uri)?.Stream;
            if (stream is null) return null;
            using (stream)
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
        }
        catch
        {
            return null;
        }
    }
}
