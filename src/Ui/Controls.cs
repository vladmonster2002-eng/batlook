// BatLook — custom-drawn controls of the main window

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
    // base for custom-drawn controls: double buffered, transparent-friendly, hover tracking
    class NeonControl : Control
    {
        protected bool hover, down;

        public NeonControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            ForeColor = Theme.Text;
            Cursor = Cursors.Hand;
        }

        // hv: smoothed hover 0..1, animated by one shared timer (~140 ms fade)
        protected float hv;
        static readonly List<NeonControl> animating = new List<NeonControl>();
        static System.Windows.Forms.Timer animTimer;

        static void Tick(object sender, EventArgs e)
        {
            for (int i = animating.Count - 1; i >= 0; i--)
            {
                var c = animating[i];
                if (c.IsDisposed) { animating.RemoveAt(i); continue; }
                bool done = c.Step();
                c.Invalidate();
                if (done) animating.RemoveAt(i);
            }
            if (animating.Count == 0) animTimer.Stop();
        }

        // advance animations; return true when nothing is moving anymore
        protected virtual bool Step()
        {
            bool done = true;
            if (appear < 1f) { appear = Math.Min(1f, appear + 0.07f); if (appear < 1f) done = false; }
            float target = hover ? 1f : 0f;
            float d = target - hv;
            if (Math.Abs(d) < 0.02f) hv = target;
            else { hv += Math.Sign(d) * Math.Min(Math.Abs(d), 0.12f); done = false; }
            return done;
        }

        // appear animation (tiles): fades in and slides up; index staggers neighbours
        float appear = 1f;
        public void Appear(int index) { appear = -0.12f * index; Animate(); }

        protected virtual void PaintBody(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            float a = Math.Max(0f, appear);
            if (a >= 1f) { PaintBody(e); return; }
            float k = 1 - (1 - a) * (1 - a) * (1 - a);   // ease-out
            e.Graphics.TranslateTransform(0, (1 - k) * 16 * Theme.Scale);
            PaintBody(e);
            e.Graphics.ResetTransform();
            using (var b = new SolidBrush(Color.FromArgb((int)(255 * (1 - k)), Theme.Bg))) e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected void Animate()
        {
            if (!animating.Contains(this)) animating.Add(this);
            if (animTimer == null) { animTimer = new System.Windows.Forms.Timer { Interval = 15 }; animTimer.Tick += Tick; }
            if (!animTimer.Enabled) animTimer.Start();
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Animate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Animate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected Graphics Prep(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            return g;
        }
    }

    class NeonButton : NeonControl
    {
        public enum Kind { Normal, Primary, Danger }
        public Kind Style = Kind.Normal;
        public string Glyph = "";

        public NeonButton(string text, Kind style)
        {
            Text = text;
            Style = style;
            Size = new Size(Theme.Px(200), Theme.Px(38));
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = new RectangleF(1.5f, 1.5f, Width - 3, Height - 3);
            float rad = 9 * Theme.Scale;
            Color edge = Style == Kind.Danger ? Theme.Red : Theme.Accent;
            using (var path = Theme.Round(r, rad))
            {
                if (!Enabled)
                {
                    using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
                    using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
                }
                else if (Style == Kind.Primary)
                {
                    if (hv > 0) Theme.Glow(g, path, Theme.Accent, hv);
                    using (var b = new LinearGradientBrush(r, down ? Theme.Mix(Theme.Accent, Color.Black, 0.2f) : Theme.Accent, Theme.Accent2, 0f))
                        g.FillPath(b, path);
                }
                else
                {
                    if (hv > 0) Theme.Glow(g, path, edge, 0.7f * hv);
                    using (var b = new SolidBrush(Theme.Mix(Theme.Card, Theme.CardHover, hv))) g.FillPath(b, path);
                    using (var p = new Pen(Theme.Mix(Theme.Border, edge, hv), 1.2f * Theme.Scale)) g.DrawPath(p, path);
                }
            }
            Color fg = !Enabled ? Theme.Dim : Style == Kind.Primary ? Color.FromArgb(10, 12, 20) : Style == Kind.Danger ? Theme.Red : Theme.Text;
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            string t = Text;
            if (Glyph.Length > 0)
            {
                var font = Theme.F(10f, true);
                var tsz = g.MeasureString(t, font);
                float gw = 22 * Theme.Scale;
                float x0 = (Width - tsz.Width - gw) / 2;
                using (var b = new SolidBrush(fg))
                {
                    g.DrawString(Glyph, Theme.Icons(11f), b, new RectangleF(x0, 0, gw, Height), sf);
                    g.DrawString(t, font, b, new RectangleF(x0 + gw, 0, tsz.Width + 4, Height), sf);
                }
            }
            else using (var b = new SolidBrush(fg)) g.DrawString(t, Theme.F(10f, true), b, new RectangleF(0, 0, Width, Height), sf);
        }
    }

    class NeonToggle : NeonControl
    {
        bool on;
        public event EventHandler Changed;

        float knob; // 0 = off position, 1 = on position

        protected override bool Step()
        {
            bool h = base.Step();
            float t = on ? 1f : 0f, d = t - knob;
            if (Math.Abs(d) < 0.03f) { knob = t; return h; }
            knob += Math.Sign(d) * Math.Min(Math.Abs(d), 0.16f);
            return false;
        }

        public NeonToggle(bool value)
        {
            on = value;
            knob = on ? 1f : 0f;
            Size = new Size(Theme.Px(48), Theme.Px(26));
        }

        public bool On
        {
            get { return on; }
            set { if (on == value) return; on = value; Animate(); }
        }

        protected override void OnClick(EventArgs e)
        {
            on = !on;
            Animate();
            var c = Changed; if (c != null) c(this, EventArgs.Empty);
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = new RectangleF(2, 2, Width - 4, Height - 4);
            using (var path = Theme.Round(r, r.Height / 2))
            {
                if (on)
                {
                    Theme.Glow(g, path, Theme.Accent, 0.6f + 0.4f * hv);
                    using (var b = new LinearGradientBrush(r, Theme.Accent, Theme.Accent2, 0f)) g.FillPath(b, path);
                }
                else
                {
                    using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
                    using (var p = new Pen(Theme.Mix(Theme.Border, Theme.Sub, hv), 1.4f * Theme.Scale)) g.DrawPath(p, path);
                }
            }
            float k = r.Height - 6 * Theme.Scale;
            float x0 = r.X + 3 * Theme.Scale, x1 = r.Right - k - 3 * Theme.Scale;
            float e2 = knob * knob * (3 - 2 * knob);
            using (var b = new SolidBrush(Theme.Mix(Theme.Sub, Color.White, e2))) g.FillEllipse(b, x0 + (x1 - x0) * e2, r.Y + 3 * Theme.Scale, k, k);
        }
    }

    // selectable chip ("24 часа", device names on the history page)
    class NeonPill : NeonControl
    {
        public bool Selected;
        public object Tag2;

        public NeonPill(string text)
        {
            Text = text;
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
            {
                var sz = g.MeasureString(text, Theme.F(9.5f, true));
                Size = new Size((int)sz.Width + Theme.Px(28), Theme.Px(32));
            }
            Margin = new Padding(0, 0, Theme.Px(8), Theme.Px(8));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = new RectangleF(1, 1, Width - 2, Height - 2);
            using (var path = Theme.Round(r, r.Height / 2))
            {
                if (Selected)
                {
                    using (var b = new LinearGradientBrush(r, Color.FromArgb(70, Theme.Accent), Color.FromArgb(70, Theme.Accent2), 0f)) g.FillPath(b, path);
                    using (var p = new Pen(Theme.Accent, 1.3f * Theme.Scale)) g.DrawPath(p, path);
                }
                else
                {
                    using (var b = new SolidBrush(Theme.Mix(Theme.Card, Theme.CardHover, hv))) g.FillPath(b, path);
                    using (var p = new Pen(Theme.Mix(Theme.Border, Theme.Sub, hv * 0.5f))) g.DrawPath(p, path);
                }
            }
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var b = new SolidBrush(Selected ? Color.White : Theme.Sub)) g.DrawString(Text, Theme.F(9.5f, true), b, new RectangleF(0, 0, Width, Height), sf);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Device tile on the main page
    // ---------------------------------------------------------------------------------------------
    class DeviceTile : NeonControl
    {
        public readonly DeviceState D;
        public Action<DeviceTile> MenuRequested;
        RectangleF moreRect;
        bool hoverMore;

        public DeviceTile(DeviceState d)
        {
            D = d;
            Size = new Size(Theme.Px(300), Theme.Px(184));
            Margin = new Padding(0, 0, Theme.Px(16), Theme.Px(16));
            Cursor = Cursors.Default;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool h = moreRect.Contains(e.Location);
            if (h != hoverMore) { hoverMore = h; Cursor = h ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right || moreRect.Contains(e.Location))
            {
                var m = MenuRequested; if (m != null) m(this);
            }
            base.OnMouseClick(e);
        }

        protected override void PaintBody(PaintEventArgs e)
        {
            var g = Prep(e);
            float s = Theme.Scale;
            var d = D;
            Color lc = Theme.LevelColor(d);
            bool live = d.Connected && d.Percent >= 0;
            var card = new RectangleF(6 * s, 6 * s, Width - 12 * s, Height - 12 * s);

            using (var path = Theme.Round(card, 16 * s))
            {
                if (hv > 0 && live) Theme.Glow(g, path, lc, 0.55f * hv);
                using (var b = new LinearGradientBrush(card, Theme.Mix(Theme.Card, Theme.CardHover, hv), Theme.Mix(Theme.Card, Theme.Bg, 0.4f), 90f))
                    g.FillPath(b, path);
                using (var p = new Pen(Theme.Mix(Theme.Border, Theme.Mix(Theme.Card, lc, 0.6f), hv), 1.2f * s)) g.DrawPath(p, path);
            }

            // icon badge
            var badge = new RectangleF(card.X + 16 * s, card.Y + 16 * s, 44 * s, 44 * s);
            using (var bp = Theme.Round(badge, 12 * s))
            {
                using (var b = new SolidBrush(Color.FromArgb(live ? 40 : 18, lc))) g.FillPath(b, bp);
                using (var p = new Pen(Color.FromArgb(live ? 120 : 60, lc))) g.DrawPath(p, bp);
            }
            var iconBox = new RectangleF(badge.X + 9 * s, badge.Y + 9 * s, badge.Width - 18 * s, badge.Height - 18 * s);
            Theme.DeviceIcon(g, d.P.Type, iconBox, live ? d.Percent : -1, live ? lc : Theme.Sub, 1.6f * s);

            // name + subtitle
            float tx = badge.Right + 12 * s, tw = card.Right - tx - 40 * s;
            var sfL = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            using (var b = new SolidBrush(Theme.Text)) g.DrawString(d.P.Name, Theme.F(11f, true), b, new RectangleF(tx, badge.Y + 1 * s, tw, 24 * s), sfL);
            string app = null;
            lock (d.Issues) foreach (var i in d.Issues) if (Health.IsVendorApp(i)) { app = i.Substring(Health.VendorApp.Length); break; }
            string sub = app != null ? L.T("Может мешать ") + app + L.T(" — нажмите «⋯»")
                       : d.Issues.Count > 0 ? L.T("Похоже, что-то не так — нажмите «⋯»")
                       : Theme.TypeName(d.P.Type) + Vendors.Label(d.P.Protocol) + (d.Hidden ? L.T(" · скрыто с панели") : "");
            using (var b = new SolidBrush(d.Issues.Count > 0 ? Theme.Amber : Theme.Sub)) g.DrawString(sub, Theme.F(9f, false), b, new RectangleF(tx, badge.Y + 24 * s, tw, 20 * s), sfL);

            // self-check warning: small amber "!" on the icon badge
            if (d.Issues.Count > 0)
            {
                var w = new RectangleF(badge.Right - 12 * s, badge.Y - 5 * s, 17 * s, 17 * s);
                using (var b = new SolidBrush(Theme.Amber)) g.FillEllipse(b, w);
                using (var b = new SolidBrush(Theme.Bg))
                    g.DrawString("!", Theme.F(8.5f, true), b, w, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
            }

            // "more" button
            moreRect = new RectangleF(card.Right - 38 * s, card.Y + 12 * s, 28 * s, 28 * s);
            if (hoverMore)
                using (var mp = Theme.Round(moreRect, 8 * s))
                using (var b = new SolidBrush(Theme.Border)) g.FillPath(b, mp);
            var sfC = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var b = new SolidBrush(hoverMore ? Theme.Accent : Theme.Sub)) g.DrawString("", Theme.Icons(11f), b, moreRect, sfC);

            // big percentage
            string big = live ? Devices.Mark(d) + d.Percent + "%" : "—";
            var bigFont = Theme.F(26f, true);
            var bigPos = new PointF(card.X + 14 * s, badge.Bottom + 6 * s);
            if (live)
                using (var glow = new SolidBrush(Color.FromArgb(45, lc)))
                {
                    g.DrawString(big, bigFont, glow, bigPos.X - 1, bigPos.Y - 1);
                    g.DrawString(big, bigFont, glow, bigPos.X + 1, bigPos.Y + 1);
                }
            using (var b = new SolidBrush(live ? lc : Theme.Dim)) g.DrawString(big, bigFont, b, bigPos);
            if (live && d.Charging)
            {
                var bsz = g.MeasureString(big, bigFont);
                using (var b = new SolidBrush(Theme.Green)) g.DrawString("", Theme.Icons(16f), b, bigPos.X + bsz.Width - 4 * s, bigPos.Y + 12 * s);
            }

            // battery bar
            var bar = new RectangleF(card.X + 16 * s, card.Bottom - 44 * s, card.Width - 32 * s, 8 * s);
            using (var tp = Theme.Round(bar, bar.Height / 2))
            using (var b = new SolidBrush(Theme.Border)) g.FillPath(b, tp);
            if (live && d.Percent > 0)
            {
                var fill = new RectangleF(bar.X, bar.Y, Math.Max(bar.Height, bar.Width * d.Percent / 100f), bar.Height);
                using (var fp = Theme.Round(fill, bar.Height / 2))
                {
                    Theme.Glow(g, fp, lc, 0.8f);
                    using (var b = new LinearGradientBrush(new RectangleF(bar.X, bar.Y, bar.Width, bar.Height), lc,
                                                           lc == Theme.Accent ? Theme.Accent3 : Theme.Mix(lc, Color.White, 0.35f), 0f))
                        g.FillPath(b, fp);
                }
            }

            // status line
            string st;
            Color dot;
            if (!d.Connected) { st = L.T("Не подключено") + (d.LastUpdate.Year > 2000 ? L.T(" · было ") + d.LastUpdate.ToString("dd.MM HH:mm") : ""); dot = Theme.Dim; }
            else if (d.Percent < 0) { st = L.T("Подключено · ждём данные"); dot = Theme.Amber; }
            else if (d.Charging) { st = L.T("Заряжается · ") + d.LastUpdate.ToString("HH:mm"); dot = Theme.Green; }
            else { st = L.T("Подключено · обновлено ") + d.LastUpdate.ToString("HH:mm"); dot = Theme.Accent; }
            if (d.P.CalibratedMax > 0) st += L.T(" · калибр.");
            if (d.Estimated && d.Connected) { st = L.T("Оценка: устройство «застряло» на 100%"); dot = Theme.Amber; }
            else if (Devices.IsStale(d)) { st = L.T("Давно не обновлялось · ") + d.LastUpdate.ToString("HH:mm"); dot = Theme.Dim; }
            else if (d.Coarse && d.Connected && !d.Charging) st += L.T(" · примерно");
            float sy = card.Bottom - 28 * s;
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, card.X + 17 * s, sy + 5 * s, 7 * s, 7 * s);
            using (var b = new SolidBrush(Theme.Sub)) g.DrawString(st, Theme.F(8.5f, false), b, new RectangleF(card.X + 30 * s, sy, card.Width - 40 * s, 18 * s), sfL);
        }
    }

    class AddTile : NeonControl
    {
        public AddTile()
        {
            Size = new Size(Theme.Px(300), Theme.Px(184));
            Margin = new Padding(0, 0, Theme.Px(16), Theme.Px(16));
        }

        protected override void PaintBody(PaintEventArgs e)
        {
            var g = Prep(e);
            float s = Theme.Scale;
            var card = new RectangleF(6 * s, 6 * s, Width - 12 * s, Height - 12 * s);
            using (var path = Theme.Round(card, 16 * s))
            {
                if (hv > 0) Theme.Glow(g, path, Theme.Accent2, 0.6f * hv);
                using (var b = new SolidBrush(Theme.Mix(Theme.Bg, Theme.Card, hv))) g.FillPath(b, path);
                using (var p = new Pen(Theme.Mix(Theme.Border, Theme.Accent2, hv), 1.4f * s) { DashStyle = DashStyle.Dash }) g.DrawPath(p, path);
            }
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var b = new SolidBrush(Theme.Mix(Theme.Sub, Theme.Accent2, hv)))
            {
                g.DrawString("", Theme.Icons(20f), b, new RectangleF(card.X, card.Y + card.Height * 0.22f, card.Width, 40 * s), sf);
                g.DrawString(L.T("Найти новое устройство"), Theme.F(10.5f, true), b, new RectangleF(card.X, card.Y + card.Height * 0.5f, card.Width, 26 * s), sf);
            }
            using (var b = new SolidBrush(Theme.Dim))
                g.DrawString(L.T("мастер подберёт профиль для донгла"), Theme.F(8.5f, false), b, new RectangleF(card.X, card.Y + card.Height * 0.66f, card.Width, 22 * s), sf);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // History chart (dark)
    // ---------------------------------------------------------------------------------------------
    class HistoryChart : NeonControl
    {
        public List<HistPoint> Points = new List<HistPoint>();
        public DateTime From, To;

        public HistoryChart() { Cursor = Cursors.Default; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            float s = Theme.Scale;
            var card = new RectangleF(0, 0, Width - 1, Height - 1);
            using (var path = Theme.Round(card, 16 * s))
            {
                using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
                using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
            }
            float left = 52 * s, right = Width - 22 * s, top = 22 * s, bottom = Height - 36 * s;
            DateTime t0 = From, t1 = To <= From ? From.AddHours(1) : To;
            Func<DateTime, float> X = tt => left + (float)((tt - t0).TotalSeconds / (t1 - t0).TotalSeconds) * (right - left);
            Func<int, float> Y = vv => bottom - vv / 100f * (bottom - top);

            using (var grid = new Pen(Color.FromArgb(44, 38, 33)))
            using (var axis = new SolidBrush(Theme.Dim))
            {
                foreach (int v in new[] { 0, 25, 50, 75, 100 })
                {
                    g.DrawLine(grid, left, Y(v), right, Y(v));
                    g.DrawString(v + "%", Theme.F(8f, false), axis, 12 * s, Y(v) - 8 * s);
                }
                for (int i = 0; i <= 4; i++)
                {
                    DateTime t = t0.AddSeconds((t1 - t0).TotalSeconds * i / 4);
                    string lbl = (t1 - t0).TotalHours <= 36 ? t.ToString("HH:mm") : t.ToString("dd.MM");
                    var sz = g.MeasureString(lbl, Theme.F(8f, false));
                    g.DrawString(lbl, Theme.F(8f, false), axis, Math.Min(Math.Max(X(t) - sz.Width / 2, left - sz.Width / 2), right - sz.Width), bottom + 8 * s);
                }
            }
            if (Points.Count == 0)
            {
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                using (var b = new SolidBrush(Theme.Sub)) g.DrawString(L.T("За этот период данных нет"), Theme.F(10f, false), b, new RectangleF(left, top, right - left, bottom - top), sf);
                return;
            }

            // split into segments at gaps > 30 min; each gets a neon line and a soft area fill
            var seg = new List<PointF>();
            Action flush = () =>
            {
                if (seg.Count >= 2)
                {
                    var area = new List<PointF>(seg);
                    area.Add(new PointF(seg[seg.Count - 1].X, bottom));
                    area.Add(new PointF(seg[0].X, bottom));
                    using (var b = new LinearGradientBrush(new RectangleF(left, top, right - left, bottom - top + 1), Color.FromArgb(70, Theme.Accent), Color.FromArgb(0, Theme.Accent2), 90f))
                        g.FillPolygon(b, area.ToArray());
                    using (var gp = new GraphicsPath())
                    {
                        gp.AddLines(seg.ToArray());
                        Theme.Glow(g, gp, Theme.Accent, 0.9f);
                        using (var p = new Pen(Theme.Accent, 2.2f * s) { LineJoin = LineJoin.Round }) g.DrawPath(p, gp);
                    }
                }
                seg.Clear();
            };
            for (int i = 0; i < Points.Count; i++)
            {
                if (i > 0 && (Points[i].T - Points[i - 1].T).TotalMinutes > 30) flush();
                seg.Add(new PointF(X(Points[i].T), Y(Points[i].Pct)));
            }
            flush();
            // charging parts on top in green
            using (var pc = new Pen(Theme.Green, 2.4f * s) { LineJoin = LineJoin.Round })
                for (int i = 1; i < Points.Count; i++)
                {
                    var a = Points[i - 1]; var b2 = Points[i];
                    if ((b2.T - a.T).TotalMinutes > 30 || !(a.Charging || b2.Charging)) continue;
                    g.DrawLine(pc, X(a.T), Y(a.Pct), X(b2.T), Y(b2.Pct));
                }
            var last = Points[Points.Count - 1];
            float lx = X(last.T), ly = Y(last.Pct);
            using (var b = new SolidBrush(Color.FromArgb(60, Theme.Accent))) g.FillEllipse(b, lx - 8 * s, ly - 8 * s, 16 * s, 16 * s);
            using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, lx - 4 * s, ly - 4 * s, 8 * s, 8 * s);
        }
    }

    // small stat card on the history page
    class StatCard : NeonControl
    {
        public string Title = "", Value = "", Note = "";
        public Color Accent = Theme.Accent;

        public StatCard() { Size = new Size(Theme.Px(220), Theme.Px(86)); Margin = new Padding(0, 0, Theme.Px(14), 0); Cursor = Cursors.Default; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            float s = Theme.Scale;
            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            using (var path = Theme.Round(r, 14 * s))
            {
                using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
                using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
            }
            using (var b = new SolidBrush(Accent)) g.FillRectangle(b, 0, 16 * s, 3 * s, Height - 32 * s);
            using (var b = new SolidBrush(Theme.Sub)) g.DrawString(Title, Theme.F(8.5f, false), b, 16 * s, 12 * s);
            using (var b = new SolidBrush(Theme.Text)) g.DrawString(Value, Theme.F(16f, true), b, 14 * s, 30 * s);
            if (Note.Length > 0) using (var b = new SolidBrush(Theme.Dim)) g.DrawString(Note, Theme.F(8f, false), b, 16 * s, Height - 22 * s);
        }
    }

    // a settings row: title, description, control on the right
    class SettingRow : Panel
    {
        public SettingRow(string title, string desc, Control right, int width)
        {
            float s = Theme.Scale;
            DoubleBuffered = true;
            BackColor = Color.Transparent;
            Size = new Size(width, Theme.Px(desc.Length > 0 ? 72 : 56));
            Margin = new Padding(0, 0, 0, Theme.Px(10));
            Paint += (o, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                var r = new RectangleF(0, 0, Width - 1, Height - 1);
                using (var path = Theme.Round(r, 12 * s))
                {
                    using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
                    using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
                }
                float ty = desc.Length > 0 ? 14 * s : (Height - 20 * s) / 2;
                using (var b = new SolidBrush(Theme.Text)) g.DrawString(title, Theme.F(10.5f, true), b, 18 * s, ty);
                if (desc.Length > 0) using (var b = new SolidBrush(Theme.Sub)) g.DrawString(desc, Theme.F(8.5f, false), b, new RectangleF(18 * s, 38 * s, Width - 40 * s - (right != null ? right.Width : 0), 30 * s));
            };
            if (right != null)
            {
                right.Location = new Point(Width - right.Width - Theme.Px(18), (Height - right.Height) / 2);
                right.Anchor = AnchorStyles.Right;
                Controls.Add(right);
            }
        }
    }

    // small dark input dialog
    static class DarkPrompt
    {
        public static string Ask(IWin32Window owner, string label, string value)
        {
            using (var f = new Form())
            {
                f.Text = "BatLook";
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = f.MaximizeBox = false;
                f.ShowInTaskbar = false;
                f.AutoScaleMode = AutoScaleMode.None;
                f.ClientSize = new Size(Theme.Px(420), Theme.Px(150));
                f.BackColor = Theme.Bg;
                f.HandleCreated += (s, e) => Theme.DarkTitle(f);
                var l = new Label { Text = label, AutoSize = true, Location = new Point(Theme.Px(18), Theme.Px(16)), ForeColor = Theme.Sub, Font = Theme.F(9.5f, false) };
                var t = new TextBox { Text = value, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Theme.F(11f, false) };
                t.SetBounds(Theme.Px(18), Theme.Px(44), Theme.Px(384), Theme.Px(30));
                var ok = new NeonButton(L.T("Сохранить"), NeonButton.Kind.Primary);
                ok.SetBounds(Theme.Px(178), Theme.Px(96), Theme.Px(120), Theme.Px(36));
                ok.Click += (s, e) => { f.DialogResult = DialogResult.OK; f.Close(); };
                var cancel = new NeonButton(L.T("Отмена"), NeonButton.Kind.Normal);
                cancel.SetBounds(Theme.Px(306), Theme.Px(96), Theme.Px(96), Theme.Px(36));
                cancel.Click += (s, e) => { f.DialogResult = DialogResult.Cancel; f.Close(); };
                t.KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Enter) { f.DialogResult = DialogResult.OK; f.Close(); }
                    else if (e.KeyCode == Keys.Escape) { f.DialogResult = DialogResult.Cancel; f.Close(); }
                };
                f.Controls.AddRange(new Control[] { l, t, ok, cancel });
                return f.ShowDialog(owner) == DialogResult.OK ? t.Text : null;
            }
        }
    }
}
