// BatLook — device list of the setup wizard: two collapsible sections, readable names, hover highlight.
// "Built-in" = devices BatLook already shows (profile or built-in driver), marked with a green check.
// "Connected" = other plugged-in devices that can be set up. Microphones, webcams, RGB/LED controllers,
// cases and similar devices without a battery are hidden (a link at the bottom shows them).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace BatLook
{
    static class DeviceSort
    {
        // obviously not battery devices: microphones, cameras, lighting, cases, fans, UPS, hubs, readers
        static readonly Regex Noise = new Regex(
            @"micro?phone|\bmic\b|solocast|quadcast|duocast|yeti|webcam|camera|\baura\b|\bled\b|rgb|lighting|light ?strip|" +
            @"lian ?li|o11 dynamic|commander|nzxt|kraken|\bfan\b|cooler|\bpump\b|\bups\b|uninterruptible|hub controller|card reader|" +
            @"fingerprint|bluetooth radio|ite device|\bene\b|polychrome|mystic|rgb fusion|icue link|lighting node|stream ?deck|wacom|tablet|" +
            @"\bdac\b|\bamp\b|audio interface|scarlett|focusrite|motherboard|aio\b",
            RegexOptions.IgnoreCase);

        // vendors that only make lighting / chipset / internal controllers
        static readonly ushort[] NoiseVids = { 0x0CF2, 0x1E71, 0x048D, 0x26CE, 0x8087, 0x2109, 0x05E3 };

        static readonly Regex Wireless = new Regex(@"wireless|receiver|dongle|2\.4 ?g|lightspeed|hyperspeed|unifying|\bbolt\b|bluetooth|\bbt\b", RegexOptions.IgnoreCase);

        public static bool IsNoise(DevGroup g)
        {
            if (g.Known) return false;
            if (Array.IndexOf(NoiseVids, g.Vid) >= 0) return true;
            if (g.Vid == 0x1532 && (g.Pid & 0xFF00) == 0x0F00) return true;   // Razer accessories: cases, docks, lights
            return Noise.IsMatch(g.Product + " " + g.Manufacturer);
        }

        public static bool LooksWireless(DevGroup g) { return Wireless.IsMatch(g.Product); }

        public static string GuessType(DevGroup g)
        {
            string n = (g.Product + " " + g.Manufacturer).ToLowerInvariant();
            if (Regex.IsMatch(n, "headset|headphone|earbud|cloud|arctis|nova|barracuda|kraken|virtuoso|\\bvoid\\b|audio")) return "headset";
            if (Regex.IsMatch(n, "keyboard|\\bkbd\\b|alloy|blackwidow|apex|\\bk[0-9]{2,3}\\b")) return "keyboard";
            if (Regex.IsMatch(n, "mouse|mice|\\bm[0-9]{3}\\b")) return "mouse";
            if (Regex.IsMatch(n, "gamepad|controller|xbox|dualsense|dualshock|joystick")) return "gamepad";
            bool mouse = false, kbd = false, tel = false;
            foreach (var c in g.Cols)
            {
                if (c.UsagePage == 1 && c.Usage == 2) mouse = true;
                if (c.UsagePage == 1 && c.Usage == 6) kbd = true;
                if (c.UsagePage == 0x0B) tel = true;
            }
            if (mouse) return "mouse";
            if (tel && !kbd) return "headset";
            if (kbd) return "keyboard";
            return "other";
        }

        // short, readable name: the profile's name when BatLook knows the device, otherwise the product name
        public static string Nice(DevGroup g)
        {
            lock (Devices.All)
            {
                var d = Devices.All.Find(x => x.P.Vid == g.Vid && x.P.Pids.Contains(g.Pid));
                if (d != null) return d.P.Name;
            }
            string n = g.Product.Trim();
            if (n.Length == 0) return L.T("Неизвестное устройство");
            n = Regex.Replace(n, @"\s+", " ");
            string m = g.Manufacturer.Trim();
            // "Beken USB Gaming Mouse" style names: keep the brand only if it isn't a chip maker
            if (m.Length > 0 && !n.ToLowerInvariant().Contains(m.ToLowerInvariant()) &&
                !Regex.IsMatch(m, "beken|compx|xenta|telink|nordic|realtek|generic|sonix|holtek|pixart|jieli|actions|semiconductor|technology co|inc\\.?$", RegexOptions.IgnoreCase))
                n = m + " " + n;
            return n;
        }
    }

    class PickerHeader : Control
    {
        public bool Open;
        public int Count;
        bool hover;

        public PickerHeader(string text, bool open)
        {
            Text = text; Open = open;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Height = Theme.Px(36);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float s = Theme.Scale;
            g.Clear(Theme.Bg);
            var sf = new StringFormat { LineAlignment = StringAlignment.Center };
            using (var b = new SolidBrush(hover ? Theme.Text : Theme.Sub))
            {
                // chevron: right when closed, down when open
                g.DrawString(Open ? "" : "", Theme.Icons(8f), b, new RectangleF(4 * s, 0, 20 * s, Height), sf);
                g.DrawString(Text.ToUpperInvariant(), Theme.F(8.5f, true), b, new RectangleF(26 * s, 0, Width - 80 * s, Height), sf);
            }
            var cnt = Count.ToString();
            var f = Theme.F(8f, true);
            var sz = g.MeasureString(cnt, f);
            var pill = new RectangleF(Width - sz.Width - 22 * s, (Height - 18 * s) / 2, sz.Width + 14 * s, 18 * s);
            using (var path = Theme.Round(pill, 9 * s))
            using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
            using (var b = new SolidBrush(Theme.Sub))
                g.DrawString(cnt, f, b, pill, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
            using (var p = new Pen(Theme.Border)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
        }
    }

    class PickerRow : Control
    {
        public readonly DevGroup G;
        public bool Selected;
        readonly string name, sub, type;
        bool hover;

        public PickerRow(DevGroup g)
        {
            G = g;
            name = DeviceSort.Nice(g);
            type = DeviceSort.GuessType(g);
            sub = Theme.TypeName(type) + "  ·  " + g.Vid.ToString("X4") + ":" + g.Pid.ToString("X4") + (DeviceSort.LooksWireless(g) && !g.Known ? "  ·  " + L.T("беспроводное") : "");
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = Theme.Px(52);
            Cursor = Cursors.Hand;
        }

        public string Type { get { return type; } }
        public string Title { get { return name; } }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float s = Theme.Scale;
            g.Clear(Theme.Bg);
            var r = new RectangleF(2 * s, 3 * s, Width - 4 * s, Height - 6 * s);
            if (Selected || hover)
                using (var path = Theme.Round(r, 9 * s))
                {
                    using (var b = new SolidBrush(Selected ? Theme.Mix(Theme.Card, Theme.Accent, 0.12f) : Theme.Card)) g.FillPath(b, path);
                    if (Selected) using (var p = new Pen(Theme.Mix(Theme.Border, Theme.Accent, 0.7f), 1.2f * s)) g.DrawPath(p, path);
                }
            Color ic = G.Known ? Theme.Green : Selected ? Theme.Accent : Theme.Sub;
            try { Theme.DeviceIcon(g, type, new RectangleF(14 * s, (Height - 24 * s) / 2, 24 * s, 24 * s), -1, ic, 1.5f * s); } catch { }
            var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            float tx = 50 * s, tw = Width - tx - 50 * s;
            using (var b = new SolidBrush(Theme.Text)) g.DrawString(name, Theme.F(10f, true), b, new RectangleF(tx, 8 * s, tw, 20 * s), sf);
            using (var b = new SolidBrush(Theme.Dim)) g.DrawString(sub, Theme.F(8.5f, false), b, new RectangleF(tx, 28 * s, tw, 18 * s), sf);
            if (G.Known)
                using (var b = new SolidBrush(Theme.Green))
                    g.DrawString("", Theme.Icons(12f), b, new RectangleF(Width - 40 * s, 0, 28 * s, Height),
                                 new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
        }
    }

    class DevicePicker : Panel
    {
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

        public event Action SelectionChanged;
        public event Action Activated;
        public PickerRow Selected { get; private set; }

        readonly PickerHeader supHeader = new PickerHeader(L.T("Встроенные"), false);
        readonly PickerHeader conHeader = new PickerHeader(L.T("Подключённые"), true);
        readonly LinkLabel more = new LinkLabel();
        List<DevGroup> sup = new List<DevGroup>(), con = new List<DevGroup>(), noise = new List<DevGroup>();
        bool showNoise;

        public DevicePicker()
        {
            AutoScroll = true;
            BackColor = Theme.Bg;
            DoubleBuffered = true;
            supHeader.Click += (s, e) => { supHeader.Open = !supHeader.Open; Rebuild(); };
            conHeader.Click += (s, e) => { conHeader.Open = !conHeader.Open; Rebuild(); };
            more.LinkColor = Theme.Dim; more.ActiveLinkColor = Theme.Accent; more.LinkBehavior = LinkBehavior.HoverUnderline;
            more.AutoSize = true;
            more.Font = Theme.F(8.5f, false);
            more.LinkClicked += (s, e) => { showNoise = !showNoise; Rebuild(); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { SetWindowTheme(Handle, "DarkMode_Explorer", null); } catch { }   // dark scrollbar on Windows 10/11
        }

        public void Fill(List<DevGroup> all)
        {
            sup.Clear(); con.Clear(); noise.Clear();
            foreach (var g in all)
            {
                if (g.Known) sup.Add(g);
                else if (DeviceSort.IsNoise(g)) noise.Add(g);
                else con.Add(g);
            }
            // likely wireless devices first, then by name
            con.Sort((a, b) =>
            {
                bool wa = DeviceSort.LooksWireless(a), wb = DeviceSort.LooksWireless(b);
                if (wa != wb) return wa ? -1 : 1;
                return string.Compare(DeviceSort.Nice(a), DeviceSort.Nice(b), StringComparison.OrdinalIgnoreCase);
            });
            sup.Sort((a, b) => string.Compare(DeviceSort.Nice(a), DeviceSort.Nice(b), StringComparison.OrdinalIgnoreCase));
            Selected = null;
            Rebuild();
            if (SelectionChanged != null) SelectionChanged();
        }

        void Rebuild()
        {
            SuspendLayout();
            int scroll = -AutoScrollPosition.Y;
            DevGroup keep = Selected != null ? Selected.G : null;
            var old = ToList(Controls);
            Controls.Clear();
            foreach (var c in old) if (c is PickerRow || (c is Label && !(c is LinkLabel))) c.Dispose();
            Selected = null;
            int w = ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2;
            int y = 0;
            supHeader.Count = sup.Count;
            conHeader.Count = con.Count + (showNoise ? noise.Count : 0);
            y = Section(supHeader, sup, y, w, keep);
            var list = new List<DevGroup>(con);
            if (showNoise) list.AddRange(noise);
            y = Section(conHeader, list, y + Theme.Px(6), w, keep);
            if (noise.Count > 0)
            {
                more.Text = showNoise ? L.T("Скрыть устройства без батареи") : L.F("Показать скрытые ({0}) — микрофоны, подсветка и т. п.", noise.Count);
                more.Location = new Point(Theme.Px(8), y + Theme.Px(8));
                Controls.Add(more);
                y += Theme.Px(34);
            }
            AutoScrollMinSize = new Size(0, y);
            ResumeLayout();
            AutoScrollPosition = new Point(0, scroll);
        }

        static List<Control> ToList(ControlCollection cc) { var l = new List<Control>(); foreach (Control c in cc) l.Add(c); return l; }

        int Section(PickerHeader h, List<DevGroup> items, int y, int w, DevGroup keep)
        {
            h.SetBounds(0, y + AutoScrollPosition.Y, w, h.Height);
            Controls.Add(h);
            y += h.Height;
            if (!h.Open) return y;
            if (items.Count == 0)
            {
                var empty = new Label
                {
                    Text = L.T("Пусто"), ForeColor = Theme.Dim, BackColor = Theme.Bg, Font = Theme.F(9f, false),
                    AutoSize = true, Location = new Point(Theme.Px(28), y + Theme.Px(8) + AutoScrollPosition.Y)
                };
                Controls.Add(empty);
                return y + Theme.Px(34);
            }
            foreach (var g in items)
            {
                var r = new PickerRow(g);
                r.SetBounds(0, y + AutoScrollPosition.Y, w, r.Height);
                r.Click += (s, e) => Select((PickerRow)s);
                r.DoubleClick += (s, e) => { Select((PickerRow)s); if (Activated != null) Activated(); };
                Controls.Add(r);
                if (g == keep) { r.Selected = true; Selected = r; }
                y += r.Height;
            }
            return y;
        }

        // pre-select the USB device with this VID and one of these PIDs (opens its section); false if it isn't plugged in
        public bool SelectDevice(ushort vid, List<ushort> pids)
        {
            DevGroup want = null;
            foreach (ushort pid in pids)
            {
                foreach (var list in new[] { con, sup, noise })
                    foreach (var g in list) if (want == null && g.Vid == vid && g.Pid == pid) want = g;
                if (want != null) break;
            }
            if (want == null) return false;
            if (sup.Contains(want)) supHeader.Open = true;
            else if (noise.Contains(want)) showNoise = true;
            else conHeader.Open = true;
            Selected = null;
            Rebuild();
            foreach (Control c in Controls)
            {
                var r = c as PickerRow;
                if (r != null && r.G == want) { Select(r); ScrollControlIntoView(r); break; }
            }
            return Selected != null;
        }

        void Select(PickerRow r)
        {
            if (Selected == r) return;
            if (Selected != null) { Selected.Selected = false; Selected.Invalidate(); }
            Selected = r;
            r.Selected = true;
            r.Invalidate();
            if (SelectionChanged != null) SelectionChanged();
        }

        protected override void OnResize(EventArgs eventargs) { base.OnResize(eventargs); if (IsHandleCreated) Rebuild(); }
    }
}
