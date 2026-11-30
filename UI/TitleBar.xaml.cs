using System.Windows;
using System.Windows.Controls;

namespace ZoneShot.UI
{
    // Barre de titre personnalisée (utilisée avec WindowChrome).
    public partial class TitleBar : UserControl
    {
        public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
            "Title", typeof(string), typeof(TitleBar), new PropertyMetadata("", (d, e) => ((TitleBar)d).TitleText.Text = (string)e.NewValue));

        public string Title { get { return (string)GetValue(TitleProperty); } set { SetValue(TitleProperty, value); } }

        Window window;

        public TitleBar()
        {
            InitializeComponent();
            Loaded += (s, e) =>
            {
                if (window != null) return;
                window = Window.GetWindow(this);
                if (window == null) return;
                MinButton.Click += (a, b) => window.WindowState = WindowState.Minimized;
                MaxButton.Click += (a, b) => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                CloseButton.Click += (a, b) => window.Close();
                window.StateChanged += (a, b) => UpdateState();
                if (window.ResizeMode == ResizeMode.NoResize || window.ResizeMode == ResizeMode.CanMinimize) MaxButton.Visibility = Visibility.Collapsed;
                UpdateState();
            };
        }

        void UpdateState()
        {
            bool max = window.WindowState == WindowState.Maximized;
            MaxButton.Content = max ? "" : "";
            MaxButton.ToolTip = max ? "Restaurer" : "Agrandir";
            // Une fenêtre agrandie déborde légèrement de l'écran avec WindowChrome : on compense.
            if (window.Content is FrameworkElement root) root.Margin = max ? new Thickness(7) : new Thickness(0);
        }
    }
}
