// BatLook — dark message box in the app's style (replaces the white system MessageBox)

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace BatLook
{
    static class DarkDialog
    {
        public static DialogResult Show(string text, string title) { return Show(null, text, title, MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(IWin32Window owner, string text, string title) { return Show(owner, text, title, MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon) { return Show(null, text, title, buttons, icon); }

        public static DialogResult Show(IWin32Window owner, string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            switch (buttons)
            {
                case MessageBoxButtons.YesNo:
                    return Ask(owner, text, title, icon, new[] { L.T("Да"), L.T("Нет") }, new[] { DialogResult.Yes, DialogResult.No });
                case MessageBoxButtons.YesNoCancel:
                    return Ask(owner, text, title, icon, new[] { L.T("Да"), L.T("Нет"), L.T("Отмена") }, new[] { DialogResult.Yes, DialogResult.No, DialogResult.Cancel });
                case MessageBoxButtons.OKCancel:
                    return Ask(owner, text, title, icon, new[] { "OK", L.T("Отмена") }, new[] { DialogResult.OK, DialogResult.Cancel });
                default:
                    return Ask(owner, text, title, icon, new[] { "OK" }, new[] { DialogResult.OK });
            }
        }

        // first button is the main one (Enter); the last one answers Esc / closing the window
        public static DialogResult Ask(IWin32Window owner, string text, string title, MessageBoxIcon icon, string[] labels, DialogResult[] results)
        {
            using (var f = new Form())
            {
                float s = Theme.Scale;
                f.Text = string.IsNullOrEmpty(title) ? "BatLook" : title;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = owner != null ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
                f.MinimizeBox = f.MaximizeBox = false;
                f.ShowInTaskbar = owner == null;
                f.TopMost = owner == null;
                f.AutoScaleMode = AutoScaleMode.None;
                f.KeyPreview = true;
                Theme.Apply(f);

                bool hasIcon = icon != MessageBoxIcon.None;
                int pad = Theme.Px(22), iconW = hasIcon ? Theme.Px(52) : 0;
                int width = Theme.Px(460);
                int textW = width - pad * 2 - iconW;
                var font = Theme.F(10f, false);
                Size ts = TextRenderer.MeasureText(text, font, new Size(textW, 10000), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                int textH = Math.Max(ts.Height, hasIcon ? Theme.Px(40) : 0);
                int btnH = Theme.Px(36), btnTop = pad + textH + Theme.Px(22);
                f.ClientSize = new Size(width, btnTop + btnH + pad);

                var lbl = new Label
                {
                    Text = text, Font = font, ForeColor = Theme.Text, BackColor = Color.Transparent, UseMnemonic = false,
                    Bounds = new Rectangle(pad + iconW, pad + Math.Max(0, (textH - ts.Height) / 2), textW, ts.Height + Theme.Px(4))
                };
                f.Controls.Add(lbl);

                if (hasIcon)
                {
                    Color c = icon == MessageBoxIcon.Error ? Theme.Red : icon == MessageBoxIcon.Warning ? Theme.Amber : Theme.Accent;
                    string glyph = icon == MessageBoxIcon.Question ? "?" : icon == MessageBoxIcon.Information ? "i" : "!";
                    var ic = new Rectangle(pad, pad, Theme.Px(38), Theme.Px(38));
                    f.Paint += (o, e) =>
                    {
                        var g = e.Graphics;
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                        using (var b = new SolidBrush(Color.FromArgb(36, c))) g.FillEllipse(b, ic);
                        using (var p = new Pen(Color.FromArgb(150, c), 1.4f * s)) g.DrawEllipse(p, ic);
                        using (var b = new SolidBrush(c))
                            g.DrawString(glyph, Theme.F(14f, true), b, ic, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
                    };
                }

                // thin separator above the buttons
                f.Paint += (o, e) =>
                {
                    using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 0, btnTop - Theme.Px(12), f.ClientSize.Width, btnTop - Theme.Px(12));
                };

                DialogResult answer = results[results.Length - 1];
                int x = width - pad;
                var buttons = new List<NeonButton>();
                for (int i = labels.Length - 1; i >= 0; i--)
                {
                    var bt = new NeonButton(labels[i], i == 0 ? NeonButton.Kind.Primary : NeonButton.Kind.Normal);
                    int bw;
                    using (var g = f.CreateGraphics()) bw = Math.Max(Theme.Px(96), (int)g.MeasureString(labels[i], Theme.F(10f, true)).Width + Theme.Px(32));
                    x -= bw;
                    bt.SetBounds(x, btnTop, bw, btnH);
                    x -= Theme.Px(8);
                    var r = results[i];
                    bt.Click += (o, e) => { answer = r; f.Close(); };
                    f.Controls.Add(bt);
                    buttons.Add(bt);
                }
                f.KeyDown += (o, e) =>
                {
                    if (e.KeyCode == Keys.Enter) { answer = results[0]; f.Close(); }
                    else if (e.KeyCode == Keys.Escape) { answer = results[results.Length - 1]; f.Close(); }
                };
                if (owner != null) f.ShowDialog(owner); else f.ShowDialog();
                return answer;
            }
        }
    }
}
