using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK;

namespace SplashAddon
{
    /// <summary>Loads artwork off the UI thread, no larger than it is shown, so 4K and larger images do not hold up the splash.</summary>
    internal static class SplashImageLoader
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        /// <param name="width">Width to fill, in pixels.</param>
        /// <param name="height">Height to fill, in pixels, or 0 to go by the width alone.</param>
        public static void LoadInto(Image target, string path, double width, double height)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                // WPF downloads these in the background by itself
                target.Source = new BitmapImage(new Uri(path));
                return;
            }

            Task.Run(() =>
            {
                try
                {
                    var bitmap = Load(path, width, height);
                    target.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                    {
                        target.Source = bitmap;
                        target.BeginAnimation(
                            UIElement.OpacityProperty,
                            new DoubleAnimation { From = 0, To = 1, Duration = TimeSpan.FromSeconds(0.3) });
                    }));
                }
                catch (Exception e)
                {
                    Logger.Error(e, "Failed to load " + path);
                }
            });
        }

        internal static BitmapSource Load(string path, double width, double height)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                // Reads the size only, not the pixels
                var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                var scale = Math.Max(width / frame.PixelWidth, height / frame.PixelHeight);
                var decodeWidth = scale > 0 && scale < 1 ? (int)Math.Ceiling(frame.PixelWidth * scale) : 0;

                stream.Position = 0;
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.StreamSource = stream;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = decodeWidth;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
        }
    }
}
