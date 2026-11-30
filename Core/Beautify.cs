using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ZoneShot.Core
{
    // Fonds proposés pour habiller une capture (dégradés, unis, aucun).
    public static class Beautify
    {
        static readonly Color[][] Presets =
        {
            new[] { Rgb(0x8B6CFF), Rgb(0x4F9DFF) },  // Violet
            new[] { Rgb(0xFF6B6B), Rgb(0xFFB86B) },  // Couchant
            new[] { Rgb(0x2BD2A3), Rgb(0x3A7BD5) },  // Menthe
            new[] { Rgb(0xF857A6), Rgb(0xFF5858) },  // Rose
            new[] { Rgb(0x00C6FB), Rgb(0x005BEA) },  // Océan
            new[] { Rgb(0xF7971E), Rgb(0xFFD200) },  // Soleil
            new[] { Rgb(0x232526), Rgb(0x414345) },  // Nuit
            new[] { Rgb(0xF2F2F5), Rgb(0xF2F2F5) },  // Clair
        };

        // Dernier index = aucun fond (transparent).
        public static int Count { get { return Presets.Length + 1; } }
        public static bool IsNone(int index) { return index >= Presets.Length; }

        static Color Rgb(int hex) { return Color.FromRgb((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex); }

        public static Brush MakeBrush(int index)
        {
            if (index < 0 || index >= Presets.Length) return Brushes.Transparent;
            var b = new LinearGradientBrush(Presets[index][0], Presets[index][1], new Point(0, 0), new Point(1, 1));
            b.Freeze();
            return b;
        }

        // Remplit un panneau de pastilles cliquables ; onSelect reçoit l'index choisi.
        public static void BuildSwatches(Panel panel, int selected, Action<int> onSelect)
        {
            panel.Children.Clear();
            for (int i = 0; i < Count; i++)
            {
                int index = i;
                var swatch = new Border
                {
                    Width = 72, Height = 44,
                    CornerRadius = new CornerRadius(8),
                    Margin = new Thickness(0, 0, 8, 8),
                    Background = IsNone(i) ? new SolidColorBrush(Color.FromArgb(0x14, 255, 255, 255)) : MakeBrush(i),
                    BorderThickness = new Thickness(2),
                    BorderBrush = i == selected ? Brushes.White : Brushes.Transparent,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = IsNone(i) ? "Aucun fond" : new[] { "Violet", "Couchant", "Menthe", "Rose", "Océan", "Soleil", "Nuit", "Clair" }[i]
                };
                if (IsNone(i))
                    swatch.Child = new Line { X1 = 8, Y1 = 20, X2 = 20, Y2 = 8, Stroke = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)), StrokeThickness = 1.5 };
                swatch.MouseLeftButtonUp += (s, e) =>
                {
                    foreach (UIElement child in panel.Children) ((Border)child).BorderBrush = Brushes.Transparent;
                    swatch.BorderBrush = Brushes.White;
                    onSelect(index);
                };
                panel.Children.Add(swatch);
            }
        }
    }
}
