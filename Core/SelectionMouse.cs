using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ZoneShot.Core
{
    // Suit la souris pendant la sélection. Certains jeux (Monster Hunter Wilds…) gardent le
    // premier plan et remettent sans cesse le curseur au centre de l'écran : la sélection ne
    // recevait alors plus que cette position figée. Le hook bas niveau reçoit pourtant chaque
    // mouvement réel (position demandée = position actuelle + déplacement), même quand le jeu
    // bloque le curseur. Si le curseur ne suit plus ces mouvements, on passe en « curseur
    // virtuel » : la sélection dessine son propre curseur et les messages souris sont avalés
    // jusqu'à la fin de la sélection. Limite connue : avaler dans un hook bas niveau ne bloque
    // PAS l'entrée brute (WM_INPUT) ; un jeu qui la lit (caméra de MH Wilds) continue de
    // bouger derrière l'image figée. Prendre le focus a été essayé sans succès (abandonné).
    // Sans blocage, rien ne change : la souris passe normalement.
    internal sealed class SelectionMouse : IDisposable
    {
        public event Action Locked;                         // passage en curseur virtuel
        public event Action<Point> Moved;                   // coordonnées écran (curseur virtuel)
        public event Action<MouseButtons, bool, Point> Button; // bouton, appuyé, position écran
        public event Action<int, Point> Wheel;              // delta, position écran

        // Mis à jour par la sélection sur son fil : si elle ne répond plus, on rend la souris.
        public volatile int Alive = Environment.TickCount;

        readonly CursorTracker tracker;
        Thread thread;
        uint threadId;
        IntPtr hook;
        Native.LowLevelKeyboardProc proc; // même signature que le hook souris ; gardé contre le GC
        bool leftEaten, rightEaten;
        long latest;
        int pending;
        readonly Control target;

        public SelectionMouse(Control target, Point start, Rectangle[] screens)
        {
            this.target = target;
            tracker = new CursorTracker(start, screens);
        }

        public void Start()
        {
            var ready = new ManualResetEventSlim();
            thread = new Thread(() =>
            {
                threadId = Native.GetCurrentThreadId();
                proc = Callback;
                hook = Native.SetWindowsHookEx(WH_MOUSE_LL, proc, Native.GetModuleHandle(null), 0);
                ready.Set();
                Native.MSG msg;
                while (Native.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }
                if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
            }) { IsBackground = true, Name = "ZoneShot souris" };
            thread.Start();
            ready.Wait(2000);
            if (hook == IntPtr.Zero) Log.Error("Suivi de la souris indisponible pendant la sélection.");
        }

        IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                var s = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                // La sélection ne répond plus : ne jamais garder la souris prisonnière.
                bool responsive = unchecked(Environment.TickCount - Alive) < 1000;
                switch (wParam.ToInt32())
                {
                    case WM_MOUSEMOVE:
                        // Jeu qui confine la souris à sa fenêtre (LoL) : on la libère tout de suite,
                        // sinon le passage vers l'autre écran ressemblerait à un blocage.
                        if (!tracker.Locked && Native.GetClipCursor(out Native.RECT clip)
                            && !Rectangle.FromLTRB(clip.Left, clip.Top, clip.Right, clip.Bottom).Contains(s.X, s.Y))
                            Native.ClipCursor(IntPtr.Zero);
                        GetCursorPos(out POINT cur);
                        bool was = tracker.Locked;
                        tracker.Move(new Point(s.X, s.Y), new Point(cur.X, cur.Y), (int)s.Time);
                        if (!tracker.Locked) break;
                        if (!was) Post(() => Locked?.Invoke());
                        PostMove(tracker.Position);
                        if (responsive) return new IntPtr(1);
                        break;
                    case WM_LBUTTONDOWN:
                        if (tracker.Locked && responsive) { leftEaten = true; PostButton(MouseButtons.Left, true); return new IntPtr(1); }
                        break;
                    case WM_LBUTTONUP:
                        if (leftEaten) { leftEaten = false; PostButton(MouseButtons.Left, false); return new IntPtr(1); }
                        break;
                    case WM_RBUTTONDOWN:
                        if (tracker.Locked && responsive) { rightEaten = true; PostButton(MouseButtons.Right, true); return new IntPtr(1); }
                        break;
                    case WM_RBUTTONUP:
                        if (rightEaten) { rightEaten = false; PostButton(MouseButtons.Right, false); return new IntPtr(1); }
                        break;
                    case WM_MOUSEWHEEL:
                        if (tracker.Locked && responsive)
                        {
                            int delta = (short)((s.MouseData >> 16) & 0xffff);
                            Point at = tracker.Position;
                            Post(() => Wheel?.Invoke(delta, at));
                            return new IntPtr(1);
                        }
                        break;
                }
            }
            return Native.CallNextHookEx(hook, nCode, wParam, lParam);
        }

        // Souris à 1000 Hz : on ne garde que la dernière position en attente.
        void PostMove(Point p)
        {
            Interlocked.Exchange(ref latest, ((long)p.X << 32) | (uint)p.Y);
            if (Interlocked.CompareExchange(ref pending, 1, 0) != 0) return;
            Post(() =>
            {
                Volatile.Write(ref pending, 0);
                long v = Interlocked.Read(ref latest);
                Moved?.Invoke(new Point((int)(v >> 32), (int)v));
            });
        }

        void PostButton(MouseButtons b, bool down)
        {
            Point at = tracker.Position;
            Post(() => Button?.Invoke(b, down, at));
        }

        void Post(Action a)
        {
            try { if (target.IsHandleCreated) target.BeginInvoke(a); } catch { }
        }

        public void Dispose()
        {
            if (threadId != 0) Native.PostThreadMessage(threadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            threadId = 0;
        }

        // Curseur transparent : en mode virtuel, le vrai curseur (figé au centre par le jeu)
        // ne doit pas rester visible par-dessus la sélection.
        public static Cursor CreateBlankCursor()
        {
            var and = new byte[32 * 4];
            for (int i = 0; i < and.Length; i++) and[i] = 0xFF;
            var xor = new byte[32 * 4];
            IntPtr h = CreateCursor(Native.GetModuleHandle(null), 0, 0, 32, 32, and, xor);
            return h == IntPtr.Zero ? Cursors.Cross : new Cursor(h);
        }

        const int WH_MOUSE_LL = 14;
        const int WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202,
                  WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205, WM_MOUSEWHEEL = 0x020A;

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        struct MSLLHOOKSTRUCT { public int X, Y; public uint MouseData, Flags, Time; public IntPtr Extra; }

        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern IntPtr CreateCursor(IntPtr inst, int xHot, int yHot, int w, int h, byte[] and, byte[] xor);
    }

    // Logique pure du suivi (testée dans tests/Program.cs).
    internal sealed class CursorTracker
    {
        readonly Rectangle[] screens;
        Point position;
        Point? expected;
        readonly System.Collections.Generic.Queue<int> misses = new System.Collections.Generic.Queue<int>();

        // Blocage : le curseur n'arrive pas là où il devait au moins MissesToLock fois en
        // WindowMs. Pas « à la suite » : une souris à 1000 Hz envoie plusieurs mouvements entre
        // deux remises au centre par le jeu (une par image), et ceux-là suivent normalement.
        internal const int MissesToLock = 5, WindowMs = 1000;

        public bool Locked { get; private set; }
        public Point Position => position;

        public CursorTracker(Point start, Rectangle[] screens)
        {
            this.screens = screens;
            position = start;
        }

        // pt : position annoncée par le hook (actuelle + déplacement, non bloquée par le jeu).
        // cursor : position réelle du curseur au moment du mouvement.
        // time : horodatage de l'événement en millisecondes.
        public void Move(Point pt, Point cursor, int time)
        {
            if (!Locked && expected.HasValue)
            {
                Point e = expected.Value;
                bool missed = Math.Abs(cursor.X - e.X) > 2 || Math.Abs(cursor.Y - e.Y) > 2;
                // Pousser la souris contre le bord de l'écran n'est pas un blocage.
                if (missed && OnScreen(e))
                {
                    misses.Enqueue(time);
                    while (misses.Count > 0 && unchecked(time - misses.Peek()) > WindowMs) misses.Dequeue();
                    if (misses.Count >= MissesToLock) Locked = true;
                }
            }
            position = Clamp(new Point(position.X + pt.X - cursor.X, position.Y + pt.Y - cursor.Y));
            expected = pt;
        }

        bool OnScreen(Point p)
        {
            foreach (Rectangle r in screens) if (r.Contains(p)) return true;
            return false;
        }

        Point Clamp(Point p)
        {
            if (screens.Length == 0 || OnScreen(p)) return p;
            Point best = p;
            long bestDist = long.MaxValue;
            foreach (Rectangle r in screens)
            {
                var c = new Point(Math.Max(r.Left, Math.Min(r.Right - 1, p.X)), Math.Max(r.Top, Math.Min(r.Bottom - 1, p.Y)));
                long d = (long)(c.X - p.X) * (c.X - p.X) + (long)(c.Y - p.Y) * (c.Y - p.Y);
                if (d < bestDist) { bestDist = d; best = c; }
            }
            return best;
        }
    }
}
