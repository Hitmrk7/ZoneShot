using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using WinForms = System.Windows.Forms;

namespace ZoneShot.Core
{
    // Détection automatique des zones pendant la sélection (comme ShareX / Snipaste).
    //
    // Niveau 1 — les fenêtres : relevées au moment du raccourci, juste après avoir figé l'écran,
    //   avec des appels qui n'envoient aucun message aux autres programmes (pas de blocage possible).
    // Niveau 2 — les zones à l'intérieur (panneaux de Discord, d'un navigateur, de l'explorateur…) :
    //   lues via l'accessibilité Windows (UI Automation) sur des fils d'arrière-plan.
    //   Si un programme ne répond pas, seul ce fil attend : l'écran de sélection n'est jamais bloqué.
    //   Les jeux (et ZoneShot lui-même) sont exclus de cette lecture.
    //
    // Toutes les coordonnées sont en pixels écran.
    sealed class ZoneDetector : IDisposable
    {
        sealed class Win
        {
            public IntPtr Handle;
            public Rectangle Bounds;
            public bool ReadInside;           // lecture UI Automation autorisée pour cette fenêtre
            public int Started;               // 0 = pas encore lancée
            public volatile Rectangle[] Inner; // zones internes (null tant que pas lues)
        }

        // Processus jamais lus par UI Automation (jeux protégés par un anti-triche).
        static readonly HashSet<string> NoInspect = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "League of Legends", "VALORANT-Win64-Shipping"
        };

        const int MinSize = 16;     // une zone plus petite n'est pas proposée
        const int MaxZones = 6000;  // par fenêtre

        readonly List<Win> windows = new List<Win>(); // de la plus haute à la plus basse
        readonly SemaphoreSlim slots = new SemaphoreSlim(3);
        volatile bool disposed;

        // Levé (sur un fil d'arrière-plan) quand de nouvelles zones internes sont connues.
        public event Action ZonesChanged;

        public static ZoneDetector Snapshot()
        {
            var d = new ZoneDetector();
            try { d.ReadWindows(); }
            catch (Exception ex) { Log.Error("Détection des fenêtres : " + ex.Message); }
            return d;
        }

        void ReadWindows()
        {
            uint self = (uint)Environment.ProcessId;
            var cls = new StringBuilder(256);
            Native.EnumWindows((h, _) =>
            {
                if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
                long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64();
                if ((ex & Native.WS_EX_TRANSPARENT) != 0) return true; // calques « traverse-clic »
                int cloaked;
                if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out cloaked, 4) == 0 && cloaked != 0) return true;

                cls.Clear();
                Native.GetClassName(h, cls, cls.Capacity);
                string c = cls.ToString();
                if (c == "Progman" || c == "WorkerW") return true; // le bureau : l'écran entier fait l'affaire

                Native.RECT r;
                if (Native.DwmGetWindowAttribute(h, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out r, 16) != 0 &&
                    !Native.GetWindowRect(h, out r)) return true;
                var b = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                if (b.Width < MinSize || b.Height < MinSize) return true;

                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                windows.Add(new Win { Handle = h, Bounds = b, ReadInside = pid != self && !IsGame(h, pid, b) });
                return true;
            }, IntPtr.Zero);
        }

        // Jeu connu, ou fenêtre plein écran sans bordure (souvent un jeu) : pas de lecture interne.
        static bool IsGame(IntPtr h, uint pid, Rectangle b)
        {
            try
            {
                // Lit le nom depuis la liste des processus du système, sans ouvrir le processus.
                if (NoInspect.Contains(Process.GetProcessById((int)pid).ProcessName)) return true;
            }
            catch { return true; }
            const long WS_CAPTION = 0x00C00000;
            long style = Native.GetWindowLongPtr(h, -16).ToInt64(); // GWL_STYLE
            return (style & WS_CAPTION) == 0 && b == WinForms.Screen.FromRectangle(b).Bounds;
        }

        // Lance la lecture des zones internes des fenêtres sous ce point (et de la fenêtre active).
        public void Prefetch(Point screen)
        {
            Win w = WindowAt(screen);
            if (w != null) StartRead(w);
            IntPtr fg = Native.GetForegroundWindow();
            foreach (Win x in windows) if (x.Handle == fg) StartRead(x);
        }

        Win WindowAt(Point p)
        {
            foreach (Win w in windows) if (w.Bounds.Contains(p)) return w;
            return null;
        }

        void StartRead(Win w)
        {
            if (!w.ReadInside || Interlocked.Exchange(ref w.Started, 1) != 0) return;
            var t = new Thread(() => ReadInside(w)) { IsBackground = true, Name = "ZoneShot zones" };
            t.SetApartmentState(ApartmentState.MTA); // recommandé pour un client UI Automation
            t.Start();
        }

        void ReadInside(Win w)
        {
            slots.Wait();
            try
            {
                if (disposed) return;
                Rectangle[] found = Read(w);
                if (disposed) return;
                w.Inner = found;
                ZonesChanged?.Invoke();
                // Chrome / Electron (Discord…) ne construisent leur arbre qu'à la première demande :
                // le premier passage ne voit presque rien, on relit un peu plus tard.
                for (int i = 0; i < 2 && found.Length < 50; i++)
                {
                    Thread.Sleep(300);
                    if (disposed) return;
                    Rectangle[] again = Read(w);
                    if (disposed) return;
                    if (again.Length <= found.Length) continue;
                    found = again;
                    w.Inner = found;
                    ZonesChanged?.Invoke();
                }
            }
            catch (Exception ex) { if (!disposed) Log.Error("Zones internes : " + ex.Message); }
            finally { slots.Release(); }
        }

        static Rectangle[] Read(Win w)
        {
            var list = new List<Rectangle>();
            // Tout l'arbre (vue « contrôles ») en un seul appel, avec le rectangle de chaque élément.
            var cache = new CacheRequest
            {
                AutomationElementMode = AutomationElementMode.None,
                TreeFilter = Automation.ControlViewCondition,
                TreeScope = TreeScope.Element | TreeScope.Descendants
            };
            cache.Add(AutomationElement.BoundingRectangleProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            // La racine doit être un élément « vivant » : on l'obtient avant de lire le cache.
            AutomationElement root = AutomationElement.FromHandle(w.Handle).GetUpdatedCache(cache);
            Walk(root, w.Bounds, w.Bounds, list);
            return list.ToArray();
        }

        // Parcourt l'arbre en rognant chaque zone par ses parents : un élément défilé hors
        // de sa zone de défilement (caché sous un en-tête, par exemple) est rogné ou écarté.
        static void Walk(AutomationElement parent, Rectangle clip, Rectangle window, List<Rectangle> list)
        {
            foreach (AutomationElement e in parent.CachedChildren)
            {
                if (list.Count >= MaxZones) return;
                if ((bool)e.GetCachedPropertyValue(AutomationElement.IsOffscreenProperty)) continue;
                System.Windows.Rect r = (System.Windows.Rect)e.GetCachedPropertyValue(AutomationElement.BoundingRectangleProperty);
                Rectangle childClip = clip;
                if (!r.IsEmpty && !double.IsInfinity(r.Width) && !double.IsNaN(r.Width) && r.Width >= 1 && r.Height >= 1)
                {
                    var b = Rectangle.FromLTRB((int)Math.Round(r.Left), (int)Math.Round(r.Top), (int)Math.Round(r.Right), (int)Math.Round(r.Bottom));
                    b.Intersect(clip);
                    if (b.IsEmpty) continue; // entièrement hors de vue : ses enfants aussi
                    childClip = b;
                    if (b.Width >= MinSize && b.Height >= MinSize && b != window) list.Add(b);
                }
                // Élément sans taille (simple regroupement) : on descend sans rogner davantage.
                Walk(e, childClip, window, list);
            }
        }

        // Zones proposées sous ce point, de la plus petite à la plus grande.
        // La dernière est toujours l'écran (moniteur) sous la souris.
        public List<Rectangle> ZonesAt(Point screen)
        {
            var result = new List<Rectangle>();
            Rectangle monitor = WinForms.Screen.FromPoint(screen).Bounds;
            Win w = WindowAt(screen);
            if (w != null)
            {
                Rectangle[] inner = w.Inner;
                if (inner != null)
                    foreach (Rectangle r in inner)
                        if (r.Contains(screen) && !result.Contains(r)) result.Add(r);
                result.Sort((a, b) => ((long)a.Width * a.Height).CompareTo((long)b.Width * b.Height));
                if (!result.Contains(w.Bounds)) result.Add(w.Bounds);
            }
            if (!result.Contains(monitor)) result.Add(monitor);
            return result;
        }

        public void Dispose() { disposed = true; }
    }
}
