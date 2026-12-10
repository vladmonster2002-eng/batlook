// BatLook — anonymous reports to the BatLook receiver (only with the user's consent).
//
//   inventory  — once a week: which HID devices are plugged in and which profile/driver BatLook used
//   diagnostic — when the self-check notices a problem, or the user says the level is wrong
//   feedback   — the user's answer to "is the level correct?"
//
// Never sent: user name, machine name, IP (the receiver doesn't store it), files, device names
// the user typed in. Sent: USB ids, product names from the devices, profile data, short raw messages.
//
// Also refreshes devices.ini from GitHub once a day, so new device profiles arrive without an update.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace BatLook
{
    // tiny JSON writer (.NET Framework 4 has no built-in one without extra references)
    class Json
    {
        readonly StringBuilder sb = new StringBuilder();
        readonly Stack<bool> first = new Stack<bool>();

        public static string Q(string s)
        {
            if (s == null) return "null";
            var b = new StringBuilder("\"");
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': b.Append("\\\""); break;
                    case '\\': b.Append("\\\\"); break;
                    case '\n': b.Append("\\n"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\t': b.Append("\\t"); break;
                    default:
                        if (c < 0x20) b.Append("\\u").Append(((int)c).ToString("x4"));
                        else b.Append(c);
                        break;
                }
            }
            return b.Append('"').ToString();
        }

        void Sep() { if (first.Count > 0) { if (!first.Peek()) sb.Append(','); first.Pop(); first.Push(false); } }
        void Key(string k) { Sep(); if (k != null) sb.Append(Q(k)).Append(':'); }

        public Json Begin(string key = null) { Key(key); sb.Append('{'); first.Push(true); return this; }
        public Json End() { sb.Append('}'); first.Pop(); return this; }
        public Json BeginArr(string key = null) { Key(key); sb.Append('['); first.Push(true); return this; }
        public Json EndArr() { sb.Append(']'); first.Pop(); return this; }
        public Json Str(string key, string v) { Key(key); sb.Append(Q(v)); return this; }
        public Json Num(string key, long v) { Key(key); sb.Append(v); return this; }
        public Json Bool(string key, bool v) { Key(key); sb.Append(v ? "true" : "false"); return this; }
        public Json Strs(string key, IEnumerable<string> list)
        {
            BeginArr(key);
            foreach (var s in list) Str(null, s);
            return EndArr();
        }
        public override string ToString() { return sb.ToString(); }
    }

    static class Telemetry
    {
        const string Url = "https://batlook.vlad-monster2002.workers.dev/v1/report";
        static bool started;

        // "" = not asked yet, "1" = allowed, "0" = declined
        public static bool Enabled { get { return Settings.Get("share", "") == "1"; } }
        public static bool Asked { get { return Settings.Get("share", "") != ""; } }

        public static void SetEnabled(bool on)
        {
            Settings.Set("share", on ? "1" : "0");
            if (on) Settings.Set("share_inventory_last", "");   // send the first inventory soon
        }

        public static void Ask(IWin32Window owner)
        {
            if (Asked) return;
            var a = DarkDialog.Ask(owner,
                L.T("Помочь BatLook поддерживать больше устройств?\n\nBatLook будет анонимно отправлять модели подключённых устройств и короткие записи их сообщений о заряде, когда что-то работает неправильно. ") +
                L.T("Это помогает исправлять поддержку моделей для всех пользователей.\n\nНе отправляются: имя пользователя и компьютера, файлы, названия, которые вы дали устройствам. Изменить можно в Настройках."),
                "BatLook", MessageBoxIcon.Question, new[] { L.T("Да, помогать"), L.T("Нет") }, new[] { DialogResult.Yes, DialogResult.No });
            SetEnabled(a == DialogResult.Yes);
        }

        public static void Start()
        {
            if (started) return;
            started = true;
            var t = new Thread(Loop) { IsBackground = true };
            t.Start();
        }

        static void Loop()
        {
            Thread.Sleep(5 * 60000);
            while (true)
            {
                try { RefreshProfiles(); } catch (Exception ex) { Dbg.Log("profiles refresh: " + ex.Message); }
                try
                {
                    DateTime last;
                    if (Enabled && (!DateTime.TryParse(Settings.Get("share_inventory_last", ""), out last) || (DateTime.Now - last).TotalDays >= 7))
                        if (Post(Inventory())) Settings.Set("share_inventory_last", DateTime.Now.ToString("o"));
                }
                catch (Exception ex) { Dbg.Log("inventory: " + ex.Message); }
                Thread.Sleep(3 * 3600000);
            }
        }

        // ---- devices.ini refresh (daily; the new profiles apply at the next start)
        static void RefreshProfiles()
        {
            DateTime last;
            if (DateTime.TryParse(Settings.Get("profiles_refresh_last", ""), out last) && (DateTime.Now - last).TotalHours < 24) return;
            string fresh = Encoding.UTF8.GetString(Updater.Fetch("devices.ini")).TrimStart('﻿');
            Settings.Set("profiles_refresh_last", DateTime.Now.ToString("o"));
            if (fresh.IndexOf("protocol", StringComparison.OrdinalIgnoreCase) < 0) return;   // not a profile file
            string path = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "devices.ini");
            string cur = File.Exists(path) ? File.ReadAllText(path).TrimStart('﻿') : "";
            if (Norm(cur) == Norm(fresh)) return;
            File.WriteAllText(path, fresh, new UTF8Encoding(false));
            Dbg.Log("devices.ini refreshed from GitHub; applies at the next start");
        }

        static string Norm(string s) { return s.Replace("\r\n", "\n").Trim(); }

        // ---- sending
        public static bool Post(string json)
        {
            try
            {
                using (var wc = Updater.Client())
                {
                    wc.Headers[HttpRequestHeader.ContentType] = "application/json; charset=utf-8";
                    wc.Encoding = Encoding.UTF8;
                    wc.UploadString(Url, "POST", json);
                }
                return true;
            }
            catch (Exception ex) { Dbg.Log("report not sent: " + ex.Message); return false; }
        }

        public static void PostAsync(string json, Action<bool> done)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool ok = Post(json);
                if (done != null) try { done(ok); } catch { }
            });
        }

        static Json Head(string kind)
        {
            return new Json().Begin().Str("kind", kind).Str("app", Updater.Current)
                .Str("os", Environment.OSVersion.Version.ToString()).Str("lang", L.Code);
        }

        static void State(Json j, DeviceState d)
        {
            var pids = new List<string>();
            lock (d.P.Pids) foreach (var x in d.P.Pids) pids.Add(x.ToString("X4"));
            j.Begin("state")
                .Str("id", d.P.Id).Str("protocol", d.P.Protocol).Str("source", d.P.Source).Str("type", d.P.Type)
                .Str("vid", d.P.Vid != 0 ? d.P.Vid.ToString("X4") : "").Strs("pids", pids)
                .Num("percent", d.Percent).Num("raw", d.Raw).Bool("charging", d.Charging).Bool("connected", d.Connected).Bool("estimated", d.Estimated)
                .Num("calibrated_max", d.P.CalibratedMax);
            lock (d.Issues) j.Strs("issues", new List<string>(d.Issues));
            j.End();
        }

        // ---- inventory: plugged-in HID devices (without microphones, lighting etc.) and BatLook's devices
        public static string Inventory()
        {
            var j = Head("inventory");
            j.BeginArr("hid");
            int skipped = 0;
            foreach (var g in DevGroup.Scan())
            {
                if (DeviceSort.IsNoise(g)) { skipped++; continue; }
                j.Begin().Str("usb", g.Vid.ToString("X4") + ":" + g.Pid.ToString("X4"))
                    .Str("product", g.Product).Str("manufacturer", g.Manufacturer).Bool("known", g.Known)
                    .Str("guess", DeviceSort.GuessType(g));
                var ch = new List<string>();
                foreach (var c in g.Cols) ch.Add(c.UsagePage.ToString("X4") + "/" + c.Usage.ToString("X4") + " in" + c.InLen + " out" + c.OutLen + " feat" + c.FeatLen + " " + c.Iface);
                j.Strs("channels", ch).End();
            }
            j.EndArr().Num("skipped", skipped);
            j.BeginArr("devices");
            List<DeviceState> all;
            lock (Devices.All) all = new List<DeviceState>(Devices.All);
            foreach (var d in all) { j.Begin(); State(j, d); j.End(); }
            j.EndArr();
            return j.End().ToString();
        }

        // ---- diagnostic: one device, with its profile and the last raw messages
        public static string Diagnostic(DeviceState d, string reason, bool? correct, int realPct)
        {
            var j = Head(correct.HasValue ? "feedback" : "diagnostic");
            j.Str("reason", reason).Str("device", d.P.Id);
            if (d.P.Vid != 0 && d.P.Pids.Count > 0) j.Str("usb", d.P.Vid.ToString("X4") + ":" + d.P.Pids[0].ToString("X4"));
            if (correct.HasValue) j.Bool("correct", correct.Value);
            if (realPct >= 0) j.Num("real_percent", realPct);
            State(j, d);
            j.Strs("profile", d.P.Lines);
            lock (d.RawLog) j.Strs("raw", new List<string>(d.RawLog));
            return j.End().ToString();
        }

        public static void SendDiagnostic(DeviceState d, string reason, bool? correct, int realPct)
        {
            PostAsync(Diagnostic(d, reason, correct, realPct), null);
        }
    }
}
