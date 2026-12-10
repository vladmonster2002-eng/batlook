// BatLook — self-check: notices when a device's readings don't make physical sense.
// Every minute it looks at each device's recent levels and flags problems such as
// "the level rises although BatLook doesn't see charging". A flagged device gets a warning
// badge on its tile; with the user's consent a diagnostic report goes to the receiver
// (at most once per device and problem per week).

using System;
using System.Collections.Generic;
using System.Threading;

namespace BatLook
{
    static class Health
    {
        public const string RiseWithoutCharging = "rise_without_charging";
        public const string FallsWhileCharging = "falls_while_charging";
        public const string Jumpy = "jumpy";
        public const string Stuck = "stuck";
        public const string VendorApp = "vendor_app:";   // + the app's name, e.g. "vendor_app:Razer Synapse"

        struct Point { public DateTime T; public int Pct; public bool Chg; }

        class Track
        {
            public readonly List<Point> Points = new List<Point>();
            public int LastPct = -1;
            public DateTime LastChange = DateTime.Now, Since = DateTime.Now;
            public DateTime SilentSince = DateTime.MinValue;
        }

        static readonly Dictionary<string, Track> tracks = new Dictionary<string, Track>();
        static bool started;

        public static bool IsVendorApp(string issue) { return issue.StartsWith(VendorApp); }

        public static string Describe(string issue)
        {
            if (IsVendorApp(issue))
                return L.T("Устройство молчит, а запущена программа «") + issue.Substring(VendorApp.Length) +
                       L.T("». Она может занимать устройство: закройте её (и в трее тоже) или уберите из автозапуска, если BatLook не видит заряд");
            switch (issue)
            {
                case RiseWithoutCharging: return L.T("Заряд растёт, но BatLook не видит зарядку");
                case FallsWhileCharging: return L.T("Заряд падает, хотя устройство вроде бы заряжается");
                case Jumpy: return L.T("Процент скачет на десятки процентов");
                case Stuck: return L.T("Устройство долго сообщает один и тот же процент — похоже, его датчик заряда «застрял»");
                default: return issue;
            }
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
            Thread.Sleep(60000);
            while (true)
            {
                try { Check(); } catch (Exception ex) { Dbg.Log("health: " + ex.Message); }
                Thread.Sleep(60000);
            }
        }

        // forget the recent readings (e.g. when an estimate is replaced by real values again)
        public static void Clear(string id)
        {
            lock (tracks) tracks.Remove(id);
        }

        public static void Dismiss(DeviceState d)
        {
            string ign = Settings.Get("dev." + d.P.Id + ".ignore_issues", "");
            lock (d.Issues)
            {
                foreach (var i in d.Issues) if (!("," + ign + ",").Contains("," + i + ",")) ign = ign.Length == 0 ? i : ign + "," + i;
                d.Issues.Clear();
            }
            Settings.Set("dev." + d.P.Id + ".ignore_issues", ign);
            Devices.Notify();
        }

        // vendor-app warnings come and go by themselves: they vanish once the device answers or the app is closed
        static void UpdateVendorIssues(DeviceState d, List<string> apps)
        {
            string ign = "," + Settings.Get("dev." + d.P.Id + ".ignore_issues", "") + ",";
            bool changed = false;
            lock (d.Issues)
            {
                changed |= d.Issues.RemoveAll(i => IsVendorApp(i) && !apps.Contains(i)) > 0;
                foreach (var a in apps)
                    if (!ign.Contains("," + a + ",") && !d.Issues.Contains(a)) { d.Issues.Add(a); changed = true; Dbg.Log("health: " + d.P.Id + " " + a); }
            }
            if (changed) Devices.Notify();
        }

        static void Check()
        {
            List<DeviceState> all;
            lock (Devices.All) all = new List<DeviceState>(Devices.All);
            DateTime now = DateTime.Now;
            HashSet<string> running = null;
            foreach (var d in all)
            {
                Track tr;
                lock (tracks) if (!tracks.TryGetValue(d.P.Id, out tr)) tracks[d.P.Id] = tr = new Track();

                // a connected device that gives no level (or stopped giving it) while its maker's app runs
                bool silent = d.Connected && (d.Percent < 0 || Devices.IsStale(d)) && d.P.Protocol != "bluetooth";
                if (!silent) tr.SilentSince = DateTime.MinValue;
                else if (tr.SilentSince == DateTime.MinValue) tr.SilentSince = now;
                var apps = new List<string>();
                if (silent && (now - tr.SilentSince).TotalMinutes >= 3)
                {
                    if (running == null) running = VendorApps.Running();
                    foreach (var a in VendorApps.For(d.P.Vid, running)) apps.Add(VendorApp + a);
                }
                UpdateVendorIssues(d, apps);

                if (!d.Connected || d.Percent < 0 || (now - d.LastUpdate).TotalMinutes > 10)
                {
                    tr.Points.Clear(); tr.LastPct = -1; tr.Since = now; tr.LastChange = now;
                    continue;
                }
                tr.Points.Add(new Point { T = now, Pct = d.Percent, Chg = d.Charging });
                tr.Points.RemoveAll(x => (now - x.T).TotalHours > 6);
                if (d.Percent != tr.LastPct || d.Charging) { tr.LastPct = d.Percent; tr.LastChange = now; }

                var found = new List<string>();
                var pts = tr.Points;
                bool justUnplugged = (now - d.UnplugAt).TotalMinutes < 15;   // readings settle after unplugging
                int jumps = 0;
                for (int i = 0; i < pts.Count; i++)
                {
                    if (i > 0 && (pts[i].T - pts[i - 1].T).TotalMinutes <= 3 && Math.Abs(pts[i].Pct - pts[i - 1].Pct) >= 25
                        && pts[i].Chg == pts[i - 1].Chg) jumps++;
                    bool allOff = !pts[i].Chg, allOn = pts[i].Chg;
                    for (int j = i + 1; j < pts.Count; j++)
                    {
                        allOff &= !pts[j].Chg; allOn &= pts[j].Chg;
                        double mins = (pts[j].T - pts[i].T).TotalMinutes;
                        if (allOff && mins <= 45 && pts[j].Pct - pts[i].Pct >= 10 && !justUnplugged && !found.Contains(RiseWithoutCharging))
                            found.Add(RiseWithoutCharging);
                        if (allOn && mins <= 60 && pts[i].Pct - pts[j].Pct >= 8 && !found.Contains(FallsWhileCharging))
                            found.Add(FallsWhileCharging);
                        if (!allOff && !allOn) break;
                    }
                }
                if (jumps >= 3) found.Add(Jumpy);
                if (d.Estimated || (d.P.Protocol != "bluetooth" && !d.Charging && (now - tr.LastChange).TotalHours >= 48 && (now - tr.Since).TotalHours >= 48))
                    found.Add(Stuck);

                string ign = "," + Settings.Get("dev." + d.P.Id + ".ignore_issues", "") + ",";
                foreach (var issue in found)
                {
                    if (ign.Contains("," + issue + ",")) continue;
                    bool isNew;
                    lock (d.Issues) { isNew = !d.Issues.Contains(issue); if (isNew) d.Issues.Add(issue); }
                    if (!isNew) continue;
                    Dbg.Log("health: " + d.P.Id + " " + issue);
                    Devices.Notify();
                    string key = "dev." + d.P.Id + ".diag_" + issue;
                    DateTime last;
                    if (Telemetry.Enabled && (!DateTime.TryParse(Settings.Get(key, ""), out last) || (now - last).TotalDays >= 7))
                    {
                        Settings.Set(key, now.ToString("o"));
                        Telemetry.SendDiagnostic(d, "auto:" + issue, null, -1);
                    }
                }
            }
        }
    }
}
