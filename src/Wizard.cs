// BatLook — "find a new device" wizard: recording and analysis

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
    // Analysis wizard: records what a dongle sends while the user charges / unplugs / restarts the
    // device, then looks for a byte that behaves like a battery percentage. Read-only: nothing is
    // ever sent to the device.
    // =============================================================================================
    class Rep
    {
        public int Src, Phase;
        public byte[] D;
        public DateTime T;
    }

    class Recorder
    {
        public readonly List<HidInfo> Srcs;
        public readonly List<Rep> Reps = new List<Rep>();
        public volatile int Phase = 0;
        public int Opened = 0;
        readonly List<SafeFileHandle> handles = new List<SafeFileHandle>();
        volatile bool stop = false;

        public Recorder(List<HidInfo> srcs) { Srcs = srcs; }

        public void Start()
        {
            for (int i = 0; i < Srcs.Count; i++)
            {
                var s = Srcs[i];
                if (s.InLen <= 0) continue;
                var h = Native.CreateFile(s.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h.IsInvalid) h = Native.CreateFile(s.Path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h.IsInvalid) continue;   // mouse/keyboard input collections are locked by Windows - normal
                handles.Add(h);
                Opened++;
                int idx = i, len = s.InLen;
                var hh = h;
                var t = new Thread(() => Read(idx, hh, len)); t.IsBackground = true; t.Start();
            }
        }

        void Read(int src, SafeFileHandle h, int len)
        {
            var buf = new byte[len];
            try
            {
                while (!stop)
                {
                    int n;
                    if (!Native.ReadFile(h, buf, len, out n, IntPtr.Zero)) return;
                    if (stop) return;
                    if (n <= 0) continue;
                    var d = new byte[n];
                    Array.Copy(buf, d, n);
                    lock (Reps) Reps.Add(new Rep { Src = src, Phase = Phase, D = d, T = DateTime.Now });
                }
            }
            catch { }
        }

        public void Stop()
        {
            stop = true;
            foreach (var h in handles)
            {
                try { Native.CancelIoEx(h, IntPtr.Zero); } catch { }
                try { h.Dispose(); } catch { }
            }
            handles.Clear();
        }

        public int Count { get { lock (Reps) return Reps.Count; } }
        public byte[] LastData { get { lock (Reps) return Reps.Count == 0 ? null : Reps[Reps.Count - 1].D; } }
        public List<Rep> Snapshot() { lock (Reps) return new List<Rep>(Reps); }
    }

    class Candidate
    {
        public HidInfo Src;
        public int SrcIndex, Len, PctByte, Score, Current, Reports;
        public int[] Match;
        public int ChgByte = -1, ChgMask = 0;
        public bool MatchesUser;
        public int Top;   // biggest value seen

        public override string ToString()
        {
            string m = string.Join(" ", Array.ConvertAll(Match, v => v < 0 ? "??" : v.ToString("X2")));
            string s = (Top <= 100 ? L.T("Заряд ") + Current + "%" : L.T("Значение ") + Current + L.T(" из 255")) + (MatchesUser ? "" : L.T(" (не совпадает с указанным)")) +
                       L.T("   —   байт ") + PctByte + L.T(" в сообщении [") + m + " …]";
            if (ChgByte >= 0) s += L.T(",  зарядка: байт ") + ChgByte + L.T(" (бит ") + ChgMask.ToString("X2") + ")";
            return s + L.T("   · сообщений: ") + Reports;
        }
    }

    static class Analyzer
    {
        // phases: 1 quiet, 2 charging, 3 unplugged, 4 power cycle, 5 entering the percentage
        public static List<Candidate> Analyze(Recorder rec, int userPct)
        {
            var reps = rec.Snapshot();
            var groups = new Dictionary<string, List<Rep>>();
            foreach (var r in reps)
            {
                if (r.D.Length < 2) continue;
                string key = r.Src + ":" + r.D.Length + ":" + r.D[0];
                List<Rep> g;
                if (!groups.TryGetValue(key, out g)) { g = new List<Rep>(); groups[key] = g; }
                g.Add(r);
            }

            var res = new List<Candidate>();
            foreach (var g in groups.Values)
            {
                int len = g[0].D.Length;
                var on = g.FindAll(q => q.Phase == 2);
                var off = g.FindAll(q => q.Phase != 2);

                for (int i = 1; i < len; i++)
                {
                    bool ok = true, allZero = true;
                    int exact = 0, near = 0, mn = 255, mx = 0, top = 0;
                    foreach (var r in g)
                    {
                        int v = r.D[i];
                        top = Math.Max(top, v);
                        if (v != 0) allZero = false;
                        if (v == userPct) exact++;
                        if (userPct >= 0 && Math.Abs(v - userPct) <= 2) near++;
                        if (r.Phase != 2) { mn = Math.Min(mn, v); mx = Math.Max(mx, v); }
                    }
                    if (!ok || allZero) continue;

                    if (mx >= mn && mx - mn > 25) continue;   // jumps around too much for a battery
                    int score;
                    bool matchesUser = userPct >= 0 && near > 0 && top <= 100;
                    if (matchesUser) score = 10 + exact * 3 + near;
                    else if (top <= 100) score = 1;   // could still be the level if the entered percentage was off
                    else score = 0;                   // 0..255 scale: calibration at the first full charge will fix it

                    // the bytes before the percentage that never change become the "match" signature
                    var match = new int[i];
                    for (int j = 0; j < i; j++)
                    {
                        int v0 = g[0].D[j];
                        bool same = true;
                        foreach (var r in g) if (r.D[j] != v0) { same = false; break; }
                        match[j] = same ? v0 : -1;
                    }

                    var c = new Candidate
                    {
                        Src = rec.Srcs[g[0].Src], SrcIndex = g[0].Src, Len = len, PctByte = i, Match = match,
                        Score = score, Current = g[g.Count - 1].D[i], Reports = g.Count,
                        MatchesUser = matchesUser, Top = top
                    };

                    // charging flag: a bit that is set while charging and never set otherwise
                    if (on.Count > 0 && off.Count > 0)
                    {
                        for (int j = 1; j < len && c.ChgByte < 0; j++)
                        {
                            if (j == i) continue;
                            for (int b = 0; b < 8; b++)
                            {
                                int mask = 1 << b;
                                int onSet = 0;
                                foreach (var r in on) if ((r.D[j] & mask) != 0) onSet++;
                                bool offClear = true;
                                foreach (var r in off) if ((r.D[j] & mask) != 0) { offClear = false; break; }
                                if (offClear && onSet > 0 && onSet * 2 >= on.Count) { c.ChgByte = j; c.ChgMask = mask; break; }
                            }
                        }
                    }
                    if (c.ChgByte >= 0) c.Score += 2;
                    res.Add(c);
                }
            }

            res.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : b.PctByte.CompareTo(a.PctByte));
            if (res.Count > 10) res.RemoveRange(10, res.Count - 10);
            return res;
        }
    }

    class DevGroup
    {
        public ushort Vid, Pid;
        public string Product = "", Manufacturer = "";
        public bool Known;
        public readonly List<HidInfo> Cols = new List<HidInfo>();

        public string Title
        {
            get
            {
                string n = Product.Length > 0 ? Product : L.T("Неизвестное устройство");
                if (Manufacturer.Length > 0 && !n.ToLowerInvariant().Contains(Manufacturer.ToLowerInvariant())) n = Manufacturer + " " + n;
                return n;
            }
        }

        // all HID devices that have at least one readable input channel, grouped by VID:PID
        public static List<DevGroup> Scan()
        {
            var map = new Dictionary<string, DevGroup>();
            var order = new List<DevGroup>();
            foreach (var h in Hid.Enumerate())
            {
                if ((h.InLen <= 0 && h.FeatLen <= 0) || h.Vid == 0) continue;
                string k = h.Vid.ToString("X4") + ":" + h.Pid.ToString("X4");
                DevGroup g;
                if (!map.TryGetValue(k, out g))
                {
                    g = new DevGroup { Vid = h.Vid, Pid = h.Pid };
                    map[k] = g; order.Add(g);
                }
                g.Cols.Add(h);
                if (g.Product.Length == 0 && h.Product.Length > 0) g.Product = h.Product;
                if (g.Manufacturer.Length == 0 && h.Manufacturer.Length > 0) g.Manufacturer = h.Manufacturer;
            }
            foreach (var g in order)
            {
                var gg = g;
                lock (Devices.All) g.Known = Devices.All.Exists(d => d.P.Vid == gg.Vid && d.P.Pids.Contains(gg.Pid));
            }
            order.Sort((a, b) => a.Known != b.Known ? a.Known.CompareTo(b.Known) : string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase));
            return order;
        }

        public override string ToString()
        {
            return Title + "   (" + Vid.ToString("X4") + ":" + Pid.ToString("X4") + L.T(", каналов: ") + Cols.Count + ")" + (Known ? L.T("   — уже поддерживается") : "");
        }
    }

    // ---------------------------------------------------------------------------------------------
    // For devices that report the battery only when asked: tries the read-only battery queries of
    // already verified profiles (devices.ini / built-in) of the same vendor. One query at a time,
    // only on channels with the same usage page, only after the user agreed. Never guesses commands.
    // ---------------------------------------------------------------------------------------------
    class ProbeHit
    {
        public Profile Fam;
        public HidInfo Col;
        public int Pct = -1;
        public bool Charging, Offline;
        public List<string> Samples = new List<string>();

        public override string ToString()
        {
            string st = Offline ? L.T("устройство выключено") : L.T("Заряд ") + Pct + "%" + (Charging ? "  ·  " + L.T("заряжается") : "");
            return L.T("Ответ на запрос «") + Fam.Name + "»:   " + st + L.T("   —   канал ") + Col.UsagePage.ToString("X4") + "/" + Col.Usage.ToString("X4");
        }
    }

    static class Probe
    {
        static bool SameVendor(ushort a, ushort b)
        {
            if (a == b) return true;
            // HyperX: old Kingston id and the HP id after the sale of the brand
            bool ha = a == 0x0951 || a == 0x03F0, hb = b == 0x0951 || b == 0x03F0;
            return ha && hb;
        }

        static bool PageOk(Profile p, HidInfo c) { return c.InLen > 0 && (p.UsagePage < 0 || c.UsagePage == p.UsagePage); }

        // verified query families that could fit this device
        public static List<Profile> Families(DevGroup g)
        {
            var res = new List<Profile>();
            foreach (var p in Profiles.Load())
            {
                if (p.Protocol != "request" || p.Requests.Count == 0) continue;
                if (p.Source != "devices.ini" && p.Source != "built-in") continue;   // never the user's own, unchecked profiles
                if (!SameVendor(p.Vid, g.Vid)) continue;
                if (!g.Cols.Exists(c => PageOk(p, c))) continue;
                res.Add(p);
            }
            return res;
        }

        public static string Describe(List<Profile> fams)
        {
            var sb = new StringBuilder();
            foreach (var p in fams)
            {
                sb.Append("• ").Append(p.Name).Append(":  ");
                var parts = new List<string>();
                foreach (var r in p.Requests) parts.Add(string.Join(" ", Array.ConvertAll(r, b => b.ToString("X2"))));
                sb.Append(string.Join("  |  ", parts.ToArray())).Append("\n");
            }
            return sb.ToString();
        }

        public static List<ProbeHit> Run(DevGroup g, List<Profile> fams)
        {
            var hits = new List<ProbeHit>();
            foreach (var p in fams)
                foreach (var c in g.Cols)
                {
                    if (!PageOk(p, c)) continue;
                    var h = Try(p, c);
                    if (h != null) hits.Add(h);
                }
            return hits;
        }

        static ProbeHit Try(Profile p, HidInfo c)
        {
            var reports = new List<byte[]>();
            var rh = Native.CreateFile(c.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (rh.IsInvalid) { rh.Dispose(); return null; }
            var t = new Thread(() =>
            {
                var buf = new byte[c.InLen];
                try
                {
                    while (true)
                    {
                        int n;
                        if (!Native.ReadFile(rh, buf, buf.Length, out n, IntPtr.Zero)) return;
                        var d = new byte[n]; Array.Copy(buf, d, n);
                        lock (reports) reports.Add(d);
                    }
                }
                catch { }
            });
            t.IsBackground = true; t.Start();
            try
            {
                Thread.Sleep(150);
                foreach (var req in p.Requests)
                {
                    Devices.SendRequest(p, c.Path, req, c.OutLen, c.FeatLen);
                    Thread.Sleep(500);
                }
                Thread.Sleep(700);
            }
            finally
            {
                try { Native.CancelIoEx(rh, IntPtr.Zero); } catch { }
                try { rh.Dispose(); } catch { }
            }

            ProbeHit hit = null;
            List<byte[]> got;
            lock (reports) got = new List<byte[]>(reports);
            foreach (var d in got)
            {
                int pct, raw, chgRaw; bool chg, off;
                int kind = Devices.Interpret(p, d, d.Length, out pct, out raw, out chg, out chgRaw, out off);
                if (kind == 0) continue;
                if (hit == null) hit = new ProbeHit { Fam = p, Col = c };
                if (hit.Samples.Count < 6) hit.Samples.Add(string.Join(" ", Array.ConvertAll(d.Length > 24 ? SubArray(d, 24) : d, b => b.ToString("X2"))));
                if (kind == 1 && off) hit.Offline = true;
                else if (kind == 1) { hit.Pct = pct; hit.Offline = false; if (p.ChargingMatch == null && p.ChargingByte >= 0) hit.Charging = chg; }
                else if (kind == 2) hit.Charging = chg;
            }
            Dbg.Log("wizard probe " + p.Id + " on " + c.UsagePage.ToString("X4") + ": " + got.Count + " reports, " + (hit == null ? "no answer" : hit.ToString()));
            return hit != null && (hit.Pct >= 0 || hit.Offline) ? hit : null;
        }

        static byte[] SubArray(byte[] d, int n) { var r = new byte[n]; Array.Copy(d, r, n); return r; }
    }

    class WizardForm : Form
    {
        readonly Label title = new Label(), info = new Label(), status = new Label();
        readonly Panel body = new Panel();
        readonly Button backBtn = new Button(), nextBtn = new Button(), extraBtn = new Button();
        readonly DevicePicker devList = new DevicePicker();
        readonly TextBox nameBox = new TextBox();
        readonly ComboBox typeBox = new ComboBox();
        readonly NumericUpDown pctBox = new NumericUpDown();
        readonly CheckBox pctUnknown = new CheckBox();
        readonly ListBox candList = new ListBox();
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();

        static readonly string[] TypeIds = { "mouse", "headset", "keyboard", "gamepad", "other" };
        static readonly string[] TypeNames = { L.T("Мышь"), L.T("Наушники"), L.T("Клавиатура"), L.T("Геймпад"), L.T("Другое") };

        int step = 0, countdown = 0, userPct = -1;
        DevGroup sel;
        Recorder rec;
        List<Candidate> cands = new List<Candidate>();
        Candidate chosen;
        string savedId = "", savedIni = "", logPath = "";
        List<Profile> families = new List<Profile>();
        readonly Button probeBtn = new Button();
        bool probing, devLoaded;
        DeviceState target;   // set up an already added device again from scratch (null = a new device)

        // manual re-setup of a device BatLook already shows: same steps as the first time,
        // the result replaces its current settings (and calibration) only when saved at the end
        public WizardForm(DeviceState d) : this()
        {
            target = d;
            Text = L.T("BatLook — настройка заново");
            ShowStep();
            SelectTarget();
        }

        public WizardForm()
        {
            Text = L.T("BatLook — поиск устройства");
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9.75f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(640, 560);

            title.SetBounds(20, 16, 600, 32);
            title.Font = new Font("Segoe UI Semibold", 13f);
            info.SetBounds(20, 54, 600, 72);
            body.SetBounds(20, 130, 600, 342);
            status.SetBounds(20, 478, 600, 24);
            status.ForeColor = Color.DimGray;
            extraBtn.SetBounds(20, 514, 220, 32);
            backBtn.SetBounds(330, 514, 100, 32);
            nextBtn.SetBounds(440, 514, 180, 32);
            backBtn.Text = L.T("Назад");
            Controls.AddRange(new Control[] { title, info, body, status, extraBtn, backBtn, nextBtn });

            backBtn.Click += (s, e) => GoBack();
            nextBtn.Click += (s, e) => GoNext();
            extraBtn.Click += (s, e) => Extra();

            devList.SetBounds(0, 0, 600, 290);
            devList.SelectionChanged += () =>
            {
                var r = devList.Selected;
                if (r == null) return;
                nameBox.Text = r.Title;
                int ti = Array.IndexOf(TypeIds, r.Type);
                typeBox.SelectedIndex = ti >= 0 ? ti : TypeIds.Length - 1;
            };
            devList.Activated += () => GoNext();
            typeBox.DropDownStyle = ComboBoxStyle.DropDownList;
            typeBox.Items.AddRange(TypeNames);
            typeBox.SelectedIndex = 0;
            pctBox.Minimum = 0; pctBox.Maximum = 100; pctBox.Value = 80;
            pctUnknown.Text = L.T("Не знаю");
            pctUnknown.CheckedChanged += (s, e) => pctBox.Enabled = !pctUnknown.Checked;
            candList.SetBounds(0, 0, 600, 320);
            candList.HorizontalScrollbar = true;
            probeBtn.Text = L.T("Отправить запросы чтения заряда");
            probeBtn.Click += (s, e) => StartProbe();

            tick.Interval = 250;
            tick.Tick += (s, e) => OnTick();
            tick.Start();
            ShowStep();
            Theme.Apply(this);
            title.ForeColor = Theme.Accent;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            tick.Stop();
            if (rec != null) rec.Stop();
            base.OnFormClosed(e);
        }

        void AddLabel(string t, int x, int y)
        {
            body.Controls.Add(new Label { Text = t, AutoSize = true, Location = new Point(x, y) });
        }

        void ShowStep()
        {
            body.Controls.Clear();
            extraBtn.Visible = false;
            backBtn.Enabled = step > 0 && step < 7;
            nextBtn.Enabled = true;
            nextBtn.Text = L.T("Далее");
            if (rec != null && step >= 1 && step <= 5) rec.Phase = step;

            switch (step)
            {
                case 0:
                    title.Text = L.T("Какое устройство настроить?");
                    info.Text = L.T("Вставьте донгл и включите устройство, затем выберите его в разделе «Подключённые» — беспроводные устройства стоят сверху. Те, что BatLook уже показывает, отмечены зелёной галочкой в разделе «Встроенные». ") +
                                L.T("BatLook только слушает устройство и ничего ему не отправляет.");
                    if (target != null)
                    {
                        title.Text = L.T("Настроить «") + target.P.Name + L.T("» заново");
                        info.Text = L.T("BatLook заново запишет сообщения устройства и найдёт в них заряд — как при первом подключении. Текущая настройка и калибровка заменятся, только если вы сохраните результат в конце. ") +
                                    L.T("Проверьте, что выбрано нужное устройство, и нажмите «Далее».");
                    }
                    if (!devLoaded) { devLoaded = true; LoadDevices(); }
                    body.Controls.Add(devList);
                    AddLabel(L.T("Название:"), 0, 306);
                    nameBox.SetBounds(80, 302, 270, 26);
                    body.Controls.Add(nameBox);
                    AddLabel(L.T("Тип:"), 370, 306);
                    typeBox.SetBounds(410, 302, 190, 26);
                    body.Controls.Add(typeBox);
                    extraBtn.Text = L.T("Обновить список");
                    extraBtn.Visible = true;
                    status.Text = "";
                    break;
                case 1:
                    title.Text = L.T("Шаг 1 из 4 — спокойная запись");
                    info.Text = L.T("Не трогайте устройство 15 секунд. BatLook записывает всё, что присылает донгл.");
                    countdown = 60;
                    nextBtn.Enabled = false;
                    break;
                case 2:
                    title.Text = L.T("Шаг 2 из 4 — зарядка");
                    info.Text = L.T("Подключите устройство к зарядке (кабель или док-станция). Подождите 5 секунд и нажмите «Далее».\n\nЕсли зарядить сейчас нельзя — нажмите «Пропустить».");
                    extraBtn.Text = L.T("Пропустить"); extraBtn.Visible = true;
                    break;
                case 3:
                    title.Text = L.T("Шаг 3 из 4 — без зарядки");
                    info.Text = L.T("Отключите зарядку. Подождите 5 секунд и нажмите «Далее».");
                    extraBtn.Text = L.T("Пропустить"); extraBtn.Visible = true;
                    break;
                case 4:
                    title.Text = L.T("Шаг 4 из 4 — выключение");
                    info.Text = L.T("Выключите устройство, подождите пару секунд и включите снова. Когда оно заработает, подождите 5 секунд и нажмите «Далее».");
                    extraBtn.Text = L.T("Пропустить"); extraBtn.Visible = true;
                    break;
                case 5:
                    title.Text = L.T("Сколько сейчас заряда?");
                    info.Text = L.T("Посмотрите процент в фирменной программе устройства или на его индикаторе. По этому числу BatLook найдёт нужный байт среди записанных данных.\n\n") +
                                L.T("Если не знаете — отметьте «Не знаю», но тогда результат будет менее надёжным.");
                    AddLabel(L.T("Заряд, %:"), 0, 8);
                    pctBox.SetBounds(80, 4, 80, 26);
                    pctUnknown.SetBounds(180, 6, 150, 24);
                    body.Controls.Add(pctBox);
                    body.Controls.Add(pctUnknown);
                    break;
                case 6:
                    title.Text = L.T("Результат");
                    if (families.Count > 0 && candList.Items.Count == 0)
                    {
                        probeBtn.SetBounds(0, 0, 320, 34);
                        probeBtn.Enabled = !probing;
                        body.Controls.Add(probeBtn);
                    }
                    else body.Controls.Add(candList);
                    nextBtn.Text = L.T("Сохранить профиль");
                    nextBtn.Enabled = candList.Items.Count > 0;
                    extraBtn.Text = L.T("Открыть журнал записи"); extraBtn.Visible = logPath.Length > 0;
                    break;
                case 7:
                    title.Text = L.T("Готово");
                    info.Text = L.T("Профиль «") + nameBox.Text.Trim() + L.T("» сохранён. После перезапуска BatLook начнёт показывать заряд этого устройства — ") +
                                L.T("значение появится, когда донгл пришлёт следующее сообщение.\n\n") +
                                L.T("Чтобы устройство заработало у всех пользователей BatLook, отправьте профиль на GitHub.");
                    nextBtn.Text = L.T("Перезапустить BatLook");
                    extraBtn.Text = L.T("Поделиться на GitHub"); extraBtn.Visible = true;
                    backBtn.Enabled = false;
                    break;
            }
        }

        void LoadDevices()
        {
            devList.Fill(DevGroup.Scan());
            SelectTarget();
        }

        void SelectTarget()
        {
            if (target == null) return;
            if (devList.SelectDevice(target.P.Vid, target.P.Pids))
            {
                nameBox.Text = target.P.Name;
                int ti = Array.IndexOf(TypeIds, target.P.Type);
                typeBox.SelectedIndex = ti >= 0 ? ti : TypeIds.Length - 1;
                status.Text = "";
            }
            else status.Text = L.T("Устройство не найдено — вставьте донгл или кабель, включите устройство и нажмите «Обновить список».");
        }

        void GoNext()
        {
            switch (step)
            {
                case 0:
                    sel = devList.Selected != null ? devList.Selected.G : null;
                    if (sel == null) { DarkDialog.Show(this, L.T("Выберите устройство в списке."), "BatLook"); return; }
                    // a device the user removed earlier: bring its known profile back instead of recording again
                    foreach (var rp in Profiles.Load())
                    {
                        if (!Devices.Removed(rp.Id) || rp.Vid != sel.Vid || !rp.Pids.Contains(sel.Pid)) continue;
                        if (DarkDialog.Show(this, L.T("BatLook уже умеет работать с этим устройством («") + rp.Name + L.T("»), но вы его удалили. Вернуть его?\n\nBatLook перезапустится."),
                                            "BatLook", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        {
                            Devices.Restore(rp.Id);
                            Process.Start(Application.ExecutablePath, "--updated");
                            Application.Exit();
                        }
                        return;
                    }
                    if (nameBox.Text.Trim().Length == 0) nameBox.Text = sel.Title;
                    if (rec != null) rec.Stop();
                    rec = new Recorder(sel.Cols);
                    rec.Start();
                    if (rec.Opened == 0)
                    {
                        rec.Stop(); rec = null;
                        DarkDialog.Show(this, L.T("Windows не даёт читать ни один канал этого устройства. Так бывает с обычными мышами и клавиатурами. Выберите другое устройство — обычно это донгл."), "BatLook");
                        return;
                    }
                    step = 1;
                    break;
                case 5:
                    userPct = pctUnknown.Checked ? -1 : (int)pctBox.Value;
                    rec.Stop();
                    RunAnalysis();
                    step = 6;
                    break;
                case 6:
                    if (!SaveProfile()) return;
                    step = 7;
                    break;
                case 7:
                    Process.Start(Application.ExecutablePath, "--updated");
                    Application.Exit();
                    return;
                default:
                    step++;
                    break;
            }
            ShowStep();
        }

        void GoBack()
        {
            if (step == 1)
            {
                if (rec != null) { rec.Stop(); rec = null; }
                step = 0;
            }
            else if (step > 0) step--;
            ShowStep();
        }

        void Extra()
        {
            switch (step)
            {
                case 0: LoadDevices(); break;
                case 2: case 3: case 4: step++; ShowStep(); break;
                case 6: if (logPath.Length > 0) Process.Start("notepad.exe", "\"" + logPath + "\""); break;
                case 7: Share(); break;
            }
        }

        void OnTick()
        {
            if (rec != null && step >= 1 && step <= 5)
            {
                var last = rec.LastData;
                status.Text = L.T("Записано сообщений: ") + rec.Count + (last != null ? L.T("    последнее: ") + Hex(last, 16) : "");
            }
            if (step == 1 && countdown > 0)
            {
                countdown--;
                nextBtn.Text = countdown > 0 ? L.T("Далее (") + (countdown / 4 + 1) + ")" : L.T("Далее");
                if (countdown == 0) nextBtn.Enabled = true;
            }
        }

        static string Hex(byte[] d, int max)
        {
            int n = Math.Min(d.Length, max);
            var sb = new StringBuilder();
            for (int i = 0; i < n; i++) { if (i > 0) sb.Append(' '); sb.Append(d[i].ToString("X2")); }
            if (d.Length > max) sb.Append(" …");
            return sb.ToString();
        }

        static string Slug(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in s.ToLowerInvariant()) sb.Append(ch < 128 && char.IsLetterOrDigit(ch) ? ch : '-');
            string r = Regex.Replace(sb.ToString(), "-+", "-").Trim('-');
            return r.Length == 0 ? "device" : r;
        }

        void RunAnalysis()
        {
            cands = Analyzer.Analyze(rec, userPct);
            logPath = WriteLog();
            candList.Items.Clear();
            foreach (var c in cands) candList.Items.Add(c);
            if (cands.Count > 0) candList.SelectedIndex = 0;

            families = rec.Count == 0 || cands.Count == 0 ? Probe.Families(sel) : new List<Profile>();
            if (rec.Count == 0 && families.Count > 0)
                info.Text = L.T("Устройство само ничего не присылает — оно сообщает заряд только в ответ на запрос. ") +
                            L.T("Для устройств этого производителя есть проверенные запросы, которые только спрашивают заряд и ничего не меняют. Нажмите кнопку ниже — BatLook покажет, что именно отправит, и спросит разрешения.");
            else if (rec.Count == 0)
                info.Text = L.T("За время записи устройство не прислало ни одного сообщения. Скорее всего, оно сообщает заряд только по запросу фирменной программы — ") +
                            L.T("такие устройства BatLook пока не поддерживает.\n\nЖурнал записи сохранён, его можно приложить к заявке на GitHub.");
            else if (cands.Count == 0)
                info.Text = L.T("Сообщения есть (") + rec.Count + L.T("), но значения, похожего на заряд") + (userPct >= 0 ? " " + userPct + "%" : "") +
                            L.T(", в них не нашлось. Проверьте процент или пройдите запись ещё раз — особенно шаги с зарядкой и выключением.") +
                            (families.Count > 0 ? " " + L.T("Ещё можно попробовать проверенные запросы чтения заряда — кнопка ниже.") : "");
            else if (cands[0].MatchesUser)
                info.Text = L.T("Похоже, нашли! Выберите вариант, в котором процент совпадает с настоящим — обычно это первый. ") +
                            L.T("Если в варианте указана зарядка — BatLook будет показывать и её. При первой полной зарядке BatLook сам уточнит шкалу.");
            else if (userPct < 0)
                info.Text = L.T("Ниже — значения, похожие на заряд. Выберите правдоподобный вариант: при первой полной зарядке BatLook сам откалибрует шкалу ") +
                            L.T("(или нажмите «Сейчас заряжено на 100%» в «Устройствах»).");
            else
                info.Text = L.T("Точного совпадения с указанным процентом нет — возможно, процент был указан неточно. Ниже — значения, похожие на заряд. ") +
                            L.T("Выберите правдоподобный вариант: при первой полной зарядке BatLook сам откалибрует шкалу (или нажмите «Сейчас заряжено на 100%» в «Устройствах»).");
        }

        void StartProbe()
        {
            if (probing || sel == null || families.Count == 0) return;
            string msg = L.T("BatLook отправит устройству только эти запросы чтения заряда — по одному, один раз:") + "\n\n" + Probe.Describe(families) + "\n" +
                         L.T("Они взяты из проверенных профилей устройств того же производителя и ничего не меняют в настройках. Отправить?");
            if (DarkDialog.Show(this, msg, "BatLook", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            probing = true;
            probeBtn.Enabled = false;
            status.Text = L.T("Отправляю запросы…");
            var g = sel; var fams = families;
            var t = new Thread(() =>
            {
                List<ProbeHit> hits;
                try { hits = Probe.Run(g, fams); } catch (Exception ex) { Dbg.Log("probe: " + ex.Message); hits = new List<ProbeHit>(); }
                try { BeginInvoke(new Action(() => ProbeDone(hits))); } catch { }
            });
            t.IsBackground = true; t.Start();
        }

        void ProbeDone(List<ProbeHit> hits)
        {
            probing = false;
            status.Text = "";
            candList.Items.Clear();
            foreach (var h in hits) candList.Items.Add(h);
            if (hits.Count > 0)
            {
                candList.SelectedIndex = 0;
                info.Text = hits[0].Offline
                    ? L.T("Устройство ответило, но сейчас оно выключено. Включите его и нажмите «Назад» → «Далее», чтобы проверить ещё раз, или сохраните профиль.")
                    : L.T("Устройство ответило! Сверьте процент с фирменной программой и сохраните профиль.");
            }
            else
                info.Text = L.T("Ни один проверенный запрос не подошёл — значит, у этой модели свой протокол. Журнал сохранён: приложите его к заявке на GitHub, и поддержку можно будет добавить.");
            families = hits.Count > 0 ? families : new List<Profile>();
            ShowStep();
        }

        string WriteLog()
        {
            try
            {
                string dir = Path.Combine(Settings.DataDir, "wizard");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, Slug(nameBox.Text) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");
                var sb = new StringBuilder();
                sb.AppendLine("BatLook " + Updater.Current + L.T(" — журнал мастера, ") + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine(L.T("Устройство: ") + nameBox.Text + "   " + sel.Vid.ToString("X4") + ":" + sel.Pid.ToString("X4"));
                sb.AppendLine(L.T("Заряд со слов пользователя: ") + (userPct >= 0 ? userPct + "%" : L.T("неизвестно")));
                sb.AppendLine(L.T("Фазы: 1 тишина, 2 на зарядке, 3 без зарядки, 4 выкл/вкл, 5 ввод процента"));
                sb.AppendLine();
                for (int i = 0; i < rec.Srcs.Count; i++)
                {
                    var s = rec.Srcs[i];
                    sb.AppendLine(L.T("канал ") + i + ": page " + s.UsagePage.ToString("X4") + " usage " + s.Usage.ToString("X4") + " in " + s.InLen + "  " + s.Iface);
                }
                sb.AppendLine();
                foreach (var r in rec.Snapshot())
                    sb.AppendLine(r.T.ToString("HH:mm:ss.fff") + L.T("  фаза ") + r.Phase + L.T("  канал ") + r.Src + "  " + Hex(r.D, 64));
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
                return path;
            }
            catch (Exception ex) { Dbg.Log("wizard log: " + ex.Message); return ""; }
        }

        ProbeHit probeHit;

        bool SaveProfile()
        {
            probeHit = candList.SelectedItem as ProbeHit;
            if (probeHit != null) return SaveRequestProfile(probeHit);
            chosen = candList.SelectedItem as Candidate;
            if (chosen == null && cands.Count > 0) chosen = cands[0];
            if (chosen == null) return false;

            string name = nameBox.Text.Trim();
            if (name.Length == 0) name = sel.Title;
            savedId = target != null ? target.P.Id : Slug(name);
            var c = chosen;
            var sb = new StringBuilder();
            sb.AppendLine("[" + savedId + "]");
            sb.AppendLine("name = " + name);
            sb.AppendLine("type = " + TypeIds[Math.Max(0, typeBox.SelectedIndex)]);
            sb.AppendLine("protocol = push");
            sb.AppendLine("vid = " + sel.Vid.ToString("X4"));
            sb.AppendLine("pid = " + sel.Pid.ToString("X4"));
            sb.AppendLine("usage_page = " + c.Src.UsagePage.ToString("X4"));
            sb.AppendLine("input_len = " + c.Src.InLen);
            if (c.Src.Iface.Length > 0) sb.AppendLine("interface = " + c.Src.Iface);
            sb.AppendLine("match = " + string.Join(" ", Array.ConvertAll(c.Match, v => v < 0 ? "??" : v.ToString("X2"))));
            sb.AppendLine("percent_byte = " + c.PctByte);
            if (c.Top > 100) sb.AppendLine("max_value = 255");
            sb.AppendLine("calibrate = auto");
            if (c.ChgByte >= 0)
            {
                sb.AppendLine("charging_byte = " + c.ChgByte);
                sb.AppendLine("charging_mask = " + c.ChgMask.ToString("X2"));
            }
            savedIni = sb.ToString();

            try { Profiles.SaveUser(savedId, savedIni); }
            catch (Exception ex)
            {
                DarkDialog.Show(this, L.T("Не удалось сохранить профиль: ") + ex.Message, "BatLook");
                return false;
            }
            Dbg.Log("wizard saved profile:\r\n" + savedIni);
            ForgetOldSetup();
            return true;
        }

        // copy of the verified family profile for this exact device
        bool SaveRequestProfile(ProbeHit h)
        {
            string name = nameBox.Text.Trim();
            if (name.Length == 0) name = sel.Title;
            savedId = target != null ? target.P.Id : Slug(name);
            var sb = new StringBuilder();
            sb.AppendLine("[" + savedId + "]");
            sb.AppendLine("name = " + name);
            sb.AppendLine("type = " + TypeIds[Math.Max(0, typeBox.SelectedIndex)]);
            sb.AppendLine("vid = " + sel.Vid.ToString("X4"));
            sb.AppendLine("pid = " + sel.Pid.ToString("X4"));
            foreach (var line in h.Fam.Lines)
            {
                string key = line.Split('=')[0].Trim().ToLowerInvariant();
                if (key == "name" || key == "type" || key == "vid" || key == "pid") continue;
                sb.AppendLine(line);
            }
            sb.AppendLine("; queries from [" + h.Fam.Id + "], checked by the wizard");
            savedIni = sb.ToString();
            try { Profiles.SaveUser(savedId, savedIni); }
            catch (Exception ex)
            {
                DarkDialog.Show(this, L.T("Не удалось сохранить профиль: ") + ex.Message, "BatLook");
                return false;
            }
            Dbg.Log("wizard saved request profile:\r\n" + savedIni);
            ForgetOldSetup();
            return true;
        }

        // the device was set up again: its old calibration, stuck-level estimate and hidden warnings no longer apply
        void ForgetOldSetup()
        {
            if (target == null) return;
            Calibration.Reset(target);
            Estimate.Reset(target);
            Settings.Set("dev." + target.P.Id + ".ignore_issues", "");
            lock (target.Issues) target.Issues.Clear();
            Dbg.Log("wizard: " + target.P.Id + " set up again from scratch");
        }

        void Share()
        {
            var sb = new StringBuilder();
            sb.Append(L.T("**Устройство:** ")).Append(nameBox.Text.Trim()).Append("\n");
            sb.Append("**USB:** ").Append(sel.Vid.ToString("X4")).Append(":").Append(sel.Pid.ToString("X4")).Append("\n");
            sb.Append(L.T("**Заряд при записи:** ")).Append(userPct >= 0 ? userPct + "%" : L.T("неизвестно")).Append("\n\n");
            sb.Append("```ini\n").Append(savedIni.Replace("\r", "")).Append("```\n\n");
            if (probeHit != null)
            {
                sb.Append(L.T("Ответы на проверенные запросы:")).Append("\n```\n");
                foreach (var line in probeHit.Samples) sb.Append(line).Append("\n");
                sb.Append("```\n\n");
            }
            sb.Append(L.T("Примеры сообщений (фаза: 1 тишина, 2 зарядка, 3 без зарядки, 4 выкл/вкл):\n```\n"));
            int n = 0;
            foreach (var r in rec.Snapshot())
            {
                if (chosen == null || r.Src != chosen.SrcIndex || r.D.Length != chosen.Len) continue;
                sb.Append(L.T("фаза ")).Append(r.Phase).Append(":  ").Append(Hex(r.D, 32)).Append("\n");
                if (++n >= 20) break;
            }
            sb.Append(L.T("```\n\n_Создано мастером BatLook ")).Append(Updater.Current).Append("_\n");
            string url = "https://github.com/vladmonster2002-eng/batlook/issues/new?title=" +
                         Uri.EscapeDataString(L.T("Профиль устройства: ") + nameBox.Text.Trim()) + "&body=" + Uri.EscapeDataString(sb.ToString());
            try { Process.Start(url); } catch (Exception ex) { DarkDialog.Show(this, ex.Message, "BatLook"); }
        }
    }
}
