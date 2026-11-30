using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZoneShot.Core
{
    public static class ImageUtil
    {
        public static BitmapSource FromGdi(System.Drawing.Bitmap b)
        {
            var rect = new System.Drawing.Rectangle(0, 0, b.Width, b.Height);
            var data = b.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var src = BitmapSource.Create(b.Width, b.Height, 96, 96, PixelFormats.Bgra32, null, data.Scan0, data.Stride * b.Height, data.Stride);
                src.Freeze();
                return src;
            }
            finally { b.UnlockBits(data); }
        }

        // Charge une image sans verrouiller le fichier. decodeWidth > 0 = miniature.
        public static BitmapSource Load(string path, int decodeWidth = 0)
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.StreamSource = new MemoryStream(File.ReadAllBytes(path));
            img.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth > 0) img.DecodePixelWidth = decodeWidth;
            img.EndInit();
            img.Freeze();
            return img;
        }

        public static void SavePng(BitmapSource src, string path)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            using (var fs = File.Create(path)) enc.Save(fs);
        }

        // Copie au format image classique + PNG (garde la transparence dans Discord, etc.).
        public static void CopyToClipboard(BitmapSource src)
        {
            var data = new DataObject();
            data.SetImage(src);
            var ms = new MemoryStream();
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            enc.Save(ms);
            data.SetData("PNG", ms, false);

            for (int i = 0; i < 6; i++)
            {
                try { Clipboard.SetDataObject(data, true); return; }
                catch (COMException) { Thread.Sleep(80); } // presse-papiers occupé par une autre appli
            }
            Log.Error("Presse-papiers indisponible.");
        }

        // Copie du texte (« Copier le texte d'une zone »). À appeler sur un fil STA.
        public static void CopyTextToClipboard(string text)
        {
            for (int i = 0; i < 6; i++)
            {
                try { Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, text), true); return; }
                catch (COMException) { Thread.Sleep(80); }
            }
            Log.Error("Presse-papiers indisponible.");
        }
    }
}
