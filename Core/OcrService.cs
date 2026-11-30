using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace ZoneShot.Core
{
    // Reconnaissance de texte avec le moteur intégré à Windows (hors ligne, gratuit).
    // Utilisée uniquement par « Copier le texte d'une zone ».
    // Langues reconnues : celles installées dans Windows (Paramètres › Heure et langue).
    static class OcrService
    {
        // Renvoie le texte trouvé (lignes séparées par des retours à la ligne), "" si aucun, null si l'OCR est indisponible.
        public static string Recognize(Bitmap image)
        {
            System.Collections.Generic.List<RectangleF> lines;
            return Recognize(image, out lines);
        }

        // lines : rectangle de chaque ligne de texte, en pixels de l'image d'origine (pour l'effet de scan).
        public static string Recognize(Bitmap image, out System.Collections.Generic.List<RectangleF> lines)
        {
            lines = new System.Collections.Generic.List<RectangleF>();
            OcrEngine engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null)
            {
                foreach (var lang in OcrEngine.AvailableRecognizerLanguages) { engine = OcrEngine.TryCreateFromLanguage(lang); break; }
                if (engine == null) { Log.Error("OCR : aucune langue de reconnaissance installée dans Windows."); return null; }
            }

            // Le petit texte d'écran est mieux lu une fois agrandi.
            int scale = 1;
            if (image.Height < 1200 && image.Width < 3000) scale = 2;
            int max = (int)OcrEngine.MaxImageDimension;
            while (scale > 1 && (image.Width * scale > max || image.Height * scale > max)) scale--;
            int w = Math.Min(image.Width * scale, max), h = Math.Min(image.Height * scale, max);

            using (var src = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(src))
                {
                    g.InterpolationMode = scale > 1 ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(image, new Rectangle(0, 0, w, h), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
                }

                var data = src.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                var bytes = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                    System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * w * 4, w * 4);
                src.UnlockBits(data);

                using (var soft = SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied))
                {
                    OcrResult result = engine.RecognizeAsync(soft).AsTask().GetAwaiter().GetResult();
                    var words = new List<Word>();
                    foreach (OcrLine line in result.Lines)
                    {
                        foreach (OcrWord word in line.Words)
                        {
                            var wr = word.BoundingRect;
                            words.Add(new Word { Text = word.Text, R = new RectangleF((float)wr.X, (float)wr.Y, (float)wr.Width, (float)wr.Height) });
                        }

                        // Union des mots de la ligne, ramenée à l'échelle de l'image d'origine.
                        float l = float.MaxValue, t = float.MaxValue, r = float.MinValue, b = float.MinValue;
                        foreach (OcrWord word in line.Words)
                        {
                            var wr = word.BoundingRect;
                            l = Math.Min(l, (float)wr.X); t = Math.Min(t, (float)wr.Y);
                            r = Math.Max(r, (float)(wr.X + wr.Width)); b = Math.Max(b, (float)(wr.Y + wr.Height));
                        }
                        if (r > l && b > t)
                            lines.Add(RectangleF.FromLTRB(l * image.Width / w, t * image.Height / h, r * image.Width / w, b * image.Height / h));
                    }
                    return Layout(words);
                }
            }
        }

        public class Word
        {
            public string Text;
            public RectangleF R;
        }

        class Row
        {
            public readonly List<Word> Words = new List<Word>();
            public float Top, Bottom, Left, Right = float.MinValue;
            public float Center { get { return (Top + Bottom) / 2; } }

            public void Add(Word w)
            {
                Words.Add(w);
                Top = Math.Min(Top, w.R.Top);
                Bottom = Math.Max(Bottom, w.R.Bottom);
                Left = Math.Min(Left, w.R.Left);
                Right = Math.Max(Right, w.R.Right);
            }
        }

        // Reconstruit la mise en page à partir de la position des mots.
        // Windows rend les blocs de texte un par un (colonne de gauche, puis colonne de droite…) :
        // on regroupe plutôt les mots par ligne visuelle, de gauche à droite.
        // - mots proches : une espace ; grand écart (colonne) : espaces pour se rapprocher de la position d'origine ;
        // - retrait à gauche conservé ;
        // - grand espace vertical entre deux lignes : ligne vide (paragraphe).
        public static string Layout(List<Word> words)
        {
            words = words.Where(w => w.R.Width > 0 && w.R.Height > 0 && !string.IsNullOrWhiteSpace(w.Text)).ToList();
            if (words.Count == 0) return "";

            // Largeur moyenne d'un caractère (sert de grille).
            float charW = Median(words.Select(w => w.R.Width / Math.Max(1, w.Text.Length)));
            float left = words.Min(w => w.R.Left);

            // 1) Lignes visuelles : mots dont les centres verticaux sont alignés.
            var rows = new List<Row>();
            foreach (Word w in words.OrderBy(w => w.R.Top + w.R.Height / 2))
            {
                float cy = w.R.Top + w.R.Height / 2;
                Row row = rows.LastOrDefault(r => Math.Abs(cy - r.Center) <= 0.35f * Math.Max(w.R.Height, r.Bottom - r.Top));
                if (row == null) { row = new Row { Top = w.R.Top, Bottom = w.R.Bottom, Left = w.R.Left }; rows.Add(row); }
                row.Add(w);
            }
            rows = rows.OrderBy(r => r.Top).ToList();
            float lineH = Median(rows.Select(r => r.Bottom - r.Top));

            // 2) Un groupe placé entièrement à droite (touches, valeur, bouton), centré entre deux lignes,
            //    appartient à la ligne du dessus : on l'y rattache sans changer sa hauteur.
            for (int i = 1; i < rows.Count; i++)
            {
                Row side = rows[i];
                Row above = rows.Take(i).LastOrDefault(r => side.Center > r.Bottom - 1 && side.Center <= r.Bottom + (r.Bottom - r.Top) * 0.9f
                                                            && side.Left > r.Right + charW * 3);
                if (above == null) continue;
                foreach (Word w in side.Words) { above.Words.Add(w); above.Right = Math.Max(above.Right, w.R.Right); }
                rows.RemoveAt(i--);
            }

            var sb = new StringBuilder();
            float prevBottom = float.NaN;
            foreach (Row row in rows.OrderBy(r => r.Top))
            {
                if (!float.IsNaN(prevBottom))
                {
                    sb.Append("\r\n");
                    if (row.Top - prevBottom > lineH * 0.9f) sb.Append("\r\n"); // paragraphe
                }
                prevBottom = row.Bottom;

                var line = new StringBuilder();
                float prevRight = float.NaN;
                foreach (Word w in row.Words.OrderBy(x => x.R.Left))
                {
                    int col = (int)Math.Round((w.R.Left - left) / charW);
                    if (float.IsNaN(prevRight))
                    {
                        if (col >= 3) line.Append(' ', col); // retrait
                    }
                    else
                    {
                        float gap = w.R.Left - prevRight;
                        if (gap > charW * 4f) line.Append(' ', Math.Max(3, Math.Min(60, col - line.Length))); // autre colonne
                        else line.Append(' ');
                    }
                    line.Append(w.Text);
                    prevRight = w.R.Right;
                }
                sb.Append(line.ToString().TrimEnd());
            }
            return sb.ToString().Trim('\r', '\n');
        }

        static float Median(IEnumerable<float> values)
        {
            var v = values.OrderBy(x => x).ToList();
            return v.Count == 0 ? 1 : Math.Max(1, v[v.Count / 2]);
        }
    }
}
