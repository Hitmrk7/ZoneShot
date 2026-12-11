using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ZoneShot.Core
{
    // Dernière sélection seulement, localement. Aucun titre de fenêtre, image,
    // texte saisi ou chemin d'application ; aucun envoi réseau.
    sealed class CaptureDiagnostic
    {
        readonly IntPtr original;
        readonly int started = Environment.TickCount;
        readonly StringBuilder entries = new StringBuilder();
        static readonly object gate = new object();
        static CaptureDiagnostic latest;
        volatile bool sampling;
        internal static string FilePath => Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "ZoneShot", "capture-diagnostic.log");

        public CaptureDiagnostic(IntPtr original)
        {
            this.original = original;
            lock (gate) latest = this;
            entries.AppendLine("ZoneShot " + typeof(CaptureDiagnostic).Assembly.GetName().Version);
            Record("created");
            StartSampler();
        }

        public void Record(string stage)
        {
            if (original == IntPtr.Zero) return; // tests isolés
            IntPtr foreground = Native.GetForegroundWindow();
            Write(stage + " originalForeground=" + (foreground == original)
                + " originalMinimized=" + Native.IsIconic(original)
                + " foreground=0x" + foreground.ToInt64().ToString("X"));
        }

        void Write(string line)
        {
            lock (gate)
            try
            {
                if (latest != this) return;
                entries.AppendLine((Environment.TickCount - started) + "ms " + line);
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, entries.ToString());
            }
            catch { } // le diagnostic ne doit jamais empêcher la capture
        }

        // Relevé fin et passif : premier plan, état physique du bouton gauche et
        // rectangle de la fenêtre d'origine, notés seulement quand ils changent.
        // Aucun message n'est envoyé au jeu (GetForegroundWindow, GetAsyncKeyState,
        // GetWindowRect, IsIconic). Permet de savoir si le premier plan disparaît
        // avant, pendant ou après l'appui, et si le jeu change de taille ou de mode.
        void StartSampler()
        {
            if (original == IntPtr.Zero) return;
            sampling = true;
            var thread = new Thread(() =>
            {
                IntPtr lastForeground = new IntPtr(-1);
                int lastButton = -1, lastIconic = -1;
                Native.RECT lastRect = default(Native.RECT);
                bool haveRect = false;
                int limit = Environment.TickCount + 30000; // sécurité si Complete n'est jamais appelé
                while (sampling && Environment.TickCount - limit < 0)
                {
                    IntPtr foreground = Native.GetForegroundWindow();
                    int button = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0 ? 1 : 0; // VK_LBUTTON
                    int iconic = Native.IsIconic(original) ? 1 : 0;
                    Native.RECT rect;
                    bool gotRect = Native.GetWindowRect(original, out rect);
                    if (foreground != lastForeground)
                        Write("sample foreground=0x" + foreground.ToInt64().ToString("X")
                            + " originalForeground=" + (foreground == original));
                    if (button != lastButton)
                        Write("sample left-button=" + (button == 1 ? "down" : "up"));
                    if (iconic != lastIconic)
                        Write("sample originalMinimized=" + (iconic == 1));
                    if (gotRect && (!haveRect || rect.Left != lastRect.Left || rect.Top != lastRect.Top
                        || rect.Right != lastRect.Right || rect.Bottom != lastRect.Bottom))
                        Write("sample originalRect=" + rect.Left + "," + rect.Top + "," + rect.Right + "," + rect.Bottom);
                    lastForeground = foreground; lastButton = button; lastIconic = iconic;
                    if (gotRect) { lastRect = rect; haveRect = true; }
                    Thread.Sleep(2);
                }
            }) { IsBackground = true, Name = "ZoneShot diagnostic", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        public async void Complete()
        {
            if (original == IntPtr.Zero) return;
            // Observe aussi l'arrivée asynchrone de la miniature, sans bloquer
            // la sélection ni conserver un observateur permanent.
            for (int i = 1; i <= 10; i++)
            {
                await Task.Delay(100).ConfigureAwait(false);
                Record("after-close-" + (i * 100) + "ms");
            }
            sampling = false;
        }
    }
}
