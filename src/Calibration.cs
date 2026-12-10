// BatLook — adaptive calibration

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
    // Adaptive calibration. A full charge tells us which raw value really means 100%:
    //  - the device says "full" (profile key full_values), or
    //  - while charging the raw value rose and then stayed flat for 30 minutes.
    // Profiles with calibrate = auto (made by the wizard) adopt that value automatically;
    // any device can also be calibrated by hand in "Devices…" ("fully charged now").
    // ---------------------------------------------------------------------------------------------
    static class Calibration
    {
        const double PlateauMinutes = 30;

        public static void Observe(DeviceState d)
        {
            var p = d.P;
            if (p.Protocol == "bluetooth" || Vendors.IsBuiltIn(p.Protocol)) return;
            lock (d)
            {
                if (!d.Charging)
                {
                    d.SessionMax = -1; d.SessionStartRaw = -1; d.FullHandled = false; d.ReportedFull = false;
                    return;
                }
                if (d.Raw < 0) return;
                DateTime now = DateTime.Now;
                if (d.SessionMax < 0) { d.SessionMax = d.SessionStartRaw = d.Raw; d.SessionStart = d.PlateauSince = now; }
                else if (d.Raw > d.SessionMax) { d.SessionMax = d.Raw; d.PlateauSince = now; }
                if (d.FullHandled) return;

                bool plateau = (now - d.PlateauSince).TotalMinutes >= PlateauMinutes && d.SessionMax >= d.SessionStartRaw + 5;
                if (!d.ReportedFull && !plateau) return;
                d.FullHandled = true;

                int target = d.SessionMax;
                int current = p.CalibratedMax > 0 ? p.CalibratedMax : p.MaxValue;
                Dbg.Log(p.Id + ": full charge detected (" + (d.ReportedFull ? "device says full" : "plateau") + "), raw " + target + ", 100% is now raw " + current);
                if (!p.AutoCalibrate || target <= 0 || target == current) return;
                if (target < current / 2) return;   // implausible, ignore
                Set(d, target, true);
            }
        }

        // between reports: plateau detection needs time to pass
        public static void Tick()
        {
            List<DeviceState> all;
            lock (Devices.All) all = new List<DeviceState>(Devices.All);
            foreach (var d in all) if (d.Connected) Observe(d);
        }

        public static void Set(DeviceState d, int rawFull, bool auto)
        {
            if (rawFull <= 0) return;
            d.P.CalibratedMax = rawFull;
            Settings.Set("dev." + d.P.Id + ".raw_full", rawFull.ToString());
            if (d.Raw >= 0) d.Percent = Math.Min(100, (int)Math.Round(d.Raw * 100.0 / rawFull));
            if (auto) d.CalibratedNotice = true;
            Dbg.Log(d.P.Id + ": calibrated, 100% = raw " + rawFull + (auto ? " (automatic)" : " (by the user)"));
        }

        public static void Reset(DeviceState d)
        {
            d.P.CalibratedMax = 0;
            Settings.Set("dev." + d.P.Id + ".raw_full", "");
            if (d.Raw >= 0) d.Percent = Math.Max(0, Math.Min(100, (int)Math.Round((d.Raw - d.P.MinValue) * 100.0 / (d.P.MaxValue - d.P.MinValue))));
            Dbg.Log(d.P.Id + ": calibration reset");
        }
    }
}
