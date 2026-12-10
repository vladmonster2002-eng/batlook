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
        public static Action<DeviceState> SetupAgain;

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
            if (Theme.AppIcon != null) Icon = Theme.AppIcon;

            nav.Add(new NavItem { Id = "devices", Title = L.T("Устройства"), Glyph = "" });
            nav.Add(new NavItem { Id = "history", Title = L.T("История заряда"), Glyph = "" });
            nav.Add(new NavItem { Id = "notify", Title = L.T("Уведомления"), Glyph = "" });
            nav.Add(new NavItem { Id = "settings", Title = L.T("Настройки"), Glyph = "" });
            nav.Add(new NavItem { Id = "dev", Title = L.T("Разработчикам"), Glyph = "" });
            nav.Add(new NavItem { Id = "about", Title = L.T("О программе"), Glyph = "" });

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
            using (var b = new SolidBrush(Theme.Dim)) g.DrawString(L.T("версия ") + Updater.Current, Theme.F(8f, false), b, logo.Right + 12 * s, logo.Y + 22 * s);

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
                using (var b = new SolidBrush(Theme.Bg)) g.DrawString(L.T("Обновить до ") + Updater.Available, Theme.F(9.5f, true), b, r, sfC);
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
            st.Controls.Add(Header(L.T("Устройства"), list.Count == 0 ? L.T("Пока ничего не найдено — подключите донгл или найдите устройство мастером")
                                                                  : L.T("Подключено ") + connected + L.T(" из ") + list.Count + L.T("   ·   щёлкните «⋯» или правой кнопкой по плитке, чтобы настроить")));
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
            int n = 0;
            foreach (var d in list)
            {
                var t = new DeviceTile(d);
                t.MenuRequested = ShowTileMenu;
                t.DoubleClick += (s, e) => { histDevice = ((DeviceTile)s).D.P.Id; Go("history"); };
                tiles.Controls.Add(t);
                t.Appear(n++);
            }
            var add = new AddTile();
            add.Click += (s, e) => AppActions.Run(AppActions.OpenWizard);
            tiles.Controls.Add(add);
            add.Appear(n);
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
            var rename = new ToolStripMenuItem(L.T("Переименовать…"));
            rename.Click += (s, e) =>
            {
                string n = DarkPrompt.Ask(this, L.T("Название устройства"), d.P.Name);
                if (n != null && n.Trim().Length > 0) { Devices.SetName(d, n.Trim()); t.Invalidate(); AppActions.Run(AppActions.RedrawWidget); }
            };
            var icon = new ToolStripMenuItem(L.T("Иконка"));
            foreach (var ty in new[] { "mouse", "headset", "keyboard", "gamepad", "other" })
            {
                var tt = ty;
                var it = new ToolStripMenuItem(Theme.TypeName(ty)) { Checked = d.P.Type == ty };
                it.Click += (s, e) => { Devices.SetType(d, tt); t.Invalidate(); AppActions.Run(AppActions.RedrawWidget); };
                icon.DropDownItems.Add(it);
            }
            var show = new ToolStripMenuItem(L.T("Показывать на панели задач")) { Checked = !d.Hidden };
            show.Click += (s, e) => { Devices.SetHidden(d, !d.Hidden); t.Invalidate(); AppActions.Run(AppActions.RedrawWidget); };
            var hist = new ToolStripMenuItem(L.T("История заряда"));
            hist.Click += (s, e) => { histDevice = d.P.Id; Go("history"); };
            var left = new ToolStripMenuItem(L.T("Левее на плитках"));
            left.Click += (s, e) => { Devices.MoveInOrder(d, -1); tileKey = ""; RebuildTiles(); };
            var right = new ToolStripMenuItem(L.T("Правее на плитках"));
            right.Click += (s, e) => { Devices.MoveInOrder(d, 1); tileKey = ""; RebuildTiles(); };
            var cal = new ToolStripMenuItem(L.T("Сейчас заряжено на 100% (калибровка)")) { Enabled = d.P.Protocol != "bluetooth" && !Vendors.IsBuiltIn(d.P.Protocol) && d.Connected && d.Raw > 0 };
            cal.Click += (s, e) =>
            {
                if (DarkDialog.Show(this, L.T("Устройство «") + d.P.Name + L.T("» сейчас заряжено полностью?\n\nBatLook запомнит текущее значение (") + d.Raw + L.T(") как 100%."),
                                    L.T("BatLook — калибровка"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                { Calibration.Set(d, d.Raw, false); t.Invalidate(); }
            };
            var calReset = new ToolStripMenuItem(L.T("Сбросить калибровку")) { Enabled = d.P.CalibratedMax > 0 };
            calReset.Click += (s, e) => { Calibration.Reset(d); t.Invalidate(); };
            // set up from scratch, as the first time (only devices read through a profile: built-in drivers and Bluetooth need no setup)
            bool profiled = (d.P.Protocol == "push" || d.P.Protocol == "request") && d.P.Vid != 0;
            var again = new ToolStripMenuItem(L.T("Настроить заново…")) { Enabled = profiled };
            again.Click += (s, e) =>
            {
                if (DarkDialog.Show(this, L.T("Настроить «") + d.P.Name + L.T("» с нуля, как при первом подключении?\n\n") +
                                    L.T("Понадобится зарядный кабель: BatLook попросит подключить и отключить зарядку, а потом выключить и включить устройство. Текущая настройка и калибровка заменятся, только если вы сохраните результат в конце."),
                                    L.T("Настроить заново"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                if (AppActions.SetupAgain != null) AppActions.SetupAgain(d);
            };
            var standard = new ToolStripMenuItem(L.T("Вернуть стандартную настройку"))
            {
                Visible = d.P.Source == "profiles.ini" && Profiles.HasStandard(d.P.Id)
            };
            standard.Click += (s, e) =>
            {
                if (DarkDialog.Show(this, L.T("Убрать вашу настройку «") + d.P.Name + L.T("» и вернуть ту, что идёт с BatLook?\n\nBatLook перезапустится."),
                                    L.T("Настроить заново"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                try { Profiles.DeleteUser(d.P.Id); }
                catch (Exception ex) { DarkDialog.Show(this, L.T("Не удалось сохранить профиль: ") + ex.Message, "BatLook"); return; }
                Calibration.Reset(d);
                Estimate.Reset(d);
                Process.Start(Application.ExecutablePath, "--updated");
                Application.Exit();
            };
            var report = new ToolStripMenuItem(L.T("Процент правильный? Ответить…"));
            report.Click += (s, e) => ReportDevice(d);
            tileMenu.Items.AddRange(new ToolStripItem[] { rename, icon, show, new ToolStripSeparator(), hist, left, right, new ToolStripSeparator(), cal, calReset,
                                                          again, standard, new ToolStripSeparator(), report });
            if (d.Issues.Count > 0)
            {
                var issue = new ToolStripMenuItem(L.T("Что не так с устройством?…")) { Tag = "accent" };
                issue.Click += (s, e) => ShowIssues(d);
                tileMenu.Items.Insert(0, issue);
                tileMenu.Items.Insert(1, new ToolStripSeparator());
            }
            var del = new ToolStripMenuItem(L.T("Удалить устройство…"));
            del.Click += (s, e) =>
            {
                if (DarkDialog.Show(this, L.T("Удалить «") + d.P.Name + L.T("» из BatLook?\n\nУстройство пропадёт с панели задач и из окна, его история заряда и настройки удалятся. ") +
                                    L.T("Вернуть его можно в Настройках или через «Найти новое устройство»."),
                                    L.T("Удалить устройство"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                Devices.Remove(d);
                AppActions.Run(AppActions.RedrawWidget);
                Go("devices");
            };
            tileMenu.Items.Add(new ToolStripSeparator());
            tileMenu.Items.Add(del);
            Theme.Tall(tileMenu);
            tileMenu.Show(Cursor.Position);
        }

        // self-check findings: explain, send a diagnostic report or hide the warning
        void ShowIssues(DeviceState d)
        {
            bool onlyApps = true;
            lock (d.Issues) foreach (var i in d.Issues) if (!Health.IsVendorApp(i)) onlyApps = false;
            if (onlyApps)
            {
                // not a profile problem: nothing to send, just explain
                var tb = new StringBuilder();
                lock (d.Issues) foreach (var i in d.Issues) tb.Append("• ").Append(Health.Describe(i)).Append("\n");
                var r = DarkDialog.Ask(this, L.T("«") + d.P.Name + L.T("» сейчас не сообщает заряд.") + "\n\n" + tb + "\n" +
                                             L.T("Предупреждение исчезнет само, когда устройство снова ответит."),
                    L.T("Проверка устройства"), MessageBoxIcon.Information,
                    new[] { L.T("Понятно"), L.T("Больше не показывать") },
                    new[] { DialogResult.OK, DialogResult.Ignore });
                if (r == DialogResult.Ignore) Health.Dismiss(d);
                return;
            }
            var sb = new StringBuilder();
            lock (d.Issues) foreach (var i in d.Issues) sb.Append("• ").Append(Health.Describe(i)).Append("\n");
            string text = L.T("BatLook заметил, что показания «") + d.P.Name + L.T("» выглядят странно:") + "\n\n" + sb + "\n" +
                          L.T("Скорее всего, профиль этой модели неточный. Отправьте диагностику — по ней поддержку модели исправят для всех. Отправляются только данные устройства, без личных данных.");
            var a = DarkDialog.Ask(this, text, L.T("Проверка устройства"), MessageBoxIcon.Warning,
                new[] { L.T("Отправить диагностику"), L.T("Всё в порядке, скрыть"), L.T("Отмена") },
                new[] { DialogResult.Yes, DialogResult.Ignore, DialogResult.Cancel });
            if (a == DialogResult.Yes)
                Telemetry.PostAsync(Telemetry.Diagnostic(d, "user:issues", null, -1), ok => Done(ok));
            else if (a == DialogResult.Ignore)
                Health.Dismiss(d);
        }

        void Done(bool ok)
        {
            try
            {
                BeginInvoke(new Action(() => DarkDialog.Show(this,
                    ok ? L.T("Спасибо! Отчёт отправлен — он поможет исправить поддержку этой модели.") : L.T("Не удалось отправить отчёт. Проверьте интернет и попробуйте позже."),
                    "BatLook", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning)));
            }
            catch { }
        }

        // "is the level correct?" — the answer (with diagnostics when it's wrong) goes to the receiver
        void ReportDevice(DeviceState d)
        {
            if (d.Percent >= 0 && d.Connected)
            {
                var a = DarkDialog.Ask(this,
                    L.T("BatLook показывает «") + d.P.Name + "»: " + d.Percent + "%" + (d.Charging ? " (" + L.T("заряжается") + ")" : "") + ".\n\n" +
                    L.T("Это совпадает с фирменной программой или индикатором устройства?"),
                    L.T("Сообщить, как работает"), MessageBoxIcon.Question,
                    new[] { L.T("Да, всё верно"), L.T("Нет, неправильно"), L.T("Отмена") },
                    new[] { DialogResult.Yes, DialogResult.No, DialogResult.Cancel });
                if (a == DialogResult.Cancel) return;
                int real = -1;
                if (a == DialogResult.No)
                {
                    string v = DarkPrompt.Ask(this, L.T("Сколько процентов на самом деле? (можно оставить пустым)"), "");
                    if (v == null) return;
                    int x; if (int.TryParse(v.Trim().TrimEnd('%'), out x) && x >= 0 && x <= 100) real = x;
                }
                Telemetry.PostAsync(Telemetry.Diagnostic(d, "user:feedback", a == DialogResult.Yes, real), ok => Done(ok));
                return;
            }
            if (DarkDialog.Show(this, L.T("Сейчас BatLook не получает данные от «") + d.P.Name + L.T("». Отправить отчёт о проблеме?"),
                                L.T("Сообщить, как работает"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                Telemetry.PostAsync(Telemetry.Diagnostic(d, "user:no_data", false, -1), ok => Done(ok));
        }

        // ---- history
        void BuildHistory()
        {
            var st = Stack();
            st.Controls.Add(Header(L.T("История заряда"), L.T("Записывается каждые 5 минут, пока устройство подключено. Зелёным — зарядка.")));

            var devs = new List<DeviceState>();
            var names = new Dictionary<string, string>();
            var data = History.Load(names);
            foreach (var d in Devices.Ordered(true)) if (data.ContainsKey(d.P.Id)) devs.Add(d);
            if (devs.Count == 0)
            {
                st.Controls.Add(new SettingRow(L.T("Пока нет данных"), L.T("Загляните сюда через полчаса — BatLook начнёт рисовать график, как только накопит несколько точек."), null, Inner));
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
            string[] rn = { L.T("24 часа"), L.T("7 дней"), L.T("30 дней"), L.T("Всё время") };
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
            statNow = new StatCard { Title = L.T("Сейчас") };
            statRate = new StatCard { Title = L.T("Средний расход"), Accent = Theme.Accent2 };
            statLeft = new StatCard { Title = L.T("Хватит примерно на"), Accent = Theme.Accent3 };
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
                statNow.Note = cur.Charging ? L.T("заряжается") : L.T("записано ") + cur.T.ToString("HH:mm");
            }
            else { statNow.Value = "—"; statNow.Note = ""; }
            double useRate = History.UseRate(History.RemoveSpikes(all));   // since the last charge, hours of use only
            if (useRate > 0)
            {
                statRate.Value = useRate.ToString("0.0") + L.T("% / ч");
                statRate.Note = L.T("за час работы, после последней зарядки");
                statLeft.Value = pts.Count > 0 && !pts[pts.Count - 1].Charging ? History.FormatHours(pts[pts.Count - 1].Pct / useRate) : "—";
                statLeft.Note = L.T("работы при таком расходе");
            }
            else if (hours >= 1 && drop > 0)
            {
                double rate = drop / hours;
                statRate.Value = rate.ToString("0.0") + L.T("% / ч");
                statRate.Note = L.T("без учёта зарядки");
                statLeft.Value = pts.Count > 0 && !pts[pts.Count - 1].Charging ? History.FormatHours(pts[pts.Count - 1].Pct / rate) : "—";
                statLeft.Note = L.T("при таком расходе");
            }
            else
            {
                statRate.Value = "—"; statRate.Note = L.T("нужен час данных без зарядки");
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
            st.Controls.Add(Header(L.T("Уведомления"), L.T("Всплывают справа над панелью задач. Во время игр и видео на весь экран — ждут, пока вы выйдете.")));
            int w = Inner;
            st.Controls.Add(SectionTitle(L.T("Когда показывать")));
            st.Controls.Add(new SettingRow(L.T("Мало заряда"), L.T("Один раз, когда заряд опустится до порога"), BoolToggle("notify_low", true, null), w));
            st.Controls.Add(new SettingRow(L.T("Порог «мало заряда»"), "", LevelBox("notify_low_level", 20, new[] { 10, 15, 20, 25, 30, 40 }), w));
            st.Controls.Add(new SettingRow(L.T("Критически мало"), L.T("Напоминание поставить на зарядку"), BoolToggle("notify_critical", true, null), w));
            st.Controls.Add(new SettingRow(L.T("Порог «критически мало»"), "", LevelBox("notify_critical_level", 10, new[] { 3, 5, 7, 10, 15 }), w));
            st.Controls.Add(new SettingRow(L.T("Заряжено полностью"), L.T("Когда устройство на зарядке дошло до 100%"), BoolToggle("notify_full", true, null), w));
            st.Controls.Add(new SettingRow(L.T("Подключение и отключение"), L.T("Когда устройство появилось или пропало"), BoolToggle("notify_connect", false, null), w));
            st.Controls.Add(SectionTitle(L.T("Проверка")));
            var sample = new NeonButton(L.T("Показать пример"), NeonButton.Kind.Primary) { Glyph = "" };
            sample.Click += (s, e) => AppActions.Run(AppActions.NotifySample);
            st.Controls.Add(sample);
        }

        // ---- settings
        void BuildSettings()
        {
            var st = Stack();
            st.Controls.Add(Header(L.T("Настройки"), ""));
            int w = Inner;
            st.Controls.Add(SectionTitle(L.T("Общие")));
            var langBox = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = new Padding(0) };
            string curLang = Settings.Get("lang", "auto");
            string[][] langs = { new[] { "auto", L.T("Авто (как в Windows)") }, new[] { "ru", "Русский" }, new[] { "uk", "Українська" }, new[] { "en", "English" } };
            foreach (var lg in langs)
            {
                var pill = new NeonPill(lg[1]) { Selected = lg[0] == curLang, Tag2 = lg[0], Margin = new Padding(0, 0, Theme.Px(6), 0) };
                pill.Click += (s, e) =>
                {
                    string v = (string)((NeonPill)s).Tag2;
                    if (v == Settings.Get("lang", "auto")) return;
                    Settings.Set("lang", v);
                    foreach (Control c in langBox.Controls) { var np = c as NeonPill; if (np != null) { np.Selected = (string)np.Tag2 == v; np.Invalidate(); } }
                    if (L.Resolve(v) == L.Code) return;
                    if (DarkDialog.Show(this, L.T("Язык изменится после перезапуска BatLook. Перезапустить сейчас?"), "BatLook", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    Process.Start(Application.ExecutablePath, "--updated");
                    Application.Exit();
                };
                langBox.Controls.Add(pill);
            }
            langBox.AutoSize = false;
            langBox.Size = langBox.PreferredSize;
            st.Controls.Add(new SettingRow(L.T("Язык интерфейса"), "", langBox, w));
            var auto = new NeonToggle(Settings.Autostart);
            auto.Changed += (s, e) => { try { Settings.Autostart = ((NeonToggle)s).On; } catch { } ((NeonToggle)s).On = Settings.Autostart; };
            st.Controls.Add(new SettingRow(L.T("Запускать вместе с Windows"), L.T("BatLook появится на панели задач сразу после входа в систему"), auto, w));
            var removed = Devices.RemovedIds();
            if (removed.Count > 0)
            {
                var back = new NeonButton(L.T("Вернуть все"), NeonButton.Kind.Normal) { Width = Theme.Px(150) };
                back.Click += (s, e) =>
                {
                    foreach (var id in Devices.RemovedIds()) Devices.Restore(id);
                    if (DarkDialog.Show(this, L.T("Удалённые устройства вернутся после перезапуска BatLook. Перезапустить сейчас?"), "BatLook",
                                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        Process.Start(Application.ExecutablePath, "--updated");
                        Application.Exit();
                    }
                };
                st.Controls.Add(new SettingRow(L.T("Удалённые устройства: ") + removed.Count, L.T("Устройства, которые вы удалили из BatLook"), back, w));
            }
            st.Controls.Add(new SettingRow(L.T("Оценивать «застрявший» заряд"),
                L.T("Если устройство долго сообщает 100% без зарядки, показывать расчётный заряд (≈) по времени работы"),
                BoolToggle("estimate_stuck", true, () => { if (!Estimate.Enabled) foreach (var x in new List<DeviceState>(Devices.All)) Estimate.Reset(x); Devices.Notify(); }), w));
            var share = new NeonToggle(Telemetry.Enabled);
            share.Changed += (s, e) => Telemetry.SetEnabled(((NeonToggle)s).On);
            st.Controls.Add(new SettingRow(L.T("Помогать улучшать поддержку устройств"),
                L.T("Анонимно: модели устройств и записи их сообщений о заряде, когда что-то работает неправильно. Без личных данных"), share, w));
            st.Controls.Add(new SettingRow(L.T("Показывать отключённые устройства"), L.T("Выключите, чтобы значки выключенных устройств пропадали с панели задач"),
                                           BoolToggle("show_disconnected", true, () => AppActions.Run(AppActions.RedrawWidget)), w));
            var styleBox = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = new Padding(0) };
            string[][] styles = { new[] { "device", L.T("Значки") }, new[] { "number", L.T("Цифра") }, new[] { "ring", L.T("Кольцо") }, new[] { "battery", L.T("Батарейка") } };
            foreach (var sv in styles)
            {
                var pill = new NeonPill(sv[1]) { Selected = sv[0] == Widget.TaskbarStyle, Tag2 = sv[0], Margin = new Padding(0, 0, Theme.Px(6), 0) };
                pill.Click += (s, e) =>
                {
                    string v = (string)((NeonPill)s).Tag2;
                    Settings.Set("widget_style", v);
                    foreach (Control c in styleBox.Controls) { var np = c as NeonPill; if (np != null) { np.Selected = (string)np.Tag2 == v; np.Invalidate(); } }
                    AppActions.Run(AppActions.RedrawWidget);
                };
                styleBox.Controls.Add(pill);
            }
            styleBox.AutoSize = false;
            styleBox.Size = styleBox.PreferredSize;
            st.Controls.Add(new SettingRow(L.T("Вид на панели задач"), L.T("Значки устройств, только цифра, кольцо или батарейка"), styleBox, w));
            st.Controls.Add(new SettingRow(L.T("Только самое разряженное"), L.T("На панели задач остаётся одно устройство — то, которое пора заряжать первым"),
                                           BoolToggle("widget_lowest", false, () => AppActions.Run(AppActions.RedrawWidget)), w));
            var reset = new NeonButton(L.T("Вернуть"), NeonButton.Kind.Normal) { Width = Theme.Px(120) };
            reset.Click += (s, e) => AppActions.Run(AppActions.ResetPosition);
            st.Controls.Add(new SettingRow(L.T("Положение на панели задач"), L.T("Плашку можно перетащить мышкой; эта кнопка вернёт её к стрелке трея"), reset, w));

            st.Controls.Add(SectionTitle(L.T("Обновления")));
            var check = new NeonButton(Updater.Available != null ? L.T("Обновить до ") + Updater.Available : L.T("Проверить"), Updater.Available != null ? NeonButton.Kind.Primary : NeonButton.Kind.Normal) { Width = Theme.Px(170) };
            check.Click += (s, e) => AppActions.Run(Updater.Available != null ? AppActions.StartUpdate : AppActions.CheckUpdates);
            st.Controls.Add(new SettingRow(L.T("Версия ") + Updater.Current, L.T("Обновления приходят из репозитория на GitHub и ставятся одной кнопкой"), check, w));
        }

        // ---- developer
        void BuildDev()
        {
            var st = Stack();
            st.Controls.Add(Header(L.T("Разработчикам"), L.T("Инструменты, которыми разбирались протоколы устройств. Всё только читает данные — устройствам ничего не отправляется.")));
            int w = Inner;
            Func<string, NeonButton.Kind, Action, NeonButton> btn = (t, k, a) =>
            {
                var b = new NeonButton(t, k) { Width = Theme.Px(170) };
                b.Click += (s, e) => a();
                return b;
            };
            st.Controls.Add(new SettingRow(L.T("Просмотр сообщений устройств"), L.T("Живой поток HID-сообщений любого устройства, чтение feature-отчётов"),
                btn(L.T("Открыть"), NeonButton.Kind.Primary, () => AppActions.Run(AppActions.OpenInspector)), w));
            st.Controls.Add(new SettingRow(L.T("Мастер поиска устройства"), L.T("Запись сообщений донгла и поиск байта с зарядом"),
                btn(L.T("Запустить"), NeonButton.Kind.Normal, () => AppActions.Run(AppActions.OpenWizard)), w));
            st.Controls.Add(new SettingRow(L.T("Папка данных"), L.T("Настройки, свои профили, история, журналы мастера"),
                btn(L.T("Открыть"), NeonButton.Kind.Normal, () => { try { Directory.CreateDirectory(Settings.DataDir); Process.Start("explorer.exe", "\"" + Settings.DataDir + "\""); } catch { } }), w));
            st.Controls.Add(new SettingRow(L.T("Журнал работы"), L.T("batlook_debug.txt рядом с программой"),
                btn(L.T("Открыть"), NeonButton.Kind.Normal, () =>
                {
                    string f = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "batlook_debug.txt");
                    try { if (File.Exists(f)) Process.Start("notepad.exe", "\"" + f + "\""); } catch { }
                }), w));
        }

        // ---- about
        void BuildAbout()
        {
            var st = Stack();
            st.Controls.Add(Header(L.T("О программе"), "BatLook " + Updater.Current + L.T(" — заряд беспроводных устройств на панели задач")));
            int w = Inner;
            var gh = new NeonButton(L.T("Открыть"), NeonButton.Kind.Normal) { Width = Theme.Px(150), Glyph = "" };
            gh.Click += (s, e) => { try { Process.Start("https://github.com/vladmonster2002-eng/batlook"); } catch { } };
            st.Controls.Add(new SettingRow(L.T("Репозиторий на GitHub"), L.T("Исходный код, профили устройств, сообщить о проблеме"), gh, w));
            st.Controls.Add(new SettingRow(L.T("Спасибо"), L.T("Протоколы устройств — по открытым описаниям HaloBattery (MIT), HeadsetControl, cloud3s-web-control, Solaar и OpenRazer. Подробности — в THIRD_PARTY_NOTICES.md."), null, w));
            st.Controls.Add(SectionTitle(L.T("Удаление")));
            var un = new NeonButton(L.T("Удалить BatLook"), NeonButton.Kind.Danger) { Width = Theme.Px(170) };
            un.Click += (s, e) => AppActions.Run(AppActions.Uninstall);
            st.Controls.Add(new SettingRow(L.T("Удалить программу"), L.T("Уберёт автозапуск, настройки и папку программы"), un, w));
        }
    }
}
