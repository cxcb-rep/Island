using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

static class DropThumbnails
{
    // One background decoder limits peak memory, even for a large drop.
    static readonly BlockingCollection<Action> requests = new BlockingCollection<Action>(64);

    static DropThumbnails()
    {
        var worker = new Thread(() =>
        {
            foreach (var request in requests.GetConsumingEnumerable()) request();
        }) { IsBackground = true, Name = "Island previews" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    public static void Load(string path, Action<BitmapSource> ready)
    {
        var ui = Dispatcher.CurrentDispatcher;
        if (!requests.TryAdd(() =>
        {
            BitmapSource result = null;
            try { result = Read(path); }
            catch (Exception) { /* Missing, locked or malformed files keep their file card. */ }
            if (!ui.HasShutdownStarted)
                ui.BeginInvoke(DispatcherPriority.Background, new Action(() => ready(result)));
        })) ready(null);
    }

    static int Orientation(BitmapFrame frame, bool jpeg)
    {
        try
        {
            var metadata = frame.Metadata as BitmapMetadata;
            if (metadata != null)
                return Convert.ToInt32(metadata.GetQuery(jpeg ? "/app1/ifd/{ushort=274}" : "/ifd/{ushort=274}"));
        }
        catch (Exception) { /* An invalid EXIF block needn't hide the image. */ }
        return 1;
    }

    static BitmapSource Read(string path)
    {
        // Use built-in image codecs only, never shell preview handlers.
        const BitmapCreateOptions options = BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation;
        const BitmapCacheOption cache = BitmapCacheOption.None;
        Func<Stream, BitmapDecoder> decode;
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".jpeg": case ".jpg": case ".jfif": decode = s => new JpegBitmapDecoder(s, options, cache); break;
            case ".png": decode = s => new PngBitmapDecoder(s, options, cache); break;
            case ".bmp": decode = s => new BmpBitmapDecoder(s, options, cache); break;
            case ".gif": decode = s => new GifBitmapDecoder(s, options, cache); break;
            case ".tif": case ".tiff": decode = s => new TiffBitmapDecoder(s, options, cache); break;
            default: return null;
        }

        bool missing;
        var item = DropShelf.Inspect(path, out missing);
        if (item == null || item.IsFolder) return null;
        using (var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            if (file.Length == 0 || file.Length > 32 * 1024 * 1024) return null;
            var decoder = decode(file);
            var frame = decoder.Frames[0];
            int w = frame.PixelWidth, h = frame.PixelHeight;
            if (w < 1 || h < 1 || w > 32768 || h > 32768 || (long)w * h > 50000000) return null;
            double scale = Math.Min(1, 192.0 / Math.Max(w, h));
            var matrix = Matrix.Identity;
            matrix.Scale(scale, scale);
            if (decoder is JpegBitmapDecoder || decoder is TiffBitmapDecoder)
            {
                int n = Orientation(frame, decoder is JpegBitmapDecoder);
                if (n == 2 || n == 7) matrix.Scale(-1, 1);
                if (n == 4 || n == 5) matrix.Scale(1, -1);
                if (n == 3) matrix.Rotate(180);
                if (n >= 5 && n <= 7) matrix.Rotate(90);
                if (n == 8) matrix.Rotate(270);
            }

            // Detach the small pixel buffer from the source decoder before closing the file.
            var scaled = new TransformedBitmap(frame, new MatrixTransform(matrix));
            var image = new FormatConvertedBitmap(scaled, PixelFormats.Pbgra32, null, 0);
            int stride = image.PixelWidth * 4;
            var pixels = new byte[stride * image.PixelHeight];
            image.CopyPixels(pixels, stride, 0);
            var preview = BitmapSource.Create(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            preview.Freeze();
            return preview;
        }
    }
}
