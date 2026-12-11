using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace ZoneShot.Core
{
    // Écran de sélection affiché sur l'image figée (WinForms, sur son propre fil).
    // Au survol, il propose la fenêtre ou la zone sous la souris (ZoneDetector).
    // Il ne prend jamais le focus (le jeu reste la fenêtre active, comme avec un overlay)
    // et reste au-dessus de tout jusqu'à ce que l'utilisateur ait choisi sa zone.
    class OverlayForm : Form
    {
        readonly Bitmap shot, dimmed;
        readonly IntPtr previousWindow;
        readonly System.Windows.Forms.Timer guard;
        readonly ZoneDetector zones;
        readonly Point origin;
        readonly bool textMode;  // « Copier le texte d'une zone »   // coin haut-gauche du bureau virtuel (écran → client)
        readonly CaptureDiagnostic diagnostic;
        Point start;
        Rectangle selection;

        // Curseur virtuel : quand le jeu bloque le vrai curseur (voir SelectionMouse).
        SelectionMouse mouse;
        bool virtualCursor;
        Point cursorScreen;
        Cursor blankCursor;

        // Position de la souris en coordonnées écran (virtuelle si le jeu bloque le curseur).
        Point CursorScreen { get { return virtualCursor ? cursorScreen : Cursor.Position; } }
        bool pressed, dragging, closing;

        // Détection automatique : zones sous la souris (petite → grande) et celle proposée.
        List<Rectangle> candidates;
        int level;               // molette : 0 = la plus petite zone
        Rectangle hover;         // en coordonnées client

        // Pixels de l'image figée, pour écarter les zones vides (fond uni, rien dedans).
        readonly int[] pixels;
        readonly Dictionary<Rectangle, bool> blankCache = new Dictionary<Rectangle, bool>();

        // Zone choisie (null si annulé).
        public Bitmap Result { get; private set; }

        // Mode texte : la zone est « scannée » à l'écran pendant que l'OCR tourne en arrière-plan,
        // puis une pastille « Texte copié » s'affiche avant de fermer.
        public string OcrText { get; private set; } // "" = aucun texte, null = erreur
        public bool OcrFinished { get { return ocrDone; } }
        Timer scanTimer;
        bool scanning, ocrDone;
        int scanStart, sweepEnd, doneAt; // doneAt = apparition de la pastille
        const int SweepMs = 900, BadgeMs = 900;

        // Lignes de texte trouvées : chacune s'encadre quand la barre passe dessus et reste encadrée
        // jusqu'à la pastille « Texte copié » ; là, tous les cadres s'effacent ensemble.
        sealed class LineFx { public RectangleF R; public int Born; public bool Lit; }
        readonly List<LineFx> lineFx = new List<LineFx>();
        const int LineAppearMs = 160, AllLitMs = 250, LineFadeMs = 280;

        public OverlayForm(Bitmap shot, Rectangle virt, IntPtr previousWindow, ZoneDetector zones, bool textMode)
        {
            this.textMode = textMode;
            this.shot = shot;
            this.previousWindow = previousWindow;
            diagnostic = new CaptureDiagnostic(previousWindow);
            this.zones = zones;
            origin = virt.Location;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            Bounds = virt;
            // Pas de « TopMost = true » : WinForms activerait la fenêtre. WS_EX_TOPMOST suffit.
            ShowInTaskbar = false;
            DoubleBuffered = true;
            // Le clic ne doit ni sélectionner ce contrôle, ni passer par le traitement
            // souris natif qui peut activer la Form malgré WS_EX_NOACTIVATE.
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.UserMouse, true);
            TabStop = false;
            Cursor = Cursors.Cross;
            Text = "ZoneShot";

            dimmed = new Bitmap(shot.Width, shot.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(dimmed))
            {
                g.DrawImage(shot, new Rectangle(0, 0, shot.Width, shot.Height), 0, 0, shot.Width, shot.Height, GraphicsUnit.Pixel);
                using (var veil = new SolidBrush(Color.FromArgb(110, 0, 0, 0))) g.FillRectangle(veil, 0, 0, shot.Width, shot.Height);
            }

            var data = shot.LockBits(new Rectangle(0, 0, shot.Width, shot.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            pixels = new int[shot.Width * shot.Height];
            for (int y = 0; y < shot.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * shot.Width, shot.Width);
            shot.UnlockBits(data);

            guard = new System.Windows.Forms.Timer { Interval = 50 };
            guard.Tick += delegate { KeepOnTop(); if (mouse != null) mouse.Alive = Environment.TickCount; };

            // Nouvelles zones internes lues en arrière-plan : on met à jour la proposition.
            zones.ZonesChanged += () =>
            {
                if (closing || !IsHandleCreated) return;
                try { BeginInvoke((MethodInvoker)(() => { if (!dragging && !closing && !scanning) UpdateHover(CursorScreen, false); })); } catch { }
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            diagnostic.Record("selection-shown");
            KeepOnTop();
            guard.Start();
            StartMouse();
            UpdateHover(CursorScreen, false);
        }

        void StartMouse()
        {
            var screens = Array.ConvertAll(Screen.AllScreens, sc => sc.Bounds);
            mouse = new SelectionMouse(this, Cursor.Position, screens);
            mouse.Locked += () =>
            {
                if (closing) return;
                diagnostic.Record("virtual-cursor");
                cursorScreen = Cursor.Position;
                virtualCursor = true;
                blankCursor = SelectionMouse.CreateBlankCursor();
                Cursor = blankCursor;
            };
            mouse.Moved += p =>
            {
                if (closing || !virtualCursor) return;
                InvalidateCursor();
                cursorScreen = p;
                InvalidateCursor();
                Point c = PointToClient(p);
                OnMouseMove(new MouseEventArgs(pressed ? MouseButtons.Left : MouseButtons.None, 0, c.X, c.Y, 0));
            };
            mouse.Button += (button, down, p) =>
            {
                if (closing || !virtualCursor) return;
                Point c = PointToClient(p);
                var e = new MouseEventArgs(button, 1, c.X, c.Y, 0);
                if (down) OnMouseDown(e); else OnMouseUp(e);
            };
            mouse.Wheel += (delta, p) =>
            {
                if (closing || !virtualCursor) return;
                Point c = PointToClient(p);
                OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, c.X, c.Y, delta));
            };
            mouse.Start();
        }

        Rectangle CursorRect()
        {
            Point c = PointToClient(cursorScreen);
            return new Rectangle(c.X - 12, c.Y - 12, 25, 25);
        }

        void InvalidateCursor() { if (virtualCursor) Invalidate(CursorRect()); }

        // Croix dessinée par la sélection en mode curseur virtuel (même allure que Cursors.Cross, lisible sur tout fond).
        void DrawVirtualCursor(Graphics g)
        {
            Point c = PointToClient(cursorScreen);
            g.SmoothingMode = SmoothingMode.None;
            using (var dark = new Pen(Color.FromArgb(190, 0, 0, 0), 3))
            using (var light = new Pen(Color.White, 1))
            {
                g.DrawLine(dark, c.X - 10, c.Y, c.X + 10, c.Y);
                g.DrawLine(dark, c.X, c.Y - 10, c.X, c.Y + 10);
                g.DrawLine(light, c.X - 9, c.Y, c.X + 9, c.Y);
                g.DrawLine(light, c.X, c.Y - 9, c.X, c.Y + 9);
            }
        }

        // Recalcule la zone proposée sous la souris (point en coordonnées écran).
        void UpdateHover(Point screen, bool keepLevel)
        {
            zones.Prefetch(screen);
            List<Rectangle> c = Filter(zones.ZonesAt(screen));
            bool same = candidates != null && candidates.Count == c.Count && candidates[0] == c[0];
            if (!same && !keepLevel) level = 0;
            candidates = c;
            level = Math.Max(0, Math.Min(level, c.Count - 1));

            Rectangle r = c[level];
            r.Offset(-origin.X, -origin.Y);
            r.Intersect(new Rectangle(0, 0, shot.Width, shot.Height));
            if (r == hover) return;
            hover = r;
            Invalidate();
        }

        // Écarte les zones sans intérêt. Les deux dernières (fenêtre, écran) sont toujours gardées.
        List<Rectangle> Filter(List<Rectangle> all)
        {
            var kept = new List<Rectangle>();
            for (int i = 0; i < all.Count; i++)
            {
                Rectangle r = all[i];
                bool always = i >= all.Count - 2;
                if (!always && IsBlank(r)) continue;
                // Presque identique à la précédente (quelques pixels de marge) : on garde la plus grande.
                if (kept.Count > 0 && NearlySame(kept[kept.Count - 1], r)) kept[kept.Count - 1] = r;
                else kept.Add(r);
            }
            return kept;
        }

        static bool NearlySame(Rectangle a, Rectangle b)
        {
            const int m = 6;
            return Math.Abs(a.Left - b.Left) <= m && Math.Abs(a.Top - b.Top) <= m &&
                   Math.Abs(a.Right - b.Right) <= m && Math.Abs(a.Bottom - b.Bottom) <= m;
        }

        // Vrai si la zone (coordonnées écran) est d'une seule couleur à 98,5 % : rien d'intéressant dedans.
        bool IsBlank(Rectangle screenRect)
        {
            bool blank;
            if (blankCache.TryGetValue(screenRect, out blank)) return blank;

            Rectangle r = screenRect;
            r.Offset(-origin.X, -origin.Y);
            r.Inflate(-3, -3); // ignore la bordure
            r.Intersect(new Rectangle(0, 0, shot.Width, shot.Height));
            blank = false;
            if (r.Width >= 8 && r.Height >= 8)
            {
                int stepX = Math.Max(1, r.Width / 64), stepY = Math.Max(1, r.Height / 64);
                var counts = new Dictionary<int, int>();
                int total = 0, best = 0;
                for (int y = r.Top; y < r.Bottom; y += stepY)
                    for (int x = r.Left; x < r.Right; x += stepX)
                    {
                        int key = (pixels[y * shot.Width + x] >> 3) & 0x1F1F1F; // couleurs proches regroupées
                        int n;
                        counts.TryGetValue(key, out n);
                        counts[key] = ++n;
                        if (n > best) best = n;
                        total++;
                    }
                blank = best >= total * 0.985;
            }
            blankCache[screenRect] = blank;
            return blank;
        }

        // Toutes les 50 ms : on reste au-dessus de tout et on garde la souris libre
        // (le jeu la verrouille dans sa fenêtre).
        void KeepOnTop()
        {
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            Native.RECT c;
            if (Native.GetClipCursor(out c) && !Rectangle.FromLTRB(c.Left, c.Top, c.Right, c.Bottom).Contains(SystemInformation.VirtualScreen))
                Native.ClipCursor(IntPtr.Zero);
        }

        // Ignore le changement d'échelle quand la fenêtre couvre des écrans de DPI différents.
        protected override void WndProc(ref Message m)
        {
            const int WM_DPICHANGED = 0x02E0;
            const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
            switch (m.Msg)
            {
                // Diagnostic : messages qui révèlent une activation, une perte de
                // capture ou un changement de mode d'affichage pendant la sélection.
                case 0x0006: diagnostic.Record("msg WM_ACTIVATE w=" + m.WParam.ToInt64()); break;
                case 0x001C: diagnostic.Record("msg WM_ACTIVATEAPP w=" + m.WParam.ToInt64()); break;
                case 0x0086: diagnostic.Record("msg WM_NCACTIVATE w=" + m.WParam.ToInt64()); break;
                case 0x0007: diagnostic.Record("msg WM_SETFOCUS"); break;
                case 0x0008: diagnostic.Record("msg WM_KILLFOCUS"); break;
                case 0x0215: diagnostic.Record("msg WM_CAPTURECHANGED"); break;
                case 0x007E: diagnostic.Record("msg WM_DISPLAYCHANGE " + (m.LParam.ToInt64() & 0xffff) + "x" + ((m.LParam.ToInt64() >> 16) & 0xffff)); break;
                case WM_MOUSEACTIVATE: diagnostic.Record("msg WM_MOUSEACTIVATE"); break;
            }
            if (m.Msg == WM_DPICHANGED) return;
            if (m.Msg == WM_MOUSEACTIVATE)
            {
                // Ne pas utiliser MA_NOACTIVATEANDEAT : le clic doit toujours tracer/capturer.
                m.Result = new IntPtr(MA_NOACTIVATE);
                return;
            }
            // Control.WmMouseDown appelle SetCapture même avec UserMouse=true.
            // Ici le calque couvre déjà le bureau virtuel : aucune capture souris
            // n'est nécessaire. Traiter les messages directement évite aussi le
            // ReleaseCapture automatique après OnMouseUp (qui ferme la fenêtre).
            // Curseur virtuel : les vrais messages souris ne reflètent que la position
            // imposée par le jeu (centre de l'écran) ; seuls ceux du hook comptent.
            if (virtualCursor && (m.Msg >= 0x0200 && m.Msg <= 0x020A)) return;
            int x = (short)(m.LParam.ToInt64() & 0xffff);
            int y = (short)((m.LParam.ToInt64() >> 16) & 0xffff);
            switch (m.Msg)
            {
                case 0x0201: // WM_LBUTTONDOWN
                case 0x0203: // WM_LBUTTONDBLCLK
                    diagnostic.Record("mouse-down");
                    OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
                    return;
                case 0x0202: // WM_LBUTTONUP
                    diagnostic.Record("mouse-up");
                    OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
                    return;
                case 0x0204: // WM_RBUTTONDOWN
                    OnMouseDown(new MouseEventArgs(MouseButtons.Right, 1, x, y, 0));
                    return;
                case 0x0205: // WM_RBUTTONUP
                    return;
                case 0x0200: // WM_MOUSEMOVE
                    OnMouseMove(new MouseEventArgs(pressed ? MouseButtons.Left : MouseButtons.None, 0, x, y, 0));
                    return;
                case 0x020A: // WM_MOUSEWHEEL : coordonnées écran
                    var p = PointToClient(new Point(x, y));
                    OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, p.X, p.Y,
                        (short)((m.WParam.ToInt64() >> 16) & 0xffff)));
                    return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            Rectangle clip = e.ClipRectangle;
            g.DrawImage(dimmed, clip, clip, GraphicsUnit.Pixel);
            if (scanning) { PaintScan(g); if (virtualCursor) DrawVirtualCursor(g); return; }

            Rectangle zone = dragging ? selection : hover;
            if (zone.Width > 0 && zone.Height > 0)
            {
                g.DrawImage(shot, zone, zone, GraphicsUnit.Pixel);
                using (var pen = new Pen(Color.FromArgb(200, Accent), 1)) g.DrawRectangle(pen, zone.X, zone.Y, zone.Width - 1, zone.Height - 1);
                DrawCorners(g, zone);
                Point at = zone.Y >= 30 ? new Point(zone.X, zone.Y - 30) : new Point(zone.X + 6, zone.Y + 6);
                DrawLabel(g, zone.Width + " × " + zone.Height, at, false);
            }
            if (!dragging)
            {
                Rectangle b = RectangleToClient(Screen.FromPoint(CursorScreen).Bounds);
                DrawLabel(g, (textMode ? "Copier le texte  •  clic = zone en surbrillance" : "Clic = capturer la zone en surbrillance")
                           + "  •  glisser = tracer  •  molette = zone plus grande / plus petite  •  Échap = annuler",
                          new Point(b.X + b.Width / 2, b.Y + 24), true);
            }
            if (virtualCursor) DrawVirtualCursor(g);
        }

        // Ambre de ZoneShot (même couleur que l'interface).
        static readonly Color Accent = Color.FromArgb(255, 178, 36);

        // Équerres de recadrage aux quatre coins de la zone (motif signature de ZoneShot).
        static void DrawCorners(Graphics g, Rectangle z)
        {
            int arm = Math.Max(6, Math.Min(22, Math.Min(z.Width, z.Height) / 4));
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            using (var pen = new Pen(Accent, 4) { LineJoin = LineJoin.Miter })
            {
                int l = z.Left + 2, t = z.Top + 2, r = z.Right - 3, b = z.Bottom - 3; // trait de 4 px entièrement dans la zone
                g.DrawLines(pen, new[] { new Point(l, t + arm), new Point(l, t), new Point(l + arm, t) });
                g.DrawLines(pen, new[] { new Point(r - arm, t), new Point(r, t), new Point(r, t + arm) });
                g.DrawLines(pen, new[] { new Point(l, b - arm), new Point(l, b), new Point(l + arm, b) });
                g.DrawLines(pen, new[] { new Point(r - arm, b), new Point(r, b), new Point(r, b - arm) });
            }
            g.SmoothingMode = old;
        }

        // Effet de scan : une barre lumineuse balaie la zone, chaque ligne de texte s'encadre
        // à son passage puis s'efface, et la pastille de résultat apparaît.
        void PaintScan(Graphics g)
        {
            Rectangle z = selection;
            g.DrawImage(shot, z, z, GraphicsUnit.Pixel);
            int now = Environment.TickCount;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (doneAt != 0)
            {
                // Léger voile coloré qui s'estompe sur la zone lue.
                int a = (int)(40 * (1 - Math.Min(1, (now - doneAt) / 350.0)));
                if (a > 0) using (var veil = new SolidBrush(Color.FromArgb(a, Accent))) g.FillRectangle(veil, z);
            }

            foreach (LineFx fx in lineFx) DrawLineHighlight(g, fx, now);

            if (!SweepFinished(now))
            {
                int y = ScanY(now);
                int band = Math.Max(24, Math.Min(90, z.Height / 3));

                // Traînée : dégradé au-dessus de la barre.
                var trail = new Rectangle(z.Left, Math.Max(z.Top, y - band), z.Width, Math.Max(1, y - Math.Max(z.Top, y - band)));
                if (trail.Height > 1)
                    using (var br = new LinearGradientBrush(new Rectangle(trail.X, trail.Y - 1, trail.Width, trail.Height + 2),
                                                            Color.FromArgb(0, Accent), Color.FromArgb(70, Accent), LinearGradientMode.Vertical))
                        g.FillRectangle(br, trail);

                // Barre lumineuse (halo + cœur clair).
                using (var glow = new Pen(Color.FromArgb(90, Accent), 6)) g.DrawLine(glow, z.Left, y, z.Right - 1, y);
                using (var core = new Pen(Color.FromArgb(245, 255, 236, 200), 2)) g.DrawLine(core, z.Left, y, z.Right - 1, y);
            }

            using (var pen = new Pen(Color.FromArgb(200, Accent), 1)) g.DrawRectangle(pen, z.X, z.Y, z.Width - 1, z.Height - 1);
            DrawCorners(g, z);
            if (doneAt != 0) DrawBadge(g, z, Math.Min(1.0, (now - doneAt) / 160.0));
        }

        // Position de la barre (accélère puis ralentit, boucle tant que la lecture n'est pas finie).
        int ScanY(int now)
        {
            double t = ((now - scanStart) % SweepMs) / (double)SweepMs;
            t = t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;
            return selection.Top + (int)(t * selection.Height);
        }

        // La barre s'arrête à la fin du passage pendant lequel la lecture s'est terminée.
        bool SweepFinished(int now) { return ocrDone && now - sweepEnd >= 0; }

        // Cadre arrondi sur la ligne : se déploie de gauche à droite, reste affiché,
        // puis s'efface avec les autres quand la pastille apparaît.
        void DrawLineHighlight(Graphics g, LineFx fx, int now)
        {
            if (!fx.Lit) return;
            int age = now - fx.Born;
            if (age < 0) return;
            double reveal = Math.Min(1.0, age / (double)LineAppearMs);
            reveal = 1 - Math.Pow(1 - reveal, 3);
            double alpha = Math.Min(1.0, age / 110.0);
            if (doneAt != 0) alpha *= 1 - Math.Min(1.0, (now - doneAt) / (double)LineFadeMs);
            if (alpha <= 0) return;
            var r = new RectangleF(fx.R.X, fx.R.Y, Math.Max(2, fx.R.Width * (float)reveal), fx.R.Height);
            float radius = Math.Min(5, r.Height / 2);
            using (var path = RoundedRect(r, radius))
            using (var fill = new SolidBrush(Color.FromArgb((int)(60 * alpha), Accent)))
            using (var border = new Pen(Color.FromArgb((int)(215 * alpha), 255, 205, 110), 1.2f))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
        }

        Rectangle BadgeRect(Rectangle z)
        {
            int w = 210, h = 40;
            var r = new Rectangle(z.Left + (z.Width - w) / 2, z.Top + (z.Height - h) / 2, w, h);
            if (z.Height < h + 12) r.Y = z.Bottom + 10;                  // zone trop basse : sous la zone
            if (r.Bottom > shot.Height) r.Y = Math.Max(0, z.Top - h - 10); // bas de l'écran : au-dessus
            return r;
        }

        void DrawBadge(Graphics g, Rectangle z, double appear)
        {
            bool ok = !string.IsNullOrEmpty(OcrText);
            string text = ok ? "Texte copié" : (OcrText == null ? "Lecture impossible" : "Aucun texte trouvé");
            Color tone = ok ? Color.FromArgb(70, 209, 154) : Color.FromArgb(242, 130, 91);
            int alpha = (int)(255 * appear);
            Rectangle r = BadgeRect(z);
            float grow = (float)(0.9 + 0.1 * appear); // petit effet de zoom à l'apparition
            var box = new RectangleF(r.X + r.Width * (1 - grow) / 2, r.Y + r.Height * (1 - grow) / 2, r.Width * grow, r.Height * grow);

            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (var font = new Font("Segoe UI Semibold", 11f, FontStyle.Regular, GraphicsUnit.Point))
            {
                SizeF ts = g.MeasureString(text, font);
                float w = ts.Width + 58;
                box = new RectangleF(box.X + (box.Width - w) / 2, box.Y, w, box.Height);
                using (var shadow = RoundedRect(new RectangleF(box.X, box.Y + 3, box.Width, box.Height), box.Height / 2))
                using (var sb = new SolidBrush(Color.FromArgb(alpha * 70 / 255, 0, 0, 0))) g.FillPath(sb, shadow);
                using (var path = RoundedRect(box, box.Height / 2))
                using (var bg = new SolidBrush(Color.FromArgb(alpha * 245 / 255, 31, 32, 36)))
                using (var border = new Pen(Color.FromArgb(alpha * 60 / 255, 255, 255, 255), 1))
                {
                    g.FillPath(bg, path);
                    g.DrawPath(border, path);
                }
                // Pastille ronde avec l'icône (coche ou point d'exclamation).
                float d = box.Height - 16;
                var dot = new RectangleF(box.X + 9, box.Y + 8, d, d);
                using (var db = new SolidBrush(Color.FromArgb(alpha, tone))) g.FillEllipse(db, dot);
                using (var mark = new Pen(Color.FromArgb(alpha, 20, 22, 28), 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    float cx = dot.X + d / 2, cy = dot.Y + d / 2;
                    if (ok) g.DrawLines(mark, new[] { new PointF(cx - d * 0.24f, cy + 0.5f), new PointF(cx - d * 0.06f, cy + d * 0.18f), new PointF(cx + d * 0.26f, cy - d * 0.18f) });
                    else { g.DrawLine(mark, cx, cy - d * 0.24f, cx, cy + d * 0.06f); g.DrawLine(mark, cx, cy + d * 0.24f, cx, cy + d * 0.25f); }
                }
                using (var tb = new SolidBrush(Color.FromArgb(alpha, 237, 237, 239)))
                    g.DrawString(text, font, tb, dot.Right + 9, box.Y + (box.Height - ts.Height) / 2);
            }
        }

        // Lance le scan : l'OCR tourne sur un autre fil, l'animation continue ici.
        void StartScan()
        {
            scanning = true;
            scanStart = Environment.TickCount;
            Bitmap crop = (Bitmap)Result.Clone(); // copie à lui : Result peut être libéré si on annule
            var worker = new System.Threading.Thread(() =>
            {
                string text = null;
                List<RectangleF> lines = null;
                try { text = OcrService.Recognize(crop, out lines); }
                catch (Exception ex) { Log.Error("Lecture du texte impossible : " + ex); }
                finally { crop.Dispose(); }
                try { BeginInvoke((MethodInvoker)(() => OnOcrDone(text, lines))); } catch { }
            }) { IsBackground = true, Name = "ZoneShot OCR" };
            worker.Start();

            scanTimer = new Timer { Interval = 15 };
            scanTimer.Tick += delegate
            {
                int now = Environment.TickCount;
                if (!SweepFinished(now))
                {
                    int y = ScanY(now);
                    foreach (LineFx fx in lineFx)
                        if (!fx.Lit && fx.R.Top + fx.R.Height / 2 <= y) { fx.Lit = true; fx.Born = now; }
                }
                else foreach (LineFx fx in lineFx) if (!fx.Lit) { fx.Lit = true; fx.Born = now; }

                if (doneAt == 0 && BadgeReady(now)) doneAt = now;
                if (doneAt != 0 && now - doneAt >= BadgeMs) { CloseAndReturn(); return; }
                Rectangle dirty = Rectangle.Union(selection, BadgeRect(selection));
                dirty.Inflate(160, 12); // halo + pastille plus large que prévu
                Invalidate(dirty);
            };
            scanTimer.Start();
            Invalidate();
        }

        // Pastille : barre arrivée en bas et toutes les lignes encadrées depuis un court instant.
        bool BadgeReady(int now)
        {
            if (!SweepFinished(now)) return false;
            foreach (LineFx fx in lineFx)
                if (!fx.Lit || now - fx.Born < LineAppearMs + AllLitMs) return false;
            return true;
        }

        void OnOcrDone(string text, List<RectangleF> lines)
        {
            OcrText = text;
            if (!string.IsNullOrEmpty(text)) ImageUtil.CopyTextToClipboard(text); // ce fil est STA
            int now = Environment.TickCount;
            int y = ScanY(now);
            int stagger = 0;
            if (lines != null)
                foreach (RectangleF r in lines)
                {
                    var fx = new LineFx { R = RectangleF.Inflate(new RectangleF(r.X + selection.X, r.Y + selection.Y, r.Width, r.Height), 6, 4) };
                    fx.R.Intersect(selection);
                    // Lignes déjà dépassées par la barre : elles s'allument en cascade rapide.
                    if (fx.R.Top + fx.R.Height / 2 <= y) { fx.Lit = true; fx.Born = now + 45 * stagger++; }
                    lineFx.Add(fx);
                }
            sweepEnd = scanStart + ((now - scanStart) / SweepMs + 1) * SweepMs;
            ocrDone = true;
        }

        static void DrawLabel(Graphics g, string text, Point p, bool centered)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            using (var font = new Font("Segoe UI Semibold", 10f, FontStyle.Regular, GraphicsUnit.Point))
            {
                SizeF size = g.MeasureString(text, font);
                if (centered) p.X -= (int)(size.Width + 16) / 2;
                var box = new RectangleF(p.X, p.Y, size.Width + 16, size.Height + 8);
                using (var path = RoundedRect(box, 6))
                using (var bg = new SolidBrush(Color.FromArgb(235, 31, 32, 36)))
                    g.FillPath(bg, path);
                g.DrawString(text, font, Brushes.White, p.X + 8, p.Y + 4);
            }
        }

        static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            float d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (scanning) return;
            if (e.Button == MouseButtons.Right) { Cancel(); return; }
            if (e.Button != MouseButtons.Left) return;
            pressed = true;
            dragging = false;
            start = e.Location;
            selection = Rectangle.Empty;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (scanning) return;
            if (pressed && !dragging && (Math.Abs(e.X - start.X) > 3 || Math.Abs(e.Y - start.Y) > 3))
            {
                dragging = true;   // tracé à la main : la proposition s'efface
                Invalidate();
            }
            if (!dragging) { UpdateHover(PointToScreen(e.Location), false); return; }

            Rectangle old = selection;
            selection = Rectangle.FromLTRB(Math.Min(start.X, e.X), Math.Min(start.Y, e.Y), Math.Max(start.X, e.X) + 1, Math.Max(start.Y, e.Y) + 1);
            selection.Intersect(new Rectangle(0, 0, shot.Width, shot.Height));
            Rectangle dirty = Rectangle.Union(old, selection);
            dirty.Inflate(4, 4);
            dirty.Y -= 34; dirty.Height += 34; dirty.Width += 140; // étiquette de taille
            Invalidate(dirty);
        }

        // Molette : vers le haut = zone englobante (plus grande), vers le bas = plus petite.
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (dragging || scanning || candidates == null) return;
            level += e.Delta > 0 ? 1 : -1;
            UpdateHover(CursorScreen, true);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !pressed) return;
            pressed = false;
            if (!dragging || selection.Width < 4 || selection.Height < 4)
                selection = hover.Width > 0 && hover.Height > 0 ? hover                  // clic simple : zone proposée
                          : RectangleToClient(Screen.FromPoint(CursorScreen).Bounds); // sinon l'écran entier
            dragging = false;
            selection.Intersect(new Rectangle(0, 0, shot.Width, shot.Height));
            try { Result = shot.Clone(selection, PixelFormat.Format32bppArgb); }
            catch (Exception ex) { Log.Error("Découpe de la zone impossible : " + ex.Message); }
            if (textMode && Result != null) StartScan();
            else CloseAndReturn();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Cancel();
        }

        public void Cancel() { CloseAndReturn(); }

        internal static bool RestoreForeground(IntPtr previous, IntPtr selectionWindow,
            Func<IntPtr> getForeground, Func<IntPtr, bool> restore)
        {
            if (previous == IntPtr.Zero) return false;
            IntPtr foreground = getForeground();
            // Windows peut renvoyer NULL après la désactivation du jeu.
            // C'est précisément le cas constaté dans le diagnostic utilisateur.
            // Une autre application active reste en revanche prioritaire (Alt+Tab).
            if (foreground != IntPtr.Zero && foreground != selectionWindow) return false;
            return restore(previous);
        }

        // Ferme l'écran de sélection et rend la main au jeu.
        void CloseAndReturn()
        {
            if (closing) return;
            closing = true;
            guard.Stop();
            if (mouse != null) mouse.Dispose(); // le jeu retrouve la souris
            if (scanTimer != null) scanTimer.Stop();
            diagnostic.Record("before-hide");
            Hide();
            diagnostic.Record("after-hide");
            bool restored = RestoreForeground(previousWindow, Handle,
                Native.GetForegroundWindow, Native.SetForegroundWindow);
            diagnostic.Record("foreground-return-result=" + restored);
            Close();
            diagnostic.Record("closed");
            diagnostic.Complete();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                guard.Dispose(); dimmed.Dispose(); if (scanTimer != null) scanTimer.Dispose();
                if (mouse != null) mouse.Dispose();
                if (blankCursor != null) blankCursor.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
