using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using ZoneShot.Core;
using ZoneShot.UI;
using WinForms = System.Windows.Forms;

namespace ZoneShot
{
    public partial class App : Application
    {
        public static KeyboardHook Hook { get; private set; }
        public static CaptureService Capture { get; private set; }
        public static UpdateService Updates { get; private set; }
        System.Windows.Threading.DispatcherTimer updateTimer;

        // Levé sur le fil de l'interface quand la liste des captures change.
        public static event Action CapturesChanged;
        // Levé sur le fil de l'interface quand le raccourci change.
        public static event Action HotkeyChanged;

        static Mutex singleInstance;
        static EventWaitHandle showSignal;
        WinForms.NotifyIcon tray;
        MainWindow main;
        bool trayHintShown;

        protected override void OnStartup(StartupEventArgs e)
        {
            bool isNew;
            singleInstance = new Mutex(true, "ZoneShot_SingleInstance_v2", out isNew);
            if (!isNew)
            {
                // Déjà lancé : on demande à l'instance existante d'afficher sa fenêtre.
                try { EventWaitHandle.OpenExisting("ZoneShot_Show_v2").Set(); } catch { }
                Shutdown();
                return;
            }
            showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "ZoneShot_Show_v2");
            new Thread(() => { while (true) { showSignal.WaitOne(); Dispatcher.InvokeAsync(ShowMain); } }) { IsBackground = true }.Start();

            DispatcherUnhandledException += (s, a) => { Log.Error(a.Exception.ToString()); a.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (s, a) => Log.Error(a.ExceptionObject.ToString());

            base.OnStartup(e);
            Settings.Current = Settings.Load();
            Updates = new UpdateService();

            Capture = new CaptureService();
            Capture.CaptureSaved += OnCaptureSaved;

            Hook = new KeyboardHook
            {
                HotkeyVk = Settings.Current.HotkeyVk,
                HotkeyModifiers = Settings.Current.HotkeyModifiers,
                TextHotkeyVk = Settings.Current.TextHotkeyVk,
                TextHotkeyModifiers = Settings.Current.TextHotkeyModifiers,
                SwallowEscape = () => Capture.IsSelecting
            };
            Hook.HotkeyPressed += () => Dispatcher.InvokeAsync(() => Capture.Start(false));
            Hook.TextHotkeyPressed += () => Dispatcher.InvokeAsync(() => Capture.Start(true));
            Capture.TextCaptured += text => TextToast.ShowOnOwnThread(text);
            Hook.EscapePressed += () => Capture.CancelSelection();
            if (!Hook.Start()) Log.Error("Impossible d'installer l'écoute du clavier.");

            CreateTray();
            updateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(6) };
            updateTimer.Tick += async (s, a) => { if (Settings.Current.AutomaticUpdates) await Updates.CheckAsync(); };
            updateTimer.Start();
            _ = CheckUpdatesAfterStartup();
            string image = e.Args.FirstOrDefault(a => a.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(a));
            if (image != null) OpenEditor(image); // « ZoneShot.exe capture.png » ouvre directement l'éditeur
            else if (!e.Args.Contains("--tray")) ShowMain();
            else tray.ShowBalloonTip(3000, "ZoneShot est prêt", "Appuie sur " + Settings.Current.HotkeyLabel + " pour capturer une zone.", WinForms.ToolTipIcon.Info);
        }

        async System.Threading.Tasks.Task CheckUpdatesAfterStartup()
        {
            await System.Threading.Tasks.Task.Delay(4000);
            if (Settings.Current.AutomaticUpdates) await Updates.CheckAsync();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            updateTimer?.Stop();
            Updates?.Dispose();
            tray?.Dispose();
            Hook?.Dispose();
            base.OnExit(e);
        }

        // Appelé sur le fil de la sélection.
        void OnCaptureSaved(string path, BitmapSource image)
        {
            if (Settings.Current.ShowPreview) PreviewWindow.ShowOnOwnThread(path, image);
            Dispatcher.InvokeAsync(() => CapturesChanged?.Invoke());
        }

        public static void NotifyCapturesChanged() { CapturesChanged?.Invoke(); }

        public static void ApplyHotkey(int vk, int mods)
        {
            Settings.Current.HotkeyVk = vk;
            Settings.Current.HotkeyModifiers = mods;
            Settings.Current.Save();
            Hook.HotkeyVk = vk;
            Hook.HotkeyModifiers = mods;
            ((App)Current).tray.Text = "ZoneShot — " + Settings.Current.HotkeyLabel;
            HotkeyChanged?.Invoke();
        }

        public static void ApplyTextHotkey(int vk, int mods)
        {
            Settings.Current.TextHotkeyVk = vk;
            Settings.Current.TextHotkeyModifiers = mods;
            Settings.Current.Save();
            Hook.TextHotkeyVk = vk;
            Hook.TextHotkeyModifiers = mods;
            HotkeyChanged?.Invoke();
        }

        public static void ShowMain()
        {
            var app = (App)Current;
            if (app.main == null)
            {
                app.main = new MainWindow();
                app.main.Closing += (s, a) =>
                {
                    // Fermer la fenêtre la cache seulement : ZoneShot reste actif pour les captures.
                    a.Cancel = true;
                    app.main.Hide();
                    if (!app.trayHintShown)
                    {
                        app.trayHintShown = true;
                        app.tray.ShowBalloonTip(3000, "ZoneShot reste actif", "Il tourne en arrière-plan. " + Settings.Current.HotkeyLabel + " pour capturer.", WinForms.ToolTipIcon.Info);
                    }
                };
            }
            app.main.Show();
            if (app.main.WindowState == WindowState.Minimized) app.main.WindowState = WindowState.Normal;
            app.main.Activate();
        }

        public static void OpenEditor(string path)
        {
            try
            {
                var editor = new EditorWindow(path);
                editor.Show();
                editor.Activate();
            }
            catch (Exception ex) { Log.Error("Ouverture de l'éditeur impossible : " + ex.Message); }
        }

        public static void OpenCaptureFolder()
        {
            Process.Start("explorer.exe", "\"" + CaptureService.Folder + "\"");
        }

        void CreateTray()
        {
            var menu = new WinForms.ContextMenuStrip { Renderer = new DarkMenuRenderer(), ShowImageMargin = false };
            menu.Items.Add("Capturer une zone", null, (s, a) => Capture.Start(false));
            menu.Items.Add("Copier le texte d'une zone", null, (s, a) => Capture.Start(true));
            menu.Items.Add("Ouvrir ZoneShot", null, (s, a) => ShowMain());
            menu.Items.Add("Ouvrir le dossier des captures", null, (s, a) => OpenCaptureFolder());
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Quitter", null, (s, a) => ExitApp());
            foreach (WinForms.ToolStripItem item in menu.Items) { item.ForeColor = System.Drawing.Color.FromArgb(237, 237, 239); item.Padding = new WinForms.Padding(4, 3, 4, 3); }

            System.Drawing.Icon icon;
            using (var stream = GetResourceStream(new Uri("pack://application:,,,/Assets/ZoneShot.ico")).Stream)
                icon = new System.Drawing.Icon(stream, WinForms.SystemInformation.SmallIconSize);

            tray = new WinForms.NotifyIcon
            {
                Icon = icon,
                Text = "ZoneShot — " + Settings.Current.HotkeyLabel,
                ContextMenuStrip = menu,
                Visible = true
            };
            tray.MouseClick += (s, a) => { if (a.Button == WinForms.MouseButtons.Left) ShowMain(); };
        }

        public static void ExitApp()
        {
            var app = (App)Current;
            app.Shutdown();
        }
    }

    // Menu de l'icône (barre des tâches) en thème sombre.
    class DarkMenuRenderer : WinForms.ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColors()) { RoundedEdges = true; }

        class DarkColors : WinForms.ProfessionalColorTable
        {
            static readonly System.Drawing.Color Bg = System.Drawing.Color.FromArgb(31, 32, 36);
            static readonly System.Drawing.Color Hover = System.Drawing.Color.FromArgb(46, 48, 53);
            public override System.Drawing.Color ToolStripDropDownBackground { get { return Bg; } }
            public override System.Drawing.Color MenuBorder { get { return System.Drawing.Color.FromArgb(52, 54, 60); } }
            public override System.Drawing.Color MenuItemBorder { get { return Hover; } }
            public override System.Drawing.Color MenuItemSelected { get { return Hover; } }
            public override System.Drawing.Color ImageMarginGradientBegin { get { return Bg; } }
            public override System.Drawing.Color ImageMarginGradientMiddle { get { return Bg; } }
            public override System.Drawing.Color ImageMarginGradientEnd { get { return Bg; } }
            public override System.Drawing.Color SeparatorDark { get { return System.Drawing.Color.FromArgb(52, 54, 60); } }
            public override System.Drawing.Color SeparatorLight { get { return Bg; } }
        }
    }
}
