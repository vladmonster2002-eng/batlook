// BatLook — device state and readers: channels, push and request protocols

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
    class DeviceState
    {
        public Profile P;
        public volatile int Percent = -1;
        public volatile bool Charging = false;
        public volatile bool Connected = false;
        public DateTime LastUpdate = DateTime.MinValue;

        public bool HideWhenDisconnected = false;   // Bluetooth: paired-but-off devices stay hidden
        public bool Hidden = false;                 // hidden by the user in the device list
        public DateTime UnplugAt = DateTime.MinValue;   // when charging stopped (readings jump right after)
        public int PendingPct = -1;                     // suspicious jump waiting for confirmation
        public volatile int Raw = -1;                   // last raw value of the percentage byte
        // calibration bookkeeping (see Calibration)
        public int SessionMax = -1, SessionStartRaw = -1;
        public DateTime SessionStart, PlateauSince;
        public bool FullHandled, ReportedFull;
        public volatile bool CalibratedNotice;
        public int ChargeBasePct = -1;          // level shown when charging started
        public DateTime ChargeBaseTime;

        // diagnostics (see Health, Telemetry): recent raw messages and problems noticed by the self-check
        public readonly List<string> RawLog = new List<string>();
        public readonly List<string> Issues = new List<string>();
        public string RawLast = "", RawLine = "";
        public bool Estimated;
        public bool Coarse;      // the device reports only rough levels (steps of 10% or more): shown with "~"
        public readonly List<int> SeenLevels = new List<int>();   // the device is stuck at 100%: Percent is BatLook's estimate (shown with "≈")
        public int RawRepeat;

        // shown on the widget only once we have ever heard from it
        public bool Seen { get { return Connected || (Percent >= 0 && !HideWhenDisconnected); } }
    }

    // Starts one listener per profile and keeps the current state of every device
    static class Devices
    {
        public static readonly List<DeviceState> All = new List<DeviceState>();
        public static event Action Changed;
        static bool started = false;

        static void Fire() { var c = Changed; if (c != null) c(); }
        public static void Notify() { Fire(); }

        // ---- wake-up: when the user comes back to the computer, devices are asked right away
        static readonly object wakeLock = new object();
        static int wakeGen;

        // waits up to ms; true when woken by Wake() (the user is back) rather than by the timeout
        public static bool WaitWake(int ms)
        {
            lock (wakeLock)
            {
                int g = wakeGen;
                DateTime end = DateTime.Now.AddMilliseconds(ms);
                while (g == wakeGen)
                {
                    int left = (int)(end - DateTime.Now).TotalMilliseconds;
                    if (left <= 0) return false;
                    Monitor.Wait(wakeLock, left);
                }
                return true;
            }
        }

        public static void Wake()
        {
            lock (wakeLock) { wakeGen++; Monitor.PulseAll(wakeLock); }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        // a sleeping wireless mouse wakes up when it is moved: after 2+ idle minutes, new input asks all devices again
        static void InputMonitor()
        {
            bool idle = false;
            while (true)
            {
                try
                {
                    var li = new LASTINPUTINFO { cbSize = 8 };
                    if (GetLastInputInfo(ref li))
                    {
                        uint idleMs = unchecked((uint)Environment.TickCount - li.dwTime);
                        if (idleMs >= 120000) idle = true;
                        else if (idle && idleMs < 3000) { idle = false; Wake(); }
                    }
                }
                catch { }
                Thread.Sleep(2000);
            }
        }

        // rough levels: once three different readings were all multiples of 10, the device is "coarse"
        public static void Observe(DeviceState d)
        {
            if (d.Charging || d.Percent < 0 || d.Estimated) return;
            lock (d.SeenLevels)
            {
                if (d.SeenLevels.Contains(d.Percent)) return;
                d.SeenLevels.Add(d.Percent);
                if (d.SeenLevels.Count > 12) d.SeenLevels.RemoveAt(0);
                bool tens = d.SeenLevels.TrueForAll(v => v % 10 == 0);
                d.Coarse = tens && d.SeenLevels.Count >= 3;
            }
        }

        // "≈" = BatLook's estimate, "~" = the device reports only rough levels
        public static string Mark(DeviceState d)
        {
            return d.Estimated ? "≈" : d.Coarse && !d.Charging ? "~" : "";
        }

        // no fresh reading for much longer than the device's usual rhythm
        public static bool IsStale(DeviceState d)
        {
            if (!d.Connected || d.Percent < 0 || d.LastUpdate.Year < 2000) return false;
            double limit;
            if (d.P.Protocol == "request") limit = d.P.PollSeconds * 3 + 30;
            else if (d.P.Protocol == "logitech") limit = 25 * 60;
            else if (Vendors.IsBuiltIn(d.P.Protocol)) limit = 5 * 60;
            else return false;   // push devices may only speak on changes; Bluetooth is Windows' value
            return (DateTime.Now - d.LastUpdate).TotalSeconds > limit;
        }

        // keeps the last 80 raw messages of a device for diagnostic reports (repeats are counted, not stored)
        public static void LogRaw(DeviceState d, byte[] buf, int n, int kind)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < n && i < 32; i++) { if (i > 0) sb.Append(' '); sb.Append(buf[i].ToString("X2")); }
            string hex = sb.ToString();
            lock (d.RawLog)
            {
                if (hex == d.RawLast && d.RawLog.Count > 0)
                {
                    d.RawRepeat++;
                    d.RawLog[d.RawLog.Count - 1] = d.RawLine + "  x" + d.RawRepeat;
                    return;
                }
                d.RawLast = hex; d.RawRepeat = 1;
                d.RawLine = DateTime.Now.ToString("HH:mm:ss") + " k" + kind + " " + (d.Charging ? "chg " : "    ") +
                            (d.Percent >= 0 ? d.Percent.ToString().PadLeft(3) : "  -") + "% | " + hex;
                d.RawLog.Add(d.RawLine);
                if (d.RawLog.Count > 80) d.RawLog.RemoveAt(0);
            }
        }

        public static DeviceState Find(string id)
        {
            lock (All) return All.Find(x => x.P.Id == id);
        }

        // devices the user removed from BatLook ("Delete device"): not shown, not read, until restored
        public static bool Removed(string id)
        {
            return ("," + Settings.Get("removed_devices", "") + ",").Contains("," + id + ",");
        }

        public static List<string> RemovedIds()
        {
            return new List<string>(Settings.Get("removed_devices", "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
        }

        public static void Remove(DeviceState d)
        {
            var ids = RemovedIds();
            if (!ids.Contains(d.P.Id)) ids.Add(d.P.Id);
            Settings.Set("removed_devices", string.Join(",", ids.ToArray()));
            Settings.RemovePrefix("dev." + d.P.Id + ".");
            try { History.Forget(d.P.Id); } catch { }
            if (d.P.Source == "profiles.ini") try { Profiles.DeleteUser(d.P.Id); } catch { }
            lock (All) All.Remove(d);
            Dbg.Log("device removed: " + d.P.Id);
            Fire();
        }

        public static void Restore(string id)
        {
            var ids = RemovedIds();
            ids.Remove(id);
            Settings.Set("removed_devices", string.Join(",", ids.ToArray()));
        }

        // devices found at runtime by built-in drivers (Logitech, Razer)
        public static DeviceState Dynamic(string id, Func<Profile> make)
        {
            lock (All)
            {
                var d = All.Find(x => x.P.Id == id);
                if (d != null) return d;
                d = new DeviceState { P = make() };
                if (Removed(id)) return d;   // read but never shown
                ApplyOverrides(d);
                All.Add(d);
                return d;
            }
        }

        public static List<DeviceState> Visible
        {
            get
            {
                var v = new List<DeviceState>();
                bool showOff = Settings.GetBool("show_disconnected", true);
                foreach (var d in Ordered(false)) if (d.Seen && !d.Hidden && (showOff || d.Connected)) v.Add(d);
                return v;
            }
        }

        // all devices in the user's order; withUnseen = also profiles whose device was never found
        public static List<DeviceState> Ordered(bool withUnseen)
        {
            List<DeviceState> all;
            lock (All) all = new List<DeviceState>(All);
            var order = new List<string>(Settings.Get("dev_order", "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            var res = new List<DeviceState>();
            foreach (var d in all) if (withUnseen || d.Seen) res.Add(d);
            // stable sort: listed ids first in their order, the rest keep their original order
            var idx = new Dictionary<DeviceState, int>();
            for (int i = 0; i < res.Count; i++)
            {
                int o = order.IndexOf(res[i].P.Id);
                idx[res[i]] = o >= 0 ? o : 10000 + i;
            }
            res.Sort((a, b) => idx[a].CompareTo(idx[b]));
            return res;
        }

        // user overrides from settings.ini
        public static void ApplyOverrides(DeviceState d)
        {
            string id = d.P.Id;
            string n = Settings.Get("dev." + id + ".name", "");
            if (n.Length > 0) d.P.Name = n;
            string t = Settings.Get("dev." + id + ".type", "");
            if (t.Length > 0) d.P.Type = t;
            d.Hidden = Settings.GetBool("dev." + id + ".hidden", false);
            foreach (var part in Settings.Get("dev." + id + ".pids", "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                ushort pid;
                if (ushort.TryParse(part, System.Globalization.NumberStyles.HexNumber, null, out pid) && !d.P.Pids.Contains(pid)) d.P.Pids.Add(pid);
            }
            int rawFull;
            if (int.TryParse(Settings.Get("dev." + id + ".raw_full", ""), out rawFull) && rawFull > 0) d.P.CalibratedMax = rawFull;
        }

        static bool HasNameOverride(string id) { return Settings.Get("dev." + id + ".name", "").Length > 0; }

        public static void SetName(DeviceState d, string name) { Settings.Set("dev." + d.P.Id + ".name", name); d.P.Name = name; Fire(); }
        public static void SetType(DeviceState d, string type) { Settings.Set("dev." + d.P.Id + ".type", type); d.P.Type = type; Fire(); }
        public static void SetHidden(DeviceState d, bool hidden) { Settings.SetBool("dev." + d.P.Id + ".hidden", hidden); d.Hidden = hidden; Fire(); }

        public static void MoveInOrder(DeviceState d, int dir)
        {
            var cur = Ordered(true);
            int i = cur.IndexOf(d), j = i + dir;
            if (i < 0 || j < 0 || j >= cur.Count) return;
            cur[i] = cur[j]; cur[j] = d;
            var ids = new List<string>();
            foreach (var x in cur) ids.Add(x.P.Id);
            Settings.Set("dev_order", string.Join(",", ids.ToArray()));
            Fire();
        }

        public static void Start()
        {
            if (started) return;
            started = true;
            foreach (var p in Profiles.Load())
            {
                if (Removed(p.Id)) continue;
                var d = new DeviceState { P = p };
                ApplyOverrides(d);
                lock (All) All.Add(d);
            }
            Settings.LoadValues(All);
            Dbg.Log("profiles: " + string.Join(", ", All.ConvertAll(x => x.P.ToString()).ToArray()));
            foreach (var d in All)
            {
                var dev = d;
                var t = new Thread(() => Supervise(dev)); t.IsBackground = true; t.Start();
            }
            var bt = new Thread(BluetoothLoop); bt.IsBackground = true; bt.Start();
            Vendors.Start();
            Health.Start();
            var im = new Thread(InputMonitor) { IsBackground = true }; im.Start();
            Telemetry.Start();
        }

        static void BluetoothLoop()
        {
            Thread.Sleep(1500);
            bool logged = false;
            while (true)
            {
                try
                {
                    var found = Bluetooth.Scan();
                    if (!logged)
                    {
                        logged = true;
                        var names = new List<string>();
                        foreach (var f in found) names.Add(f.Name + " " + f.Percent + "%" + (f.Connected ? "" : " (off)"));
                        Dbg.Log("bluetooth: " + (names.Count == 0 ? "no devices with battery" : string.Join(", ", names.ToArray())));
                    }
                    bool changed = false;
                    var seenIds = new List<string>();
                    foreach (var f in found)
                    {
                        string id = "bt-" + (f.Address.Length > 0 ? f.Address.ToLowerInvariant() : f.Name.ToLowerInvariant());
                        seenIds.Add(id);
                        DeviceState d;
                        lock (All) d = All.Find(x => x.P.Id == id);
                        if (d == null && Removed(id)) continue;
                        if (d == null)
                        {
                            d = new DeviceState
                            {
                                P = new Profile { Id = id, Name = f.Name, Type = Bluetooth.GuessType(f.Name), Protocol = "bluetooth", Source = "bluetooth" },
                                HideWhenDisconnected = true
                            };
                            ApplyOverrides(d);
                            lock (All) All.Add(d);
                            changed = true;
                        }
                        if (!HasNameOverride(id) && d.P.Name != f.Name) { d.P.Name = f.Name; changed = true; }
                        if (d.Percent != f.Percent || d.Connected != f.Connected)
                        {
                            d.Percent = f.Percent; d.Connected = f.Connected; d.Charging = false;
                            d.LastUpdate = DateTime.Now;
                            changed = true;
                        }
                    }
                    // devices that vanished (unpaired / radio off)
                    lock (All)
                        foreach (var d in All)
                            if (d.P.Protocol == "bluetooth" && d.Connected && !seenIds.Contains(d.P.Id)) { d.Connected = false; changed = true; }
                    if (changed) Fire();
                }
                catch (Exception ex) { Dbg.Log("bluetooth: " + ex.Message); }
                Thread.Sleep(30000);
            }
        }

        class Channel
        {
            public string Path;
            public int InLen, OutLen, FeatLen;
            public ushort Pid;
            public bool Candidate;   // same vendor, unknown product id: listened to, trusted only after a matching report
        }

        // Keeps a reader on EVERY matching channel at once: the dongle and the device on its cable can both be
        // present (some dongles keep talking while the device charges), and either may be the one that reports.
        static void Supervise(DeviceState d)
        {
            var active = new Dictionary<string, bool>();        // path -> counts as "connected"
            var rejected = new Dictionary<string, DateTime>();  // candidate paths that turned out to be something else
            while (true)
            {
                try
                {
                    foreach (var ch in FindChannels(d.P))
                    {
                        lock (active)
                        {
                            if (active.ContainsKey(ch.Path)) continue;
                            DateTime until;
                            if (ch.Candidate && rejected.TryGetValue(ch.Path, out until) && DateTime.Now < until) continue;
                            active[ch.Path] = !ch.Candidate;
                        }
                        var c = ch;
                        var t = new Thread(() => ReadChannel(d, c, active, rejected)); t.IsBackground = true; t.Start();
                    }
                }
                catch (Exception ex) { Dbg.Log(d.P.Id + ": " + ex.Message); }

                int live = 0;
                lock (active) foreach (var v in active.Values) if (v) live++;
                if (d.P.Protocol != "request")
                {
                    if (d.Connected != (live > 0)) { d.Connected = live > 0; Fire(); }
                }
                else if (live == 0 && d.Connected) { d.Connected = false; Fire(); }
                Thread.Sleep(3000);
            }
        }

        static string ShortPath(string path)
        {
            var m = Regex.Match(path, "vid_[0-9a-f]{4}&pid_[0-9a-f]{4}(&mi_[0-9a-f]+)?(&col[0-9a-f]+)?", RegexOptions.IgnoreCase);
            return m.Success ? m.Value.ToUpperInvariant() : path;
        }

        static void ReadChannel(DeviceState d, Channel ch, Dictionary<string, bool> active, Dictionary<string, DateTime> rejected)
        {
            var p = d.P;
            bool request = p.Protocol == "request" && !ch.Candidate;
            var alive = new bool[] { true };
            try
            {
                using (var h = Native.CreateFile(ch.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) return;
                    Dbg.Log(p.Id + ": " + (ch.Candidate ? "trying" : "listening") + " " + ShortPath(ch.Path));
                    if (request)
                    {
                        var t = new Thread(() => RequestLoop(d, ch.Path, ch.OutLen, ch.FeatLen, alive)); t.IsBackground = true; t.Start();
                    }
                    var buf = new byte[Math.Max(Math.Max(ch.InLen, p.MinLength), 1)];
                    bool trusted = !ch.Candidate;
                    int foreign = 0;
                    while (true)
                    {
                        int n;
                        if (!Native.ReadFile(h, buf, buf.Length, out n, IntPtr.Zero)) break;
                        int pct, raw, chgRaw; bool chg, off;
                        int kind = Interpret(p, buf, n, out pct, out raw, out chg, out chgRaw, out off);
                        if (trusted || kind != 0) LogRaw(d, buf, n, kind);
                        if (!trusted)
                        {
                            if (kind == 1 && !off)
                            {
                                trusted = true;
                                Learn(d, ch.Pid);
                                lock (active) active[ch.Path] = true;
                            }
                            else
                            {
                                if (++foreign >= 20) { lock (active) rejected[ch.Path] = DateTime.Now.AddMinutes(10); break; }
                                continue;
                            }
                        }
                        Apply(d, kind, pct, raw, chg, chgRaw, off);
                    }
                }
            }
            catch (Exception ex) { Dbg.Log(p.Id + ": " + ex.Message); }
            finally
            {
                alive[0] = false;
                lock (active) active.Remove(ch.Path);
            }
        }

        static void Apply(DeviceState d, int kind, int pct, int raw, bool chg, int chgRaw, bool off)
        {
            var p = d.P;
            if (kind == 1 && off)
            {
                if (d.Connected) { d.Connected = false; Fire(); }
                return;
            }
            if (kind == 1)
            {
                if (p.ChargingByte >= 0 && p.ChargingMatch == null) SetCharging(d, chg, chgRaw);
                if (AcceptPercent(d, pct)) { d.Percent = Estimate.Adjust(d, LimitChargeRise(d, pct)); d.Raw = raw; d.LastUpdate = DateTime.Now; Observe(d); }
                d.Connected = true;
                Calibration.Observe(d);
                Fire();
            }
            else if (kind == 2)
            {
                bool changed = d.Charging != chg;
                SetCharging(d, chg, chgRaw);
                Calibration.Observe(d);
                if (changed) Fire();
            }
        }

        // the same device seen under another product id (e.g. on its USB cable) - remember it
        static void Learn(DeviceState d, ushort pid)
        {
            var ids = new List<string>();
            lock (d.P.Pids)
            {
                if (d.P.Pids.Contains(pid)) return;
                d.P.Pids.Add(pid);
                foreach (var x in d.P.Pids) ids.Add(x.ToString("X4"));
            }
            Settings.Set("dev." + d.P.Id + ".pids", string.Join(" ", ids.ToArray()));
            Dbg.Log(d.P.Id + ": learned product id " + pid.ToString("X4") + " (same device on another connection)");
        }

        static bool ClaimedByOther(Profile p, ushort pid)
        {
            lock (All)
                foreach (var o in All)
                    if (o.P != p && o.P.Vid == p.Vid && o.P.Pids.Contains(pid)) return true;
            return false;
        }

        static readonly Regex VidPidRx = new Regex("vid_([0-9a-f]{4})&pid_([0-9a-f]{4})", RegexOptions.IgnoreCase);

        static List<Channel> FindChannels(Profile p)
        {
            var exact = new List<Channel>();
            var fallback = new List<Channel>();
            var candidates = new List<Channel>();
            List<ushort> pids;
            lock (p.Pids) pids = new List<ushort>(p.Pids);
            // a device can be recognised under a new product id only if its profile is specific enough
            bool learnable = p.Protocol == "push" && p.UsagePage >= 0 && p.InputLen > 0 && p.Match.Length >= 2;

            Guid g; Native.HidD_GetHidGuid(out g);
            IntPtr set = Native.SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
            try
            {
                for (int i = 0; ; i++)
                {
                    var d = new Native.SP_DEVICE_INTERFACE_DATA(); d.cbSize = Marshal.SizeOf(d);
                    if (!Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) break;
                    int req;
                    Native.SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    IntPtr det = Marshal.AllocHGlobal(req);
                    string path = null;
                    try
                    {
                        Marshal.WriteInt32(det, IntPtr.Size == 8 ? 8 : 6);
                        if (Native.SetupDiGetDeviceInterfaceDetail(set, ref d, det, req, out req, IntPtr.Zero))
                            path = Marshal.PtrToStringUni(new IntPtr(det.ToInt64() + 4));
                    }
                    finally { Marshal.FreeHGlobal(det); }
                    if (path == null) continue;

                    var m = VidPidRx.Match(path);
                    if (!m.Success) continue;
                    ushort vid = Convert.ToUInt16(m.Groups[1].Value, 16), pid = Convert.ToUInt16(m.Groups[2].Value, 16);
                    if (vid != p.Vid) continue;
                    bool known = pids.Contains(pid);
                    if (!known && (!learnable || ClaimedByOther(p, pid))) continue;

                    using (var q = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                    {
                        if (q.IsInvalid) continue;
                        IntPtr pd;
                        if (!Native.HidD_GetPreparsedData(q, out pd)) continue;
                        var c = new Native.HIDP_CAPS();
                        Native.HidP_GetCaps(pd, ref c);
                        Native.HidD_FreePreparsedData(pd);
                        var ch = new Channel
                        {
                            Path = path, Pid = pid, InLen = c.InputReportByteLength,
                            OutLen = c.OutputReportByteLength, FeatLen = c.FeatureReportByteLength
                        };
                        bool pageOk = p.UsagePage < 0 || c.UsagePage == p.UsagePage;
                        bool lenOk = p.InputLen <= 0 || c.InputReportByteLength == p.InputLen;
                        if (known)
                        {
                            if (pageOk && lenOk && c.InputReportByteLength > 0 && (p.UsagePage >= 0 || p.InputLen > 0)) exact.Add(ch);
                            else if (p.Iface.Length > 0 && path.ToLowerInvariant().Contains(p.Iface)) fallback.Add(ch);
                        }
                        else if (c.UsagePage == p.UsagePage && c.InputReportByteLength == p.InputLen)
                        {
                            ch.Candidate = true;
                            candidates.Add(ch);
                        }
                    }
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }

            var res = exact.Count > 0 ? exact : fallback;
            res.AddRange(candidates);
            return res;
        }

        const double HoldAfterUnplugSeconds = 3;

        static void SetCharging(DeviceState d, bool chg, int chgRaw)
        {
            if (d.Charging && !chg) d.UnplugAt = DateTime.Now;
            if (!d.Charging && chg) { d.ChargeBasePct = d.Connected ? d.Percent : -1; d.ChargeBaseTime = DateTime.Now; }
            d.Charging = chg;
            d.ReportedFull = chg && d.P.FullValues != null && Array.IndexOf(d.P.FullValues, chgRaw) >= 0;
        }

        // Devices that estimate the level from battery voltage jump up as soon as the charger is connected
        // (the charging voltage is higher). While charging, the shown level rises no faster than a real
        // battery can charge, starting from the level before the charger was connected.
        static int LimitChargeRise(DeviceState d, int pct)
        {
            if (!d.Charging || d.P.MaxChargeRate <= 0 || d.ChargeBasePct < 0) return pct;
            double mins = (DateTime.Now - d.ChargeBaseTime).TotalMinutes;
            int cap = d.ChargeBasePct + (int)Math.Floor(mins * d.P.MaxChargeRate);
            return Math.Min(pct, Math.Max(cap, d.ChargeBasePct));
        }

        // Right after the charger is removed many devices briefly report a wrong (often 100%) value.
        // 1) ignore readings for a few seconds after unplugging;
        // 2) on battery the level can't jump up: a rise of more than 10% needs a second reading to confirm it.
        static bool AcceptPercent(DeviceState d, int pct)
        {
            if ((DateTime.Now - d.UnplugAt).TotalSeconds < HoldAfterUnplugSeconds) return false;
            if (!d.Charging && d.Connected && d.Percent >= 0 && pct > d.Percent + 10)
            {
                if (d.PendingPct >= 0 && Math.Abs(d.PendingPct - pct) <= 3) { d.PendingPct = -1; return true; }
                d.PendingPct = pct;
                return false;
            }
            d.PendingPct = -1;
            return true;
        }

        // protocol = request: periodically sends the profile's (read-only) battery queries
        static void RequestLoop(DeviceState d, string path, int outLen, int featLen, bool[] alive)
        {
            var p = d.P;
            Thread.Sleep(800);
            while (alive[0])
            {
                foreach (var req in p.Requests)
                {
                    if (!alive[0]) return;
                    SendRequest(p, path, req, outLen, featLen);
                    Thread.Sleep(300);
                }
                DateTime until = DateTime.Now.AddSeconds(p.PollSeconds);
                while (alive[0] && DateTime.Now < until)
                    if (WaitWake(1000)) break;   // the user is back: ask right away
                // no answers for a while -> device switched off
                if (d.Connected && (DateTime.Now - d.LastUpdate).TotalSeconds > p.PollSeconds * 2.5 + 5)
                {
                    d.Connected = false;
                    Fire();
                }
            }
        }

        public static void SendRequest(Profile p, string path, byte[] req, int outLen, int featLen)
        {
            bool feature = p.RequestVia == "feature";
            int size = feature ? featLen : outLen;
            var buf = new byte[Math.Max(size, req.Length)];
            Array.Copy(req, buf, req.Length);
            // a separate handle: a synchronous write on the reading handle would wait for the read to finish
            using (var w = Native.CreateFile(path, 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (w.IsInvalid) { Dbg.Log(p.Id + ": can't open for writing, err " + Marshal.GetLastWin32Error()); return; }
                bool ok;
                if (feature) ok = Native.HidD_SetFeature(w, buf, buf.Length);
                else
                {
                    int written;
                    ok = Native.WriteFile(w, buf, buf.Length, out written, IntPtr.Zero);
                    if (!ok) ok = Native.HidD_SetOutputReport(w, buf, buf.Length);
                }
                if (!ok) Dbg.Log(p.Id + ": request failed, err " + Marshal.GetLastWin32Error());
            }
        }

        static bool IsCharging(Profile p, byte b)
        {
            return p.ChargingValues != null ? Array.IndexOf(p.ChargingValues, (int)b) >= 0 : (b & p.ChargingMask) != 0;
        }

        static bool Matches(int[] m, byte[] buf, int n)
        {
            if (n < m.Length) return false;
            for (int i = 0; i < m.Length; i++)
                if (m[i] >= 0 && buf[i] != m[i]) return false;
            return true;
        }

        // 0 = not ours, 1 = percentage report (or "offline"), 2 = charging-only report
        public static int Interpret(Profile p, byte[] buf, int n, out int pct, out int raw, out bool charging, out int chgRaw, out bool offline)
        {
            pct = -1; raw = -1; charging = false; chgRaw = -1; offline = false;
            if (n >= p.PercentLength && Matches(p.Match, buf, n))
            {
                if (p.OfflineByte >= 0 && buf[p.OfflineByte] == p.OfflineValue) { offline = true; return 1; }
                raw = buf[p.PercentByte] & p.PercentMask;
                if (raw > Math.Max(p.MaxValue, p.CalibratedMax) || raw < p.MinValue) return 0;
                int max = p.CalibratedMax > 0 ? p.CalibratedMax : p.MaxValue;
                if (p.MinValue > 0) pct = Math.Min(100, (int)Math.Round((raw - p.MinValue) * 100.0 / (max - p.MinValue)));
                else pct = Math.Min(100, max == 100 ? raw : (int)Math.Round(raw * 100.0 / max));
                if (p.ChargingByte >= 0 && p.ChargingMatch == null)
                {
                    chgRaw = buf[p.ChargingByte];
                    charging = IsCharging(p, buf[p.ChargingByte]);
                    // many mice send level 0 while on the cable (Attack Shark X11 and other 1D57 dongles):
                    // that is "charging, level unknown", not an empty battery
                    if (charging && raw == 0) { pct = -1; return 2; }
                }
                return 1;
            }
            if (p.ChargingMatch != null && p.ChargingByte >= 0 && p.ChargingByte < n && Matches(p.ChargingMatch, buf, n))
            {
                chgRaw = buf[p.ChargingByte];
                charging = IsCharging(p, buf[p.ChargingByte]);
                return 2;
            }
            return 0;
        }

    }
}
