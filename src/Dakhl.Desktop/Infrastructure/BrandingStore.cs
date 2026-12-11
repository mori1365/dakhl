using System.IO;
using System.Windows.Media.Imaging;

namespace Dakhl.Desktop.Infrastructure;

/// <summary>
/// Stores the optional business logo next to the other local application data.
/// Only the file name is kept in the settings table; the image itself stays on
/// disk so database backups remain small.
/// </summary>
public static class BrandingStore
{
    private const string FilePrefix = "logo-";
    private const long MaxBytes = 8 * 1024 * 1024;

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Dakhl", "branding");

    /// <summary>Resolves a stored file name to a real file inside the branding folder.</summary>
    public static string? Resolve(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;

        var name = fileName.Trim();
        if (!string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal)) return null;

        var path = Path.Combine(Folder, name);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Copies a user-selected image into the branding folder and returns its new file name.</summary>
    public static string Import(string sourcePath)
    {
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("فایل لوگو پیدا نشد.", sourcePath);

        var info = new FileInfo(sourcePath);
        if (info.Length > MaxBytes)
            throw new InvalidOperationException("حجم لوگو نباید بیشتر از ۸ مگابایت باشد.");

        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(extension)) extension = ".png";

        Directory.CreateDirectory(Folder);
        var name = $"{FilePrefix}{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}{extension}";
        File.Copy(sourcePath, Path.Combine(Folder, name), overwrite: false);
        return name;
    }

    /// <summary>Removes logos that are no longer referenced by the current setting.</summary>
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
            // A cleanup failure must never block saving the business identity.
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

    /// <summary>Decodes the logo with an on-load cache so the file is not kept locked.</summary>
    public static BitmapSource? Load(string? fileName, int decodeWidth = 320)
    {
        var path = Resolve(fileName);
        if (path is null) return null;

        try
        {
            using var stream = File.OpenRead(path);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }
}
