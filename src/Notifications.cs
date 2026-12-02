// BatLook — popup notifications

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
    // ---------------------------------------------------------------------------------------------
    // Notifications: low / critical battery, charging finished, connected / disconnected.
    // Own small popup above the taskbar (no tray icon or toast registration needed).
    // ---------------------------------------------------------------------------------------------
    class ToastForm : Form
    {
        static readonly List<ToastForm> open = new List<ToastForm>();
        readonly string head, text;
        readonly Color accent;
        readonly bool light;
        readonly System.Windows.Forms.Timer life = new System.Windows.Forms.Timer();

        public ToastForm(string head, string text, Color accent, bool light)
        {
            this.head = head; this.text = text; this.accent = accent; this.light = light;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = light ? Color.FromArgb(249, 249, 249) : Color.FromArgb(38, 38, 38);
            float scale;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            Size = new Size((int)(340 * scale), (int)(78 * scale));
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int gap = (int)(10 * scale);
            int stack = 0;
            lock (open) foreach (var t in open) if (!t.IsDisposed) stack += t.Height + gap;
            Location = new Point(wa.Right - Width - gap, wa.Bottom - Height - gap - stack);
            try { Region = Region.FromHrgn(Native.CreateRoundRectRgn(0, 0, Width + 1, Height + 1, (int)(14 * scale), (int)(14 * scale))); } catch { }
            Click += (s, e) => Close();
            life.Interval = 7000;
            life.Tick += (s, e) => { life.Stop(); Close(); };
            lock (open) open.Add(this);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00000080 /*TOOLWINDOW*/ | 0x00000008 /*TOPMOST*/ | 0x08000000 /*NOACTIVATE*/;
                return cp;
            }
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); life.Start(); }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            lock (open) open.Remove(this);
            life.Dispose();
            base.OnFormClosed(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float s = ScreenDpi() / 96f;
            using (var br = new SolidBrush(accent)) g.FillRectangle(br, 0, 0, 5 * s, Height);
            Color fg = light ? Color.FromArgb(25, 25, 25) : Color.FromArgb(240, 240, 240);
            Color sub = light ? Color.FromArgb(90, 90, 90) : Color.FromArgb(185, 185, 185);
            using (var f1 = new Font("Segoe UI Semibold", 11f))
            using (var f2 = new Font("Segoe UI", 9.5f))
            using (var b1 = new SolidBrush(fg))
            using (var b2 = new SolidBrush(sub))
            {
                g.DrawString(head, f1, b1, new RectangleF(18 * s, 12 * s, Width - 30 * s, 24 * s));
                g.DrawString(text, f2, b2, new RectangleF(18 * s, 38 * s, Width - 30 * s, Height - 42 * s));
            }
        }

        static float ScreenDpi()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX;
        }
    }

    class Notifier
    {
        class Track
        {
            public bool Known, LowSent, CritSent, FullSent, WasConnected;
        }

        readonly Dictionary<string, Track> tracks = new Dictionary<string, Track>();
        readonly List<ToastForm> pending = new List<ToastForm>();
        public Func<bool> Suppressed = () => false;   // true while a fullscreen app is active
        public Func<bool> Light = () => false;

        public static int LowLevel { get { return Settings.GetInt("notify_low_level", 20); } }
        public static int CritLevel { get { return Settings.GetInt("notify_critical_level", 10); } }

        static readonly Color Red = Color.FromArgb(232, 72, 60);
        static readonly Color Amber = Color.FromArgb(240, 160, 40);
        static readonly Color Green = Color.FromArgb(60, 190, 110);
        static readonly Color Gray = Color.FromArgb(130, 130, 130);

        // call on the UI thread whenever device states change
        public void Check()
        {
            List<DeviceState> all;
            lock (Devices.All) all = new List<DeviceState>(Devices.All);
            foreach (var d in all)
            {
                Track t;
                if (!tracks.TryGetValue(d.P.Id, out t)) { t = new Track(); tracks[d.P.Id] = t; }
                int pct = d.Percent;
                bool chg = d.Charging, con = d.Connected;

                // connected / disconnected (not on the very first observation)
                if (t.Known && con != t.WasConnected && Settings.GetBool("notify_connect", false))
                    Show(d.P.Name, con ? "Подключено" : "Отключено", Gray);
                t.WasConnected = con;
                t.Known = true;
                if (d.CalibratedNotice)
                {
                    d.CalibratedNotice = false;
                    Show(d.P.Name, "Откалибровано по полной зарядке: теперь полный заряд = 100%", Green);
                }
                if (!con || pct < 0) continue;   // stale values from the last session don't count

                if (chg)
                {
                    t.LowSent = false; t.CritSent = false;
                    if (pct >= 100 && !t.FullSent)
                    {
                        t.FullSent = true;
                        if (Settings.GetBool("notify_full", true)) Show(d.P.Name, "Заряжено полностью — можно отключать", Green);
                    }
                    continue;
                }
                t.FullSent = false;

                if (pct <= CritLevel && !t.CritSent)
                {
                    t.CritSent = true; t.LowSent = true;
                    if (Settings.GetBool("notify_critical", true)) Show(d.P.Name, "Критически мало заряда: " + pct + "%. Поставьте на зарядку.", Red);
                }
                else if (pct <= LowLevel && !t.LowSent)
                {
                    t.LowSent = true;
                    if (Settings.GetBool("notify_low", true)) Show(d.P.Name, "Мало заряда: осталось " + pct + "%", Amber);
                }
                if (pct >= LowLevel + 5) t.LowSent = false;
                if (pct >= CritLevel + 5) t.CritSent = false;
            }
            FlushPending();
        }

        public void Show(string head, string text, Color accent)
        {
            var f = new ToastForm(head, text, accent, Light());
            if (Suppressed()) { pending.Add(f); return; }
            f.Show();
        }

        // show what was held back during a fullscreen app
        public void FlushPending()
        {
            if (pending.Count == 0 || Suppressed()) return;
            foreach (var f in pending) if (!f.IsDisposed) f.Show();
            pending.Clear();
        }
    }
}
