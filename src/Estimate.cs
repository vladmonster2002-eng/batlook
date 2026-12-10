// BatLook — estimated level for devices whose battery gauge gets stuck at 100%.
//
// Some inexpensive mice (e.g. Attack Shark X11) keep reporting 100% for days after a full charge,
// even in their own vendor app. When a device has reported 100% without charging for 8 hours of use,
// BatLook shows an estimate instead: 100% minus (drain rate × hours of use since then), marked "≈".
// The drain rate comes from the device's own history (or a typical value for its type).
// As soon as the device reports anything other than 100%, or starts charging, the real value is used again.

using System;
using System.Collections.Generic;

namespace BatLook
{
    static class Estimate
    {
        const double StartAfterHours = 8;

        class State { public DateTime LastTick; public double Minutes; public double Rate; public DateTime Saved; }
        static readonly Dictionary<string, State> states = new Dictionary<string, State>();

        public static bool Enabled { get { return Settings.GetBool("estimate_stuck", true); } }

        static string Key(DeviceState d, string k) { return "dev." + d.P.Id + ".stuck_" + k; }

        // called with every level the device reports; returns the level to show
        public static int Adjust(DeviceState d, int reported)
        {
            if (!Enabled || d.Charging || reported < 100 || Vendors.IsBuiltIn(d.P.Protocol) || d.P.Protocol == "bluetooth")
            {
                Reset(d);
                return reported;
            }
            State st;
            lock (states)
            {
                if (!states.TryGetValue(d.P.Id, out st))
                {
                    st = new State();
                    double m; double.TryParse(Settings.Get(Key(d, "minutes"), "0"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out m);
                    double r; double.TryParse(Settings.Get(Key(d, "rate"), "0"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r);
                    st.Minutes = m; st.Rate = r; st.LastTick = DateTime.Now; st.Saved = DateTime.Now;
                    states[d.P.Id] = st;
                    if (st.Rate <= 0) { st.Rate = LearnRate(d); Save(d, st); }
                }
                // count only time when the device is on and talking (gaps over 5 minutes = switched off / asleep)
                double gap = (DateTime.Now - st.LastTick).TotalMinutes;
                if (gap > 0 && gap <= 5) st.Minutes += gap;
                st.LastTick = DateTime.Now;
                if ((DateTime.Now - st.Saved).TotalMinutes >= 10) Save(d, st);
            }
            double hours = st.Minutes / 60.0;
            if (hours < StartAfterHours) { d.Estimated = false; return reported; }
            if (!d.Estimated) Dbg.Log("estimate: " + d.P.Id + " reports 100% for " + hours.ToString("0.0") + " h of use, rate " + st.Rate.ToString("0.00") + " %/h");
            d.Estimated = true;
            return Math.Max(1, Math.Min(99, (int)Math.Round(100 - st.Rate * hours)));
        }

        static void Save(DeviceState d, State st)
        {
            st.Saved = DateTime.Now;
            Settings.Set(Key(d, "minutes"), st.Minutes.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            Settings.Set(Key(d, "rate"), st.Rate.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture));
        }

        public static void Reset(DeviceState d)
        {
            bool had;
            lock (states) { had = states.Remove(d.P.Id); }
            if (had || Settings.Get(Key(d, "minutes"), "") != "")
            {
                Settings.Set(Key(d, "minutes"), "");
                Settings.Set(Key(d, "rate"), "");
            }
            if (d.Estimated) { Dbg.Log("estimate: " + d.P.Id + " reports real values again"); Health.Clear(d.P.Id); }
            d.Estimated = false;
        }

        // %/hour from the history while the level was really falling (stuck 100% stretches don't count)
        static double LearnRate(DeviceState d)
        {
            try
            {
                List<HistPoint> pts;
                if (History.Load(new Dictionary<string, string>()).TryGetValue(d.P.Id, out pts))
                {
                    pts = History.RemoveSpikes(pts);
                    double drop = 0, hours = 0;
                    for (int i = 1; i < pts.Count; i++)
                    {
                        var a = pts[i - 1]; var b = pts[i];
                        double dh = (b.T - a.T).TotalHours;
                        if (a.Charging || b.Charging || dh <= 0 || dh > 0.5 || b.Pct > a.Pct || a.Pct >= 99) continue;
                        drop += a.Pct - b.Pct; hours += dh;
                    }
                    if (hours >= 2 && drop > 0)
                    {
                        double r = drop / hours;
                        if (r >= 0.1 && r <= 20) return r;
                    }
                }
            }
            catch (Exception ex) { Dbg.Log("estimate rate: " + ex.Message); }
            switch (d.P.Type)
            {
                case "headset": return 4.0;
                case "keyboard": return 0.5;
                case "mouse": return 1.0;
                default: return 1.5;
            }
        }
    }
}
