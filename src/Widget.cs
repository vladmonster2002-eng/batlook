// BatLook — the taskbar widget and its menu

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
    class Widget : Form
    {
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly List<ToolStripItem> deviceItems = new List<ToolStripItem>();
        WizardForm wizard;
        readonly Notifier notifier = new Notifier();
        InspectorForm inspectorForm;
        ToolStripMenuItem showOffItem;
        readonly List<KeyValuePair<ToolStripMenuItem, string>> notifyItems = new List<KeyValuePair<ToolStripMenuItem, string>>();
        readonly System.Windows.Forms.Timer histTimer = new System.Windows.Forms.Timer();
        public static bool OfferWizard = false;
        readonly ToolStripMenuItem autoItem = new ToolStripMenuItem(L.T("Запуск с Windows"));
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        float scale = 1f;
        string lastKey = "";
        bool hiddenForFullscreen = false;
        DateTime lastThemeCheck = DateTime.MinValue;
        bool light = false;
        int offset = 0;              // user drag offset in pixels (negative = further left)
        bool dragging = false, dragMoved = false;
        int dragStartX = 0, dragStartOffset = 0;
        readonly System.Windows.Forms.Timer menuWatch = new System.Windows.Forms.Timer();
        DateTime lastMenuClose = DateTime.MinValue;
        Native.WinEventProc fgProc;   // kept in a field so the GC doesn't collect the callback
        IntPtr fgHook = IntPtr.Zero;
        readonly ToolStripMenuItem updateItem = new ToolStripMenuItem();
        readonly ToolStripMenuItem checkItem = new ToolStripMenuItem(L.T("Проверить обновления"));
        readonly System.Windows.Forms.Timer updTimer = new System.Windows.Forms.Timer();
        bool updating = false;

        IntPtr lastAppWindow = IntPtr.Zero;   // last normal app window that was active (to return focus after Start)
        bool prevFgWasStart = false;
        Native.WinEventProc locProc;
        IntPtr locHook = IntPtr.Zero;
        Action onMouseChanged, onUpdateChanged;

        public Widget()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Text = "BatLook";

            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;

            autoItem.Checked = Settings.Autostart;
            autoItem.Click += (s, e) => { Settings.Autostart = !Settings.Autostart; autoItem.Checked = Settings.Autostart; };
            var resetItem = new ToolStripMenuItem(L.T("Вернуть на место"));
            resetItem.Click += (s, e) => { offset = 0; Settings.SaveOffset(0); Redraw(true); };
            var exitItem = new ToolStripMenuItem(L.T("Выход"));
            exitItem.Click += (s, e) => Application.Exit();
            updateItem.Tag = "accent";
            updateItem.Visible = false;
            updateItem.Click += (s, e) => StartUpdate();
            checkItem.Click += (s, e) => Updater.CheckAsync(err => Ui(() =>
            {
                if (err != null) DarkDialog.Show(L.T("Не удалось проверить обновления:\n") + err, "BatLook");
                else if (Updater.Available == null) DarkDialog.Show(L.T("У вас последняя версия (") + Updater.Current + ").", "BatLook");
                else ShowMenu();
            }));
            var notifyMenu = new ToolStripMenuItem(L.T("Уведомления"));
            Func<string, string, bool, ToolStripMenuItem> opt = (text, key, def) =>
            {
                var it = new ToolStripMenuItem(text) { Checked = Settings.GetBool(key, def), CheckOnClick = true };
                it.CheckedChanged += (s2, e2) => Settings.SetBool(key, it.Checked);
                notifyItems.Add(new KeyValuePair<ToolStripMenuItem, string>(it, key + (def ? "|1" : "|0")));
                return it;
            };
            var testItem = new ToolStripMenuItem(L.T("Показать пример"));
            testItem.Click += (s, e) => notifier.Show("Attack Shark X11", L.T("Мало заряда: осталось ") + Notifier.LowLevel + "%", Theme.Amber, "mouse", Notifier.LowLevel);
            notifyMenu.DropDownItems.AddRange(new ToolStripItem[] {
                opt(L.T("Мало заряда (") + Notifier.LowLevel + "%)", "notify_low", true),
                opt(L.T("Критически мало (") + Notifier.CritLevel + "%)", "notify_critical", true),
                opt(L.T("Зарядка завершена"), "notify_full", true),
                opt(L.T("Подключение и отключение"), "notify_connect", false),
                new ToolStripSeparator(), testItem });
            notifier.Suppressed = () => hiddenForFullscreen;
            notifier.Light = () => light;

            var openItem = new ToolStripMenuItem(L.T("Открыть BatLook")) { Font = Theme.F(9.5f, true), Tag = "accent" };
            openItem.Click += (s, e) => MainForm.Open("devices");

            var historyItem = new ToolStripMenuItem(L.T("История заряда…"));
            historyItem.Click += (s, e) => MainForm.Open("history");
            histTimer.Interval = 5 * 60 * 1000;
            histTimer.Tick += (s, e) => { Calibration.Tick(); History.Record(false); };

            var wizardItem = new ToolStripMenuItem(L.T("Найти новое устройство…"));
            wizardItem.Click += (s, e) => OpenWizard();
            showOffItem = new ToolStripMenuItem(L.T("Показывать отключённые"))
            {
                Checked = Settings.GetBool("show_disconnected", true),
                CheckOnClick = true
            };
            showOffItem.CheckedChanged += (s, e) => { Settings.SetBool("show_disconnected", showOffItem.Checked); lastKey = ""; Redraw(true); };
            menu.Items.AddRange(new ToolStripItem[] { openItem, historyItem, wizardItem, notifyMenu, new ToolStripSeparator(),
                autoItem, showOffItem, resetItem, new ToolStripSeparator(), checkItem, updateItem, new ToolStripSeparator(), exitItem });

            onUpdateChanged = () => Ui(() => { Redraw(true); MainForm.NotifyChanged(); });

            // what the main window can ask the widget to do
            AppActions.OpenWizard = OpenWizard;
            AppActions.SetupAgain = SetupAgain;
            AppActions.OpenInspector = OpenInspector;
            AppActions.StartUpdate = StartUpdate;
            AppActions.Uninstall = Uninstall;
            AppActions.RedrawWidget = () => { lastKey = ""; Redraw(true); };
            AppActions.ResetPosition = () => { offset = 0; Settings.SaveOffset(0); lastKey = ""; Redraw(true); };
            AppActions.NotifySample = () => notifier.Show("Attack Shark X11", L.T("Мало заряда: осталось ") + Notifier.LowLevel + "%", Theme.Amber, "mouse", Notifier.LowLevel);
            AppActions.CheckUpdates = () => Updater.CheckAsync(err => Ui(() =>
            {
                if (err != null) DarkDialog.Show(L.T("Не удалось проверить обновления:\n") + err, "BatLook");
                else if (Updater.Available == null) DarkDialog.Show(L.T("У вас последняя версия (") + Updater.Current + ").", "BatLook");
                MainForm.NotifyChanged();
            }));
            Updater.Changed += onUpdateChanged;
            updTimer.Interval = 8000;   // first check shortly after start, then every 3 hours
            updTimer.Tick += (s, e) => { updTimer.Interval = 3 * 60 * 60 * 1000; Updater.CheckAsync(null); };

            offset = Settings.LoadOffset();

            MouseDown += (s, e) =>
            {
                if (menu.Visible) { CloseMenu(); return; }
                if (e.Button != MouseButtons.Left) return;
                dragging = true; dragMoved = false;
                dragStartX = Cursor.Position.X; dragStartOffset = offset;
            };
            MouseMove += (s, e) =>
            {
                if (!dragging) return;
                int dx = Cursor.Position.X - dragStartX;
                if (!dragMoved && Math.Abs(dx) < 4) return;
                dragMoved = true;
                offset = dragStartOffset + dx;
                Redraw(false);
            };
            MouseUp += (s, e) =>
            {
                bool wasDrag = dragging && dragMoved;
                dragging = false;
                if (wasDrag) { Settings.SaveOffset(offset); return; }
                if ((DateTime.Now - lastMenuClose).TotalMilliseconds < 400) return; // this click just closed the menu
                ShowMenu();
            };

            timer.Interval = 500;
            timer.Tick += (s, e) => Tick();

            // the widget never takes focus, so the menu can't see outside clicks by itself — watch the mouse while it's open
            menuWatch.Interval = 40;
            menuWatch.Tick += (s, e) =>
            {
                if (!menu.Visible) { menuWatch.Stop(); return; }
                bool down = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x02) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x04) & 0x8000) != 0;
                if (down && !CursorInMenu(menu, Cursor.Position)) CloseMenu();
                else if ((Native.GetAsyncKeyState(0x1B) & 0x8000) != 0) CloseMenu();
            };
            menu.Closed += (s, e) => { lastMenuClose = DateTime.Now; menuWatch.Stop(); };

            onMouseChanged = () =>
            {
                try
                {
                    if (IsHandleCreated) BeginInvoke((Action)(() =>
                    {
                        Settings.SaveValues(Devices.All);
                        notifier.Check();
                        History.Record(true);
                        Redraw(true);
                        MainForm.NotifyChanged();
                    }));
                }
                catch { }
            };
            Devices.Changed += onMouseChanged;
        }

        protected override void Dispose(bool disposing)
        {
            Devices.Changed -= onMouseChanged;
            Updater.Changed -= onUpdateChanged;
            if (fgHook != IntPtr.Zero) { Native.UnhookWinEvent(fgHook); fgHook = IntPtr.Zero; }
            if (locHook != IntPtr.Zero) { Native.UnhookWinEvent(locHook); locHook = IntPtr.Zero; }
            base.Dispose(disposing);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00080000 /*LAYERED*/ | 0x00000080 /*TOOLWINDOW*/ | 0x00000008 /*TOPMOST*/ | 0x08000000 /*NOACTIVATE*/;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            light = Settings.LightTaskbar;
            Redraw(true);
            timer.Start();
            updTimer.Start();
            histTimer.Start();
            Devices.Start();
            if (OfferWizard)
            {
                OfferWizard = false;
                var offer = new System.Windows.Forms.Timer { Interval = 2500 };
                offer.Tick += (s2, e2) =>
                {
                    offer.Stop(); offer.Dispose();
                    if (DarkDialog.Show(L.T("BatLook будет показывать заряд беспроводных устройств на панели задач.\n\nНайти и настроить ваши устройства сейчас?"),
                                        "BatLook", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        OpenWizard();
                };
                offer.Start();
            }
            if (!Telemetry.Asked)
            {
                var ask = new System.Windows.Forms.Timer { Interval = 45000 };
                ask.Tick += (s2, e2) =>
                {
                    Form owner = null;
                    foreach (Form f in Application.OpenForms)
                    {
                        if (f is WizardForm) return;               // setting a device up: ask later
                        if (f is MainForm && f.Visible) owner = f;   // the window is open: ask over it
                    }
                    ask.Stop(); ask.Dispose();
                    Telemetry.Ask(owner);
                };
                ask.Start();
            }
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(3000); Updater.Cleanup(); });

            // react instantly when the active window changes (Start menu, alt-tab, games) instead of waiting for the timer
            // out-of-context hooks are delivered on this (UI) thread
            fgProc = (hook, ev, hwnd, idObj, idChild, thread, time) => { try { OnForeground(hwnd); } catch (Exception ex) { Dbg.Log("OnForeground: " + ex.Message); } };
            fgHook = Native.SetWinEventHook(3 /*EVENT_SYSTEM_FOREGROUND*/, 3, IntPtr.Zero, fgProc, 0, 0, 0 /*OUTOFCONTEXT*/);

            // the active window changed size/position (e.g. a YouTube video going fullscreen) -> re-check immediately
            locProc = (hook, ev, hwnd, idObj, idChild, thread, time) =>
            {
                if (idObj != 0 /*OBJID_WINDOW*/ || hwnd == IntPtr.Zero || hwnd == Handle) return;
                if (hwnd != Native.GetForegroundWindow()) return;
                try { Tick(); } catch { }
            };
            locHook = Native.SetWinEventHook(0x800B /*EVENT_OBJECT_LOCATIONCHANGE*/, 0x800B, IntPtr.Zero, locProc, 0, 0, 0);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (fgHook != IntPtr.Zero) { Native.UnhookWinEvent(fgHook); fgHook = IntPtr.Zero; }
            base.OnFormClosed(e);
        }

        void OpenInspector()
        {
            if (inspectorForm == null || inspectorForm.IsDisposed) { inspectorForm = new InspectorForm(); inspectorForm.Show(); }
            else { if (inspectorForm.WindowState == FormWindowState.Minimized) inspectorForm.WindowState = FormWindowState.Normal; inspectorForm.Activate(); }
        }

        void SetupAgain(DeviceState d)
        {
            if (wizard != null && !wizard.IsDisposed)
            {
                // one wizard at a time: finish or close the open one first
                if (wizard.WindowState == FormWindowState.Minimized) wizard.WindowState = FormWindowState.Normal;
                wizard.Activate();
                return;
            }
            wizard = new WizardForm(d); wizard.Show();
        }

        void OpenWizard()
        {
            if (wizard == null || wizard.IsDisposed) { wizard = new WizardForm(); wizard.Show(); }
            else { if (wizard.WindowState == FormWindowState.Minimized) wizard.WindowState = FormWindowState.Normal; wizard.Activate(); }
        }

        void Ui(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { }
        }

        void StartUpdate()
        {
            if (updating) return;
            updating = true;
            CloseMenu();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err = Updater.Apply();
                Ui(() =>
                {
                    if (err == null) { Application.Exit(); return; }
                    updating = false;
                    DarkDialog.Show(err, L.T("BatLook — обновление"));
                });
            });
        }

        void ShowMenu()
        {
            UpdateInfo();
            Theme.Tall(menu);
            menu.Show(Cursor.Position);
            try { Native.SetForegroundWindow(menu.Handle); } catch { }
            menuWatch.Start();
        }

        // the main menu and every open submenu (submenus are separate windows next to it)
        static bool CursorInMenu(ToolStrip strip, Point pt)
        {
            if (strip.Visible && strip.Bounds.Contains(pt)) return true;
            foreach (ToolStripItem it in strip.Items)
            {
                var dd = it as ToolStripDropDownItem;
                if (dd != null && dd.HasDropDownItems && dd.DropDown.Visible && CursorInMenu(dd.DropDown, pt)) return true;
            }
            return false;
        }

        void CloseMenu()
        {
            menu.Close();
            lastMenuClose = DateTime.Now;
            menuWatch.Stop();
        }

        void Uninstall()
        {
            string bat = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "uninstall.bat");
            if (!File.Exists(bat))
            {
                DarkDialog.Show(L.T("Не найден uninstall.bat рядом с BatLook.exe"), "BatLook");
                return;
            }
            System.Diagnostics.Process.Start(bat);
        }

        void UpdateInfo()
        {
            foreach (var it in deviceItems) { menu.Items.Remove(it); it.Dispose(); }
            deviceItems.Clear();

            var list = Devices.Visible;
            if (list.Count == 0) deviceItems.Add(new ToolStripMenuItem(L.T("Устройства не найдены")) { Enabled = false });
            foreach (var d in list)
            {
                string t = d.P.Name + "   ";
                if (!d.Connected || d.Percent < 0) t += "—";
                else t += Devices.Mark(d) + d.Percent + "%" + (d.Charging ? "  ·  " + L.T("заряжается") : "");
                deviceItems.Add(new ToolStripMenuItem(t) { Enabled = false });
            }
            deviceItems.Add(new ToolStripSeparator());
            for (int i = 0; i < deviceItems.Count; i++) menu.Items.Insert(i, deviceItems[i]);

            // the main window can change these too
            autoItem.Checked = Settings.Autostart;
            if (showOffItem != null) showOffItem.Checked = Settings.GetBool("show_disconnected", true);
            foreach (var kv in notifyItems)
            {
                var parts = kv.Value.Split('|');
                kv.Key.Checked = Settings.GetBool(parts[0], parts[1] == "1");
            }

            string av = Updater.Available;
            updateItem.Visible = av != null;
            updateItem.Enabled = !updating;
            updateItem.Text = updating ? L.T("Обновляется…") : L.T("Обновить до версии ") + av;
            checkItem.Text = L.T("Проверить обновления");
        }

        void Tick()
        {
            if ((DateTime.Now - lastThemeCheck).TotalSeconds >= 3) { lastThemeCheck = DateTime.Now; light = Settings.LightTaskbar; }

            bool fs = ForegroundIsFullscreen();
            if (fs && !hiddenForFullscreen) { Native.ShowWindow(Handle, 0); hiddenForFullscreen = true; }
            else if (!fs && hiddenForFullscreen) { Native.ShowWindow(Handle, 4); hiddenForFullscreen = false; lastKey = ""; notifier.FlushPending(); }

            if (!hiddenForFullscreen)
            {
                Redraw(false);
                // the Windows 11 taskbar pulls itself to the front when clicked — push us back on top
                Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            }
        }

        static readonly string[] ShellClasses = {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
            "XamlExplorerHostIslandWindow", "ForegroundStaging", "MultitaskingViewFrame", "TaskListThumbnailWnd",
            "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland", "Xaml_WindowedPopupClass" };
        static readonly string[] ShellProcesses = {
            "explorer", "startmenuexperiencehost", "searchhost", "searchapp", "shellexperiencehost", "shellhost", "textinputhost" };

        // ---- shell window detection (cached per window handle: process lookup is relatively slow)
        readonly System.Collections.Generic.Dictionary<IntPtr, string> procCache = new System.Collections.Generic.Dictionary<IntPtr, string>();

        static string ClassOf(IntPtr h)
        {
            var sb = new StringBuilder(128); Native.GetClassName(h, sb, 128); return sb.ToString();
        }

        string ProcessOf(IntPtr h)
        {
            string name;
            if (procCache.TryGetValue(h, out name)) return name;
            name = "";
            try
            {
                uint pid; Native.GetWindowThreadProcessId(h, out pid);
                using (var pr = Process.GetProcessById((int)pid)) name = pr.ProcessName.ToLowerInvariant();
            }
            catch { }
            if (procCache.Count > 300) procCache.Clear();
            procCache[h] = name;
            return name;
        }

        bool IsShellWindow(IntPtr h)
        {
            return Array.IndexOf(ShellClasses, ClassOf(h)) >= 0 || Array.IndexOf(ShellProcesses, ProcessOf(h)) >= 0;
        }

        bool IsStartSurface(IntPtr h)
        {
            string p = ProcessOf(h);
            return p == "startmenuexperiencehost" || p == "searchhost" || p == "searchapp";
        }

        bool IsOwnWindow(IntPtr h)
        {
            return h == Handle || (menu.IsHandleCreated && h == menu.Handle);
        }

        void OnForeground(IntPtr hwnd)
        {
            if (hwnd != IntPtr.Zero && !IsOwnWindow(hwnd))
            {
                bool start = IsStartSurface(hwnd);
                if (ClassOf(hwnd) == "Shell_TrayWnd" && prevFgWasStart)
                    RestoreFocusSoon();   // Start was closed by a click on the taskbar
                else if (!start && Native.IsWindowVisible(hwnd) && !IsShellWindow(hwnd))
                    lastAppWindow = hwnd;
                prevFgWasStart = start;
            }
            Tick();
        }

        // After Start is closed with the mouse, Windows leaves the taskbar active and lifted above every normal window
        // (our widget included) until something else is activated. Closing Start with the Win key returns focus
        // to the previous app — do the same thing here.
        void RestoreFocusSoon()
        {
            var t = new System.Windows.Forms.Timer { Interval = 150 };
            t.Tick += (s, e) =>
            {
                t.Stop(); t.Dispose();
                IntPtr fg = Native.GetForegroundWindow();
                if (ClassOf(fg) != "Shell_TrayWnd") return;   // user already opened something else (flyout, app)
                IntPtr target = lastAppWindow;
                if (target == IntPtr.Zero || !Native.IsWindow(target) || !Native.IsWindowVisible(target) || Native.IsIconic(target))
                    target = Native.FindWindow("Progman", null);
                if (target == IntPtr.Zero) return;

                uint pid;
                uint fgThread = Native.GetWindowThreadProcessId(fg, out pid);
                uint me = Native.GetCurrentThreadId();
                bool attached = fgThread != 0 && fgThread != me && Native.AttachThreadInput(me, fgThread, true);
                Native.SetForegroundWindow(target);
                if (attached) Native.AttachThreadInput(me, fgThread, false);
                Dbg.Log("Start closed by mouse -> focus returned to " + Dbg.Cls(target) + ", now fg=" + Dbg.Cls(Native.GetForegroundWindow()));
                Tick();
            };
            t.Start();
        }

        bool ForegroundIsFullscreen()
        {
            // Windows' own answer first: a Direct3D game in exclusive fullscreen
            int quns;
            if (Native.SHQueryUserNotificationState(out quns) == 0 && quns == 3 /*QUNS_RUNNING_D3D_FULL_SCREEN*/) return true;

            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero || IsOwnWindow(fg)) return false;
            if (!Native.IsWindowVisible(fg)) return false;

            // shell surfaces (Start, search...) can stay "foreground" while cloaked (invisible)
            int cloaked;
            if (Native.DwmGetWindowAttribute(fg, 14 /*DWMWA_CLOAKED*/, out cloaked, 4) == 0 && cloaked != 0) return false;

            Native.RECT r;
            if (!Native.GetWindowRect(fg, out r)) return false;
            Rectangle b = Screen.PrimaryScreen.Bounds;
            if (!(r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom)) return false;

            return !IsShellWindow(fg);
        }

        // left edge of the notification area (the "^" chevron), or -1 if not found
        int TrayLeft(Rectangle screen)
        {
            try
            {
                IntPtr tb = Native.FindWindow("Shell_TrayWnd", null);
                if (tb == IntPtr.Zero) return -1;
                IntPtr tn = Native.FindWindowEx(tb, IntPtr.Zero, "TrayNotifyWnd", null);
                if (tn == IntPtr.Zero) return -1;
                Native.RECT r;
                if (!Native.GetWindowRect(tn, out r)) return -1;
                int wdt = r.Right - r.Left;
                if (wdt < 40 || wdt > screen.Width / 2 || r.Left < screen.Left + screen.Width / 2) return -1;
                return r.Left;
            }
            catch { return -1; }
        }

        // what the widget shows: every device we have heard from, or a "--" placeholder
        List<DeviceState> ShownDevices()
        {
            var v = Devices.Visible;
            if (v.Count == 0) v.Add(new DeviceState { P = new Profile { Id = "none", Name = "-", Type = "mouse" } });
            if (v.Count > 1 && Settings.GetBool("widget_lowest", false))
            {
                // only the device that needs the charger first (the first one if none reports a level)
                DeviceState low = null;
                foreach (var d in v) if (Live(d) && (low == null || d.Percent < low.Percent)) low = d;
                v = new List<DeviceState> { low ?? v[0] };
            }
            return v;
        }

        // taskbar look: device icons (default), number only, ring, battery
        public static string TaskbarStyle
        {
            get
            {
                string st = Settings.Get("widget_style", "device");
                return st == "number" || st == "ring" || st == "battery" ? st : "device";
            }
        }

        // the icon box of one item in the current style (0 x 0 = no icon)
        static void ItemIcon(DeviceState d, int h, out float iw, out float ih)
        {
            switch (TaskbarStyle)
            {
                case "number": iw = ih = 0; break;
                case "ring": iw = ih = (float)Math.Round(h * 0.6f); break;
                case "battery": IconSize("other", h, out iw, out ih); break;
                default: IconSize(d.P.Type, h, out iw, out ih); break;
            }
        }

        // the text next to the icon ("" in the ring style: the number is inside the ring)
        static string ItemText(DeviceState d) { return TaskbarStyle == "ring" ? "" : Label(d); }

        // icon box for a device type, relative to the taskbar height
        public static void IconSize(string type, int h, out float iw, out float ih)
        {
            float bh = h * 0.42f;
            switch (type)
            {
                case "mouse": ih = bh; iw = bh * 0.64f; break;
                case "headset": ih = bh; iw = bh * 0.95f; break;
                case "keyboard": ih = bh * 0.62f; iw = bh * 1.35f; break;
                case "gamepad": ih = bh * 0.68f; iw = bh * 1.25f; break;
                default: ih = bh * 0.56f; iw = bh * 1.05f; break;   // generic battery
            }
        }

        // a device that is not connected right now shows a dash, not its last known value
        static string Label(DeviceState d) { return (!d.Connected || d.Percent < 0) ? "--" : Devices.Mark(d) + d.Percent + "%"; }
        static bool Live(DeviceState d) { return d.Connected && d.Percent >= 0; }

        Font MakeFont() { return new Font("Segoe UI Semibold", 14f * scale, FontStyle.Regular, GraphicsUnit.Pixel); }

        float BoltHeight(int h) { return h * 0.42f * 0.62f; }

        float ItemWidth(Graphics g, Font font, DeviceState d, int h)
        {
            float iw, ih; ItemIcon(d, h, out iw, out ih);
            string txt = ItemText(d);
            float tw = txt.Length == 0 ? 0 : g.MeasureString(txt, font, PointF.Empty, StringFormat.GenericTypographic).Width;
            float w = iw + (iw > 0 && tw > 0 ? 7 * scale : 0) + tw;
            if (d.Charging && Live(d)) w += 4 * scale + BoltHeight(h) * 0.55f;
            return w;
        }

        float ItemGap { get { return 12 * scale; } }

        int ContentWidth(int h, List<DeviceState> items)
        {
            float total = 4 * scale + 6 * scale + (items.Count - 1) * ItemGap;
            using (var tmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(tmp))
            using (var font = MakeFont())
                foreach (var d in items) total += ItemWidth(g, font, d, h);
            return (int)Math.Ceiling(total);
        }

        void Redraw(bool force)
        {
            Rectangle b = Screen.PrimaryScreen.Bounds, wa = Screen.PrimaryScreen.WorkingArea;
            int h = b.Bottom - wa.Bottom;
            if (h <= 0) h = (int)(48 * scale);
            var items = ShownDevices();
            int w = ContentWidth(h, items);

            int tray = TrayLeft(b);
            int anchorRight = tray > 0 ? tray - (int)Math.Round(4 * scale) : b.Right - (int)Math.Round(250 * scale);
            int x = anchorRight - w + offset;
            if (x < b.Left) x = b.Left;
            if (x + w > b.Right) x = b.Right - w;
            int y = b.Bottom - h;

            var parts = new List<string> { x.ToString(), y.ToString(), w.ToString(), h.ToString(), light.ToString(), (Updater.Available != null).ToString(), TaskbarStyle };
            foreach (var d in items) parts.Add(d.P.Id + ":" + d.Percent + ":" + d.Charging + ":" + d.Connected);
            string key = string.Join("|", parts.ToArray());
            if (!force && key == lastKey) return;
            lastKey = key;

            using (var bmp = Render(w, h, items)) SetBitmap(bmp, x, y);
        }

        Bitmap Render(int w, int h, List<DeviceState> items)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            using (var font = MakeFont())
            {
                g.Clear(Color.FromArgb(1, 0, 0, 0)); // almost invisible, but catches clicks
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                float stroke = Math.Max(1.3f, 1.5f * scale);
                float x = 4 * scale;
                bool first = true;

                foreach (var d in items)
                {
                    int pct = Live(d) ? d.Percent : -1;
                    bool charging = d.Charging && Live(d);
                    bool fresh = d.Connected;

                    Color fg = light ? Color.FromArgb(28, 28, 28) : Color.FromArgb(245, 245, 245);
                    Color col = fg;
                    if (pct >= 0 && charging) col = light ? Color.FromArgb(16, 124, 56) : Color.FromArgb(108, 220, 140);
                    else if (pct >= 0 && pct <= 20) col = light ? Color.FromArgb(196, 43, 28) : Color.FromArgb(255, 105, 95);
                    int alpha = (fresh && pct >= 0) ? 255 : 130;
                    col = Color.FromArgb(alpha, col);

                    float iw, ih; ItemIcon(d, h, out iw, out ih);
                    float ix = x, iy = (h - ih) / 2f;
                    string style = TaskbarStyle;
                    if (style == "ring") DrawRing(g, ix, iy, iw, pct, Live(d) ? Devices.Mark(d) : "", col, fg, alpha);
                    else if (iw > 0) DrawIcon(g, style == "battery" ? "other" : d.P.Type, ix, iy, iw, ih, pct, col, alpha, stroke);

                    // update available: small blue dot at the top-right of the first icon (or of the number)
                    if (first && Updater.Available != null)
                    {
                        float dd = 5.5f * scale;
                        float dx = iw > 0 ? ix + iw - dd * 0.4f : ix + ItemWidth(g, font, d, h) - dd * 0.2f;
                        float dy = iw > 0 ? iy - dd * 0.5f : h * 0.22f;
                        using (var br = new SolidBrush(Color.FromArgb(255, 60, 150, 255)))
                            g.FillEllipse(br, dx, dy, dd, dd);
                    }
                    first = false;

                    string txt = ItemText(d);
                    using (var br = new SolidBrush(col))
                    {
                        SizeF sz = txt.Length == 0 ? SizeF.Empty : g.MeasureString(txt, font, PointF.Empty, StringFormat.GenericTypographic);
                        float tx = ix + iw + (iw > 0 && txt.Length > 0 ? 7 * scale : 0);
                        float ty = (h - sz.Height) / 2f;
                        if (txt.Length > 0) g.DrawString(txt, font, br, tx, ty, StringFormat.GenericTypographic);

                        if (charging && pct >= 0)
                        {
                            float bh = BoltHeight(h), bw = bh * 0.55f;
                            float bx = tx + sz.Width + 4 * scale, by = (h - bh) / 2f;
                            var bolt = new PointF[] {
                                new PointF(bx + bw * 0.62f, by),
                                new PointF(bx,              by + bh * 0.56f),
                                new PointF(bx + bw * 0.45f, by + bh * 0.56f),
                                new PointF(bx + bw * 0.36f, by + bh),
                                new PointF(bx + bw,         by + bh * 0.42f),
                                new PointF(bx + bw * 0.55f, by + bh * 0.42f) };
                            g.FillPolygon(br, bolt);
                        }
                    }

                    x += ItemWidth(g, font, d, h) + ItemGap;
                }
            }
            return bmp;
        }

        // ring style: a faint full circle, the charged part as an arc from the top, the number inside
        void DrawRing(Graphics g, float x, float y, float dia, int pct, string mark, Color col, Color fg, int alpha)
        {
            float pw = Math.Max(2f, 2.6f * scale);
            float r = pw / 2f;
            using (var back = new Pen(Color.FromArgb(alpha * 55 / 255, fg), pw))
                g.DrawEllipse(back, x + r, y + r, dia - pw, dia - pw);
            if (pct > 0)
                using (var arc = new Pen(col, pw) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(arc, x + r, y + r, dia - pw, dia - pw, -90, Math.Max(4f, 360f * pct / 100f));
            string num = pct < 0 ? "–" : mark + pct;
            float fs = dia * (num.Length >= 3 ? 0.36f : 0.44f);
            using (var f = new Font("Segoe UI Semibold", fs, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var br = new SolidBrush(col))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(num, f, br, new RectangleF(x - dia * 0.2f, y, dia * 1.4f, dia + 1), sf);
        }

        // outline of the part of the icon that "fills up" with charge
        static GraphicsPath IconBody(string type, float x, float y, float w, float h)
        {
            switch (type)
            {
                case "mouse": return RoundRect(x, y, w, h, w / 2f);
                case "headset":
                    {
                        float cw = w * 0.28f, ch = h * 0.5f;
                        var p = new GraphicsPath();
                        using (var l = RoundRect(x, y + h - ch, cw, ch, cw * 0.4f)) p.AddPath(l, false);
                        using (var r = RoundRect(x + w - cw, y + h - ch, cw, ch, cw * 0.4f)) p.AddPath(r, false);
                        return p;
                    }
                case "keyboard": return RoundRect(x, y, w, h, h * 0.25f);
                case "gamepad": return RoundRect(x, y, w, h, h * 0.5f);
                default: return RoundRect(x, y, w, h, h * 0.22f);
            }
        }

        public static void DrawIcon(Graphics g, string type, float x, float y, float w, float h, int pct, Color col, int alpha, float stroke)
        {
            using (var body = IconBody(type, x, y, w, h))
            using (var pen = new Pen(col, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (pct > 0)
                {
                    RectangleF bb = body.GetBounds();
                    var oldClip = g.Clip;
                    g.SetClip(body);
                    float fillH = bb.Height * pct / 100f;
                    using (var br = new SolidBrush(Color.FromArgb(alpha * 90 / 255, col)))
                        g.FillRectangle(br, bb.X, bb.Bottom - fillH, bb.Width, fillH);
                    g.Clip = oldClip;
                }
                g.DrawPath(pen, body);

                switch (type)
                {
                    case "mouse":
                        g.DrawLine(pen, x + w / 2f, y + h * 0.14f, x + w / 2f, y + h * 0.32f);
                        break;
                    case "headset":
                        {
                            float cw = w * 0.28f, ch = h * 0.5f;
                            g.DrawArc(pen, x + cw * 0.5f, y, w - cw, 2 * (h - ch), 180, 180);
                        }
                        break;
                    case "keyboard":
                        g.DrawLine(pen, x + w * 0.3f, y + h * 0.68f, x + w * 0.7f, y + h * 0.68f);
                        break;
                    case "gamepad":
                        {
                            float cx = x + w * 0.3f, cy = y + h * 0.5f, s = h * 0.2f;
                            g.DrawLine(pen, cx - s, cy, cx + s, cy);
                            g.DrawLine(pen, cx, cy - s, cx, cy + s);
                        }
                        break;
                    default:
                        g.DrawLine(pen, x + w + stroke * 1.5f, y + h * 0.32f, x + w + stroke * 1.5f, y + h * 0.68f);
                        break;
                }
            }
        }

        static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
        {
            var p = new GraphicsPath();
            float d = Math.Min(r * 2, Math.Min(w, h));
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void SetBitmap(Bitmap bmp, int x, int y)
        {
            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            IntPtr memDc = Native.CreateCompatibleDC(screenDc);
            IntPtr hBmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hBmp = bmp.GetHbitmap(Color.FromArgb(0));
                old = Native.SelectObject(memDc, hBmp);
                var size = new Native.SIZE(bmp.Width, bmp.Height);
                var src = new Native.POINT(0, 0);
                var dst = new Native.POINT(x, y);
                var blend = new Native.BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
            }
            finally
            {
                Native.ReleaseDC(IntPtr.Zero, screenDc);
                if (hBmp != IntPtr.Zero) { Native.SelectObject(memDc, old); Native.DeleteObject(hBmp); }
                Native.DeleteDC(memDc);
            }
        }
    }
}
