// BatLook — battery history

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
    // Battery history: history.csv in %APPDATA%\BatLook, one line per device every 5 minutes
    // (and right away when charging starts/stops). Shown as a chart on the history page of the main window.
    // ---------------------------------------------------------------------------------------------
    class HistPoint
    {
        public DateTime T;
        public int Pct;
        public bool Charging;
    }

    static class History
    {
        static readonly object lk = new object();
        static readonly Dictionary<string, bool> lastCharging = new Dictionary<string, bool>();
        public static string FilePath { get { return Path.Combine(Settings.DataDir, "history.csv"); } }

        public static void Record(bool onlyChanges)
        {
            List<DeviceState> all;
            lock (Devices.All) all = new List<DeviceState>(Devices.All);
            var sb = new StringBuilder();
            foreach (var d in all)
            {
                if (!d.Connected || d.Percent < 0) continue;
                bool prev;
                bool changed = !lastCharging.TryGetValue(d.P.Id, out prev) || prev != d.Charging;
                lastCharging[d.P.Id] = d.Charging;
                if (onlyChanges && !changed) continue;
                sb.Append(DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss")).Append(';').Append(d.P.Id).Append(';')
                  .Append(d.P.Name.Replace(";", ",")).Append(';').Append(d.Percent).Append(';').Append(d.Charging ? 1 : 0).Append("\r\n");
            }
            if (sb.Length == 0) return;
            lock (lk)
            {
                try
                {
                    Directory.CreateDirectory(Settings.DataDir);
                    File.AppendAllText(FilePath, sb.ToString());
                    var fi = new FileInfo(FilePath);
                    if (fi.Length > 5 * 1024 * 1024)
                    {
                        var lines = File.ReadAllLines(FilePath);
                        int keep = lines.Length * 6 / 10;
                        var tail = new string[keep];
                        Array.Copy(lines, lines.Length - keep, tail, 0, keep);
                        File.WriteAllLines(FilePath, tail);
                    }
                }
                catch (Exception ex) { Dbg.Log("history: " + ex.Message); }
            }
        }

        // removes a device's lines (when its profile is deleted)
        public static void Forget(string id)
        {
            lock (lk)
            {
                try
                {
                    if (!File.Exists(FilePath)) return;
                    var keep = new List<string>();
                    foreach (var line in File.ReadAllLines(FilePath))
                    {
                        var p = line.Split(';');
                        if (p.Length > 1 && p[1] == id) continue;
                        keep.Add(line);
                    }
                    File.WriteAllLines(FilePath, keep.ToArray());
                }
                catch (Exception ex) { Dbg.Log("history forget: " + ex.Message); }
            }
        }

        // a lone point that jumps up while not charging (e.g. the "100%" right after unplugging) is noise
        public static List<HistPoint> RemoveSpikes(List<HistPoint> pts)
        {
            var res = new List<HistPoint>();
            for (int i = 0; i < pts.Count; i++)
            {
                var c = pts[i];
                if (!c.Charging && i > 0)
                {
                    var a = pts[i - 1];
                    bool nearPrev = (c.T - a.T).TotalMinutes <= 30;
                    bool upFromPrev = nearPrev && c.Pct > a.Pct + 8;
                    bool downAfter = i + 1 >= pts.Count || (pts[i + 1].T - c.T).TotalMinutes > 30 || pts[i + 1].Pct < c.Pct - 8;
                    if (upFromPrev && (a.Charging || downAfter)) continue;
                }
                res.Add(c);
            }
            return res;
        }


        // Drain rate in %/hour of USE since the last charge (the method of HaloBattery, MIT):
        // only time while the device is on and on battery counts (a gap between records adds at most 10 minutes),
        // the series restarts after charging or a rise of 3+ points, and the rate is a least-squares line.
        // No answer (-1) until there are 30 minutes of use and a drop of 3+ points.
        public static double UseRate(List<HistPoint> pts)
        {
            if (pts == null || pts.Count < 3) return -1;
            var t = new List<double>(); var v = new List<double>();
            double used = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                var p = pts[i];
                if (p.Charging) { t.Clear(); v.Clear(); used = 0; continue; }
                if (t.Count > 0)
                {
                    var prev = pts[i - 1];
                    if (p.Pct >= v[v.Count - 1] + 3) { t.Clear(); v.Clear(); used = 0; }
                    else used += Math.Min(600, Math.Max(0, (p.T - prev.T).TotalSeconds));
                }
                t.Add(used); v.Add(p.Pct);
            }
            if (t.Count < 3 || used < 1800 || v[0] - v[v.Count - 1] < 3) return -1;
            double mt = 0, mv = 0;
            for (int i = 0; i < t.Count; i++) { mt += t[i]; mv += v[i]; }
            mt /= t.Count; mv /= t.Count;
            double num = 0, den = 0;
            for (int i = 0; i < t.Count; i++) { num += (t[i] - mt) * (v[i] - mv); den += (t[i] - mt) * (t[i] - mt); }
            if (den <= 0) return -1;
            double perSecond = -num / den;
            return perSecond > 0 ? perSecond * 3600 : -1;
        }

        public static string FormatHours(double h)
        {
            if (h < 1) return (int)Math.Round(h * 60) + L.T(" мин");
            if (h < 48) return Math.Round(h, 1).ToString("0.#") + L.T(" ч");
            return Math.Round(h / 24, 1).ToString("0.#") + L.T(" дн");
        }

        // id -> name, and points for every device
        public static Dictionary<string, List<HistPoint>> Load(Dictionary<string, string> names)
        {
            var res = new Dictionary<string, List<HistPoint>>();
            string[] lines;
            lock (lk)
            {
                try { lines = File.Exists(FilePath) ? File.ReadAllLines(FilePath) : new string[0]; }
                catch { lines = new string[0]; }
            }
            foreach (var line in lines)
            {
                var p = line.Split(';');
                if (p.Length < 5) continue;
                DateTime t;
                int pct;
                if (!DateTime.TryParseExact(p[0], "yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture,
                                            System.Globalization.DateTimeStyles.None, out t)) continue;
                if (!int.TryParse(p[3], out pct)) continue;
                List<HistPoint> list;
                if (!res.TryGetValue(p[1], out list)) { list = new List<HistPoint>(); res[p[1]] = list; }
                list.Add(new HistPoint { T = t, Pct = pct, Charging = p[4] == "1" });
                names[p[1]] = p[2];
            }
            return res;
        }
    }
}
