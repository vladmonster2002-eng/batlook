// BatLook — dark warm-neon theme and menu renderer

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
    // =============================================================================================
    // Dark neon theme: colours, helpers, menu renderer and small custom-drawn controls
    // =============================================================================================
    static class Theme
    {
        // warm dark backgrounds
        public static readonly Color Bg = Color.FromArgb(14, 12, 11);
        public static readonly Color Side = Color.FromArgb(20, 17, 15);
        public static readonly Color Card = Color.FromArgb(27, 23, 20);
        public static readonly Color CardHover = Color.FromArgb(36, 30, 26);
        public static readonly Color Border = Color.FromArgb(52, 44, 38);
        public static readonly Color Text = Color.FromArgb(245, 239, 233);
        public static readonly Color Sub = Color.FromArgb(168, 154, 142);
        public static readonly Color Dim = Color.FromArgb(112, 101, 92);
        // warm neon accent: orange -> red-orange, golden highlight
        public static readonly Color Accent = Color.FromArgb(255, 140, 40);
        public static readonly Color Accent2 = Color.FromArgb(255, 84, 46);
        public static readonly Color Accent3 = Color.FromArgb(255, 198, 92);
        // level colours
        public static readonly Color Green = Color.FromArgb(76, 230, 140);
        public static readonly Color Amber = Color.FromArgb(250, 210, 40);
        public static readonly Color Red = Color.FromArgb(255, 70, 70);

        public const string IconFont = "Segoe MDL2 Assets";
        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        static float scale = 0;

        public static float Scale
        {
            get
            {
                if (scale <= 0) using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
                return scale;
            }
        }

        public static int Px(float v) { return (int)Math.Round(v * Scale); }

        // fonts are cached: they are created a lot while painting
        public static Font F(float size, bool bold)
        {
            string key = size + (bold ? "b" : "");
            Font f;
            if (!fonts.TryGetValue(key, out f)) { f = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size); fonts[key] = f; }
            return f;
        }

        public static Font Icons(float size)
        {
            string key = "i" + size;
            Font f;
            if (!fonts.TryGetValue(key, out f)) { f = new Font(IconFont, size); fonts[key] = f; }
            return f;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // soft neon halo: a few wide, very transparent strokes under the real outline
        public static void Glow(Graphics g, GraphicsPath path, Color c, float strength)
        {
            for (int i = 4; i >= 1; i--)
                using (var p = new Pen(Color.FromArgb((int)(18 * strength * (5 - i)), c), i * 2.2f * Scale) { LineJoin = LineJoin.Round })
                    g.DrawPath(p, path);
        }

        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static Color LevelColor(DeviceState d)
        {
            if (!d.Connected || d.Percent < 0) return Dim;
            if (d.Charging) return Green;
            if (d.Percent <= Notifier.CritLevel) return Red;
            if (d.Percent <= Notifier.LowLevel) return Amber;
            return Accent;
        }

        public static string TypeName(string type)
        {
            switch (type)
            {
                case "mouse": return L.T("Мышь");
                case "headset": return L.T("Наушники");
                case "keyboard": return L.T("Клавиатура");
                case "gamepad": return L.T("Геймпад");
                default: return L.T("Устройство");
            }
        }

        // dark title bar and border on Windows 11 (ignored on older systems)
        public static void DarkTitle(Form f)
        {
            try
            {
                int on = 1;
                Native.DwmSetWindowAttribute(f.Handle, 20, ref on, 4);           // immersive dark mode
                int caption = Side.R | (Side.G << 8) | (Side.B << 16);
                Native.DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);      // caption colour
                int border = Border.R | (Border.G << 8) | (Border.B << 16);
                Native.DwmSetWindowAttribute(f.Handle, 34, ref border, 4);       // border colour
                int text = Text.R | (Text.G << 8) | (Text.B << 16);
                Native.DwmSetWindowAttribute(f.Handle, 36, ref text, 4);         // caption text colour
            }
            catch { }
        }

        // quick dark restyle for the older standard-control windows (wizard, inspector, dialogs)
        // app icon: from the exe (built with /win32icon), or BatLook.ico next to it for exes built by older updaters
        static Icon appIcon;
        public static Icon AppIcon
        {
            get
            {
                if (appIcon == null)
                {
                    try
                    {
                        string ico = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "BatLook.ico");
                        appIcon = System.IO.File.Exists(ico) ? new Icon(ico) : Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                    }
                    catch { }
                }
                return appIcon;
            }
        }

        public static void Apply(Control root)
        {
            var f = root as Form;
            if (f != null)
            {
                if (AppIcon != null) { f.Icon = AppIcon; f.ShowIcon = true; }
                f.BackColor = Bg; f.ForeColor = Text;
                f.HandleCreated += (s, e) => DarkTitle(f);
                if (f.IsHandleCreated) DarkTitle(f);
            }
            foreach (Control c in root.Controls) ApplyOne(c);
            root.ControlAdded += (s, e) => ApplyOne(e.Control);
        }

        static void ApplyOne(Control c)
        {
            if (c is TextBox || c is ListBox || c is ComboBox || c is NumericUpDown || c is ListView)
            {
                c.BackColor = Card; c.ForeColor = Text;
                var tb = c as TextBox; if (tb != null) tb.BorderStyle = BorderStyle.FixedSingle;
                var lb = c as ListBox; if (lb != null) lb.BorderStyle = BorderStyle.FixedSingle;
                var cb = c as ComboBox; if (cb != null) cb.FlatStyle = FlatStyle.Flat;
            }
            else if (c is Button)
            {
                var b = (Button)c;
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = Card; b.ForeColor = Text;
                b.FlatAppearance.BorderColor = Border;
                b.FlatAppearance.MouseOverBackColor = CardHover;
                b.FlatAppearance.MouseDownBackColor = Border;
            }
            else if (c is CheckBox || c is RadioButton || c is Label)
            {
                c.ForeColor = c.ForeColor == Color.DimGray ? Sub : Text;
                if (!(c.BackColor == Color.Transparent)) c.BackColor = Color.Transparent;
            }
            else if (c is Panel)
            {
                if (c.BackColor == SystemColors.Control || c.BackColor == Color.White) c.BackColor = Bg;
            }
            foreach (Control ch in c.Controls) ApplyOne(ch);
            c.ControlAdded += (s, e) => ApplyOne(e.Control);
        }

        // roomier menu items (recursively, submenus included)
        public static void Tall(ToolStrip strip)
        {
            strip.Font = F(10f, false);
            foreach (ToolStripItem it in strip.Items)
            {
                if (it is ToolStripSeparator) continue;
                it.Padding = new Padding(2, Px(5), 2, Px(5));
                var dd = it as ToolStripDropDownItem;
                if (dd != null && dd.HasDropDownItems) Tall(dd.DropDown);
            }
        }

        // shared icon drawing for the taskbar widget and the window
        public static void DeviceIcon(Graphics g, string type, RectangleF box, int pct, Color col, float stroke)
        {
            float iw, ih;
            Widget.IconSize(type, (int)(box.Height / 0.42f), out iw, out ih);
            float x = box.X + (box.Width - iw) / 2, y = box.Y + (box.Height - ih) / 2;
            Widget.DrawIcon(g, type, x, y, iw, ih, pct, col, col.A, stroke);
        }
    }

    class NeonColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Side; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Side; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Side; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Side; } }
        public override Color MenuBorder { get { return Theme.Border; } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color MenuItemSelected { get { return Theme.CardHover; } }
        public override Color SeparatorDark { get { return Theme.Border; } }
        public override Color SeparatorLight { get { return Theme.Border; } }
    }

    class NeonMenuRenderer : ToolStripProfessionalRenderer
    {
        public NeonMenuRenderer() : base(new NeonColors()) { RoundedEdges = false; }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(Theme.Side)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            using (var b = new LinearGradientBrush(new Rectangle(0, 0, Math.Max(1, e.ToolStrip.Width), 1), Color.FromArgb(150, Theme.Accent), Color.FromArgb(150, Theme.Accent3), 0f))
            using (var p = new Pen(b))
                e.Graphics.DrawRectangle(p, r);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(Theme.Side)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            bool accent = "accent".Equals(e.Item.Tag) && e.Item.Enabled;
            if ((!e.Item.Selected || !e.Item.Enabled) && !accent) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2);
            if (accent && !e.Item.Selected)
            {
                // highlighted item (Open BatLook, Update): soft warm fill and outline even without the mouse
                using (var path = Theme.Round(r, 6 * Theme.Scale))
                {
                    using (var b = new LinearGradientBrush(r, Color.FromArgb(38, Theme.Accent), Color.FromArgb(22, Theme.Accent2), 0f))
                        g.FillPath(b, path);
                    using (var p = new Pen(Color.FromArgb(90, Theme.Accent)))
                        g.DrawPath(p, path);
                }
                return;
            }
            using (var path = Theme.Round(r, 6 * Theme.Scale))
            {
                using (var b = new LinearGradientBrush(r, Color.FromArgb(70, Theme.Accent), Color.FromArgb(55, Theme.Accent2), 0f))
                    g.FillPath(b, path);
                using (var p = new Pen(Color.FromArgb(170, Theme.Accent)))
                    g.DrawPath(p, path);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Theme.Sub : e.Item.Selected ? Color.White : "accent".Equals(e.Item.Tag) ? Theme.Accent3 : Theme.Text;
            if (!(e.Item is ToolStripMenuItem)) { base.OnRenderItemText(e); return; }
            // the default renderer puts the text a few pixels above the middle of tall items: center it ourselves
            var r = new Rectangle(e.TextRectangle.X, 0, Math.Max(1, e.Item.Width - e.TextRectangle.X - 4), e.Item.Height);
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, r, e.TextColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding |
                TextFormatFlags.EndEllipsis | TextFormatFlags.HidePrefix);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 10, y, e.Item.Width - 10, y);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.Accent;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ImageRectangle;
            using (var p = new Pen(Theme.Accent, 2f * Theme.Scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[] {
                    new PointF(r.Left + r.Width * 0.18f, r.Top + r.Height * 0.55f),
                    new PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.78f),
                    new PointF(r.Left + r.Width * 0.84f, r.Top + r.Height * 0.28f) });
        }
    }
}
