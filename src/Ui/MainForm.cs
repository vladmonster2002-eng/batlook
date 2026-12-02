// BatLook — the main window

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace BatLook
{
    // actions of the taskbar widget that the main window can trigger
    static class AppActions
    {
        public static Action OpenWizard, OpenInspector, CheckUpdates, StartUpdate, ResetPosition, RedrawWidget, NotifySample, Uninstall;

        public static void Run(Action a) { if (a != null) a(); }
    }

    // ---------------------------------------------------------------------------------------------
    // Main window
    // ---------------------------------------------------------------------------------------------
    class MainForm : Form
    {
        static MainForm instance;

        public static void Open(string page)
        {
            if (instance == null || instance.IsDisposed) { instance = new MainForm(); instance.Show(); }
            if (instance.WindowState == FormWindowState.Minimized) instance.WindowState = FormWindowState.Normal;
            if (page != null) instance.Go(page);
            instance.Activate();
            instance.BringToFront();
        }

        public static void NotifyChanged()
        {
            var f = instance;
            if (f == null || f.IsDisposed || !f.IsHandleCreated) return;
            try { f.BeginInvoke((Action)f.OnDevicesChanged); } catch { }
        }

        class NavItem
        {
            public string Id, Title, Glyph;
            public RectangleF Rect;
        }

        readonly List<NavItem> nav = new List<NavItem>();
        readonly Panel side = new Panel(), content = new Panel();
        string page = "devices";
        int hoverNav = -1;
        readonly FlowLayoutPanel tiles = new FlowLayoutPanel();
        string tileKey = "";
        readonly ContextMenuStrip tileMenu = new ContextMenuStrip();
        // history page state
        string histDevice;
        int histRange = 0;   // 0 = 24 h, 1 = 7 d, 2 = 30 d, 3 = all
        HistoryChart chart;
        StatCard statNow, statRate, statLeft;
        readonly System.Windows.Forms.Timer refresh = new System.Windows.Forms.Timer();

        public MainForm()
        {
            Text = "BatLook";
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.F(9.5f, false);
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            ClientSize = new Size(Theme.Px(1080), Theme.Px(700));
            MinimumSize = new Size(Theme.Px(860), Theme.Px(560));
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            nav.Add(new NavItem { Id = "devices", Title = "Устройства", Glyph = "" });
            nav.Add(new NavItem { Id = "history", Title = "История заряда", Glyph = "" });
            nav.Add(new NavItem { Id = "notify", Title = "Уведомления", Glyph = "" });
            nav.Add(new NavItem { Id = "settings", Title = "Настройки", Glyph = "" });
            nav.Add(new NavItem { Id = "dev", Title = "Разработчикам", Glyph = "" });
            nav.Add(new NavItem { Id = "about", Title = "О программе", Glyph = "" });

            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(side, true, null);
            side.Dock = DockStyle.Left;
            side.Width = Theme.Px(232);
            side.BackColor = Theme.Side;
            side.Paint += PaintSide;
            side.MouseMove += (s, e) =>
            {
                int h = -1;
                for (int i = 0; i < nav.Count; i++) if (nav[i].Rect.Contains(e.Location)) h = i;
                if (h != hoverNav) { hoverNav = h; side.Cursor = h >= 0 || UpdateRect().Contains(e.Location) ? Cursors.Hand : Cursors.Default; side.Invalidate(); }
                else side.Cursor = h >= 0 || UpdateRect().Contains(e.Location) ? Cursors.Hand : Cursors.Default;
            };
            side.MouseLeave += (s, e) => { hoverNav = -1; side.Invalidate(); };
            side.MouseClick += (s, e) =>
            {
                foreach (var n in nav) if (n.Rect.Contains(e.Location)) { Go(n.Id); return; }
                if (Updater.Available != null && UpdateRect().Contains(e.Location)) AppActions.Run(AppActions.StartUpdate);
            };

            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(content, true, null);
            content.Dock = DockStyle.Fill;
            content.BackColor = Theme.Bg;
            content.AutoScroll = true;
            content.Padding = new Padding(Theme.Px(36), Theme.Px(28), Theme.Px(28), Theme.Px(28));

            Controls.Add(content);
            Controls.Add(side);

            tiles.BackColor = Theme.Bg;
            tiles.AutoSize = true;
            tiles.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            tiles.WrapContents = true;

            refresh.Interval = 30000;
            refresh.Tick += (s, e) => { if (page == "devices") { foreach (Control c in tiles.Controls) c.Invalidate(); } else if (page == "history") LoadHistory(); };
            refresh.Start();
            // pages are laid out for the current width: rebuild after resizing / maximizing
            ResizeEnd += (s, e) => Go(page);
            SizeChanged += (s, e) => { if (WindowState != lastState) { lastState = WindowState; if (WindowState != FormWindowState.Minimized) Go(page); } };
        }

        FormWindowState lastState = FormWindowState.Normal;

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Go(page);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitle(this);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            refresh.Stop();
            base.OnFormClosed(e);
        }

        RectangleF UpdateRect()
        {
            float s = Theme.Scale;
            return new RectangleF(16 * s, side.Height - 92 * s, side.Width - 32 * s, 40 * s);
        }

        void PaintSide(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float s = Theme.Scale;

            // logo
            var logo = new RectangleF(22 * s, 26 * s, 34 * s, 34 * s);
            using (var lp = Theme.Round(logo, 10 * s))
            {
                Theme.Glow(g, lp, Theme.Accent, 0.7f);
                using (var b = new LinearGradientBrush(logo, Theme.Accent, Theme.Accent3, 45f)) g.FillPath(b, lp);
            }
            var sfC = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var b = new SolidBrush(Theme.Bg)) g.DrawString("", Theme.Icons(14f), b, logo, sfC);
            using (var b = new SolidBrush(Theme.Text)) g.DrawString("BatLook", Theme.F(15f, true), b, logo.Right + 10 * s, logo.Y - 2 * s);
            using (var b = new SolidBrush(Theme.Dim)) g.DrawString("версия " + Updater.Current, Theme.F(8f, false), b, logo.Right + 12 * s, logo.Y + 22 * s);

            float y = 96 * s;
            for (int i = 0; i < nav.Count; i++)
            {
                var n = nav[i];
                n.Rect = new RectangleF(12 * s, y, side.Width - 24 * s, 44 * s);
                bool sel = n.Id == page;
                if (sel || i == hoverNav)
                    using (var p = Theme.Round(n.Rect, 10 * s))
                    {
                        if (sel)
                        {
                            using (var b = new LinearGradientBrush(n.Rect, Color.FromArgb(60, Theme.Accent), Color.FromArgb(10, Theme.Accent2), 0f)) g.FillPath(b, p);
                        }
                        else using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
                    }
                if (sel)
                {
                    var bar = new RectangleF(n.Rect.X, n.Rect.Y + 10 * s, 3 * s, n.Rect.Height - 20 * s);
                    using (var bp = Theme.Round(bar, 1.5f * s))
                    {
                        Theme.Glow(g, bp, Theme.Accent, 1f);
                        using (var b = new SolidBrush(Theme.Accent)) g.FillPath(b, bp);
                    }
                }
                Color fg = sel ? Theme.Text : (i == hoverNav ? Theme.Text : Theme.Sub);
                using (var b = new SolidBrush(sel ? Theme.Accent : fg))
                    g.DrawString(n.Glyph, Theme.Icons(12f), b, new RectangleF(n.Rect.X + 12 * s, n.Rect.Y, 26 * s, n.Rect.Height), sfC);
                var sfL = new StringFormat { LineAlignment = StringAlignment.Center };
                using (var b = new SolidBrush(fg))
                    g.DrawString(n.Title, Theme.F(10f, sel), b, new RectangleF(n.Rect.X + 46 * s, n.Rect.Y, n.Rect.Width - 50 * s, n.Rect.Height), sfL);
                y += 48 * s;
            }

            // update badge
            if (Updater.Available != null)
            {
                var r = UpdateRect();
                using (var p = Theme.Round(r, 10 * s))
                {
                    Theme.Glow(g, p, Theme.Accent2, 0.8f);
                    using (var b = new LinearGradientBrush(r, Theme.Accent, Theme.Accent2, 0f)) g.FillPath(b, p);
                }
                using (var b = new SolidBrush(Theme.Bg)) g.DrawString("Обновить до " + Updater.Available, Theme.F(9.5f, true), b, r, sfC);
            }
            using (var b = new SolidBrush(Theme.Dim))
                g.DrawString("github.com/vladmonster2002-eng/batlook", Theme.F(7.5f, false), b, 18 * s, side.Height - 34 * s);
        }

        // ---------------------------------------------------------------- pages

        public void Go(string id)
        {
            page = id;
            side.Invalidate();
            content.SuspendLayout();
            // the tile panel is reused between visits: take it out before the old page is disposed
            if (tiles.Parent != null) tiles.Parent.Controls.Remove(tiles);
            var old = new List<Control>();
            foreach (Control c in content.Controls) old.Add(c);
            content.Controls.Clear();
            foreach (var c in old) c.Dispose();
            content.AutoScrollPosition = new Point(0, 0);
            chart = null;
            switch (id)
            {
                case "devices": BuildDevices(); break;
                case "history": BuildHistory(); break;
                case "notify": BuildNotify(); break;
                case "settings": BuildSettings(); break;
                case "dev": BuildDev(); break;
                default: BuildAbout(); break;
            }
            content.ResumeLayout();
        }

        int Inner { get { return Math.Max(Theme.Px(400), content.ClientSize.Width - content.Padding.Horizontal - Theme.Px(8)); } }

        // vertical stack inside the content area
        FlowLayoutPanel Stack()
        {
            var f = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Theme.Bg,
                Location = new Point(content.Padding.Left, content.Padding.Top),
                Margin = new Padding(0)
            };
            content.Controls.Add(f);
            return f;
        }

        Control Header(string title, string sub)
        {
            var p = new Panel { Size = new Size(Inner, Theme.Px(sub.Length > 0 ? 78 : 56)), BackColor = Theme.Bg, Margin = new Padding(0, 0, 0, Theme.Px(12)) };
            p.Paint += (o, e) =>
            {
                var g = e.Graphics;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                using (var b = new SolidBrush(Theme.Text)) g.DrawString(title, Theme.F(20f, true), b, -2, 0);
                if (sub.Length > 0) using (var b = new SolidBrush(Theme.Sub)) g.DrawString(sub, Theme.F(10f, false), b, 0, Theme.Px(44));
            };
            return p;
        }

        Control SectionTitle(string t)
        {
            var l = new Label { Text = t.ToUpperInvariant(), AutoSize = true, ForeColor = Theme.Dim, Font = Theme.F(8.5f, true), Margin = new Padding(2, Theme.Px(14), 0, Theme.Px(8)) };
            return l;
        }

        // ---- devices
        void BuildDevices()
        {
            var st = Stack();
            int connected = 0;
            var list = Devices.Ordered(false);
            foreach (var d in list) if (d.Connected) connected++;
            st.Controls.Add(Header("Устройства", list.Count == 0 ? "Пока ничего не найдено — подключите донгл или найдите устройство мастером"
                                                                  : "Подключено " + connected + " из " + list.Count + "   ·   щёлкните «⋯» или правой кнопкой по плитке, чтобы настроить"));
            st.Controls.Add(tiles);
            tileKey = "";
            RebuildTiles();
        }

        void RebuildTiles()
        {
            var list = Devices.Ordered(false);
            var ids = new List<string>();
            foreach (var d in list) ids.Add(d.P.Id);
            string key = string.Join("|", ids.ToArray());
            if (key == tileKey) { foreach (Control c in tiles.Controls) c.Invalidate(); return; }
            tileKey = key;
            tiles.SuspendLayout();
            var oldTiles = new List<Control>();
            foreach (Control c in tiles.Controls) oldTiles.Add(c);
            tiles.Controls.Clear();
            foreach (var c in oldTiles) c.Dispose();
            foreach (var d in list)
            {
                var t = new DeviceTile(d);
                t.MenuRequested = ShowTileMenu;
                t.DoubleClick += (s, e) => { histDevice = ((DeviceTile)s).D.P.Id; Go("history"); };
                tiles.Controls.Add(t);
            }
            var add = new AddTile();
            add.Click += (s, e) => AppActions.Run(AppActions.OpenWizard);
            tiles.Controls.Add(add);
            LayoutTiles();
            tiles.ResumeLayout();
        }

        void LayoutTiles()
        {
            tiles.MaximumSize = new Size(Inner + Theme.Px(16), 0);
            tiles.MinimumSize = new Size(Inner, 0);
        }

        void OnDevicesChanged()
        {
            if (page == "devices") RebuildTiles();
            side.Invalidate();
        }

        void ShowTileMenu(DeviceTile t)
        {
            var d = t.D;
            tileMenu.Items.Clear();
            var rename = new ToolStripMenuItem("Переименовать…");
            rename.Click += (s, e) =>
            {
                string n = DarkPrompt.Ask(this, "Название устройства", d.P.Name);
                if (n != null && n.Trim().Length > 0) { Devices.SetName(d, n.Trim()); t.Invalidate(); AppActions.Run(AppActions.RedrawWidget); }
            };
            var icon = new ToolStripMenuItem("Иконка");
            foreach (var ty in new[] { "mouse", "headset", "keyboard", "gamepad", "other" })
            {
                var tt = ty;
                var it = new ToolStripMenuItem(Theme.TypeName(ty)) { Checked = d.P.Type == ty };
                it.Click += (s, e) => { Devices.SetType(d, tt); t.Invalidate(); AppActions.Run(AppActions.RedrawWidget); };
                icon.DropDownItems.Add(it);
            }
            var show = new ToolStripMenuItem("Показывать на панели задач") { Checked = !d.Hidden };
            show.Click += (s, e) => { Devices.SetHidden(d, !d.Hidden); t.Invalidate(); AppActions.Run(AppActions.RedrawWidget); };
            var hist = new ToolStripMenuItem("История заряда");
            hist.Click += (s, e) => { histDevice = d.P.Id; Go("history"); };
            var left = new ToolStripMenuItem("Левее на плитках");
            left.Click += (s, e) => { Devices.MoveInOrder(d, -1); tileKey = ""; RebuildTiles(); };
            var right = new ToolStripMenuItem("Правее на плитках");
            right.Click += (s, e) => { Devices.MoveInOrder(d, 1); tileKey = ""; RebuildTiles(); };
            var cal = new ToolStripMenuItem("Сейчас заряжено на 100% (калибровка)") { Enabled = d.P.Protocol != "bluetooth" && d.Connected && d.Raw > 0 };
            cal.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "Устройство «" + d.P.Name + "» сейчас заряжено полностью?\n\nBatLook запомнит текущее значение (" + d.Raw + ") как 100%.",
                                    "BatLook — калибровка", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                { Calibration.Set(d, d.Raw, false); t.Invalidate(); }
            };
            var calReset = new ToolStripMenuItem("Сбросить калибровку") { Enabled = d.P.CalibratedMax > 0 };
            calReset.Click += (s, e) => { Calibration.Reset(d); t.Invalidate(); };
            tileMenu.Items.AddRange(new ToolStripItem[] { rename, icon, show, new ToolStripSeparator(), hist, left, right, new ToolStripSeparator(), cal, calReset });
            if (d.P.Source == "profiles.ini")
            {
                var del = new ToolStripMenuItem("Удалить профиль…");
                del.Click += (s, e) =>
                {
                    if (MessageBox.Show(this, "Удалить профиль «" + d.P.Name + "»?\n\nBatLook перезапустится.", "BatLook", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    try { Profiles.DeleteUser(d.P.Id); History.Forget(d.P.Id); }
                    catch (Exception ex) { MessageBox.Show(this, "Не удалось удалить: " + ex.Message, "BatLook"); return; }
                    Process.Start(Application.ExecutablePath, "--updated");
                    Application.Exit();
                };
                tileMenu.Items.Add(new ToolStripSeparator());
                tileMenu.Items.Add(del);
            }
            Theme.Tall(tileMenu);
            tileMenu.Show(Cursor.Position);
        }

        // ---- history
        void BuildHistory()
        {
            var st = Stack();
            st.Controls.Add(Header("История заряда", "Записывается каждые 5 минут, пока устройство подключено. Зелёным — зарядка."));

            var devs = new List<DeviceState>();
            var names = new Dictionary<string, string>();
            var data = History.Load(names);
            foreach (var d in Devices.Ordered(true)) if (data.ContainsKey(d.P.Id)) devs.Add(d);
            if (devs.Count == 0)
            {
                st.Controls.Add(new SettingRow("Пока нет данных", "Загляните сюда через полчаса — BatLook начнёт рисовать график, как только накопит несколько точек.", null, Inner));
                return;
            }
            if (histDevice == null || !devs.Exists(x => x.P.Id == histDevice)) histDevice = devs[0].P.Id;

            var devRow = new FlowLayoutPanel { AutoSize = true, BackColor = Theme.Bg, Margin = new Padding(0, 0, 0, Theme.Px(4)), MaximumSize = new Size(Inner, 0) };
            foreach (var d in devs)
            {
                var pill = new NeonPill(d.P.Name) { Selected = d.P.Id == histDevice, Tag2 = d.P.Id };
                pill.Click += (s, e) => { histDevice = (string)((NeonPill)s).Tag2; Go("history"); };
                devRow.Controls.Add(pill);
            }
            st.Controls.Add(devRow);
            var rangeRow = new FlowLayoutPanel { AutoSize = true, BackColor = Theme.Bg, Margin = new Padding(0, 0, 0, Theme.Px(10)) };
            string[] rn = { "24 часа", "7 дней", "30 дней", "Всё время" };
            for (int i = 0; i < rn.Length; i++)
            {
                var pill = new NeonPill(rn[i]) { Selected = i == histRange, Tag2 = i };
                pill.Click += (s, e) => { histRange = (int)((NeonPill)s).Tag2; Go("history"); };
                rangeRow.Controls.Add(pill);
            }
            st.Controls.Add(rangeRow);

            chart = new HistoryChart { Size = new Size(Inner, Theme.Px(320)), Margin = new Padding(0, 0, 0, Theme.Px(14)) };
            st.Controls.Add(chart);
            var stats = new FlowLayoutPanel { AutoSize = true, BackColor = Theme.Bg };
            statNow = new StatCard { Title = "Сейчас" };
            statRate = new StatCard { Title = "Средний расход", Accent = Theme.Accent2 };
            statLeft = new StatCard { Title = "Хватит примерно на", Accent = Theme.Accent3 };
            stats.Controls.AddRange(new Control[] { statNow, statRate, statLeft });
            st.Controls.Add(stats);
            LoadHistory();
        }

        void LoadHistory()
        {
            if (chart == null || histDevice == null) return;
            var names = new Dictionary<string, string>();
            var data = History.Load(names);
            List<HistPoint> all;
            if (!data.TryGetValue(histDevice, out all)) all = new List<HistPoint>();
            DateTime t1 = DateTime.Now, t0;
            switch (histRange)
            {
                case 0: t0 = t1.AddHours(-24); break;
                case 1: t0 = t1.AddDays(-7); break;
                case 2: t0 = t1.AddDays(-30); break;
                default: t0 = all.Count > 0 ? all[0].T : t1.AddHours(-24); break;
            }
            var pts = History.RemoveSpikes(all.FindAll(p => p.T >= t0 && p.T <= t1));
            chart.From = t0; chart.To = t1; chart.Points = pts;
            chart.Invalidate();

            double drop = 0, hours = 0;
            for (int i = 1; i < pts.Count; i++)
            {
                var a = pts[i - 1]; var b = pts[i];
                double dh = (b.T - a.T).TotalHours;
                if (a.Charging || b.Charging || dh <= 0 || dh > 0.5 || b.Pct > a.Pct) continue;
                drop += a.Pct - b.Pct; hours += dh;
            }
            if (pts.Count > 0)
            {
                var cur = pts[pts.Count - 1];
                statNow.Value = cur.Pct + "%";
                statNow.Note = cur.Charging ? "заряжается" : "записано " + cur.T.ToString("HH:mm");
            }
            else { statNow.Value = "—"; statNow.Note = ""; }
            if (hours >= 1 && drop > 0)
            {
                double rate = drop / hours;
                statRate.Value = rate.ToString("0.0") + "% / ч";
                statRate.Note = "без учёта зарядки";
                statLeft.Value = pts.Count > 0 && !pts[pts.Count - 1].Charging ? History.FormatHours(pts[pts.Count - 1].Pct / rate) : "—";
                statLeft.Note = "при таком расходе";
            }
            else
            {
                statRate.Value = "—"; statRate.Note = "нужен час данных без зарядки";
                statLeft.Value = "—"; statLeft.Note = "";
            }
            statNow.Invalidate(); statRate.Invalidate(); statLeft.Invalidate();
        }

        // ---- notifications
        NeonToggle BoolToggle(string key, bool def, Action after)
        {
            var t = new NeonToggle(Settings.GetBool(key, def));
            t.Changed += (s, e) => { Settings.SetBool(key, ((NeonToggle)s).On); if (after != null) after(); };
            return t;
        }

        ComboBox LevelBox(string key, int def, int[] values)
        {
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Width = Theme.Px(80), Font = Theme.F(10f, false) };
            int cur = Settings.GetInt(key, def);
            foreach (int v in values) cb.Items.Add(v + "%");
            int idx = Array.IndexOf(values, cur);
            cb.SelectedIndex = idx >= 0 ? idx : 0;
            cb.SelectedIndexChanged += (s, e) => Settings.Set(key, values[cb.SelectedIndex].ToString());
            return cb;
        }

        void BuildNotify()
        {
            var st = Stack();
            st.Controls.Add(Header("Уведомления", "Всплывают справа над панелью задач. Во время игр и видео на весь экран — ждут, пока вы выйдете."));
            int w = Inner;
            st.Controls.Add(SectionTitle("Когда показывать"));
            st.Controls.Add(new SettingRow("Мало заряда", "Один раз, когда заряд опустится до порога", BoolToggle("notify_low", true, null), w));
            st.Controls.Add(new SettingRow("Порог «мало заряда»", "", LevelBox("notify_low_level", 20, new[] { 10, 15, 20, 25, 30, 40 }), w));
            st.Controls.Add(new SettingRow("Критически мало", "Напоминание поставить на зарядку", BoolToggle("notify_critical", true, null), w));
            st.Controls.Add(new SettingRow("Порог «критически мало»", "", LevelBox("notify_critical_level", 10, new[] { 3, 5, 7, 10, 15 }), w));
            st.Controls.Add(new SettingRow("Заряжено полностью", "Когда устройство на зарядке дошло до 100%", BoolToggle("notify_full", true, null), w));
            st.Controls.Add(new SettingRow("Подключение и отключение", "Когда устройство появилось или пропало", BoolToggle("notify_connect", false, null), w));
            st.Controls.Add(SectionTitle("Проверка"));
            var sample = new NeonButton("Показать пример", NeonButton.Kind.Primary) { Glyph = "" };
            sample.Click += (s, e) => AppActions.Run(AppActions.NotifySample);
            st.Controls.Add(sample);
        }

        // ---- settings
        void BuildSettings()
        {
            var st = Stack();
            st.Controls.Add(Header("Настройки", ""));
            int w = Inner;
            st.Controls.Add(SectionTitle("Общие"));
            var auto = new NeonToggle(Settings.Autostart);
            auto.Changed += (s, e) => { try { Settings.Autostart = ((NeonToggle)s).On; } catch { } ((NeonToggle)s).On = Settings.Autostart; };
            st.Controls.Add(new SettingRow("Запускать вместе с Windows", "BatLook появится на панели задач сразу после входа в систему", auto, w));
            st.Controls.Add(new SettingRow("Показывать отключённые устройства", "Выключите, чтобы значки выключенных устройств пропадали с панели задач",
                                           BoolToggle("show_disconnected", true, () => AppActions.Run(AppActions.RedrawWidget)), w));
            var reset = new NeonButton("Вернуть", NeonButton.Kind.Normal) { Width = Theme.Px(120) };
            reset.Click += (s, e) => AppActions.Run(AppActions.ResetPosition);
            st.Controls.Add(new SettingRow("Положение на панели задач", "Плашку можно перетащить мышкой; эта кнопка вернёт её к стрелке трея", reset, w));

            st.Controls.Add(SectionTitle("Обновления"));
            var check = new NeonButton(Updater.Available != null ? "Обновить до " + Updater.Available : "Проверить", Updater.Available != null ? NeonButton.Kind.Primary : NeonButton.Kind.Normal) { Width = Theme.Px(170) };
            check.Click += (s, e) => AppActions.Run(Updater.Available != null ? AppActions.StartUpdate : AppActions.CheckUpdates);
            st.Controls.Add(new SettingRow("Версия " + Updater.Current, "Обновления приходят из репозитория на GitHub и ставятся одной кнопкой", check, w));
        }

        // ---- developer
        void BuildDev()
        {
            var st = Stack();
            st.Controls.Add(Header("Разработчикам", "Инструменты, которыми разбирались протоколы устройств. Всё только читает данные — устройствам ничего не отправляется."));
            int w = Inner;
            Func<string, NeonButton.Kind, Action, NeonButton> btn = (t, k, a) =>
            {
                var b = new NeonButton(t, k) { Width = Theme.Px(170) };
                b.Click += (s, e) => a();
                return b;
            };
            st.Controls.Add(new SettingRow("Просмотр сообщений устройств", "Живой поток HID-сообщений любого устройства, чтение feature-отчётов",
                btn("Открыть", NeonButton.Kind.Primary, () => AppActions.Run(AppActions.OpenInspector)), w));
            st.Controls.Add(new SettingRow("Мастер поиска устройства", "Запись сообщений донгла и поиск байта с зарядом",
                btn("Запустить", NeonButton.Kind.Normal, () => AppActions.Run(AppActions.OpenWizard)), w));
            st.Controls.Add(new SettingRow("Папка данных", "Настройки, свои профили, история, журналы мастера",
                btn("Открыть", NeonButton.Kind.Normal, () => { try { Directory.CreateDirectory(Settings.DataDir); Process.Start("explorer.exe", "\"" + Settings.DataDir + "\""); } catch { } }), w));
            st.Controls.Add(new SettingRow("Журнал работы", "batlook_debug.txt рядом с программой",
                btn("Открыть", NeonButton.Kind.Normal, () =>
                {
                    string f = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "batlook_debug.txt");
                    try { if (File.Exists(f)) Process.Start("notepad.exe", "\"" + f + "\""); } catch { }
                }), w));
        }

        // ---- about
        void BuildAbout()
        {
            var st = Stack();
            st.Controls.Add(Header("О программе", "BatLook " + Updater.Current + " — заряд беспроводных устройств на панели задач"));
            int w = Inner;
            var gh = new NeonButton("Открыть", NeonButton.Kind.Normal) { Width = Theme.Px(150), Glyph = "" };
            gh.Click += (s, e) => { try { Process.Start("https://github.com/vladmonster2002-eng/batlook"); } catch { } };
            st.Controls.Add(new SettingRow("Репозиторий на GitHub", "Исходный код, профили устройств, сообщить о проблеме", gh, w));
            st.Controls.Add(new SettingRow("Спасибо", "Протоколы гарнитур — по открытым описаниям HeadsetControl и cloud3s-web-control (только факты о протоколах, без чужого кода).", null, w));
            st.Controls.Add(SectionTitle("Удаление"));
            var un = new NeonButton("Удалить BatLook", NeonButton.Kind.Danger) { Width = Theme.Px(170) };
            un.Click += (s, e) => AppActions.Run(AppActions.Uninstall);
            st.Controls.Add(new SettingRow("Удалить программу", "Уберёт автозапуск, настройки и папку программы", un, w));
        }
    }
}
