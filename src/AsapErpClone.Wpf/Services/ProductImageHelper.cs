using System.IO;
using System.Windows.Media.Imaging;

namespace AsapErpClone.Wpf.Services;

public static class ProductImageHelper
{
    public const int MaxFileSizeBytes = 2 * 1024 * 1024;

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".jfif", ".bmp"
    };

    public static bool TryEncodeFile(string filePath, out string base64, out string? errorMessage)
    {
        base64 = string.Empty;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            errorMessage = "Image file was not found.";
            return false;
        }

        var extension = Path.GetExtension(filePath);
        if (!AllowedExtensions.Contains(extension))
        {
            errorMessage = "Unsupported image type. Use PNG, JPG, GIF, WEBP, or BMP.";
            return false;
        }

        var fileInfo = new FileInfo(filePath);
        if (fileInfo.Length > MaxFileSizeBytes)
        {
            errorMessage = "Image must be 2 MB or smaller.";
            return false;
        }

        base64 = Convert.ToBase64String(File.ReadAllBytes(filePath));
        return true;
    }

    public static BitmapImage? TryCreatePreviewImage(string? base64Data, int decodePixelWidth = 0)
    {
        if (string.IsNullOrWhiteSpace(base64Data))
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(base64Data.Trim());
            if (bytes.Length == 0)
            {
                return null;
            }

            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (decodePixelWidth > 0)
            {
                image.DecodePixelWidth = decodePixelWidth;
            }

            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    public static BitmapImage? TryCreateThumbnailFromProductRow(string? imageData, string? imagePath, int decodePixelWidth = 96)
    {
        var preview = TryCreatePreviewImage(imageData, decodePixelWidth);
        if (preview is not null)
        {
            return preview;
        }

        var legacyBase64 = TryLoadLegacyFilePathAsBase64(imagePath);
        return TryCreatePreviewImage(legacyBase64, decodePixelWidth);
    }

    public static string? TryLoadLegacyFilePathAsBase64(string? imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
        {
            return null;
        }

        return TryEncodeFile(imagePath, out var base64, out _) ? base64 : null;
    }

    public static string ResolveDisplayFileName(string? imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return string.Empty;
        }

        return Path.GetFileName(imagePath.Trim());
    }
}
