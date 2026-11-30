using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ZoneShot.Core;

namespace ZoneShot.UI
{
    public partial class EditorWindow : Window
    {
        enum Tool { Arrow, Rect, Highlight, Text, Pixelate, Number, Crop, Pen, Mask, Picker }

        // Une modification annulable.
        interface IEdit { void Undo(); void Redo(); }

        sealed class AddEdit : IEdit
        {
            readonly Canvas canvas; readonly UIElement element;
            public AddEdit(Canvas c, UIElement e) { canvas = c; element = e; }
            public void Undo() { canvas.Children.Remove(element); }
            public void Redo() { canvas.Children.Add(element); }
        }

        sealed class CropEdit : IEdit
        {
            readonly EditorWindow w; readonly BitmapSource before, after; readonly double dx, dy;
            public CropEdit(EditorWindow w, BitmapSource before, BitmapSource after, double dx, double dy) { this.w = w; this.before = before; this.after = after; this.dx = dx; this.dy = dy; }
            public void Undo() { w.SetBase(before); w.ShiftAnnotations(dx, dy); }
            public void Redo() { w.SetBase(after); w.ShiftAnnotations(-dx, -dy); }
        }

        static readonly Color[] Palette =
        {
            Color.FromRgb(0xFF, 0x4D, 0x5E), Color.FromRgb(0xFF, 0xC9, 0x3C), Color.FromRgb(0x3D, 0xDC, 0x84),
            Color.FromRgb(0x4D, 0xA8, 0xFF), Color.FromRgb(0x9D, 0x7B, 0xFF), Colors.White, Color.FromRgb(0x12, 0x12, 0x16)
        };

        readonly List<IEdit> undo = new List<IEdit>();
        readonly List<IEdit> redo = new List<IEdit>();
        readonly string sourcePath;
        BitmapSource baseImage;
        Color color = Palette[0];
        int backgroundIndex;
        string format = "Libre";
        Color insetColor = Colors.White;
        RadioButton previousAnnotationTool;
        bool loading = true;

        FrameworkElement drawing; // annotation en cours de tracé
        Tool drawingTool;
        readonly List<Point> penPoints = new List<Point>();
        Point start;
        TextBox editingText;

        public EditorWindow(string path)
        {
            InitializeComponent();
            sourcePath = path;
            SourceInitialized += (s, e) => WindowEffects.ApplyMica(this);
            Bar.Title = "Éditeur — " + System.IO.Path.GetFileName(path);

            SetBase(ImageUtil.Load(path));
            BuildColorPanel();
            RefreshColor();
            previousAnnotationTool = ToolArrow;
            foreach (var tool in new[] { ToolArrow, ToolRect, ToolHighlight, ToolText, ToolPixelate, ToolNumber, ToolCrop, ToolPen, ToolMask })
                tool.Checked += (s, e) => previousAnnotationTool = (RadioButton)s;

            var st = Settings.Current;
            backgroundIndex = st.BackgroundIndex;
            BeautifyToggle.IsChecked = st.BeautifyByDefault;
            PaddingSlider.Value = st.Padding;
            RadiusSlider.Value = st.Radius;
            ShadowSlider.Value = st.Shadow;
            Beautify.BuildSwatches(EditorSwatches, backgroundIndex, i => { backgroundIndex = i; UpdateFrame(); });
            loading = false;
            UpdateFrame();
            BuildStyleList();

            PreviewKeyDown += OnKey;
            Ink.LostMouseCapture += (s, e) => CancelDrawing();
            Deactivated += (s, e) => CancelDrawing();
        }

        // ================= Image de base et habillage =================

        void SetBase(BitmapSource image)
        {
            baseImage = image;
            BaseImage.Source = image;
            BaseImage.Width = image.PixelWidth;
            BaseImage.Height = image.PixelHeight;
            Ink.Width = image.PixelWidth;
            Ink.Height = image.PixelHeight;
            UpdateFrame();
        }

        // Épaisseur des traits proportionnelle à la taille de l'image.
        double Stroke { get { return Math.Max(3, Math.Round(Math.Min(baseImage.PixelWidth, baseImage.PixelHeight) / 180.0)); } }

        void Beautify_Changed(object sender, RoutedEventArgs e) { UpdateFrame(); }
        void Beautify_SliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { UpdateFrame(); }

        void UpdateFrame()
        {
            if (loading || baseImage == null) return;
            bool on = BeautifyToggle.IsChecked == true;
            BeautifyPanel.Opacity = on ? 1 : 0.45;
            BeautifyPanel.IsEnabled = on;

            double pad = on ? PaddingSlider.Value : 0;
            double radius = on ? RadiusSlider.Value : 0;
            double shadow = on ? ShadowSlider.Value : 0;
            PaddingValue.Text = (int)PaddingSlider.Value + " px";
            RadiusValue.Text = (int)RadiusSlider.Value + " px";
            ShadowValue.Text = (int)ShadowSlider.Value + " %";

            Composition.Background = on ? Beautify.MakeBrush(backgroundIndex) : Brushes.Transparent;
            double inset = on ? InsetSlider.Value : 0;
            Composition.Padding = FrameLayout.Padding(baseImage.PixelWidth, baseImage.PixelHeight, pad, inset, on ? format : "Libre");
            ImageInset.Padding = new Thickness(inset);
            ImageInset.Background = inset > 0 ? new SolidColorBrush(insetColor) : Brushes.Transparent;
            ImageInset.CornerRadius = new CornerRadius(radius + inset);
            ShadowBorder.CornerRadius = new CornerRadius(radius + inset);
            ShadowBorder.Visibility = shadow > 0 ? Visibility.Visible : Visibility.Hidden;
            ShadowEffect.BlurRadius = shadow * 0.8;
            ShadowEffect.ShadowDepth = shadow * 0.12;
            ShadowEffect.Opacity = 0.2 + shadow / 250.0;
            ContentGrid.Clip = radius > 0 ? new RectangleGeometry(new Rect(0, 0, baseImage.PixelWidth, baseImage.PixelHeight), radius, radius) : null;
            InsetValue.Text = ((int)InsetSlider.Value) + " px";
            var outer = Composition.Padding;
            OutputDimensions.Text = ((int)(baseImage.PixelWidth + inset * 2 + outer.Left + outer.Right)) + " × " +
                ((int)(baseImage.PixelHeight + inset * 2 + outer.Top + outer.Bottom)) + " px";
        }

        // ================= Couleurs =================

        void BuildColorPanel()
        {
            foreach (Color c in Palette)
            {
                Color chosen = c;
                var dot = new Border
                {
                    Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Margin = new Thickness(3, 0, 3, 0),
                    Background = new SolidColorBrush(c), Cursor = Cursors.Hand,
                    BorderThickness = new Thickness(2),
                    BorderBrush = c == color ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255))
                };
                dot.MouseLeftButtonUp += (s, e) =>
                {
                    color = chosen;
                    foreach (Border b in ColorPanel.Children) b.BorderBrush = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255));
                    dot.BorderBrush = Brushes.White;
                    RefreshColor();
                    if (editingText != null) { editingText.Foreground = new SolidColorBrush(color); editingText.CaretBrush = editingText.Foreground; }
                };
                ColorPanel.Children.Add(dot);
            }
        }

        Brush ColorBrush { get { var b = new SolidColorBrush(color); b.Freeze(); return b; } }

        void RefreshColor()
        {
            ColorHex.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            SelectedColor.Background = new SolidColorBrush(color);
            foreach (Border dot in ColorPanel.Children)
                dot.BorderBrush = ((SolidColorBrush)dot.Background).Color == color ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255));
        }

        Color SampleColor(Point point)
        {
            int x = Math.Clamp((int)Math.Floor(point.X), 0, baseImage.PixelWidth - 1);
            int y = Math.Clamp((int)Math.Floor(point.Y), 0, baseImage.PixelHeight - 1);
            var source = new FormatConvertedBitmap(baseImage, PixelFormats.Bgra32, null, 0);
            byte[] pixel = new byte[4];
            source.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
        }

        void CopyColor_Click(object sender, RoutedEventArgs e)
        {
            try { Clipboard.SetText(ColorHex.Text); ShowToast(ColorHex.Text + " copié"); }
            catch (Exception ex) { Log.Error(ex.Message); ShowToast("La copie de la couleur a échoué"); }
        }

        void Format_Checked(object sender, RoutedEventArgs e)
        {
            format = (string)((RadioButton)sender).Tag;
            if (!loading) { BeautifyToggle.IsChecked = true; UpdateFrame(); }
        }

        void InsetColor_Click(object sender, RoutedEventArgs e)
        { insetColor = color; UpdateFrame(); }

        AppearancePreset CaptureStyle(string name) => new AppearancePreset {
            Name = name, Enabled = BeautifyToggle.IsChecked == true, Background = backgroundIndex,
            Padding = (int)PaddingSlider.Value, Radius = (int)RadiusSlider.Value, Shadow = (int)ShadowSlider.Value,
            Inset = (int)InsetSlider.Value, InsetColor = insetColor.ToString(), Format = format };

        void ApplyStyle(AppearancePreset preset)
        {
            loading = true;
            backgroundIndex = Math.Clamp(preset.Background, 0, Beautify.Count - 1);
            PaddingSlider.Value = Math.Clamp(preset.Padding, 0, 200);
            RadiusSlider.Value = Math.Clamp(preset.Radius, 0, 40);
            ShadowSlider.Value = Math.Clamp(preset.Shadow, 0, 100);
            InsetSlider.Value = Math.Clamp(preset.Inset, 0, 24);
            try { insetColor = (Color)ColorConverter.ConvertFromString(preset.InsetColor); }
            catch { insetColor = Colors.White; }
            format = FrameLayout.Formats.Contains(preset.Format) ? preset.Format : "Libre";
            foreach (RadioButton button in FormatOptions.Children) button.IsChecked = (string)button.Tag == format;
            BeautifyToggle.IsChecked = preset.Enabled;
            StyleName.Text = preset.Name;
            Beautify.BuildSwatches(EditorSwatches, backgroundIndex, i => { backgroundIndex = i; UpdateFrame(); });
            loading = false;
            UpdateFrame();
        }

        void BuildStyleList()
        {
            StyleList.Children.Clear();
            Settings.Current.Styles ??= new List<AppearancePreset>();
            foreach (AppearancePreset preset in Settings.Current.Styles)
            {
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                var remove = new Button { Content = "×", Width = 30, Padding = new Thickness(0), ToolTip = "Supprimer ce style", Margin = new Thickness(6, 0, 0, 0) };
                DockPanel.SetDock(remove, Dock.Right);
                remove.Click += (s, e) => {
                    Settings.Current.Styles.Remove(preset);
                    if (!Settings.Current.Save()) ShowToast("Le style n’a pas pu être supprimé du disque");
                    BuildStyleList(); };
                var apply = new Button { Content = preset.Name, HorizontalContentAlignment = HorizontalAlignment.Left, ToolTip = "Appliquer ce style" };
                apply.Click += (s, e) => ApplyStyle(preset);
                row.Children.Add(remove); row.Children.Add(apply); StyleList.Children.Add(row);
            }
        }

        void SaveStyle_Click(object sender, RoutedEventArgs e)
        {
            if (!AppearancePreset.Store(Settings.Current.Styles, CaptureStyle(StyleName.Text)))
            { ShowToast("Donne un nom au style (20 styles maximum)"); return; }
            bool saved = Settings.Current.Save(); BuildStyleList();
            ShowToast(saved ? "Style enregistré" : "Le style n’a pas pu être enregistré sur le disque");
        }

        // ================= Outils =================

        Tool CurrentTool
        {
            get
            {
                if (ToolRect.IsChecked == true) return Tool.Rect;
                if (ToolHighlight.IsChecked == true) return Tool.Highlight;
                if (ToolText.IsChecked == true) return Tool.Text;
                if (ToolPixelate.IsChecked == true) return Tool.Pixelate;
                if (ToolNumber.IsChecked == true) return Tool.Number;
                if (ToolCrop.IsChecked == true) return Tool.Crop;
                if (ToolPen.IsChecked == true) return Tool.Pen;
                if (ToolMask.IsChecked == true) return Tool.Mask;
                if (ToolPicker.IsChecked == true) return Tool.Picker;
                return Tool.Arrow;
            }
        }

        Point Clamp(Point p)
        {
            return new Point(Math.Max(0, Math.Min(Ink.Width, p.X)), Math.Max(0, Math.Min(Ink.Height, p.Y)));
        }

        void Ink_Down(object sender, MouseButtonEventArgs e)
        {
            if (editingText != null) { CommitText(); return; }
            CancelDrawing();
            start = Clamp(e.GetPosition(Ink));
            drawingTool = CurrentTool;
            double t = Stroke;

            switch (CurrentTool)
            {
                case Tool.Picker:
                    color = SampleColor(start); RefreshColor();
                    if (editingText != null) editingText.Foreground = ColorBrush;
                    CopyColor_Click(null, null);
                    previousAnnotationTool.IsChecked = true;
                    return;
                case Tool.Mask:
                    drawing = new Rectangle { Fill = Brushes.Black };
                    break;
                case Tool.Pen:
                    penPoints.Clear();
                    penPoints.Add(start);
                    drawing = new Polyline { Stroke = ColorBrush, StrokeThickness = t,
                        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                        StrokeLineJoin = PenLineJoin.Round, Points = new PointCollection { start } };
                    break;
                case Tool.Text:
                    StartText(start);
                    return;
                case Tool.Number:
                    AddNumber(start);
                    return;
                case Tool.Arrow:
                    drawing = new Path { Stroke = ColorBrush, Fill = ColorBrush, StrokeThickness = t, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
                    break;
                case Tool.Rect:
                    drawing = new Rectangle { Stroke = ColorBrush, StrokeThickness = t, RadiusX = t * 1.5, RadiusY = t * 1.5 };
                    break;
                case Tool.Highlight:
                    drawing = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x60, color.R, color.G, color.B)), RadiusX = t, RadiusY = t };
                    break;
                case Tool.Pixelate:
                case Tool.Crop:
                    drawing = new Rectangle { Stroke = Brushes.White, StrokeThickness = Math.Max(1.5, t / 2), StrokeDashArray = new DoubleCollection { 4, 3 }, Fill = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)) };
                    break;
            }
            Ink.Children.Add(drawing);
            Ink.CaptureMouse();
            UpdateDrawing(start);
        }

        void Ink_Move(object sender, MouseEventArgs e)
        {
            if (drawing != null && e.LeftButton != MouseButtonState.Pressed) { CancelDrawing(); return; }
            if (drawing != null) UpdateDrawing(Clamp(e.GetPosition(Ink)));
        }

        void UpdateDrawing(Point p)
        {
            if (drawing is Polyline line)
            {
                if ((p - penPoints[penPoints.Count - 1]).Length >= 0.5)
                { penPoints.Add(p); line.Points.Add(p); }
                return;
            }
            if (drawing is Path path)
            {
                path.Data = ArrowGeometry(start, p, Stroke);
                return;
            }
            Canvas.SetLeft(drawing, Math.Min(start.X, p.X));
            Canvas.SetTop(drawing, Math.Min(start.Y, p.Y));
            drawing.Width = Math.Abs(p.X - start.X);
            drawing.Height = Math.Abs(p.Y - start.Y);
        }

        void Ink_Up(object sender, MouseButtonEventArgs e)
        {
            if (drawing == null) return;
            Point end = Clamp(e.GetPosition(Ink));
            UpdateDrawing(end);
            FrameworkElement shape = drawing;
            drawing = null;
            Ink.ReleaseMouseCapture();
            Ink.Children.Remove(shape);

            if (drawingTool == Tool.Pen)
            {
                AddPenStroke(penPoints, (Keyboard.Modifiers & ModifierKeys.Alt) == 0);
                penPoints.Clear();
                return;
            }

            if (Math.Abs(end.X - start.X) < 4 && Math.Abs(end.Y - start.Y) < 4) return; // trop petit : ignoré

            var rect = new Rect(start, end);
            switch (drawingTool)
            {
                case Tool.Pixelate: AddPixelate(rect); break;
                case Tool.Crop: ApplyCrop(rect); break;
                case Tool.Mask: AddMask(rect); break;
                default: Push(new AddEdit(Ink, shape)); Ink.Children.Add(shape); break;
            }
        }

        void AddMask(Rect rect)
        {
            var mask = new Rectangle { Width = rect.Width, Height = rect.Height, Fill = Brushes.Black };
            Canvas.SetLeft(mask, rect.X); Canvas.SetTop(mask, rect.Y);
            Ink.Children.Add(mask); Push(new AddEdit(Ink, mask));
        }

        void AddPenStroke(IReadOnlyList<Point> points, bool recognize)
        {
            if (points.Count < 2 || points.All(p => (p - points[0]).Length < 3)) return;
            Geometry geometry = SmartPen.Create(points, recognize, out PenShape kind);
            var path = new Path { Data = geometry, Stroke = ColorBrush, StrokeThickness = Stroke,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round };
            Ink.Children.Add(path);
            Push(new AddEdit(Ink, path));
        }

        void CancelDrawing()
        {
            if (drawing == null) return;
            var unfinished = drawing;
            drawing = null;
            Ink.Children.Remove(unfinished);
            penPoints.Clear();
            if (Ink.IsMouseCaptured) Ink.ReleaseMouseCapture();
        }

        static Geometry ArrowGeometry(Point a, Point b, double t)
        {
            Vector v = b - a;
            double len = v.Length;
            if (len < 1) return Geometry.Empty;
            v /= len;
            var n = new Vector(-v.Y, v.X);
            double head = Math.Min(len * 0.6, t * 5), width = t * 3.4;
            Point baseCenter = b - v * head;
            var group = new GeometryGroup();
            group.Children.Add(new LineGeometry(a, b - v * head * 0.6));
            var tri = new StreamGeometry();
            using (var ctx = tri.Open())
            {
                ctx.BeginFigure(b, true, true);
                ctx.LineTo(baseCenter + n * width, true, true);
                ctx.LineTo(baseCenter - n * width, true, true);
            }
            group.Children.Add(tri);
            group.Freeze();
            return group;
        }

        void AddNumber(Point p)
        {
            int number = Ink.Children.OfType<FrameworkElement>().Count(c => "num".Equals(c.Tag)) + 1;
            double d = Math.Max(30, Stroke * 8);
            bool lightColor = color.R * 0.299 + color.G * 0.587 + color.B * 0.114 > 170;
            var marker = new Grid { Width = d, Height = d, Tag = "num" };
            marker.Children.Add(new Ellipse { Fill = ColorBrush, Stroke = Brushes.White, StrokeThickness = Math.Max(2, d / 14) });
            marker.Children.Add(new TextBlock
            {
                Text = number.ToString(), FontSize = d * 0.5, FontWeight = FontWeights.Bold,
                Foreground = lightColor ? Brushes.Black : Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            });
            marker.Effect = new DropShadowEffect { BlurRadius = d / 4, ShadowDepth = 1, Opacity = 0.4 };
            Canvas.SetLeft(marker, p.X - d / 2);
            Canvas.SetTop(marker, p.Y - d / 2);
            Ink.Children.Add(marker);
            Push(new AddEdit(Ink, marker));
        }

        void AddPixelate(Rect r)
        {
            var area = new Int32Rect((int)r.X, (int)r.Y, Math.Max(1, (int)r.Width), Math.Max(1, (int)r.Height));
            area.Width = Math.Min(area.Width, baseImage.PixelWidth - area.X);
            area.Height = Math.Min(area.Height, baseImage.PixelHeight - area.Y);
            if (area.Width < 2 || area.Height < 2) return;

            double block = Math.Max(8, baseImage.PixelWidth / 120.0);
            var cropped = new CroppedBitmap(baseImage, area);
            var small = new TransformedBitmap(cropped, new ScaleTransform(Math.Min(1, 1 / block * 1.0), Math.Min(1, 1 / block * 1.0)));
            small.Freeze();
            var img = new Image { Source = small, Width = area.Width, Height = area.Height, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
            Canvas.SetLeft(img, area.X);
            Canvas.SetTop(img, area.Y);
            Ink.Children.Add(img);
            Push(new AddEdit(Ink, img));
        }

        void ApplyCrop(Rect r)
        {
            var area = new Int32Rect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height);
            area.Width = Math.Min(area.Width, baseImage.PixelWidth - area.X);
            area.Height = Math.Min(area.Height, baseImage.PixelHeight - area.Y);
            if (area.Width < 8 || area.Height < 8) return;

            var before = baseImage;
            var after = new CroppedBitmap(before, area);
            after.Freeze();
            var edit = new CropEdit(this, before, after, area.X, area.Y);
            edit.Redo();
            Push(edit);
            ToolArrow.IsChecked = true; // après un recadrage, on revient à la flèche
        }

        void ShiftAnnotations(double dx, double dy)
        {
            foreach (UIElement child in Ink.Children)
            {
                double left = Canvas.GetLeft(child), top = Canvas.GetTop(child);
                Canvas.SetLeft(child, (double.IsNaN(left) ? 0 : left) + dx);
                Canvas.SetTop(child, (double.IsNaN(top) ? 0 : top) + dy);
            }
        }

        // ================= Texte =================

        void StartText(Point p)
        {
            double size = Math.Max(20, Stroke * 7);
            editingText = new TextBox
            {
                Style = (Style)FindResource("InkTextBox"),
                FontSize = size, FontWeight = FontWeights.SemiBold, FontFamily = (FontFamily)FindResource("UiFont"),
                Foreground = ColorBrush, CaretBrush = ColorBrush, MinWidth = size * 2
            };
            Canvas.SetLeft(editingText, p.X);
            Canvas.SetTop(editingText, p.Y - size * 0.7);
            editingText.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter || e.Key == Key.Escape) { CommitText(); e.Handled = true; }
            };
            editingText.LostKeyboardFocus += (s, e) => CommitText();
            Ink.Children.Add(editingText);
            Dispatcher.InvokeAsync(() => { if (editingText != null) Keyboard.Focus(editingText); }, System.Windows.Threading.DispatcherPriority.Input);
        }

        void CommitText()
        {
            TextBox box = editingText;
            if (box == null) return;
            editingText = null;
            Ink.Children.Remove(box);
            if (string.IsNullOrWhiteSpace(box.Text)) return;

            var label = new TextBlock
            {
                Text = box.Text, FontSize = box.FontSize, FontWeight = box.FontWeight, FontFamily = box.FontFamily,
                Foreground = box.Foreground,
                Effect = new DropShadowEffect { BlurRadius = box.FontSize / 4, ShadowDepth = 0, Opacity = 0.7 }
            };
            Canvas.SetLeft(label, Canvas.GetLeft(box) + 5);
            Canvas.SetTop(label, Canvas.GetTop(box) + 1);
            Ink.Children.Add(label);
            Push(new AddEdit(Ink, label));
        }

        // ================= Annuler / rétablir =================

        void Push(IEdit edit) { undo.Add(edit); redo.Clear(); }

        void Undo_Click(object sender, RoutedEventArgs e) { DoUndo(); }
        void Redo_Click(object sender, RoutedEventArgs e) { DoRedo(); }

        void DoUndo()
        {
            CancelDrawing();
            CommitText();
            if (undo.Count == 0) return;
            IEdit edit = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            edit.Undo();
            redo.Add(edit);
        }

        void DoRedo()
        {
            CancelDrawing();
            if (redo.Count == 0) return;
            IEdit edit = redo[redo.Count - 1];
            redo.RemoveAt(redo.Count - 1);
            edit.Redo();
            undo.Add(edit);
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (Keyboard.FocusedElement is TextBox) return; // annotation ou nom de style
            if (e.Key == Key.Escape && drawing != null) { CancelDrawing(); e.Handled = true; return; }
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

            if (ctrl && e.Key == Key.Z && !shift) { DoUndo(); e.Handled = true; }
            else if (ctrl && (e.Key == Key.Y || (e.Key == Key.Z && shift))) { DoRedo(); e.Handled = true; }
            else if (ctrl && e.Key == Key.C) { Copy_Click(null, null); e.Handled = true; }
            else if (ctrl && e.Key == Key.S) { Save_Click(null, null); e.Handled = true; }
            else if (!ctrl)
            {
                RadioButton tool = null;
                switch (e.Key)
                {
                    case Key.D1: case Key.NumPad1: tool = ToolArrow; break;
                    case Key.D2: case Key.NumPad2: tool = ToolRect; break;
                    case Key.D3: case Key.NumPad3: tool = ToolHighlight; break;
                    case Key.D4: case Key.NumPad4: tool = ToolText; break;
                    case Key.D5: case Key.NumPad5: tool = ToolPixelate; break;
                    case Key.D6: case Key.NumPad6: tool = ToolNumber; break;
                    case Key.D7: case Key.NumPad7: tool = ToolCrop; break;
                    case Key.D8: case Key.NumPad8: case Key.P: tool = ToolPen; break;
                    case Key.D9: case Key.NumPad9: case Key.M: tool = ToolMask; break;
                    case Key.I: tool = ToolPicker; break;
                }
                if (tool != null) { CancelDrawing(); tool.IsChecked = true; e.Handled = true; }
            }
        }

        // ================= Export =================

        // Rend l'image finale (capture + annotations + habillage) en pixels réels.
        BitmapSource Render()
        {
            CancelDrawing();
            CommitText();
            Composition.UpdateLayout();
            double w = Composition.ActualWidth, h = Composition.ActualHeight;
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                var brush = new VisualBrush(Composition)
                {
                    Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top,
                    ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h)
                };
                dc.DrawRectangle(brush, null, new Rect(0, 0, w, h));
            }
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(w), (int)Math.Ceiling(h), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            bmp.Freeze();
            return bmp;
        }

        void Copy_Click(object sender, RoutedEventArgs e)
        {
            try { ImageUtil.CopyToClipboard(Render()); ShowToast("Copiée dans le presse-papiers"); }
            catch (Exception ex) { Log.Error("Copie impossible : " + ex.Message); ShowToast("La copie a échoué"); }
        }

        void Save_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string path = CaptureService.SaveNew(Render(), "_edit");
                ShowToast("Enregistrée : " + System.IO.Path.GetFileName(path));
                App.NotifyCapturesChanged();
            }
            catch (Exception ex) { Log.Error("Enregistrement impossible : " + ex.Message); ShowToast("L'enregistrement a échoué"); }
        }

        void ShowToast(string text)
        {
            ToastText.Text = text;
            var anim = new DoubleAnimationUsingKeyFrames();
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150))));
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1900))));
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(2200))));
            Toast.BeginAnimation(OpacityProperty, anim);
        }
    }
}
