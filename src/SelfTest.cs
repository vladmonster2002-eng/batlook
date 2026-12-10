// BatLook — self-test: runs recorded device messages through BatLook's own parsers and checks the result.
//
//   BatLook.exe --selftest [cases file] [log file]
//
// Exit code = number of failed cases (0 = all passed). Results go to the log file (default selftest_log.txt
// next to the exe), because BatLook is a window app without a console. Used by test_build.bat and by
// GitHub Actions on every change, so a fix for one model can't silently break another.
//
// Cases file (tests/cases.txt), one case per line:   target | hex bytes | expected
//   targets:  profile:<id> (a devices.ini profile), xenta, compx, drivercore, x66,
//             logitech:<feature hex>, razer:<class hex>:<command hex>, userate
//   expected: "<percent>,<charging 0/1>"  e.g. 75,0
//             "-,<charging>"              a charging-only message (the level stays as it was)
//             "none"                       the message must be refused / ignored
//             "off", "asleep", "busy"      the device is off / asleep / busy
//             "<lo>..<hi>"                 for userate: drain rate range in %/hour
//   userate takes "<minute>:<percent>:<charging 0/1>" points separated by spaces instead of hex.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace BatLook
{
    static class SelfTest
    {
        public static int Run(string casesPath, string logPath)
        {
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            if (string.IsNullOrEmpty(casesPath)) casesPath = Path.Combine(dir, Path.Combine("tests", "cases.txt"));
            if (string.IsNullOrEmpty(logPath)) logPath = Path.Combine(dir, "selftest_log.txt");
            var log = new StringBuilder();
            int pass = 0, fail = 0;
            try
            {
                var profiles = new Dictionary<string, Profile>();
                string ini = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(casesPath)), Path.Combine("..", "devices.ini"));
                if (!File.Exists(ini)) ini = Path.Combine(dir, "devices.ini");
                foreach (var p in Profiles.Parse(File.ReadAllText(ini), "devices.ini")) profiles[p.Id] = p;

                int lineNo = 0;
                foreach (var raw in File.ReadAllLines(casesPath))
                {
                    lineNo++;
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    var parts = line.Split('|');
                    if (parts.Length < 3) { fail++; log.AppendLine("FAIL line " + lineNo + ": bad case format"); continue; }
                    string target = parts[0].Trim(), data = parts[1].Trim(), expect = parts[2].Split('#')[0].Trim().ToLowerInvariant();
                    string got;
                    try { got = Eval(target, data, profiles); }
                    catch (Exception ex) { got = "error: " + ex.Message; }
                    bool ok = Matches(got, expect);
                    if (ok) pass++; else fail++;
                    log.AppendLine((ok ? "pass" : "FAIL") + "  line " + lineNo + "  " + target + "  [" + data + "]  expected " + expect + ", got " + got);
                }
            }
            catch (Exception ex) { fail++; log.AppendLine("FAIL: " + ex.Message); }
            log.Insert(0, "BatLook " + Updater.Current + " self-test: " + pass + " passed, " + fail + " failed\r\n");
            try { File.WriteAllText(logPath, log.ToString()); } catch { }
            return fail;
        }

        static bool Matches(string got, string expect)
        {
            if (expect.Contains(".."))
            {
                var r = expect.Split(new[] { ".." }, StringSplitOptions.None);
                double lo = double.Parse(r[0], CultureInfo.InvariantCulture), hi = double.Parse(r[1], CultureInfo.InvariantCulture), v;
                return double.TryParse(got, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= lo && v <= hi;
            }
            return got == expect;
        }

        static byte[] Hex(string s)
        {
            var list = new List<byte>();
            foreach (var t in s.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries))
                list.Add(Convert.ToByte(t, 16));
            return list.ToArray();
        }

        static string Pair(int pct, bool chg) { return (pct < 0 ? "-" : pct.ToString()) + "," + (chg ? "1" : "0"); }

        static string Eval(string target, string data, Dictionary<string, Profile> profiles)
        {
            if (target == "userate") return UseRate(data);
            byte[] b = Hex(data);
            int pct; bool chg;

            if (target.StartsWith("profile:"))
            {
                Profile p;
                if (!profiles.TryGetValue(target.Substring(8), out p)) return "no such profile";
                int raw, chgRaw; bool off;
                int kind = Devices.Interpret(p, b, b.Length, out pct, out raw, out chg, out chgRaw, out off);
                if (kind == 0) return "none";
                if (kind == 1 && off) return "off";
                if (kind == 2) return Pair(-1, chg);
                bool hasChg = p.ChargingByte >= 0 && p.ChargingMatch == null;
                return Pair(pct, hasChg && chg);
            }
            if (target == "xenta")
            {
                int model;
                if (!Xenta.Parse(b, b.Length, out model, out pct, out chg)) return "none";
                return Pair(pct, chg);
            }
            if (target == "compx")
                return Compx.ParsePower(b, out pct, out chg) ? Pair(pct, chg) : "none";
            if (target == "drivercore")
            {
                var full = new byte[65];
                Array.Copy(b, full, Math.Min(b.Length, 65));
                int st = DriverCore.ParseReply(full, out pct, out chg);
                return st == 0 ? Pair(pct, chg) : st == 1 ? "asleep" : "none";
            }
            if (target == "x66")
            {
                int lvl = SonixX66.ParseReply(b, b.Length);
                return lvl >= 0 ? Pair(lvl, false) : "none";
            }
            if (target.StartsWith("logitech:"))
            {
                int feature = Convert.ToInt32(target.Substring(9), 16);
                return Logitech.ParseFeature(feature, b, out pct, out chg) ? Pair(pct, chg) : "none";
            }
            if (target.StartsWith("razer:"))
            {
                var t = target.Split(':');
                var resp = new byte[91];
                Array.Copy(b, resp, Math.Min(b.Length, 91));
                int v = Razer.ParseResponse(resp, Convert.ToByte(t[1], 16), Convert.ToByte(t[2], 16));
                return v == -2 ? "busy" : v < 0 ? "none" : Razer.Percent(v).ToString();
            }
            return "unknown target";
        }

        // "<minute>:<percent>:<charging>" points -> History.UseRate in %/hour
        static string UseRate(string data)
        {
            var pts = new List<HistPoint>();
            var t0 = new DateTime(2026, 1, 1);
            foreach (var tok in data.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var f = tok.Split(':');
                pts.Add(new HistPoint { T = t0.AddMinutes(double.Parse(f[0], CultureInfo.InvariantCulture)), Pct = int.Parse(f[1]), Charging = f.Length > 2 && f[2] == "1" });
            }
            double r = History.UseRate(pts);
            return r < 0 ? "none" : r.ToString("0.00", CultureInfo.InvariantCulture);
        }
    }
}
