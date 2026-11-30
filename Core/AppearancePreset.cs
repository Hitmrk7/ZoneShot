using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace ZoneShot.Core
{
    public sealed class AppearancePreset
    {
        public string Name { get; set; } = "";
        public bool Enabled { get; set; } = true;
        public int Background { get; set; }
        public int Padding { get; set; } = 64;
        public int Radius { get; set; } = 16;
        public int Shadow { get; set; } = 50;
        public int Inset { get; set; }
        public string InsetColor { get; set; } = "#FFFFFF";
        public string Format { get; set; } = "Libre";

        // Remplacement explicite par nom ; ne touche pas au disque, facilite les tests isolés.
        public static bool Store(List<AppearancePreset> styles, AppearancePreset preset)
        {
            preset.Name = (preset.Name ?? "").Trim();
            if (preset.Name.Length == 0 || preset.Name.Length > 40) return false;
            int index = styles.FindIndex(p => string.Equals(p.Name, preset.Name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) styles[index] = preset;
            else if (styles.Count < 20) styles.Add(preset);
            else return false;
            return true;
        }
    }

    public static class FrameLayout
    {
        public static readonly string[] Formats = { "Libre", "1:1", "16:9", "9:16", "4:3", "3:2" };

        public static Thickness Padding(double width, double height, double margin, double inset, string format)
        {
            double w = width + 2 * (margin + inset), h = height + 2 * (margin + inset);
            if (format != "Libre" && Formats.Contains(format))
            {
                string[] parts = format.Split(':');
                int rw = int.Parse(parts[0]), rh = int.Parse(parts[1]);
                double multiple = Math.Ceiling(Math.Max(w / rw, h / rh));
                return new Thickness((multiple * rw - width - 2 * inset) / 2,
                    (multiple * rh - height - 2 * inset) / 2,
                    (multiple * rw - width - 2 * inset) / 2,
                    (multiple * rh - height - 2 * inset) / 2);
            }
            return new Thickness(margin);
        }
    }
}
