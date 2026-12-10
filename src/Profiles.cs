// BatLook — device profiles: format and loading (devices.ini, profiles.ini)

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
    // Listens to the Attack Shark dongle. The dongle pushes reports: 03 55 40 <state> <percent>
    // state: 01 = on battery, 03 = charging (bit 0x02)
    // ---------------------------------------------------------------------------------------------
    // Device profiles. A profile describes HOW to read battery from one device model; the code only
    // knows generic protocol types. Sources (later ones override earlier ones by id):
    //   1) built-in defaults below  2) devices.ini next to the exe (comes with updates)
    //   3) %APPDATA%\BatLook\profiles.ini (user's own profiles, e.g. from the future analysis wizard)
    // ---------------------------------------------------------------------------------------------
    class Profile
    {
        public string Id = "", Name = "", Type = "other", Protocol = "push";
        public string Source = "";          // built-in | devices.ini | profiles.ini | bluetooth
        public ushort Vid, Pid;                              // Pid = first of Pids (for display)
        public List<ushort> Pids = new List<ushort>();      // one profile can cover several product IDs
        public int UsagePage = -1;          // HID usage page of the collection to listen to (-1 = any)
        public int InputLen = 0;            // expected input report length (0 = any)
        public string Iface = "";           // fallback: substring of the device path, e.g. "mi_02&col03"
        public int[] Match = new int[0];    // report prefix; -1 = wildcard (??)
        public int PercentByte = -1;
        public int ChargingByte = -1, ChargingMask = 0;
        public int MaxValue = 100;          // raw value that means 100%
        public int MinValue = 0;            // raw value that means 0% (below it: not a reading)
        public int PercentMask = 0xFF;      // bits of the percentage byte that hold the level (others may be flags)
        public int[] ChargingMatch = null;  // charging flag comes in a different report (null = same report)
        public int[] ChargingValues = null; // exact byte values meaning "charging" (instead of a bit mask)
        public int[] FullValues = null;     // charging byte values meaning "fully charged" (for calibration)
        public bool AutoCalibrate = false;  // calibrate = auto: adopt the raw value seen at full charge as 100%
        public int CalibratedMax = 0;       // raw value that means 100% after calibration (0 = not calibrated)
        public double MaxChargeRate = 1.5;  // %/min: shown level can't rise faster while charging (0 = off)
        public int OfflineByte = -1, OfflineValue = 0;   // e.g. "headset off" while the dongle is plugged in
        public List<string> Lines = new List<string>();  // the profile's "key = value" lines as written (to copy a profile)

        // protocol = request: the app asks, the device answers
        public List<byte[]> Requests = new List<byte[]>();   // first byte = report ID
        public string RequestVia = "output";                 // output | feature
        public int PollSeconds = 60;

        // bytes needed in the percentage report
        public int PercentLength
        {
            get
            {
                int n = Math.Max(Math.Max(Match.Length, PercentByte + 1), OfflineByte + 1);
                if (ChargingMatch == null) n = Math.Max(n, ChargingByte + 1);
                return n;
            }
        }

        public int MinLength
        {
            get { return Math.Max(PercentLength, ChargingByte + 1); }
        }

        public override string ToString() { return Id + " (" + Vid.ToString("X4") + ":" + Pid.ToString("X4") + ")"; }
    }

    static class Profiles
    {
        // the Attack Shark X11 profile is built in, so the app works even without devices.ini
        const string Defaults = @"
[attack-shark-x11]
name = Attack Shark X11
type = mouse
protocol = push
vid = 1D57
pid = FA60 FA55
usage_page = 000A
input_len = 5
interface = mi_02&col03
match = 03 55 40
percent_byte = 4
charging_byte = 3
charging_mask = 02
";

        public static string UserFile { get { return Path.Combine(Settings.DataDir, "profiles.ini"); } }
        static string BundledFile { get { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "devices.ini"); } }

        public static List<Profile> Load()
        {
            var byId = new Dictionary<string, Profile>();
            var order = new List<string>();
            Action<string, string> add = (text, source) =>
            {
                foreach (var p in Parse(text, source))
                {
                    if (!byId.ContainsKey(p.Id)) order.Add(p.Id);
                    byId[p.Id] = p;
                }
            };
            add(Defaults, "built-in");
            try { if (File.Exists(BundledFile)) add(File.ReadAllText(BundledFile), "devices.ini"); } catch (Exception ex) { Dbg.Log("devices.ini: " + ex.Message); }
            try { if (File.Exists(UserFile)) add(File.ReadAllText(UserFile), "profiles.ini"); } catch (Exception ex) { Dbg.Log("profiles.ini: " + ex.Message); }
            var list = new List<Profile>();
            foreach (string id in order) list.Add(byId[id]);
            return list;
        }

        static int Hex(string s) { return Convert.ToInt32(s.Trim(), 16); }

        static int[] Pattern(string val)
        {
            var parts = val.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var r = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) r[i] = parts[i] == "??" ? -1 : Hex(parts[i]);
            return r;
        }

        static byte[] Bytes(string val)
        {
            var parts = val.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var r = new byte[parts.Length];
            for (int i = 0; i < parts.Length; i++) r[i] = (byte)Hex(parts[i]);
            return r;
        }

        // is there a profile with this id that comes with BatLook (built in or devices.ini)?
        public static bool HasStandard(string id)
        {
            foreach (var p in Parse(Defaults, "built-in")) if (p.Id == id) return true;
            try { if (File.Exists(BundledFile)) foreach (var p in Parse(File.ReadAllText(BundledFile), "devices.ini")) if (p.Id == id) return true; }
            catch { }
            return false;
        }

        public static void DeleteUser(string id)
        {
            if (!File.Exists(UserFile)) return;
            var outL = new List<string>();
            bool skip = false;
            foreach (string l in File.ReadAllLines(UserFile))
            {
                string t = l.Trim();
                if (t.StartsWith("[") && t.EndsWith("]")) skip = t.Substring(1, t.Length - 2).Trim().ToLowerInvariant() == id;
                if (!skip) outL.Add(l);
            }
            File.WriteAllLines(UserFile, outL.ToArray());
        }

        // writes/replaces one [id] section in the user's profiles.ini
        public static void SaveUser(string id, string ini)
        {
            var outL = new List<string>();
            if (File.Exists(UserFile))
            {
                bool skip = false;
                foreach (string l in File.ReadAllLines(UserFile))
                {
                    string t = l.Trim();
                    if (t.StartsWith("[") && t.EndsWith("]")) skip = t.Substring(1, t.Length - 2).Trim().ToLowerInvariant() == id;
                    if (!skip) outL.Add(l);
                }
            }
            while (outL.Count > 0 && outL[outL.Count - 1].Trim().Length == 0) outL.RemoveAt(outL.Count - 1);
            if (outL.Count > 0) outL.Add("");
            outL.Add("; added by the BatLook wizard " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            outL.AddRange(ini.Replace("\r", "").TrimEnd('\n').Split('\n'));
            Directory.CreateDirectory(Settings.DataDir);
            File.WriteAllLines(UserFile, outL.ToArray());
        }

        public static List<Profile> Parse(string text, string source)
        {
            var result = new List<Profile>();
            Profile cur = null;
            int lineNo = 0;
            foreach (string raw in text.Replace("\r", "").Split('\n'))
            {
                lineNo++;
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    if (cur != null && Valid(cur, source)) result.Add(cur);
                    cur = new Profile { Id = line.Substring(1, line.Length - 2).Trim().ToLowerInvariant(), Source = source };
                    continue;
                }
                if (cur == null) continue;
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                cur.Lines.Add(line);
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string val = line.Substring(eq + 1).Trim();
                int c = val.IndexOf(" ;"); if (c >= 0) val = val.Substring(0, c).Trim();   // trailing comment
                try
                {
                    switch (key)
                    {
                        case "name": cur.Name = val; break;
                        case "type": cur.Type = val.ToLowerInvariant(); break;
                        case "protocol": cur.Protocol = val.ToLowerInvariant(); break;
                        case "vid": cur.Vid = (ushort)Hex(val); break;
                        case "pid":
                            foreach (var part in val.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries)) cur.Pids.Add((ushort)Hex(part));
                            if (cur.Pids.Count > 0) cur.Pid = cur.Pids[0];
                            break;
                        case "charging_values": cur.ChargingValues = Pattern(val); break;
                        case "full_values": cur.FullValues = Pattern(val); break;
                        case "max_charge_rate": cur.MaxChargeRate = double.Parse(val, System.Globalization.CultureInfo.InvariantCulture); break;
                        case "calibrate": cur.AutoCalibrate = val.ToLowerInvariant() == "auto"; break;
                        case "usage_page": cur.UsagePage = Hex(val); break;
                        case "input_len": cur.InputLen = int.Parse(val); break;
                        case "interface": cur.Iface = val.ToLowerInvariant(); break;
                        case "match": cur.Match = Pattern(val); break;
                        case "charging_match": cur.ChargingMatch = Pattern(val); break;
                        case "offline_byte": cur.OfflineByte = int.Parse(val); break;
                        case "offline_value": cur.OfflineValue = Hex(val); break;
                        case "request":
                        case "request2":
                        case "request3": cur.Requests.Add(Bytes(val)); break;
                        case "request_via": cur.RequestVia = val.ToLowerInvariant(); break;
                        case "poll_seconds": cur.PollSeconds = Math.Max(10, int.Parse(val)); break;
                        case "percent_byte": cur.PercentByte = int.Parse(val); break;
                        case "charging_byte": cur.ChargingByte = int.Parse(val); break;
                        case "charging_mask": cur.ChargingMask = Hex(val); break;
                        case "max_value": cur.MaxValue = int.Parse(val); break;
                        case "min_value": cur.MinValue = int.Parse(val); break;
                        case "percent_mask": cur.PercentMask = Hex(val); break;
                    }
                }
                catch { Dbg.Log(source + " line " + lineNo + ": bad value for '" + key + "'"); }
            }
            if (cur != null && Valid(cur, source)) result.Add(cur);
            return result;
        }

        static bool Valid(Profile p, string source)
        {
            bool proto = p.Protocol == "push" || (p.Protocol == "request" && p.Requests.Count > 0);
            bool ok = p.Id.Length > 0 && p.Vid != 0 && p.Pids.Count > 0 && proto && p.PercentByte >= 0 && p.MaxValue > p.MinValue;
            if (!ok) Dbg.Log(source + ": profile [" + p.Id + "] skipped (incomplete or unsupported protocol '" + p.Protocol + "')");
            if (p.Name.Length == 0) p.Name = p.Id;
            return ok;
        }
    }
}
