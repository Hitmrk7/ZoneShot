using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZoneShot.Core;

namespace ZoneShot.UI
{
    public class CaptureItem
    {
        public string Path { get; set; }
        public DateTime Date { get; set; }
        public string DateLabel { get; set; }
        public string TimeLabel { get; set; }
        public string SizeLabel { get; set; }
        public BitmapSource Thumb { get; set; }
    }

    // Captures d'un même jour.
    public class CaptureGroup
    {
        public string Title { get; set; }
        public string CountLabel { get; set; }
        public List<CaptureItem> Items { get; set; }
    }

    public partial class MainWindow : Window
    {
        List<CaptureItem> allCaptures = new List<CaptureItem>();
        bool loadingSettings;
        bool recordingHotkey;
        bool recordingText; // true : on enregistre le raccourci « Copier le texte »
        System.Windows.Threading.DispatcherTimer captureTimer;

        public MainWindow()
        {
            InitializeComponent();
            SourceInitialized += (s, e) => WindowEffects.ApplyMica(this);
            Resources["TileWidth"] = 232.0;
            Resources["TileHeight"] = 146.0;
            Loaded += (s, e) => { LoadSettingsIntoUi(); LoadCaptures(); };
            CaptureScroll.SizeChanged += (s, e) => LayoutTiles();
            SizeChanged += (s, e) => SidebarHotkey.Visibility = ActualWidth < 1100 ? Visibility.Collapsed : Visibility.Visible;
            CaptureScroll.ScrollChanged += (s, e) => { if (e.ViewportWidthChange != 0) LayoutTiles(); };
            App.CapturesChanged += LoadCaptures;
            App.HotkeyChanged += RefreshHotkeyLabels;
            IsVisibleChanged += (s, e) => { if (IsVisible) { captureTimer?.Stop(); LoadCaptures(); } };

            string version = typeof(MainWindow).Assembly.GetName().Version.ToString(3);
            VersionText.Text = "Version " + version;
            AboutText.Text = "Version " + version;
            if (App.Updates != null) App.Updates.Changed += RefreshUpdateState;
            Closed += (s, e) => { if (App.Updates != null) App.Updates.Changed -= RefreshUpdateState; };
        }

        // ================= Navigation =================

        void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (PageCaptures == null) return;
            PageCaptures.Visibility = NavCaptures.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageHotkeys.Visibility = NavHotkeys.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageAppearance.Visibility = NavAppearance.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageSettings.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            if (NavHotkeys.IsChecked != true) StopRecording();
        }

        void Capture_Click(object sender, RoutedEventArgs e)
        {
            StartDelayedCapture(0);
        }

        void CaptureDelayMenu_Click(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            button.ContextMenu.PlacementTarget = button;
            button.ContextMenu.IsOpen = true;
        }

        void CaptureDelayed_Click(object sender, RoutedEventArgs e)
        { StartDelayedCapture(int.Parse((string)((MenuItem)sender).Tag)); }

        void StartDelayedCapture(int seconds)
        {
            captureTimer?.Stop();
            // On cache la fenêtre pour qu'elle n'apparaisse pas sur la capture.
            Hide();
            captureTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(250, seconds * 1000)) };
            captureTimer.Tick += (s, a) => { captureTimer.Stop(); App.Capture.Start(); };
            captureTimer.Start();
        }

        void OpenFolder_Click(object sender, RoutedEventArgs e) { App.OpenCaptureFolder(); }

        // ================= Captures =================

        async void LoadCaptures()
        {
            if (!IsLoaded) return;
            string folder = CaptureService.Folder;
            string[] folders = CaptureService.GalleryFolders.ToArray();
            List<CaptureItem> items = await Task.Run(() => folders.SelectMany(ReadCaptures)
                .OrderByDescending(c => c.Date).Take(300).ToList());
            allCaptures = items;
            ApplyFilter();
            string shortFolder = folder.Replace(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "~");
            CaptureCount.Text = (items.Count == 0 ? "Aucune capture" : items.Count + (items.Count > 1 ? " captures" : " capture")) + ". Enregistrement : " + shortFolder;
        }

        static List<CaptureItem> ReadCaptures(string folder)
        {
            var list = new List<CaptureItem>();
            if (!Directory.Exists(folder)) return list;
            FileInfo[] files;
            try { files = new DirectoryInfo(folder).GetFiles("*.png").OrderByDescending(f => f.LastWriteTime).Take(300).ToArray(); }
            catch (IOException) { return list; }
            catch (UnauthorizedAccessException) { return list; }
            foreach (var f in files)
            {
                try
                {
                    var item = new CaptureItem
                    {
                        Path = f.FullName, Date = f.LastWriteTime, DateLabel = FormatDate(f.LastWriteTime),
                        TimeLabel = f.LastWriteTime.ToString("HH:mm", CultureInfo.InvariantCulture)
                    };
                    using (var fs = File.OpenRead(f.FullName))
                    {
                        var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                        item.SizeLabel = dec.Frames[0].PixelWidth + " × " + dec.Frames[0].PixelHeight;
                    }
                    item.Thumb = ImageUtil.Load(f.FullName, 460);
                    list.Add(item);
                }
                catch { }
            }
            return list;
        }

        static string FormatDate(DateTime d)
        {
            var fr = new CultureInfo("fr-FR");
            if (d.Date == DateTime.Today) return "Aujourd'hui, " + d.ToString("HH:mm", fr);
            if (d.Date == DateTime.Today.AddDays(-1)) return "Hier, " + d.ToString("HH:mm", fr);
            if (d.Year == DateTime.Today.Year) return d.ToString("d MMM, HH:mm", fr);
            return d.ToString("d MMM yyyy", fr);
        }

        void Search_Changed(object sender, TextChangedEventArgs e)
        {
            SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            ApplyFilter();
        }

        void ApplyFilter()
        {
            string q = SearchBox.Text.Trim().ToLowerInvariant();
            var shown = string.IsNullOrEmpty(q)
                ? allCaptures
                : allCaptures.Where(c => c.DateLabel.ToLowerInvariant().Contains(q) || System.IO.Path.GetFileName(c.Path).ToLowerInvariant().Contains(q)).ToList();
            CaptureList.ItemsSource = shown
                .GroupBy(c => c.Date.Date)
                .Select(g => new CaptureGroup { Title = DayTitle(g.Key), CountLabel = g.Count().ToString(), Items = g.ToList() })
                .ToList();

            bool empty = shown.Count == 0;
            EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            CaptureScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            if (empty && allCaptures.Count > 0)
            {
                EmptyFrame.Visibility = Visibility.Collapsed;
                EmptyTitle.Text = "Aucune capture pour « " + SearchBox.Text.Trim() + " »";
                EmptyText.Text = "Cherche un jour, comme « hier », « 25 nov. » ou « aujourd'hui ».";
            }
            else
            {
                EmptyFrame.Visibility = Visibility.Visible;
                KeyCaps.Fill(EmptyKeys, Settings.Current.HotkeyLabel, 13);
                EmptyTitle.Text = "Tout commence par une zone";
                EmptyText.Text = "Sélectionne une zone de l’écran, même en jeu. Tes captures apparaîtront ici.";
            }
        }

        // Les vignettes remplissent toute la largeur : autant de colonnes que possible (220 px minimum).
        void LayoutTiles()
        {
            const double gap = 20, min = 220;
            double width = CaptureScroll.ViewportWidth > 0 ? CaptureScroll.ViewportWidth : CaptureScroll.ActualWidth - 10;
            double avail = width - 6 - 1; // marge gauche (place des équerres) + arrondi
            if (avail <= min) return;
            int cols = Math.Max(1, (int)(avail / (min + gap)));
            double w = Math.Floor(avail / cols - gap); // chaque vignette a sa marge droite
            Resources["TileWidth"] = w;
            Resources["TileHeight"] = Math.Round(w * 0.62);
        }

        static string DayTitle(DateTime day)
        {
            var fr = new CultureInfo("fr-FR");
            if (day == DateTime.Today) return "Aujourd'hui";
            if (day == DateTime.Today.AddDays(-1)) return "Hier";
            string s = day.ToString(day.Year == DateTime.Today.Year ? "dddd d MMMM" : "d MMMM yyyy", fr);
            return char.ToUpper(s[0], fr) + s.Substring(1);
        }

        static bool FromButton(object source)
        {
            for (var d = source as DependencyObject; d != null; d = VisualTreeHelper.GetParent(d))
                if (d is Button) return true;
            return false;
        }

        void Card_Click(object sender, MouseButtonEventArgs e)
        {
            if (FromButton(e.OriginalSource)) return;
            var item = (CaptureItem)((FrameworkElement)sender).Tag;
            App.OpenEditor(item.Path);
        }

        void CardCopy_Click(object sender, RoutedEventArgs e)
        {
            var item = (CaptureItem)((FrameworkElement)sender).Tag;
            try { ImageUtil.CopyToClipboard(ImageUtil.Load(item.Path)); }
            catch (Exception ex) { Log.Error("Copie impossible : " + ex.Message); }
        }

        void CardShow_Click(object sender, RoutedEventArgs e)
        {
            var item = (CaptureItem)((FrameworkElement)sender).Tag;
            Process.Start("explorer.exe", "/select,\"" + item.Path + "\"");
        }

        void CardDelete_Click(object sender, RoutedEventArgs e)
        {
            var item = (CaptureItem)((FrameworkElement)sender).Tag;
            if (Native.SendToRecycleBin(item.Path)) LoadCaptures();
        }

        // ================= Raccourcis =================

        void RefreshHotkeyLabels()
        {
            string label = Settings.Current.HotkeyLabel;
            SidebarHotkey.Text = label.Replace(" + ", " ");
            KeyCaps.Fill(HotkeyKeys, label);
            KeyCaps.Fill(TextHotkeyKeys, Settings.Current.TextHotkeyLabel);
            bool rec = recordingHotkey && !recordingText, recText = recordingHotkey && recordingText;
            HotkeyKeys.Visibility = rec ? Visibility.Collapsed : Visibility.Visible;
            HotkeyText.Visibility = rec ? Visibility.Visible : Visibility.Collapsed;
            TextHotkeyKeys.Visibility = recText ? Visibility.Collapsed : Visibility.Visible;
            TextHotkeyText.Visibility = recText ? Visibility.Visible : Visibility.Collapsed;
            if (EmptyState.Visibility == Visibility.Visible) ApplyFilter();
        }

        void Hotkey_Click(object sender, RoutedEventArgs e) { StartRecording(false); }
        void TextHotkey_Click(object sender, RoutedEventArgs e) { StartRecording(true); }

        void StartRecording(bool text)
        {
            if (recordingHotkey) { bool same = recordingText == text; StopRecording(); if (same) return; }
            recordingHotkey = true;
            recordingText = text;
            HotkeyError.Visibility = Visibility.Collapsed;
            (text ? TextHotkeyText : HotkeyText).Text = "Appuie sur une combinaison…";
            (text ? TextHotkeyButton : HotkeyButton).BorderBrush = (Brush)FindResource("AccentBrush");
            RefreshHotkeyLabels();
            App.Hook.RecordNext((vk, mods) => Dispatcher.InvokeAsync(() => OnHotkeyRecorded(vk, mods)));
        }

        void OnHotkeyRecorded(int vk, int mods)
        {
            if (!recordingHotkey) return;
            if (vk == Native.VK_ESCAPE && mods == 0) { StopRecording(); return; }
            if (mods == 0 && !Settings.CanBeUsedAlone(vk))
            {
                HotkeyError.Text = "« " + Settings.KeyName(vk) + " » seule risque de gêner ton jeu : ajoute Ctrl, Maj ou Alt.";
                HotkeyError.Visibility = Visibility.Visible;
                App.Hook.RecordNext((v, m) => Dispatcher.InvokeAsync(() => OnHotkeyRecorded(v, m)));
                return;
            }
            bool clash = recordingText ? (vk == Settings.Current.HotkeyVk && mods == Settings.Current.HotkeyModifiers)
                                       : (vk == Settings.Current.TextHotkeyVk && mods == Settings.Current.TextHotkeyModifiers);
            if (clash)
            {
                HotkeyError.Text = Settings.FormatHotkey(vk, mods) + " est déjà utilisé par l'autre raccourci.";
                HotkeyError.Visibility = Visibility.Visible;
                App.Hook.RecordNext((v, m) => Dispatcher.InvokeAsync(() => OnHotkeyRecorded(v, m)));
                return;
            }
            if (recordingText) App.ApplyTextHotkey(vk, mods); else App.ApplyHotkey(vk, mods);
            StopRecording();
        }

        void StopRecording()
        {
            if (!recordingHotkey) return;
            recordingHotkey = false;
            App.Hook.CancelRecord();
            HotkeyButton.ClearValue(BorderBrushProperty);
            TextHotkeyButton.ClearValue(BorderBrushProperty);
            RefreshHotkeyLabels();
        }

        // ================= Apparence =================

        void LoadSettingsIntoUi()
        {
            loadingSettings = true;
            var s = Settings.Current;
            RefreshHotkeyLabels();

            BeautifyDefault.IsChecked = s.BeautifyByDefault;
            PaddingSlider.Value = s.Padding;
            RadiusSlider.Value = s.Radius;
            ShadowSlider.Value = s.Shadow;
            Beautify.BuildSwatches(AppearanceSwatches, s.BackgroundIndex, i => { Settings.Current.BackgroundIndex = i; Settings.Current.Save(); UpdateAppearancePreview(); });

            FolderText.Text = CaptureService.Folder;
            ShowPreviewToggle.IsChecked = s.ShowPreview;
            PreviewSecondsSlider.Value = s.PreviewSeconds;
            PreviewDurationCard.Opacity = s.ShowPreview ? 1 : 0.5;
            loadingSettings = false;
            UpdateAppearancePreview();
            PreviewSecondsText.Text = s.PreviewSeconds + " s";
            try { StartupToggle.IsChecked = StartupService.IsEnabled; }
            catch { StartupToggle.IsChecked = false; }
            StartupToggle.IsEnabled = StartupService.IsInstalled;
            StartupDescription.Text = StartupService.IsInstalled
                ? "Prêt à capturer, sans ouvrir la fenêtre principale."
                : "Disponible après installation avec ZoneShot Setup.";
            AutoUpdateToggle.IsChecked = s.AutomaticUpdates;
            RefreshUpdateState();
        }

        void Startup_Click(object sender, RoutedEventArgs e)
        {
            try { StartupService.SetEnabled(StartupToggle.IsChecked == true); StartupDescription.Text = "Prêt à capturer, sans ouvrir la fenêtre principale."; }
            catch (Exception ex)
            {
                StartupToggle.IsChecked = !StartupToggle.IsChecked;
                StartupDescription.Text = "Le lancement automatique n’a pas pu être modifié.";
                Log.Error(ex.Message);
            }
        }

        void AutomaticUpdates_Click(object sender, RoutedEventArgs e)
        {
            Settings.Current.AutomaticUpdates = AutoUpdateToggle.IsChecked == true;
            Settings.Current.Save();
            if (Settings.Current.AutomaticUpdates && App.Updates != null) _ = App.Updates.CheckAsync();
        }

        void RefreshUpdateState()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(RefreshUpdateState); return; }
            var updates = App.Updates;
            UpdateStatus.Text = updates?.Status ?? "Disponible dans la version installée.";
            CheckUpdateButton.IsEnabled = updates?.CanCheck == true && !updates.IsBusy;
            RestartUpdateButton.Visibility = updates?.IsReady == true ? Visibility.Visible : Visibility.Collapsed;
        }

        async void CheckUpdates_Click(object sender, RoutedEventArgs e)
        { if (App.Updates != null) await App.Updates.CheckAsync(); }

        void RestartUpdate_Click(object sender, RoutedEventArgs e)
        { App.Updates?.RestartToUpdate(); }

        void Appearance_Changed(object sender, RoutedEventArgs e)
        {
            if (loadingSettings) return;
            Settings.Current.BeautifyByDefault = BeautifyDefault.IsChecked == true;
            Settings.Current.Save();
        }

        void AppearanceSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (loadingSettings || PreviewFrame == null) return;
            Settings.Current.Padding = (int)PaddingSlider.Value;
            Settings.Current.Radius = (int)RadiusSlider.Value;
            Settings.Current.Shadow = (int)ShadowSlider.Value;
            Settings.Current.Save();
            UpdateAppearancePreview();
        }

        void UpdateAppearancePreview()
        {
            var s = Settings.Current;
            PaddingValue.Text = s.Padding + " px";
            RadiusValue.Text = s.Radius + " px";
            ShadowValue.Text = s.Shadow + " %";
            PreviewFrame.Background = Beautify.MakeBrush(s.BackgroundIndex);
            PreviewFrame.Padding = new Thickness(s.Padding);
            PreviewImage.CornerRadius = new CornerRadius(s.Radius);
            PreviewShadow.CornerRadius = new CornerRadius(s.Radius);
            PreviewShadow.Visibility = s.Shadow > 0 ? Visibility.Visible : Visibility.Hidden;
            PreviewShadowEffect.BlurRadius = s.Shadow * 0.8;
            PreviewShadowEffect.ShadowDepth = s.Shadow * 0.12;
            PreviewShadowEffect.Opacity = 0.2 + s.Shadow / 250.0;
        }

        // ================= Réglages =================

        void ChangeFolder_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Dossier des captures", InitialDirectory = CaptureService.Folder };
            if (dlg.ShowDialog(this) != true) return;
            if (!CaptureService.IsWritable(dlg.FolderName))
            {
                FolderError.Text = "ZoneShot ne peut pas écrire dans ce dossier. Choisis-en un autre, ou autorise ZoneShot dans la protection contre les ransomwares de Windows.";
                FolderError.Visibility = Visibility.Visible;
                return;
            }
            FolderError.Visibility = Visibility.Collapsed;
            Settings.Current.CaptureFolder = dlg.FolderName;
            Settings.Current.Save();
            FolderText.Text = CaptureService.Folder;
            LoadCaptures();
        }

        void ShowPreview_Click(object sender, RoutedEventArgs e)
        {
            Settings.Current.ShowPreview = ShowPreviewToggle.IsChecked == true;
            Settings.Current.Save();
            PreviewDurationCard.Opacity = Settings.Current.ShowPreview ? 1 : 0.5;
        }

        void PreviewSeconds_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (PreviewSecondsText == null) return;
            PreviewSecondsText.Text = (int)PreviewSecondsSlider.Value + " s";
            if (loadingSettings) return;
            Settings.Current.PreviewSeconds = (int)PreviewSecondsSlider.Value;
            Settings.Current.Save();
        }
    }
}
