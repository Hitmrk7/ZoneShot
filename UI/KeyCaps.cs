using System.Windows;
using System.Windows.Controls;

namespace ZoneShot.UI
{
    // Affiche un raccourci (« Maj + Alt + S ») sous forme de touches de clavier.
    public static class KeyCaps
    {
        public static void Fill(Panel panel, string label, double fontSize = 12)
        {
            panel.Children.Clear();
            var style = (Style)panel.FindResource("KeyCap");
            bool first = true;
            foreach (string key in label.Split(new[] { " + " }, System.StringSplitOptions.RemoveEmptyEntries))
            {
                var cap = new Border { Style = style, Child = new TextBlock { Text = key, FontSize = fontSize, HorizontalAlignment = HorizontalAlignment.Center } };
                if (fontSize > 12) cap.Padding = new Thickness(fontSize * 0.75, fontSize * 0.3, fontSize * 0.75, fontSize * 0.35);
                if (first) cap.Margin = new Thickness(0);
                first = false;
                panel.Children.Add(cap);
            }
        }
    }
}
