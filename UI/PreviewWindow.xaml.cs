using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ZoneShot.Core;
using WinForms = System.Windows.Forms;

namespace ZoneShot.UI
{
    // Miniature affichée dans le coin après une capture.
    // Comme l'écran de sélection, elle tourne sur son propre fil et ne prend jamais le focus :
    // elle peut s'afficher par-dessus le jeu sans le perturber.
    public partial class PreviewWindow : Window
    {
        static PreviewWindow current;

        readonly string path;
        readonly BitmapSource image;
        readonly DispatcherTimer timer;
        Point dragStart;
        bool mouseDown, closing;

        public static void ShowOnOwnThread(string path, BitmapSource image)
        {
            PreviewWindow old = current;
            if (old != null) old.Dispatcher.InvokeAsync(old.FadeOut);

            var thread = new Thread(() =>
            {
                var w = new PreviewWindow(path, image);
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
            thread.Name = "ZoneShot miniature";
            thread.Start();
        }

        PreviewWindow(string path, BitmapSource image)
        {
            InitializeComponent();
            this.path = path;
            this.image = image;
            Thumb.ImageSource = image;

            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Max(2, Settings.Current.PreviewSeconds)) };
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
            int x = area.Right - (r.Right - r.Left);
            int y = area.Bottom - (r.Bottom - r.Top);
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        }

        void FadeIn()
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
            Slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });

            // Les équerres de recadrage marquent la capture à son arrivée, puis s'effacent.
            var marks = new DoubleAnimationUsingKeyFrames();
            marks.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
            marks.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260))));
            marks.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1000))));
            marks.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1300))));
            marks.FillBehavior = FillBehavior.Stop;
            ThumbMarks.BeginAnimation(OpacityProperty, marks);
            ThumbArea.MouseEnter += (s, e) => { ThumbMarks.BeginAnimation(OpacityProperty, null); ThumbMarks.Opacity = 1; };
            ThumbArea.MouseLeave += (s, e) => { ThumbMarks.BeginAnimation(OpacityProperty, null); ThumbMarks.Opacity = 0; };
        }

        void FadeOut()
        {
            if (closing) return;
            closing = true;
            timer.Stop();
            var anim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160));
            anim.Completed += (s, e) => Close();
            Root.BeginAnimation(OpacityProperty, anim);
            Slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(10, TimeSpan.FromMilliseconds(160)));
        }

        void Copy_Click(object sender, RoutedEventArgs e)
        {
            ImageUtil.CopyToClipboard(image);
            Status.Text = "Copiée dans le presse-papiers";
        }

        void Edit_Click(object sender, RoutedEventArgs e) { OpenEditor(); }

        void OpenEditor()
        {
            string p = path;
            Application.Current.Dispatcher.InvokeAsync(() => App.OpenEditor(p));
            FadeOut();
        }

        void Folder_Click(object sender, RoutedEventArgs e)
        {
            Process.Start("explorer.exe", "/select,\"" + path + "\"");
            FadeOut();
        }

        void Close_Click(object sender, RoutedEventArgs e) { FadeOut(); }

        // Clic = éditer ; glisser = déposer le fichier dans une autre appli (Discord, dossier…).
        void Thumb_Down(object sender, MouseButtonEventArgs e)
        {
            mouseDown = true;
            dragStart = e.GetPosition(this);
        }

        void Thumb_Move(object sender, MouseEventArgs e)
        {
            if (!mouseDown || e.LeftButton != MouseButtonState.Pressed) return;
            Vector moved = e.GetPosition(this) - dragStart;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            mouseDown = false;
            timer.Stop();
            var data = new DataObject(DataFormats.FileDrop, new[] { path });
            data.SetImage(image);
            DragDrop.DoDragDrop(ThumbHost, data, DragDropEffects.Copy);
            Status.Text = "Image déposée";
            if (!Root.IsMouseOver) timer.Start();
        }

        void Thumb_Up(object sender, MouseButtonEventArgs e)
        {
            if (!mouseDown) return;
            mouseDown = false;
            OpenEditor();
        }
    }
}
