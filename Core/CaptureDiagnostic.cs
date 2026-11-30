using System;
using System.IO;
using System.Text;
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
        internal static string FilePath => Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "ZoneShot", "capture-diagnostic.log");

        public CaptureDiagnostic(IntPtr original)
        {
            this.original = original;
            lock (gate) latest = this;
            entries.AppendLine("ZoneShot " + typeof(CaptureDiagnostic).Assembly.GetName().Version);
            Record("created");
        }

        public void Record(string stage)
        {
            if (original == IntPtr.Zero) return; // tests isolés
            lock (gate)
            try
            {
                if (latest != this) return;
                IntPtr foreground = Native.GetForegroundWindow();
                entries.AppendLine((Environment.TickCount - started) + "ms " + stage
                    + " originalForeground=" + (foreground == original)
                    + " originalMinimized=" + Native.IsIconic(original)
                    + " foreground=0x" + foreground.ToInt64().ToString("X"));
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, entries.ToString());
            }
            catch { } // le diagnostic ne doit jamais empêcher la capture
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
        }
    }
}
