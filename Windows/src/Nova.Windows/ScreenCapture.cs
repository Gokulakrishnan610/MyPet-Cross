using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace Nova.Windows;

/// <summary>Captures the primary screen as a small JPEG that fits in one NovaLink reply.</summary>
public static class ScreenCapture
{
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    public static byte[]? CapturePrimary()
    {
        try
        {
            int width = GetSystemMetrics(0), height = GetSystemMetrics(1);
            if (width <= 0 || height <= 0) return null;
            using var full = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(full)) g.CopyFromScreen(0, 0, 0, 0, new Size(width, height));
            var scale = Math.Min(1.0, 1000.0 / Math.Max(width, height));
            using var small = new Bitmap(full, new Size(Math.Max(1, (int)(width * scale)), Math.Max(1, (int)(height * scale))));
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            foreach (var quality in new long[] { 50, 38, 28, 20 })
            {
                using var parameters = new EncoderParameters(1);
                parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                using var stream = new MemoryStream();
                small.Save(stream, codec, parameters);
                if (stream.Length <= 165_000) return stream.ToArray();
            }
        }
        catch { }
        return null;
    }
}
