// BatLook — developer tool: live HID message view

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
    // Developer tool: live view of everything a HID device sends (+ reading feature reports).
    // Read-only: GET requests only, nothing is written to the device.
    // ---------------------------------------------------------------------------------------------
    class InspectorForm : Form
    {
        readonly ListBox devList = new ListBox();
        readonly TextBox outBox = new TextBox();
        readonly Button startBtn = new Button(), clearBtn = new Button(), copyBtn = new Button(), saveBtn = new Button(),
                        featBtn = new Button(), refreshBtn = new Button();
        readonly CheckBox dedupe = new CheckBox();
        readonly Label status = new Label();
        readonly System.Windows.Forms.Timer pump = new System.Windows.Forms.Timer();
        Recorder rec;
        DevGroup cur;
        int shown = 0;
        readonly Dictionary<int, string> lastPerChannel = new Dictionary<int, string>();

        public InspectorForm()
        {
            Text = "BatLook — просмотр сообщений устройств";
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9.75f);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1000, 600);
            MinimumSize = new Size(760, 420);

            devList.SetBounds(12, 12, 330, 540);
            devList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
            devList.HorizontalScrollbar = true;
            devList.DoubleClick += (s, e) => StartStop();

            refreshBtn.Text = "Обновить список";
            refreshBtn.SetBounds(12, 558, 330, 30);
            refreshBtn.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            refreshBtn.Click += (s, e) => LoadDevices();

            int x = 354;
            foreach (var b in new[] { startBtn, featBtn, clearBtn, copyBtn, saveBtn })
            {
                b.SetBounds(x, 12, b == featBtn ? 190 : 120, 30);
                x += b.Width + 8;
                Controls.Add(b);
            }
            startBtn.Text = "Слушать"; startBtn.Click += (s, e) => StartStop();
            featBtn.Text = "Прочитать feature-отчёты"; featBtn.Click += (s, e) => ReadFeatures();
            clearBtn.Text = "Очистить"; clearBtn.Click += (s, e) => { outBox.Clear(); lastPerChannel.Clear(); };
            copyBtn.Text = "Копировать"; copyBtn.Click += (s, e) => { if (outBox.TextLength > 0) Clipboard.SetText(outBox.Text); };
            saveBtn.Text = "Сохранить…"; saveBtn.Click += (s, e) => Save();

            dedupe.Text = "Скрывать повторы";
            dedupe.Checked = true;
            dedupe.AutoSize = true;
            dedupe.Location = new Point(354, 50);
            dedupe.Anchor = AnchorStyles.Top | AnchorStyles.Left;

            outBox.Multiline = true;
            outBox.ReadOnly = true;
            outBox.ScrollBars = ScrollBars.Both;
            outBox.WordWrap = false;
            outBox.Font = new Font("Consolas", 9.5f);
            outBox.BackColor = Color.FromArgb(250, 250, 250);
            outBox.SetBounds(354, 78, 634, 474);
            outBox.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            status.SetBounds(354, 562, 634, 24);
            status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            status.ForeColor = Color.DimGray;
            status.Text = "Выберите устройство и нажмите «Слушать». Окно только читает данные и ничего не отправляет устройству.";

            Controls.AddRange(new Control[] { devList, refreshBtn, dedupe, outBox, status });

            pump.Interval = 200;
            pump.Tick += (s, e) => Pump();
            pump.Start();
            LoadDevices();
            Theme.Apply(this);
            outBox.BackColor = Theme.Card;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            pump.Stop();
            if (rec != null) rec.Stop();
            base.OnFormClosed(e);
        }

        void LoadDevices()
        {
            devList.Items.Clear();
            devList.Items.AddRange(DevGroup.Scan().ToArray());
        }

        void Append(string line)
        {
            if (outBox.TextLength > 400000) outBox.Text = outBox.Text.Substring(outBox.TextLength - 200000);
            outBox.AppendText(line + "\r\n");
        }

        void StartStop()
        {
            if (rec != null)
            {
                rec.Stop(); rec = null;
                startBtn.Text = "Слушать";
                Append("— остановлено —");
                return;
            }
            cur = devList.SelectedItem as DevGroup;
            if (cur == null) { status.Text = "Сначала выберите устройство в списке слева."; return; }
            rec = new Recorder(cur.Cols);
            rec.Start();
            shown = 0;
            lastPerChannel.Clear();
            Append("— " + cur + " —");
            for (int i = 0; i < cur.Cols.Count; i++)
            {
                var c = cur.Cols[i];
                Append(string.Format("  канал {0}: page {1:X4} usage {2:X4}  in {3}  feat {4}  {5}", i, c.UsagePage, c.Usage, c.InLen, c.FeatLen, c.Iface));
            }
            if (rec.Opened == 0)
            {
                Append("  Windows не даёт читать ни один канал (так бывает с обычными мышами/клавиатурами).");
                rec.Stop(); rec = null;
                return;
            }
            Append("  открыто каналов: " + rec.Opened + ". Ждём сообщения…");
            startBtn.Text = "Стоп";
        }

        void Pump()
        {
            if (rec == null) return;
            var all = rec.Snapshot();
            for (; shown < all.Count; shown++)
            {
                var r = all[shown];
                string hex = Hex(r.D);
                string prev;
                if (dedupe.Checked && lastPerChannel.TryGetValue(r.Src, out prev) && prev == hex) continue;
                lastPerChannel[r.Src] = hex;
                Append(r.T.ToString("HH:mm:ss.fff") + "  кан." + r.Src + "  " + hex);
            }
            status.Text = "Сообщений получено: " + all.Count;
        }

        void ReadFeatures()
        {
            var g = devList.SelectedItem as DevGroup;
            if (g == null) { status.Text = "Сначала выберите устройство в списке слева."; return; }
            Append("— feature-отчёты: " + g + " —");
            for (int i = 0; i < g.Cols.Count; i++)
            {
                var c = g.Cols[i];
                if (c.FeatLen <= 0) continue;
                using (var h = Native.CreateFile(c.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) { Append("  канал " + i + ": нельзя открыть"); continue; }
                    var ids = c.FeatureIds.Count > 0 ? c.FeatureIds : new List<int> { 0 };
                    foreach (int id in ids)
                    {
                        var buf = new byte[c.FeatLen];
                        buf[0] = (byte)id;
                        if (Native.HidD_GetFeature(h, buf, buf.Length)) Append("  канал " + i + "  id " + id.ToString("X2") + ":  " + Hex(buf));
                        else Append("  канал " + i + "  id " + id.ToString("X2") + ":  ошибка " + Marshal.GetLastWin32Error());
                    }
                }
            }
        }

        void Save()
        {
            using (var dlg = new SaveFileDialog { Filter = "Текст (*.txt)|*.txt", FileName = "batlook_hid_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt" })
                if (dlg.ShowDialog(this) == DialogResult.OK) File.WriteAllText(dlg.FileName, outBox.Text, Encoding.UTF8);
        }

        static string Hex(byte[] d)
        {
            int last = d.Length - 1;
            while (last > 0 && d[last] == 0) last--;
            var sb = new StringBuilder();
            for (int i = 0; i <= last; i++) { if (i > 0) sb.Append(' '); sb.Append(d[i].ToString("X2")); }
            if (last < d.Length - 1) sb.Append("  (+" + (d.Length - 1 - last) + " нулей)");
            return sb.ToString();
        }
    }
}
