using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SysFetch
{
    sealed class MainForm : Form
    {
        const TextFormatFlags TF = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        Theme T;
        Font fVal, fBold, fIcon, fBig, fSmall, fSmallBold;
        string monoFamily, iconFamily;
        List<Row> rows;
        bool collecting;
        readonly string user = Environment.UserName, host = Environment.MachineName;
        readonly LiveSampler sampler = new LiveSampler();
        readonly Timer timer = new Timer { Interval = 1000 };
        readonly ToolTip tip = new ToolTip { InitialDelay = 400, ReshowDelay = 100 };
        ContextMenuStrip menu, themeMenu;
        ToolStripMenuItem miBlur, miLive;

        float S;
        int pad, lineH, charW, valX, sq, gap, barW;
        Rectangle rName, rEye, rPal, rMinus, rPlus, rLive;
        int rowsTop, liveTop, underlineY;
        string hover;
        Bitmap blurCache;

        // speed gauge
        readonly SpeedTest speed = new SpeedTest();
        readonly Timer anim = new Timer { Interval = 33 };
        SpeedState seenState = SpeedState.Idle;
        double shown;
        Point gC;
        int gR, gStroke, headerBottom, infoX;
        Rectangle rTest;
        static readonly double[] Stops = { 0, 10, 50, 100, 250, 500, 1000, 2500 };

        static readonly string[] MeterLabels = { "CPU", "RAM", "GPU", "VRAM" };

        public MainForm()
        {
            Settings.Load();
            T = Theme.Find(Settings.Theme);

            Text = "SysFetch";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            try { using (var dg = Graphics.FromHwnd(IntPtr.Zero)) S = dg.DpiX / 96f; } catch { S = 1f; }
            var installed = new InstalledFontCollection().Families.Select(f => f.Name).ToList();
            monoFamily = new[] { "Cascadia Mono", "Cascadia Code", "Consolas", "Courier New" }.First(n => installed.Contains(n) || n == "Courier New");
            iconFamily = installed.Contains("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

            BuildFonts();
            BuildMenus();
            ApplyTheme();
            Relayout();
            PlaceWindow();

            timer.Tick += (s, e) => { if (!CanFitUptime()) Relayout(); Invalidate(); };
            anim.Tick += (s, e) => AnimTick();
            if (Settings.LastMbps >= 0) shown = Settings.LastMbps;
        }

        // ---------------- lifecycle ----------------
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ApplyDwm(); }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            sampler.Start();
            timer.Start();
            Collect();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (WindowState == FormWindowState.Normal) { Settings.X = Left; Settings.Y = Top; }
            Settings.Save();
            base.OnFormClosing(e);
        }

        void Collect()
        {
            if (collecting) return;
            collecting = true;
            Task.Run(() => SysInfo.Collect()).ContinueWith(t =>
            {
                if (IsDisposed) return;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        collecting = false;
                        if (t.Status == TaskStatus.RanToCompletion) rows = t.Result;
                        Relayout();
                        Invalidate();
                    }));
                }
                catch { }
            });
        }

        void PlaceWindow()
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            Point p = new Point(wa.Right - Width - (int)(40 * S), wa.Top + (int)(80 * S));
            if (Settings.X != int.MinValue)
            {
                var cand = new Point(Settings.X, Settings.Y);
                if (Screen.AllScreens.Any(s => s.WorkingArea.Contains(new Point(cand.X + 40, cand.Y + 10)))) p = cand;
            }
            Location = p;
        }

        // ---------------- fonts / theme ----------------
        void BuildFonts()
        {
            fVal?.Dispose(); fBold?.Dispose(); fIcon?.Dispose();
            float sz = Settings.FontSize;
            fVal = new Font(monoFamily, sz, FontStyle.Regular);
            fBold = new Font(monoFamily, sz, FontStyle.Bold);
            fIcon = new Font(iconFamily, sz * 0.95f, FontStyle.Regular);
            fBig?.Dispose(); fSmall?.Dispose(); fSmallBold?.Dispose();
            fBig = new Font(monoFamily, sz * 1.55f, FontStyle.Bold);
            fSmall = new Font(monoFamily, sz * 0.78f, FontStyle.Regular);
            fSmallBold = new Font(monoFamily, sz * 0.78f, FontStyle.Bold);
            DropBlur();
        }

        void DropBlur() { blurCache?.Dispose(); blurCache = null; }

        void ApplyTheme()
        {
            BackColor = T.Bg;
            ToolStripManager.Renderer = new ThemedRenderer(T);
            RebuildThemeItems();
            ApplyDwm();
            DropBlur();
            Invalidate();
        }

        void SetTheme(Theme t)
        {
            T = t;
            Settings.Theme = t.Name;
            Settings.Save();
            ApplyTheme();
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
        static int Ref(Color c) => c.R | (c.G << 8) | (c.B << 16);

        void ApplyDwm()
        {
            if (!IsHandleCreated) return;
            try
            {
                int on = 1; DwmSetWindowAttribute(Handle, 20, ref on, 4);      // immersive dark mode
                int cap = Ref(T.Caption); DwmSetWindowAttribute(Handle, 35, ref cap, 4);   // caption colour (Win11)
                int txt = Ref(T.CaptionText); DwmSetWindowAttribute(Handle, 36, ref txt, 4);
                int brd = Ref(T.Edge); DwmSetWindowAttribute(Handle, 34, ref brd, 4);
            }
            catch { }
        }

        // ---------------- menus ----------------
        void BuildMenus()
        {
            menu = new ContextMenuStrip { ShowImageMargin = true };
            var miTheme = new ToolStripMenuItem("Theme");
            miTheme.DropDownOpening += (s, e) => FillThemeItems(miTheme.DropDownItems);
            FillThemeItems(miTheme.DropDownItems);

            var miSize = new ToolStripMenuItem("Text size");
            miSize.DropDownItems.Add(new ToolStripMenuItem("Larger", null, (s, e) => ChangeFont(+1)) { ShortcutKeyDisplayString = "Ctrl +" });
            miSize.DropDownItems.Add(new ToolStripMenuItem("Smaller", null, (s, e) => ChangeFont(-1)) { ShortcutKeyDisplayString = "Ctrl −" });
            miSize.DropDownItems.Add(new ToolStripMenuItem("Reset", null, (s, e) => ChangeFont(0)) { ShortcutKeyDisplayString = "Ctrl 0" });

            miBlur = new ToolStripMenuItem("Blur name", null, (s, e) => ToggleBlur()) { ShortcutKeyDisplayString = "Ctrl+B" };
            miLive = new ToolStripMenuItem("Live meters", null, (s, e) => ToggleLive()) { ShortcutKeyDisplayString = "Ctrl+L" };

            var miSpeed = new ToolStripMenuItem("Speed test");
            miSpeed.DropDownOpening += (s, e) => FillSpeedItems(miSpeed.DropDownItems);
            FillSpeedItems(miSpeed.DropDownItems);

            menu.Items.Add(miTheme);
            menu.Items.Add(miSize);
            menu.Items.Add(miBlur);
            menu.Items.Add(miLive);
            menu.Items.Add(miSpeed);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Refresh", null, (s, e) => Collect()) { ShortcutKeyDisplayString = "F5" });
            menu.Items.Add(new ToolStripMenuItem("Copy info", null, (s, e) => CopyInfo()) { ShortcutKeyDisplayString = "Ctrl+C" });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Exit", null, (s, e) => Close()));
            menu.Opening += (s, e) => { miBlur.Checked = Settings.Blur; miLive.Checked = Settings.LiveOpen; };

            themeMenu = new ContextMenuStrip { ShowImageMargin = true };
            themeMenu.Opening += (s, e) => FillThemeItems(themeMenu.Items);
        }

        void RebuildThemeItems()
        {
            if (themeMenu != null) FillThemeItems(themeMenu.Items);
        }

        void FillThemeItems(ToolStripItemCollection items)
        {
            foreach (ToolStripItem it in items) it.Image?.Dispose();
            items.Clear();
            foreach (var t in Theme.All)
            {
                var th = t;
                var it = new ToolStripMenuItem(t.Name, Swatch(t), (s, e) => SetTheme(th)) { Tag = t };
                if (t == T) it.Font = new Font(it.Font, FontStyle.Bold);
                items.Add(it);
            }
        }

        void FillSpeedItems(ToolStripItemCollection items)
        {
            items.Clear();
            items.Add(new ToolStripMenuItem(speed.Busy ? "Stop test" : "Run download test", null, (s, e) => ToggleSpeed()));
            items.Add(new ToolStripSeparator());
            items.Add(new ToolStripMenuItem("Server") { Enabled = false });
            var cur = SpeedServers.Find(Settings.SpeedServer);
            foreach (var sv in SpeedServers.All)
            {
                var x = sv;
                items.Add(new ToolStripMenuItem(sv.Name, null, (s, e) => { Settings.SpeedServer = x.Name; Settings.Save(); Invalidate(); }) { Checked = sv == cur });
            }
        }

        Bitmap Swatch(Theme t)
        {
            int s = Math.Max(16, (int)(16 * S));
            var b = new Bitmap(s, s);
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(t.Bg);
                int m = Math.Max(2, s / 7), gp = Math.Max(1, s / 16), q = (s - 2 * m - gp) / 2;
                for (int i = 0; i < 4; i++)
                    using (var br = new SolidBrush(t.Logo[i]))
                        g.FillRectangle(br, m + (i % 2) * (q + gp), m + (i / 2) * (q + gp), q, q);
                using (var p = new Pen(t.Divider)) g.DrawRectangle(p, 0, 0, s - 1, s - 1);
            }
            return b;
        }

        // ---------------- actions ----------------
        void ChangeFont(int d)
        {
            float nv = d == 0 ? Settings.DefaultFont : Math.Max(8f, Math.Min(22f, Settings.FontSize + d));
            if (Math.Abs(nv - Settings.FontSize) < 0.01f && d != 0) return;
            Settings.FontSize = nv;
            BuildFonts();
            Relayout();
            Invalidate();
            Settings.Save();
        }

        void ToggleBlur() { Settings.Blur = !Settings.Blur; Settings.Save(); Invalidate(); }

        void ToggleLive() { Settings.LiveOpen = !Settings.LiveOpen; Settings.Save(); Relayout(); Invalidate(); }

        void ToggleSpeed()
        {
            if (speed.Busy) speed.Cancel();
            else speed.Start(SpeedServers.Find(Settings.SpeedServer));
            anim.Start();
            Invalidate();
        }

        void AnimTick()
        {
            var st = speed.State;
            double target = speed.Busy ? (st == SpeedState.Download ? speed.LiveMbps : 0) : Math.Max(0, Settings.LastMbps);
            if (st != seenState)
            {
                if (st == SpeedState.Done)
                {
                    Settings.LastMbps = speed.ResultMbps;
                    Settings.LastPing = speed.PingMs;
                    Settings.LastServer = speed.Server?.Short ?? "";
                    Settings.LastAt = DateTime.Now;
                    Settings.Save();
                    target = speed.ResultMbps;
                }
                seenState = st;
            }
            shown += (target - shown) * 0.22;
            if (!speed.Busy && Math.Abs(target - shown) < 0.05) { shown = target; anim.Stop(); }
            Invalidate(new Rectangle(0, 0, ClientSize.Width, headerBottom + 2));
        }

        void CycleTheme()
        {
            int i = Array.IndexOf(Theme.All, T);
            SetTheme(Theme.All[(i + 1) % Theme.All.Length]);
        }

        void CopyInfo()
        {
            var sb = new StringBuilder();
            sb.AppendLine(user + "@" + host);
            sb.AppendLine(new string('-', user.Length + host.Length + 1));
            int w = AllRows().Max(r => r.Label.Length) + 2;
            foreach (var r in AllRows())
                for (int i = 0; i < r.Lines.Count; i++)
                    sb.AppendLine((i == 0 ? r.Label : "").PadRight(w) + r.Lines[i].Plain);
            if (Settings.LastMbps >= 0)
                sb.AppendLine("Download".PadRight(w) + FormatMbps(Settings.LastMbps) + " Mbps" +
                    (Settings.LastPing >= 0 ? $" · {Settings.LastPing:0} ms" : "") + " · " + Settings.LastServer);
            try { Clipboard.SetText(sb.ToString()); } catch { }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Control | Keys.Oemplus:
                case Keys.Control | Keys.Add:
                case Keys.Control | Keys.Shift | Keys.Oemplus: ChangeFont(+1); return true;
                case Keys.Control | Keys.OemMinus:
                case Keys.Control | Keys.Subtract: ChangeFont(-1); return true;
                case Keys.Control | Keys.D0:
                case Keys.Control | Keys.NumPad0: ChangeFont(0); return true;
                case Keys.F5: Collect(); return true;
                case Keys.Control | Keys.C: CopyInfo(); return true;
                case Keys.Control | Keys.B: ToggleBlur(); return true;
                case Keys.Control | Keys.L: ToggleLive(); return true;
                case Keys.Control | Keys.T: CycleTheme(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---------------- rows ----------------
        IEnumerable<Row> AllRows()
        {
            if (rows != null) foreach (var r in rows) yield return r;
            yield return new Row("Uptime").V(SysInfo.Uptime());
            int procs = sampler.Snap.Ready ? sampler.Snap.Procs : 0;
            yield return new Row("Processes").V(procs > 0 ? procs.ToString(Inv) : "…");
        }

        // ---------------- layout ----------------
        Size M(Graphics g, string s, Font f) => s.Length == 0 ? Size.Empty : TextRenderer.MeasureText(g, s, f, new Size(int.MaxValue, int.MaxValue), TF);

        int LineWidth(Graphics g, Line l) => l.Segs.Sum(s => M(g, s.Text, s.Style == Sty.Accent ? fBold : fVal).Width);

        int uptimeReserve;

        bool CanFitUptime()
        {
            using (var g = CreateGraphics())
                return M(g, SysInfo.Uptime(), fVal).Width <= uptimeReserve;
        }

        void Relayout()
        {
            using (var g = CreateGraphics())
            {
                pad = (int)(20 * S);
                gap = Math.Max(2, (int)(3 * S));
                lineH = M(g, "Ag", fVal).Height + (int)(4 * S);
                charW = Math.Max(1, M(g, "0000000000", fVal).Width / 10);
                sq = (int)Math.Round(lineH * 1.25);
                barW = charW * 16;

                var labels = AllRows().Select(r => r.Label).Concat(MeterLabels).Concat(new[] { "▼ LIVE" });
                int labelW = labels.Max(l => M(g, l, fBold).Width) + charW * 2;
                valX = pad + labelW;

                int content = 0;
                foreach (var r in AllRows()) foreach (var l in r.Lines) content = Math.Max(content, LineWidth(g, l));
                uptimeReserve = Math.Max(M(g, SysInfo.Uptime(), fVal).Width, M(g, "99 days, 23 hours, 59 mins", fVal).Width);
                content = Math.Max(content, uptimeReserve);
                content = Math.Max(content, M(g, "CPU 100% · RAM 100% · GPU 100% 100°C", fVal).Width);
                content = Math.Max(content, barW + charW * 2 + M(g, "100%  99.9 / 99.9 GB", fVal).Width);
                if (rows == null) content = Math.Max(content, M(g, "gathering system info…", fVal).Width);

                int nameW = M(g, user + "@" + host, fBold).Width;
                int ib = lineH + (int)(2 * S);
                int headerW = nameW + (int)(10 * S) + ib + (int)(24 * S) + ib * 3 + (int)(8 * S);

                int W = Math.Max(valX + content, pad + headerW) + pad;

                // speed gauge, top-right in the empty space beside the logo
                gR = (int)Math.Round(lineH * 2.25);
                gStroke = Math.Max(4, (int)(gR * 0.14));
                int gaugeW = 2 * gR + gStroke;
                int infoW = new[] { M(g, "Download", fBold).Width, M(g, "Leaseweb DC · 999 ms", fSmall).Width, M(g, "tested Dec 30, 12:59 PM", fSmall).Width }.Max();
                int logoW = 2 * sq + gap;
                W = Math.Max(W, pad + logoW + (int)(24 * S) + infoW + (int)(20 * S) + gaugeW + pad);
                gC = new Point(W - pad - gStroke / 2 - gR, pad + gStroke / 2 + gR);
                var tsz = M(g, "STOP", fSmallBold);
                int bw = tsz.Width + (int)(18 * S), bh = tsz.Height + (int)(7 * S);
                rTest = new Rectangle(gC.X - bw / 2, gC.Y + (int)(0.50 * gR), bw, bh);
                int arcBottom = gC.Y + (int)(Math.Sin(20 * Math.PI / 180) * gR) + gStroke;
                headerBottom = Math.Max(pad + logoW, Math.Max(rTest.Bottom, arcBottom));
                infoX = pad + logoW + (int)(24 * S);

                int y = headerBottom + (int)(14 * S);
                rName = new Rectangle(pad, y + (ib - lineH) / 2, nameW, lineH);
                rEye = new Rectangle(pad + nameW + (int)(10 * S), y, ib, ib);
                rPal = new Rectangle(W - pad - ib, y, ib, ib);
                rPlus = new Rectangle(rPal.X - ib - (int)(4 * S), y, ib, ib);
                rMinus = new Rectangle(rPlus.X - ib - (int)(2 * S), y, ib, ib);
                underlineY = y + ib + (int)(4 * S);
                y = underlineY + (int)(12 * S);

                rowsTop = y;
                int lines = AllRows().Sum(r => Math.Max(1, r.Lines.Count));
                if (rows == null) lines += 1;
                y += lines * lineH + (int)(12 * S);

                liveTop = y;
                var liveSz = M(g, "▼ LIVE", fBold);
                rLive = new Rectangle(pad - (int)(4 * S), liveTop - (int)(2 * S), liveSz.Width + (int)(8 * S), lineH);
                y += lineH;
                if (Settings.LiveOpen) y += (int)(6 * S) + MeterLabels.Length * lineH;
                y += pad - (int)(4 * S);

                ClientSize = new Size(W, y);
            }
        }

        // ---------------- painting ----------------
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (T.Bottom != T.Bg && ClientSize.Height > 0)
                using (var bg = new LinearGradientBrush(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height + 1), T.Bg, T.Bottom, 90f))
                    g.FillRectangle(bg, ClientRectangle);
            else g.Clear(T.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // logo
            for (int i = 0; i < 4; i++)
                using (var b = new SolidBrush(T.Logo[i]))
                    g.FillRectangle(b, pad + (i % 2) * (sq + gap), pad + (i / 2) * (sq + gap), sq, sq);

            DrawGauge(g);

            // name
            if (Settings.Blur)
            {
                if (blurCache == null) blurCache = MakeBlur();
                int m = (blurCache.Width - rName.Width) / 2;
                g.DrawImageUnscaled(blurCache, rName.X - m, rName.Y - (blurCache.Height - rName.Height) / 2);
            }
            else DrawName(g, rName.X, rName.Y);
            using (var p = new Pen(T.Divider, Math.Max(1f, S)))
                g.DrawLine(p, pad, underlineY, rEye.Right, underlineY);

            DrawIcon(g, "eye", rEye, Settings.Blur ? "" : "");
            DrawIcon(g, "minus", rMinus, "");
            DrawIcon(g, "plus", rPlus, "");
            DrawIcon(g, "pal", rPal, "");

            // rows
            int y = rowsTop;
            if (rows == null)
            {
                TextRenderer.DrawText(g, "gathering system info…", fVal, new Point(valX, y), T.Sub, TF);
                y += lineH;
            }
            foreach (var r in AllRows())
            {
                TextRenderer.DrawText(g, r.Label, fBold, new Point(pad, y), T.Label, TF);
                if (r.Lines.Count == 0) y += lineH;
                foreach (var l in r.Lines)
                {
                    int x = valX;
                    foreach (var s in l.Segs)
                    {
                        var f = s.Style == Sty.Accent ? fBold : fVal;
                        var c = s.Style == Sty.Value ? T.Value : s.Style == Sty.Sub ? T.Sub : T.Accent;
                        TextRenderer.DrawText(g, s.Text, f, new Point(x, y), c, TF);
                        x += M(g, s.Text, f).Width;
                    }
                    y += lineH;
                }
            }

            DrawLive(g);
        }

        static double Frac(double mbps)
        {
            if (mbps <= 0) return 0;
            for (int i = 1; i < Stops.Length; i++)
                if (mbps <= Stops[i])
                    return (i - 1 + (mbps - Stops[i - 1]) / (Stops[i] - Stops[i - 1])) / (Stops.Length - 1);
            return 1;
        }

        static string FormatMbps(double v) => v < 10 ? v.ToString("0.0", Inv) : v.ToString("0", Inv);

        static string Ago(DateTime t)
        {
            if (t == DateTime.MinValue) return "";
            return t.Date == DateTime.Today ? "tested " + t.ToString("h:mm tt", Inv)
                 : "tested " + t.ToString("MMM d, h:mm tt", Inv);
        }

        void DrawGauge(Graphics g)
        {
            const float start = 160f, sweep = 220f;
            var arc = new RectangleF(gC.X - gR, gC.Y - gR, gR * 2, gR * 2);
            var st = speed.State;
            bool busy = speed.Busy;
            bool have = busy || Settings.LastMbps >= 0;

            using (var p = new Pen(T.Track, gStroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(p, arc, start, sweep);

            // ticks at the scale stops
            using (var p = new Pen(T.Sub, Math.Max(1f, S)))
            {
                float ri = gR - gStroke * 0.95f, ro = gR - gStroke * 0.65f;
                for (int i = 0; i < Stops.Length; i++)
                {
                    double a = (start + sweep * i / (Stops.Length - 1)) * Math.PI / 180;
                    g.DrawLine(p, gC.X + (float)Math.Cos(a) * ri, gC.Y + (float)Math.Sin(a) * ri,
                                  gC.X + (float)Math.Cos(a) * ro, gC.Y + (float)Math.Sin(a) * ro);
                }
            }

            float f = (float)Frac(shown);
            if (have && f > 0.002f)
            {
                float sw = Math.Max(0.5f, sweep * f);
                if (T.Glow)
                {
                    // soft neon bloom under the arc
                    for (int k = 3; k >= 1; k--)
                        using (var bb = new LinearGradientBrush(new RectangleF(arc.X - gStroke * 2, arc.Y, arc.Width + gStroke * 4, arc.Height),
                                   Color.FromArgb(22 + 8 * (3 - k), T.Label), Color.FromArgb(22 + 8 * (3 - k), T.Accent), 0f))
                        using (var p = new Pen(bb, gStroke * (1f + 0.55f * k)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                            g.DrawArc(p, arc, start, sw);
                }
                using (var br = ArcBrush(new RectangleF(arc.X - gStroke, arc.Y, arc.Width + gStroke * 2, arc.Height), busy ? T.Label : T.Accent))
                using (var p = new Pen(br, gStroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(p, arc, start, sw);
            }

            // number + unit
            string num = !have ? "–" : st == SpeedState.Ping ? "···" : FormatMbps(shown);
            var nsz = M(g, num, fBig);
            int ny = gC.Y - nsz.Height / 2 - (int)(gR * 0.12);
            TextRenderer.DrawText(g, num, fBig, new Point(gC.X - nsz.Width / 2, ny), busy ? T.Label : T.Value, TF);
            var usz = M(g, "Mbps", fSmall);
            TextRenderer.DrawText(g, "Mbps", fSmall, new Point(gC.X - usz.Width / 2, ny + nsz.Height + (int)(1 * S)), T.Sub, TF);

            // test button
            bool h = hover == "test";
            using (var path = Rounded(rTest, rTest.Height / 2))
            {
                using (var b = new SolidBrush(h ? T.Hover : BgAt(rTest.Y + rTest.Height / 2))) g.FillPath(b, path);
                using (var p = new Pen(h ? T.Accent : T.Divider, Math.Max(1f, S))) g.DrawPath(p, path);
            }
            TextRenderer.DrawText(g, busy ? "STOP" : "TEST", fSmallBold, rTest, h ? T.Accent : T.Label,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

            // info column beside the logo
            string l2, l3;
            Color c2 = T.Sub;
            var sv = SpeedServers.Find(Settings.SpeedServer);
            if (st == SpeedState.Ping) { l2 = "measuring ping…"; l3 = sv.Short; c2 = T.Accent; }
            else if (st == SpeedState.Download)
            {
                l2 = $"testing… {Math.Max(0, 8 - (int)speed.Elapsed)}s";
                l3 = sv.Short + (speed.PingMs >= 0 ? $" · {speed.PingMs:0} ms" : "");
                c2 = T.Accent;
            }
            else if (st == SpeedState.Failed) { l2 = "test failed"; l3 = sv.Short + " unreachable"; }
            else if (Settings.LastMbps >= 0)
            {
                l2 = Settings.LastServer + (Settings.LastPing >= 0 ? $" · {Settings.LastPing:0} ms" : "");
                l3 = Ago(Settings.LastAt);
            }
            else { l2 = "press TEST to measure"; l3 = sv.Short; }

            int lh1 = M(g, "Download", fBold).Height, lh2 = M(g, "Ag", fSmall).Height + (int)(3 * S);
            int total = lh1 + (int)(4 * S) + lh2 * 2;
            int iy = pad + (headerBottom - pad - total) / 2;
            TextRenderer.DrawText(g, "Download", fBold, new Point(infoX, iy), T.Label, TF);
            iy += lh1 + (int)(4 * S);
            TextRenderer.DrawText(g, l2, fSmall, new Point(infoX, iy), c2, TF);
            TextRenderer.DrawText(g, l3, fSmall, new Point(infoX, iy + lh2), T.Sub, TF);
        }

        Color BgAt(int y) => T.BgAt(ClientSize.Height > 0 ? y / (float)ClientSize.Height : 0);

        Brush ArcBrush(RectangleF r, Color solid)
        {
            if (!T.Glow) return new SolidBrush(solid);
            var rr = new RectangleF(r.X - 1, r.Y, r.Width + 2, Math.Max(1, r.Height));
            return new LinearGradientBrush(rr, T.Label, T.Accent, 0f);
        }

        void DrawName(Graphics g, int x, int y)
        {
            TextRenderer.DrawText(g, user, fBold, new Point(x, y), T.Label, TF);
            x += M(g, user, fBold).Width;
            TextRenderer.DrawText(g, "@", fBold, new Point(x, y), T.Sub, TF);
            x += M(g, "@", fBold).Width;
            TextRenderer.DrawText(g, host, fBold, new Point(x, y), T.Label, TF);
        }

        Bitmap MakeBlur()
        {
            int m = (int)(8 * S);
            var b = new Bitmap(rName.Width + 2 * m, rName.Height + 2 * m, PixelFormat.Format32bppArgb);
            var nb = BgAt(rName.Y + rName.Height / 2);
            using (var g = Graphics.FromImage(b)) { g.Clear(nb); DrawName(g, m, m); }
            using (var ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                int f = Math.Max(4, (int)(lineH / 3.2f));
                for (int pass = 0; pass < 2; pass++)
                {
                    using (var small = new Bitmap(Math.Max(1, b.Width / f), Math.Max(1, b.Height / f), PixelFormat.Format32bppArgb))
                    {
                        using (var g = Graphics.FromImage(small))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.DrawImage(b, new Rectangle(0, 0, small.Width, small.Height), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, ia);
                        }
                        using (var g = Graphics.FromImage(b))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.Clear(nb);
                            g.DrawImage(small, new Rectangle(0, 0, b.Width, b.Height), 0, 0, small.Width, small.Height, GraphicsUnit.Pixel, ia);
                        }
                    }
                }
            }
            return b;
        }

        void DrawIcon(Graphics g, string key, Rectangle r, string glyph)
        {
            bool h = hover == key;
            if (h)
                using (var b = new SolidBrush(T.Hover))
                using (var path = Rounded(r, (int)(5 * S)))
                    g.FillPath(b, path);
            TextRenderer.DrawText(g, glyph, fIcon, r, h ? T.Accent : T.Sub,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        static GraphicsPath Rounded(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static string Pct(float v) => v < 0 ? "–" : Math.Round(v).ToString("0", Inv) + "%";

        void DrawLive(Graphics g)
        {
            var s = sampler.Snap;
            string head = (Settings.LiveOpen ? "▼" : "▶") + " LIVE";
            TextRenderer.DrawText(g, head, fBold, new Point(pad, liveTop), hover == "live" ? T.Accent : T.Label, TF);

            if (!Settings.LiveOpen)
            {
                string sum = !s.Ready ? "warming up…"
                    : $"CPU {Pct(s.Cpu)} · RAM {Pct(s.Ram)} · GPU {Pct(s.Gpu)}" + (s.GpuTemp >= 0 ? $" {s.GpuTemp:0}°C" : "");
                TextRenderer.DrawText(g, sum, fVal, new Point(valX, liveTop), T.Sub, TF);
                return;
            }

            int y = liveTop + lineH + (int)(6 * S);
            double vPct = s.VramTotalGB > 0 ? s.VramUsedGB / s.VramTotalGB * 100 : -1;
            var meters = new (string label, float pct, string extra)[]
            {
                ("CPU", s.Cpu, ""),
                ("RAM", s.Ram, s.RamTotalGB > 0 ? $"{s.RamUsedGB:0.0} / {s.RamTotalGB:0.0} GB" : ""),
                ("GPU", s.Gpu, s.GpuTemp >= 0 ? $"{s.GpuTemp:0}°C" : ""),
                ("VRAM", (float)vPct, s.VramTotalGB > 0 ? $"{s.VramUsedGB:0.0} / {s.VramTotalGB:0.0} GB" : "n/a"),
            };
            int bh = Math.Max(4, (int)(lineH * 0.38f));
            foreach (var m in meters)
            {
                TextRenderer.DrawText(g, m.label, fBold, new Point(pad + charW * 2, y), T.Sub, TF);
                var track = new Rectangle(valX, y + (lineH - bh) / 2 - (int)(1 * S), barW, bh);
                using (var b = new SolidBrush(T.Track)) using (var p = Rounded(track, bh / 2)) g.FillPath(b, p);
                if (m.pct > 0)
                {
                    int fw = Math.Max(bh, (int)(barW * Math.Min(100f, m.pct) / 100f));
                    using (var b = ArcBrush(track, T.Accent)) using (var p = Rounded(new Rectangle(track.X, track.Y, fw, bh), bh / 2)) g.FillPath(b, p);
                }
                int x = valX + barW + charW * 2;
                string pct = m.pct < 0 ? "" : Pct(m.pct);
                TextRenderer.DrawText(g, pct, fVal, new Point(x, y), T.Value, TF);
                x += M(g, "100% ", fVal).Width + charW;
                TextRenderer.DrawText(g, m.extra, fVal, new Point(m.pct < 0 ? valX + barW + charW * 2 : x, y), T.Sub, TF);
                y += lineH;
            }
        }

        // ---------------- mouse ----------------
        string HitTest(Point p)
        {
            if (rEye.Contains(p)) return "eye";
            if (rPal.Contains(p)) return "pal";
            if (rPlus.Contains(p)) return "plus";
            if (rMinus.Contains(p)) return "minus";
            if (rLive.Contains(p)) return "live";
            if (rTest.Contains(p)) return "test";
            return null;
        }

        static string TipFor(string key)
        {
            switch (key)
            {
                case "eye": return "Blur / show name  (Ctrl+B)";
                case "pal": return "Theme  (Ctrl+T cycles)";
                case "plus": return "Larger text  (Ctrl +)";
                case "minus": return "Smaller text  (Ctrl −)";
                case "live": return "Show / hide live meters  (Ctrl+L)";
                case "test": return "Run / stop download speed test (right-click for servers)";
                default: return "";
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var h = HitTest(e.Location);
            if (h != hover)
            {
                hover = h;
                Cursor = h != null ? Cursors.Hand : Cursors.Default;
                tip.SetToolTip(this, TipFor(h));
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover != null) { hover = null; Cursor = Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Right) { menu.Show(this, e.Location); return; }
            if (e.Button != MouseButtons.Left) return;
            switch (HitTest(e.Location))
            {
                case "eye": ToggleBlur(); break;
                case "pal": themeMenu.Show(this, new Point(rPal.Right, rPal.Bottom + (int)(2 * S)), ToolStripDropDownDirection.BelowLeft); break;
                case "plus": ChangeFont(+1); break;
                case "minus": ChangeFont(-1); break;
                case "live": ToggleLive(); break;
                case "test": ToggleSpeed(); break;
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if ((ModifierKeys & Keys.Control) != 0) ChangeFont(e.Delta > 0 ? +1 : -1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { speed.Cancel(); anim.Dispose(); fBig?.Dispose(); fSmall?.Dispose(); fSmallBold?.Dispose(); timer.Dispose(); tip.Dispose(); DropBlur(); fVal?.Dispose(); fBold?.Dispose(); fIcon?.Dispose(); }
            base.Dispose(disposing);
        }
    }

    // ---------------- themed context menus ----------------
    sealed class ThemedColors : ProfessionalColorTable
    {
        readonly Theme T;
        public ThemedColors(Theme t) { T = t; UseSystemColors = false; }
        public override Color ToolStripDropDownBackground => T.Bg;
        public override Color ImageMarginGradientBegin => T.Bg;
        public override Color ImageMarginGradientMiddle => T.Bg;
        public override Color ImageMarginGradientEnd => T.Bg;
        public override Color MenuBorder => T.Divider;
        public override Color MenuItemBorder => T.Divider;
        public override Color MenuItemSelected => T.Hover;
        public override Color MenuItemSelectedGradientBegin => T.Hover;
        public override Color MenuItemSelectedGradientEnd => T.Hover;
        public override Color MenuItemPressedGradientBegin => T.Hover;
        public override Color MenuItemPressedGradientEnd => T.Hover;
        public override Color SeparatorDark => T.Divider;
        public override Color SeparatorLight => T.Bg;
        public override Color CheckBackground => T.Hover;
        public override Color CheckSelectedBackground => T.Hover;
        public override Color CheckPressedBackground => T.Hover;
    }

    sealed class ThemedRenderer : ToolStripProfessionalRenderer
    {
        readonly Theme T;
        public ThemedRenderer(Theme t) : base(new ThemedColors(t)) { T = t; RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? T.Sub : (e.Item.Tag as Theme) == T ? T.Accent : T.Value;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = T.Sub;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            r.Inflate(2, 2);
            using (var b = new SolidBrush(T.Hover)) e.Graphics.FillRectangle(b, r);
            TextRenderer.DrawText(e.Graphics, "✓", e.Item.Font, r, T.Accent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}
