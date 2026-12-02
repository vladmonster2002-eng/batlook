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
        readonly string head, text, type;
        readonly int pct;
        readonly Color accent;
        readonly System.Windows.Forms.Timer life = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer { Interval = 15 };
        float t;              // 0..1 appear progress
        bool closing, hoverX;
        int targetY;
        RectangleF closeRect;

        public ToastForm(string head, string text, Color accent, string type, int pct)
        {
            this.head = head; this.text = text; this.accent = accent; this.type = type ?? ""; this.pct = pct;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Theme.Bg;
            Opacity = 0;
            float s = Theme.Scale;
            Size = new Size(Theme.Px(360), Theme.Px(86));
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int gap = Theme.Px(12);
            int stack = 0;
            lock (open) foreach (var o in open) if (!o.IsDisposed) stack += o.Height + gap;
            targetY = wa.Bottom - Height - gap - stack;
            Location = new Point(wa.Right - Width - gap, targetY + Theme.Px(24));
            try { Region = Region.FromHrgn(Native.CreateRoundRectRgn(0, 0, Width + 1, Height + 1, Theme.Px(22), Theme.Px(22))); } catch { }
            closeRect = new RectangleF(Width - 34 * s, 8 * s, 26 * s, 26 * s);
            MouseUp += (o, e) => Dismiss();
            MouseMove += (o, e) =>
            {
                bool h = closeRect.Contains(e.Location);
                if (h != hoverX) { hoverX = h; Invalidate(); }
                life.Stop(); life.Start();   // keep it while the mouse is on it
            };
            MouseLeave += (o, e) => { if (hoverX) { hoverX = false; Invalidate(); } };
            Cursor = Cursors.Hand;
            life.Interval = 7000;
            life.Tick += (o, e) => { life.Stop(); Dismiss(); };
            anim.Tick += (o, e) => Step();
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

        protected override void OnShown(EventArgs e) { base.OnShown(e); anim.Start(); life.Start(); }

        void Dismiss()
        {
            if (closing) return;
            closing = true;
            life.Stop();
            anim.Start();
        }

        // ease-out slide up + fade in; reverse on close
        void Step()
        {
            t += closing ? -0.12f : 0.08f;
            if (t >= 1f) { t = 1f; anim.Stop(); }
            if (t <= 0f) { anim.Stop(); Close(); return; }
            float e = 1 - (1 - t) * (1 - t) * (1 - t);
            Opacity = e;
            Top = targetY + (int)((1 - e) * Theme.Px(24));
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            lock (open) open.Remove(this);
            life.Dispose();
            anim.Dispose();
            base.OnFormClosed(e);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float s = Theme.Scale;
            g.Clear(Theme.Bg);
            var card = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.Round(card, 11 * s))
            {
                using (var b = new LinearGradientBrush(card, Theme.Card, Theme.Bg, 90f)) g.FillPath(b, path);
                // warm glow from the accent side
                using (var gp = new GraphicsPath())
                {
                    gp.AddEllipse(-60 * s, -40 * s, 170 * s, Height + 80 * s);
                    using (var pb = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(46, accent), SurroundColors = new[] { Color.FromArgb(0, accent) } })
                    {
                        g.SetClip(path);
                        g.FillPath(pb, gp);
                        g.ResetClip();
                    }
                }
                using (var p = new Pen(Theme.Mix(Theme.Border, accent, 0.35f), 1.2f * s)) g.DrawPath(p, path);
            }
            // accent bar
            using (var bar = Theme.Round(new RectangleF(0, 14 * s, 4 * s, Height - 28 * s), 2 * s))
            using (var b = new LinearGradientBrush(new RectangleF(0, 14 * s, 4 * s, Height - 28 * s), accent, Theme.Mix(accent, Theme.Accent2, 0.5f), 90f))
                g.FillPath(b, bar);
            // device icon in a soft circle
            var ic = new RectangleF(18 * s, (Height - 46 * s) / 2, 46 * s, 46 * s);
            using (var b = new SolidBrush(Color.FromArgb(34, accent))) g.FillEllipse(b, ic);
            using (var p = new Pen(Color.FromArgb(110, accent), 1.2f * s)) g.DrawEllipse(p, ic);
            try { Theme.DeviceIcon(g, type.Length > 0 ? type : "other", RectangleF.Inflate(ic, -11 * s, -11 * s), pct, accent, 1.6f * s); } catch { }
            float tx = 76 * s, tw = Width - tx - 40 * s;
            using (var b1 = new SolidBrush(Theme.Text))
            using (var b2 = new SolidBrush(Theme.Sub))
            {
                g.DrawString(head, Theme.F(10.5f, true), b1, new RectangleF(tx, 16 * s, tw, 22 * s), new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
                g.DrawString(text, Theme.F(9f, false), b2, new RectangleF(tx, 40 * s, tw + 24 * s, Height - 44 * s));
            }
            using (var b = new SolidBrush(hoverX ? Theme.Text : Theme.Dim))
                g.DrawString("\uE8BB", Theme.Icons(8f), b, closeRect, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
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

        static Color Red { get { return Theme.Red; } }
        static Color Amber { get { return Theme.Amber; } }
        static Color Green { get { return Theme.Green; } }
        static Color Gray { get { return Theme.Sub; } }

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
                    Show(d.P.Name, con ? L.T("Подключено") : L.T("Отключено"), (con ? Theme.Accent : Gray), d.P.Type, d.Percent);
                t.WasConnected = con;
                t.Known = true;
                if (d.CalibratedNotice)
                {
                    d.CalibratedNotice = false;
                    Show(d.P.Name, L.T("Откалибровано по полной зарядке: теперь полный заряд = 100%"), Green, d.P.Type, d.Percent);
                }
                if (!con || pct < 0) continue;   // stale values from the last session don't count

                if (chg)
                {
                    t.LowSent = false; t.CritSent = false;
                    if (pct >= 100 && !t.FullSent)
                    {
                        t.FullSent = true;
                        if (Settings.GetBool("notify_full", true)) Show(d.P.Name, L.T("Заряжено полностью — можно отключать"), Green, d.P.Type, d.Percent);
                    }
                    continue;
                }
                t.FullSent = false;

                if (pct <= CritLevel && !t.CritSent)
                {
                    t.CritSent = true; t.LowSent = true;
                    if (Settings.GetBool("notify_critical", true)) Show(d.P.Name, L.T("Критически мало заряда: ") + pct + L.T("%. Поставьте на зарядку."), Red, d.P.Type, d.Percent);
                }
                else if (pct <= LowLevel && !t.LowSent)
                {
                    t.LowSent = true;
                    if (Settings.GetBool("notify_low", true)) Show(d.P.Name, L.T("Мало заряда: осталось ") + pct + "%", Amber, d.P.Type, d.Percent);
                }
                if (pct >= LowLevel + 5) t.LowSent = false;
                if (pct >= CritLevel + 5) t.CritSent = false;
            }
            FlushPending();
        }

        public void Show(string head, string text, Color accent) { Show(head, text, accent, "", -1); }

        public void Show(string head, string text, Color accent, string type, int pct)
        {
            var f = new ToastForm(head, text, accent, type, pct);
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
