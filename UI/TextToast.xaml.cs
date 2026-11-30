using System;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ZoneShot.Core;
using WinForms = System.Windows.Forms;

namespace ZoneShot.UI
{
    // Petite notification après « Copier le texte d'une zone ».
    // Même recette que la miniature : son propre fil, jamais de focus (s'affiche par-dessus le jeu).
    public partial class TextToast : Window
    {
        static TextToast current;
        readonly DispatcherTimer timer;
        bool closing;

        // text : texte copié ; "" = aucun texte trouvé ; null = OCR indisponible.
        public static void ShowOnOwnThread(string text)
        {
            TextToast old = current;
            if (old != null) old.Dispatcher.InvokeAsync(old.FadeOut);

            var thread = new Thread(() =>
            {
                var w = new TextToast(text);
                current = w;
                w.Closed += (s, e) =>
                {
                    if (current == w) current = null;
                    w.Dispatcher.InvokeShutdown();
                };
                w.Show();
                Dispatcher.Run();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Name = "ZoneShot texte copié";
            thread.Start();
        }

        TextToast(string text)
        {
            InitializeComponent();

            if (string.IsNullOrEmpty(text))
            {
                Heading.Text = text == null ? "Lecture du texte impossible" : "Aucun texte trouvé";
                BadgeIcon.Text = "";
                BadgeIcon.Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0x82, 0x5B));
                Badge.Background = new SolidColorBrush(Color.FromArgb(0x2E, 0xF2, 0x82, 0x5B));
                PreviewBox.Visibility = Visibility.Collapsed;
                Detail.Text = text == null ? "Aucune langue de reconnaissance n'est installée dans Windows."
                                           : "Essaie une zone plus grande ou un texte plus net. Le presse-papiers n'a pas changé.";
            }
            else
            {
                int lines = text.Split('\n').Length;
                Preview.Text = text;
                Detail.Text = lines + (lines > 1 ? " lignes" : " ligne") + ", " + text.Length + " caractères, prêt à coller";
            }

            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            timer.Tick += (s, e) => FadeOut();
            Root.MouseEnter += (s, e) => timer.Stop();
            Root.MouseLeave += (s, e) => { if (!closing) timer.Start(); };

            SourceInitialized += (s, e) =>
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(hwnd, Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW);
            };
            Loaded += (s, e) => { PlaceInCorner(); FadeIn(); timer.Start(); };
            DpiChanged += (s, e) => Dispatcher.InvokeAsync(PlaceInCorner, DispatcherPriority.Background);
        }

        // En bas à droite de l'écran où se trouve la souris, au-dessus de tout, sans activation.
        void PlaceInCorner()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            Native.RECT r;
            Native.GetWindowRect(hwnd, out r);
            var area = WinForms.Screen.FromPoint(WinForms.Cursor.Position).WorkingArea;
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, area.Right - (r.Right - r.Left), area.Bottom - (r.Bottom - r.Top), 0, 0,
                                Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        }

        void FadeIn()
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
            Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        }

        void FadeOut()
        {
            if (closing) return;
            closing = true;
            timer.Stop();
            var anim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160));
            anim.Completed += (s, e) => Close();
            Root.BeginAnimation(OpacityProperty, anim);
            Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, TimeSpan.FromMilliseconds(160)));
        }

        void Close_Click(object sender, RoutedEventArgs e) { FadeOut(); }
    }
}
