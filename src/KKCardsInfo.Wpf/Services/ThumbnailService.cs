using System.IO;
using System.Windows.Media.Imaging;

namespace KKCardsInfo.Wpf.Services;

public static class ThumbnailService
{
    public static BitmapImage? Create(byte[]? pngPrefix, int decodePixelWidth = 240)
    {
        if (pngPrefix is not { Length: > 0 })
            return null;

        try
        {
            using var stream = new MemoryStream(pngPrefix, writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.DecodePixelWidth = decodePixelWidth;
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
