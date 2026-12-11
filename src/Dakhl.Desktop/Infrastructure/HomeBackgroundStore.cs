using System.IO;
using System.Windows.Media.Imaging;

namespace Dakhl.Desktop.Infrastructure;

/// <summary>
/// Keeps the optional welcome-page image next to the other application data.
/// Only the file name is stored in the settings table; the binary never enters
/// the SQLite database, so backups stay small.
/// </summary>
public static class HomeBackgroundStore
{
    private const string FilePrefix = "welcome-";
    private const long MaxBytes = 25 * 1024 * 1024;

    /// <summary>Built-in Iranian architecture photo used until the user picks another one.</summary>
    private static readonly Uri DefaultUri = new(
        "pack://application:,,,/Dakhl.Desktop;component/Assets/welcome-default.jpg",
        UriKind.Absolute);

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Dakhl", "backgrounds");

    public static string? CurrentPath => Resolve(ThemeManager.HomeBackground);

    /// <summary>Resolves a stored file name to a real file inside the backgrounds folder.</summary>
    public static string? Resolve(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;

        var name = fileName.Trim();
        if (!string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal)) return null;

        var path = Path.Combine(Folder, name);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Copies a user-selected image into the backgrounds folder and returns its new file name.</summary>
    public static string Import(string sourcePath)
    {
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("فایل تصویر پیدا نشد.", sourcePath);

        var info = new FileInfo(sourcePath);
        if (info.Length > MaxBytes)
            throw new InvalidOperationException("حجم تصویر نباید بیشتر از ۲۵ مگابایت باشد.");

        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(extension)) extension = ".png";

        Directory.CreateDirectory(Folder);
        var name = $"{FilePrefix}{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}{extension}";
        File.Copy(sourcePath, Path.Combine(Folder, name), overwrite: false);
        return name;
    }

    /// <summary>Deletes an old image after its replacement has been saved.</summary>
    public static void Delete(string? fileName)
    {
        var path = Resolve(fileName);
        if (path is null) return;
        try { File.Delete(path); }
        catch { /* A locked file can be cleaned up on the next import. */ }
    }

    /// <summary>Removes backgrounds that are no longer referenced by the current setting.</summary>
    public static void Prune(string? keep)
    {
        try
        {
            if (!Directory.Exists(Folder)) return;
            var current = Resolve(keep);
            foreach (var file in Directory.EnumerateFiles(Folder, FilePrefix + "*"))
            {
                if (string.Equals(file, current, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(file); }
                catch { /* best effort */ }
            }
        }
        catch
        {
            // A cleanup failure must never block saving the appearance settings.
        }
    }

    /// <summary>Checks that a user-selected file is a decodable image before copying it.</summary>
    public static bool CanDecode(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath)) return false;
        try
        {
            using var stream = File.OpenRead(sourcePath);
            var decoder = BitmapDecoder.Create(stream,
                BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            return decoder.Frames.Count > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Decodes the image with an on-load cache so the file is not kept locked.
    /// Returns null for a missing or unreadable file, letting the page fall back
    /// to the built-in photo (or the gradient if the photo cannot be loaded).
    /// </summary>
    public static BitmapSource? Load(string? fileName, int decodeWidth = 1920)
    {
        var path = Resolve(fileName);
        if (path is null) return null;

        try
        {
            using var stream = File.OpenRead(path);
            return Decode(stream, decodeWidth);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Loads the bundled welcome photo, used when no custom image is selected.</summary>
    public static BitmapSource? LoadDefault(int decodeWidth = 1920)
    {
        try
        {
            var resource = System.Windows.Application.GetResourceStream(DefaultUri);
            if (resource?.Stream is null) return null;
            using var stream = resource.Stream;
            return Decode(stream, decodeWidth);
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource Decode(Stream stream, int decodeWidth)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
