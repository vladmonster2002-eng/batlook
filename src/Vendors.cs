// BatLook — built-in drivers for Logitech (HID++ 2.0) and Razer devices.
//
// Both only send documented READ commands (get battery level / charging state / device name).
// Protocol facts come from the public descriptions in Solaar (HID++) and OpenRazer (Razer reports);
// no code from those projects is used. Devices are found automatically: no profile needed.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace BatLook
{
    static class Vendors
    {
        static bool started;

        public static void Start()
        {
            if (started || Settings.Get("vendor_drivers", "1") == "0") return;
            started = true;
            var t1 = new Thread(Logitech.Loop) { IsBackground = true }; t1.Start();
            var t2 = new Thread(Razer.Loop) { IsBackground = true }; t2.Start();
            var t3 = new Thread(Xenta.Loop) { IsBackground = true }; t3.Start();
            var t4 = new Thread(Compx.Loop) { IsBackground = true }; t4.Start();
            var t5 = new Thread(DriverCore.Loop) { IsBackground = true }; t5.Start();
            var t6 = new Thread(SonixX66.Loop) { IsBackground = true }; t6.Start();
        }

        // devices found by the built-in drivers (no profile, no calibration)
        public static bool IsBuiltIn(string protocol)
        {
            return protocol == "logitech" || protocol == "razer" || protocol == "xenta" || protocol == "compx" ||
                   protocol == "drivercore" || protocol == "sonix";
        }

        public static string Label(string protocol)
        {
            switch (protocol)
            {
                case "bluetooth": return " · Bluetooth";
                case "logitech": return " · Logitech HID++";
                case "razer": return " · Razer";
                case "xenta": return " · Xenta";
                case "compx": return " · CompX";
                case "drivercore": return " · DriverCore";
                case "sonix": return " · Sonix";
                default: return "";
            }
        }

        public static string Slug(string s)
        {
            s = Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            return s.Length == 0 ? "device" : s;
        }

        // create the device on its first successful reading, then just update it
        public static void Report(string id, string name, string type, string source, int pct, bool charging)
        {
            if (pct < 0 || pct > 100) return;   // an impossible value is never shown: a wrong 0% is worse than none
            var d = Devices.Dynamic(id, () => new Profile { Id = id, Name = name, Type = type, Protocol = source, Source = source });
            if (!d.Charging && charging) { d.ChargeBasePct = d.Connected ? d.Percent : -1; d.ChargeBaseTime = DateTime.Now; }
            if (d.Charging && !charging) d.UnplugAt = DateTime.Now;
            // on the cable some mice report a few points less than before it was plugged in: never show a drop while charging
            if (charging && d.ChargeBasePct > pct) pct = d.ChargeBasePct;
            bool changed = d.Percent != pct || d.Charging != charging || !d.Connected;
            d.Percent = pct;
            d.Raw = d.Percent;
            d.Charging = charging;
            d.Connected = true;
            d.LastUpdate = DateTime.Now;
            Devices.Observe(d);
            if (changed) Devices.Notify();
        }

        public static void Lost(string id)
        {
            var d = Devices.Find(id);
            if (d != null && d.Connected) { d.Connected = false; d.Charging = false; Devices.Notify(); }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Logitech HID++ 2.0: Unifying / Bolt / Lightspeed receivers and directly connected devices.
    // Long reports (ID 0x11, 20 bytes) on the vendor collection (usage page FF00, usage 0002):
    //   [11] [device index] [feature index] [function << 4 | software id] [16 bytes of parameters]
    // Feature 0x0000 (root) function 0 maps a feature ID to its index on this device.
    // Battery: 0x1004 unified battery, 0x1000 battery status, 0x1001 battery voltage,
    // 0x1F20 ADC measurement (headsets: G733, G535, G PRO X...). Name: 0x0005.
    // Headsets carry HID++ on usage page FF43 / usage 0202 instead of FF00 / 0002.
    // ---------------------------------------------------------------------------------------------
    static class Logitech
    {
        const ushort Vid = 0x046D;
        const byte SwId = 0x0B;   // our software id: answers to other apps (G HUB, Options) are ignored

        class Link
        {
            public string Path;
            public int OutLen;
            public volatile bool Alive = true;
            readonly object sync = new object();
            readonly object callLock = new object();
            readonly List<byte[]> inbox = new List<byte[]>();
            SafeFileHandle read;

            public Action<Link, byte[]> OnEvent;

            public bool Open()
            {
                read = Native.CreateFile(Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (read.IsInvalid) return false;
                var t = new Thread(Reader) { IsBackground = true }; t.Start();
                return true;
            }

            void Reader()
            {
                var buf = new byte[20];
                try
                {
                    while (true)
                    {
                        int n;
                        if (!Native.ReadFile(read, buf, buf.Length, out n, IntPtr.Zero)) break;
                        if (n < 7 || buf[0] != 0x11) continue;
                        if ((buf[3] & 0x0F) == 0 && buf[2] != 0xFF)
                        {
                            // a notification the device sent by itself (software id 0), e.g. "battery changed"
                            var ev = new byte[n]; Array.Copy(buf, ev, n);
                            var h = OnEvent;
                            if (h != null) try { h(this, ev); } catch { }
                            continue;
                        }
                        if ((buf[3] & 0x0F) != SwId && !(buf[2] == 0xFF && (buf[4] & 0x0F) == SwId)) continue;
                        var copy = new byte[n]; Array.Copy(buf, copy, n);
                        lock (sync) { inbox.Add(copy); Monitor.PulseAll(sync); }
                    }
                }
                catch { }
                Alive = false;
                lock (sync) Monitor.PulseAll(sync);
            }

            // one request, waits for the matching answer; null on error or timeout
            public byte[] Call(byte dev, byte feat, byte fn, byte[] args, int timeoutMs)
            {
                lock (callLock)
                {
                    if (!Alive) return null;
                    lock (sync) inbox.Clear();
                    var req = new byte[Math.Max(OutLen, 20)];
                    req[0] = 0x11; req[1] = dev; req[2] = feat; req[3] = (byte)((fn << 4) | SwId);
                    if (args != null) Array.Copy(args, 0, req, 4, Math.Min(args.Length, 16));
                    using (var w = Native.CreateFile(Path, 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                    {
                        if (w.IsInvalid) return null;
                        int written;
                        if (!Native.WriteFile(w, req, req.Length, out written, IntPtr.Zero) && !Native.HidD_SetOutputReport(w, req, req.Length)) return null;
                    }
                    DateTime end = DateTime.Now.AddMilliseconds(timeoutMs);
                    lock (sync)
                    {
                        while (true)
                        {
                            foreach (var r in inbox)
                            {
                                if (r[1] != dev) continue;
                                if (r[2] == feat && r[3] == req[3]) { inbox.Clear(); return r; }
                                if (r[2] == 0xFF && r[3] == feat && r[4] == req[3]) { inbox.Clear(); return null; }   // HID++ 2.0 error
                            }
                            inbox.Clear();
                            int left = (int)(end - DateTime.Now).TotalMilliseconds;
                            if (left <= 0 || !Alive) return null;
                            Monitor.Wait(sync, left);
                        }
                    }
                }
            }
        }

        class Dev
        {
            public Link L;
            public byte Index;
            public string Id, Name, Type;
            public int BatFeature;      // 0x1004 / 0x1000 / 0x1001 / 0x1F20
            public byte BatIndex;
            public int Fails;
            public DateTime NextPoll;
        }

        // Battery is read rarely (every 10 minutes): the devices also announce changes by themselves,
        // and frequent requests keep a mouse from sleeping (advice from LGS Tray Battery / Solaar).
        const int PollMinutes = 10;
        const int RetrySeconds = 30;

        static readonly Dictionary<string, Link> links = new Dictionary<string, Link>();
        static readonly List<Dev> devs = new List<Dev>();

        static byte FeatureIndex(Link l, byte dev, int feature)
        {
            var r = l.Call(dev, 0x00, 0, new[] { (byte)(feature >> 8), (byte)feature }, 600);
            return r == null ? (byte)0 : r[4];
        }

        static string ReadName(Link l, byte dev)
        {
            byte fi = FeatureIndex(l, dev, 0x0005);
            if (fi == 0) return null;
            var r = l.Call(dev, fi, 0, null, 600);
            if (r == null) return null;
            int len = r[4];
            var bytes = new List<byte>();
            while (bytes.Count < len)
            {
                var f = l.Call(dev, fi, 1, new[] { (byte)bytes.Count }, 600);
                if (f == null) break;
                int got = 0;
                for (int i = 4; i < f.Length && bytes.Count < len; i++, got++) bytes.Add(f[i]);
                if (got == 0) break;
            }
            string name = Encoding.UTF8.GetString(bytes.ToArray()).TrimEnd('\0').Trim();
            return name.Length > 0 ? name : null;
        }

        static string ReadType(Link l, byte dev)
        {
            byte fi = FeatureIndex(l, dev, 0x0005);
            if (fi == 0) return "other";
            var r = l.Call(dev, fi, 2, null, 600);
            if (r == null) return "other";
            switch (r[4])
            {
                case 0: case 2: return "keyboard";
                case 3: case 4: case 5: return "mouse";
                case 8: return "headset";
                case 11: case 12: return "gamepad";
                default: return "other";
            }
        }

        // pct, charging; false if the device didn't answer
        static bool ReadBattery(Dev d, out int pct, out bool charging)
        {
            pct = -1; charging = false;
            var r = d.L.Call(d.Index, d.BatIndex, d.BatFeature == 0x1004 ? (byte)1 : (byte)0, null, 2000);   // a dozing radio needs up to ~0.5 s
            if (r == null) return false;
            return Parse(d, r, out pct, out charging);
        }

        // the reply to a battery request and the device's own battery notification have the same layout
        static bool Parse(Dev d, byte[] r, out int pct, out bool charging)
        {
            if (!ParseFeature(d.BatFeature, r, out pct, out charging)) return false;
            if ((d.BatFeature == 0x1001 || d.BatFeature == 0x1F20) && charging)
            {
                // on the charger the voltage is inflated: keep the level from before the cable (as Solaar and HaloBattery do)
                var s = Devices.Find(d.Id);
                if (s != null && s.Percent >= 0) pct = s.Charging && s.ChargeBasePct >= 0 ? s.ChargeBasePct : s.Percent;
            }
            return true;
        }

        public static bool ParseFeature(int feature, byte[] r, out int pct, out bool charging)
        {
            pct = -1; charging = false;
            if (r == null || r.Length < 7) return false;
            if (feature == 0x1004)
            {
                // state of charge %, level flags (1 critical, 2 low, 4 good, 8 full), charging status
                pct = r[4];
                if (pct == 0) pct = (r[5] & 8) != 0 ? 90 : (r[5] & 4) != 0 ? 50 : (r[5] & 2) != 0 ? 20 : (r[5] & 1) != 0 ? 5 : 0;
                int st = r[6];
                charging = st >= 1 && st <= 3;
                if (st == 3) pct = 100;
            }
            else if (feature == 0x1000)
            {
                // discharge level %, next level, status (0 discharging, 1 recharging, 2 almost full, 3 full, 4 slow recharge)
                pct = r[4];
                int st = r[6];
                charging = st >= 1 && st <= 4;
                if (st == 3) pct = 100;
                if (pct == 0 && !charging) return false;
            }
            else if (feature == 0x1F20)
            {
                // ADC measurement: voltage in mV (big endian) + flags (bit 0 = battery present / headset on, bit 1 = charging)
                int mv = (r[4] << 8) | r[5];
                if ((r[6] & 0x01) == 0) return false;          // headset off: no reading
                if (mv < 3000 || mv > 4500) return false;
                pct = FromVoltage(mv);
                charging = (r[6] & 0x02) != 0;
            }
            else
            {
                // voltage in mV (big endian) + flags (bit 7 = on charger)
                int mv = (r[4] << 8) | r[5];
                if (mv < 3000 || mv > 4500) return false;   // not a battery reading (device off / bad frame)
                pct = FromVoltage(mv);
                charging = (r[6] & 0x80) != 0;
            }
            return pct >= 0 && pct <= 100;
        }

        static void OnEvent(Link l, byte[] ev)
        {
            Dev d;
            lock (devs) d = devs.Find(x => x.L == l && x.Index == ev[1] && x.BatIndex == ev[2]);
            if (d == null) return;
            int pct; bool chg;
            if (!Parse(d, ev, out pct, out chg)) return;
            d.Fails = 0;
            d.NextPoll = DateTime.Now.AddMinutes(PollMinutes);
            Vendors.Report(d.Id, d.Name, d.Type, "logitech", pct, chg);
        }

        // typical Li-ion discharge curve: millivolts -> percent
        static readonly int[,] Curve = { { 4186, 100 }, { 4067, 90 }, { 3989, 80 }, { 3922, 70 }, { 3859, 60 }, { 3811, 50 },
                                          { 3778, 40 }, { 3751, 30 }, { 3717, 20 }, { 3671, 10 }, { 3646, 5 }, { 3579, 2 }, { 3500, 0 } };

        public static int FromVoltage(int mv)
        {
            if (mv >= Curve[0, 0]) return 100;
            for (int i = 1; i < Curve.GetLength(0); i++)
                if (mv >= Curve[i, 0])
                {
                    double t = (mv - Curve[i, 0]) / (double)(Curve[i - 1, 0] - Curve[i, 0]);
                    return (int)Math.Round(Curve[i, 1] + t * (Curve[i - 1, 1] - Curve[i, 1]));
                }
            return 0;
        }

        // look for a battery-reporting device behind this index
        static Dev Probe(Link l, byte index)
        {
            // root ping (function 1): HID++ 2.0 devices answer, empty receiver slots don't
            if (l.Call(index, 0x00, 1, new byte[] { 0, 0, 0x5A }, 500) == null) return null;
            foreach (int f in new[] { 0x1004, 0x1000, 0x1001, 0x1F20 })
            {
                byte fi = FeatureIndex(l, index, f);
                if (fi == 0) continue;
                var d = new Dev { L = l, Index = index, BatFeature = f, BatIndex = fi };
                d.Name = ReadName(l, index) ?? ("Logitech #" + index);
                d.Type = ReadType(l, index);
                if (d.Type == "other" && f == 0x1F20) d.Type = "headset";   // ADC measurement is the headsets' battery feature
                d.Id = "logi-" + Vendors.Slug(d.Name);
                return d;
            }
            return null;
        }

        public static void Loop()
        {
            Thread.Sleep(2500);
            DateTime nextScan = DateTime.MinValue;
            while (true)
            {
                try
                {
                    if (DateTime.Now >= nextScan)
                    {
                        nextScan = DateTime.Now.AddMinutes(2);
                        Scan();
                    }
                    Dev[] all;
                    lock (devs) all = devs.ToArray();
                    foreach (var d in all)
                    {
                        if (DateTime.Now < d.NextPoll && d.L.Alive) continue;
                        int pct; bool chg;
                        if (d.L.Alive && ReadBattery(d, out pct, out chg))
                        {
                            d.Fails = 0;
                            d.NextPoll = DateTime.Now.AddMinutes(PollMinutes);
                            Vendors.Report(d.Id, d.Name, d.Type, "logitech", pct, chg);
                        }
                        else if (++d.Fails >= 3 || !d.L.Alive)
                        {
                            Vendors.Lost(d.Id);
                            lock (devs) devs.Remove(d);   // found again by the next scan when it wakes up
                        }
                        else d.NextPoll = DateTime.Now.AddSeconds(RetrySeconds);
                    }
                }
                catch (Exception ex) { Dbg.Log("logitech: " + ex.Message); }
                if (Devices.WaitWake(15000))
                {
                    // the user is back at the computer: read everything now
                    lock (devs) foreach (var d in devs) d.NextPoll = DateTime.MinValue;
                    nextScan = DateTime.MinValue;
                }
            }
        }

        static void Scan()
        {
            foreach (var key in new List<string>(links.Keys)) if (!links[key].Alive) links.Remove(key);
            foreach (var h in Hid.Enumerate())
            {
                bool hidpp = (h.UsagePage == 0xFF00 && h.Usage == 0x0002) || (h.UsagePage == 0xFF43 && h.Usage == 0x0202);
                if (h.Vid != Vid || !hidpp || h.InLen != 20) continue;
                Link l;
                if (!links.TryGetValue(h.Path, out l))
                {
                    l = new Link { Path = h.Path, OutLen = h.OutLen, OnEvent = OnEvent };
                    if (!l.Open()) continue;
                    links[h.Path] = l;
                    Dbg.Log("logitech: HID++ channel " + h.Pid.ToString("X4") + " " + h.Product);
                }
                // 0xFF = the device itself (cable / Bluetooth), 1..6 = devices paired to a receiver
                foreach (byte idx in new byte[] { 0xFF, 1, 2, 3, 4, 5, 6 })
                {
                    bool have;
                    lock (devs) have = devs.Exists(x => x.L == l && x.Index == idx);
                    if (have) continue;
                    var d = Probe(l, idx);
                    if (d == null) continue;
                    lock (devs) have = devs.Exists(x => x.Id == d.Id);
                    if (have) continue;   // same device seen through another channel
                    Dbg.Log("logitech: found " + d.Name + " (" + d.Type + ") index " + idx.ToString("X2") + " battery feature " + d.BatFeature.ToString("X4"));
                    lock (devs) devs.Add(d);
                }
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Razer: 90-byte feature report (91 with report ID 0) on the device's control interface:
    //   [status] [transaction id] [remaining packets x2] [protocol type] [data size] [class] [command]
    //   [80 bytes of arguments] [crc = xor of bytes 2..87] [reserved]
    // Battery level: class 07 command 80 (args[1] = 0..255). Charging: class 07 command 84 (args[1] = 1).
    // Only models known to have a battery are queried (list from OpenRazer's device descriptions).
    // ---------------------------------------------------------------------------------------------
    static class Razer
    {
        const ushort Vid = 0x1532;

        // product id | type | model (wired, wireless and receiver ids of one model share the model name)
        static readonly string[] Known =
        {
            "001F|mouse|Razer Naga Epic",
            "0024|mouse|Razer Mamba 2012",
            "0025|mouse|Razer Mamba 2012",
            "0032|mouse|Razer Ouroboros",
            "003E|mouse|Razer Naga Epic Chroma",
            "003F|mouse|Razer Naga Epic Chroma",
            "0044|mouse|Razer Mamba Chroma",
            "0045|mouse|Razer Mamba Chroma",
            "0059|mouse|Razer Lancehead",
            "005A|mouse|Razer Lancehead",
            "0062|mouse|Razer Atheris",
            "006F|mouse|Razer Lancehead Wireless",
            "0070|mouse|Razer Lancehead Wireless",
            "0072|mouse|Razer Mamba Wireless",
            "0073|mouse|Razer Mamba Wireless",
            "0077|mouse|Razer Pro Click",
            "007A|mouse|Razer Viper Ultimate",
            "007B|mouse|Razer Viper Ultimate",
            "007C|mouse|Razer DeathAdder V2 Pro",
            "007D|mouse|Razer DeathAdder V2 Pro",
            "0080|mouse|Razer Pro Click",
            "0083|mouse|Razer Basilisk X HyperSpeed",
            "0086|mouse|Razer Basilisk Ultimate",
            "0088|mouse|Razer Basilisk Ultimate",
            "008F|mouse|Razer Naga Pro",
            "0090|mouse|Razer Naga Pro",
            "0094|mouse|Razer Orochi V2",
            "0095|mouse|Razer Orochi V2",
            "009A|mouse|Razer Pro Click Mini",
            "009C|mouse|Razer DeathAdder V2 X HyperSpeed",
            "009E|mouse|Razer Viper Mini SE",
            "009F|mouse|Razer Viper Mini SE",
            "00A5|mouse|Razer Viper V2 Pro",
            "00A6|mouse|Razer Viper V2 Pro",
            "00A7|mouse|Razer Naga V2 Pro",
            "00A8|mouse|Razer Naga V2 Pro",
            "00AA|mouse|Razer Basilisk V3 Pro",
            "00AB|mouse|Razer Basilisk V3 Pro",
            "00AF|mouse|Razer Cobra Pro",
            "00B0|mouse|Razer Cobra Pro",
            "00B3|mouse|Razer HyperPolling Wireless Dongle",
            "00B4|mouse|Razer Naga V2 HyperSpeed",
            "00B6|mouse|Razer DeathAdder V3 Pro",
            "00B7|mouse|Razer DeathAdder V3 Pro",
            "00B8|mouse|Razer Viper V3 HyperSpeed",
            "00B9|mouse|Razer Basilisk V3 X HyperSpeed",
            "00BE|mouse|Razer DeathAdder V4 Pro",
            "00BF|mouse|Razer DeathAdder V4 Pro",
            "00C0|mouse|Razer Viper V3 Pro",
            "00C1|mouse|Razer Viper V3 Pro",
            "00C2|mouse|Razer DeathAdder V3 Pro",
            "00C3|mouse|Razer DeathAdder V3 Pro",
            "00C4|mouse|Razer DeathAdder V3 HyperSpeed",
            "00C5|mouse|Razer DeathAdder V3 HyperSpeed",
            "00C7|mouse|Razer Pro Click V2 Vertical Edition",
            "00C8|mouse|Razer Pro Click V2 Vertical Edition",
            "00CC|mouse|Razer Basilisk V3 Pro 35K",
            "00CD|mouse|Razer Basilisk V3 Pro 35K",
            "00D0|mouse|Razer Pro Click V2",
            "00D1|mouse|Razer Pro Click V2",
            "00D3|mouse|Razer Basilisk Mobile",
            "00D4|mouse|Razer Basilisk Mobile",
            "00D6|mouse|Razer Basilisk V3 Pro 35K Phantom Green Edition",
            "00D7|mouse|Razer Basilisk V3 Pro 35K Phantom Green Edition",
            "00DA|mouse|Razer Cobra HyperSpeed",
            "00DB|mouse|Razer Cobra HyperSpeed",
            "00DE|mouse|Razer Viper V3 Pro SE",
            "00DF|mouse|Razer Viper V3 Pro SE",
            "00E0|mouse|Razer Orochi V2 (2026)",
            "00E5|mouse|Razer Viper V4 Pro",
            "00E6|mouse|Razer Viper V4 Pro",
            "0258|keyboard|Razer BlackWidow V3 Mini HyperSpeed",
            "025A|keyboard|Razer BlackWidow V3 Pro",
            "025C|keyboard|Razer BlackWidow V3 Pro",
            "0271|keyboard|Razer BlackWidow V3 Mini HyperSpeed",
            "0290|keyboard|Razer DeathStalker V2 Pro",
            "0292|keyboard|Razer DeathStalker V2 Pro",
            "0296|keyboard|Razer DeathStalker V2 Pro TKL",
            "0298|keyboard|Razer DeathStalker V2 Pro TKL",
            "02B9|keyboard|Razer BlackWidow V4 Mini HyperSpeed",
            "02BA|keyboard|Razer BlackWidow V4 Mini HyperSpeed",
            "02CD|keyboard|Razer Joro",
            "02D2|keyboard|Razer BlackWidow V4 Low-profile Tenkeyless HyperSpeed",
            "02D4|keyboard|Razer BlackWidow V4 Low-profile Tenkeyless HyperSpeed",
            "02D5|keyboard|Razer BlackWidow V4 Tenkeyless HyperSpeed",
            "02D7|keyboard|Razer BlackWidow V4 Tenkeyless HyperSpeed",
        };

        class Model { public string Type, Name; }
        static Dictionary<ushort, Model> models;

        static Dictionary<ushort, Model> Models()
        {
            if (models != null) return models;
            var m = new Dictionary<ushort, Model>();
            foreach (var s in Known)
            {
                var p = s.Split('|');
                m[Convert.ToUInt16(p[0], 16)] = new Model { Type = p[1], Name = p[2] };
            }
            return models = m;
        }

        // transaction ids differ between generations; the one that worked is remembered per product id
        static readonly Dictionary<ushort, byte> txFor = new Dictionary<ushort, byte>();
        static readonly byte[] TxTry = { 0x1F, 0xFF, 0x3F };

        static byte[] Packet(byte tx, byte cls, byte cmd, byte size)
        {
            var b = new byte[91];          // b[0] = report id 0, then the 90-byte report
            b[2] = tx; b[6] = size; b[7] = cls; b[8] = cmd;
            byte crc = 0;
            for (int i = 3; i < 89; i++) crc ^= b[i];   // report bytes 2..87
            b[89] = crc;
            return b;
        }

        // returns args[1] of the answer, or -1
        static int Query(SafeFileHandle h, byte tx, byte cls, byte cmd)
        {
            var req = Packet(tx, cls, cmd, 0x02);
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (!Native.HidD_SetFeature(h, req, req.Length)) return -1;
                Thread.Sleep(60 + attempt * 40);
                var resp = new byte[91];
                if (!Native.HidD_GetFeature(h, resp, resp.Length)) return -1;
                int v = ParseResponse(resp, cls, cmd);
                if (v == -2) continue;   // busy: ask again
                return v;
            }
            return -1;
        }

        // args[1] of a 91-byte answer (with report id 0 in front); -2 = busy, -1 = failed / not this command
        public static int ParseResponse(byte[] resp, byte cls, byte cmd)
        {
            if (resp == null || resp.Length < 11) return -1;
            if (resp[1] == 0x01) return -2;
            if (resp[1] != 0x02 || resp[7] != cls || resp[8] != cmd) return -1;
            return resp[10];
        }

        public static int Percent(int level255) { return (int)Math.Round(level255 * 100.0 / 255); }

        static bool Read(string path, ushort pid, out int pct, out bool charging)
        {
            pct = -1; charging = false;
            var h = Native.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) { h.Dispose(); h = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); }
            using (h)
            {
                if (h.IsInvalid) return false;
                byte known;
                var order = new List<byte>();
                if (txFor.TryGetValue(pid, out known)) order.Add(known);
                foreach (var t in TxTry) if (!order.Contains(t)) order.Add(t);
                foreach (var tx in order)
                {
                    int lvl = Query(h, tx, 0x07, 0x80);
                    if (lvl < 0) continue;
                    txFor[pid] = tx;
                    pct = Percent(lvl);
                    charging = Query(h, tx, 0x07, 0x84) == 1;
                    return true;
                }
            }
            return false;
        }

        public static void Loop()
        {
            Thread.Sleep(3000);
            var lastOk = new Dictionary<string, DateTime>();
            var badPath = new Dictionary<string, DateTime>();
            while (true)
            {
                try
                {
                    var ms = Models();
                                        var done = new List<string>();
                    foreach (var h in Hid.Enumerate())
                    {
                        Model m;
                        if (h.Vid != Vid || h.FeatLen != 91 || !ms.TryGetValue(h.Pid, out m)) continue;
                        string id = "razer-" + Vendors.Slug(m.Name.Replace("Razer ", ""));
                        if (done.Contains(id)) continue;
                        DateTime until;
                        if (badPath.TryGetValue(h.Path, out until) && DateTime.Now < until) continue;
                        int pct; bool chg;
                        if (Read(h.Path, h.Pid, out pct, out chg))
                        {
                            done.Add(id);
                            if (!lastOk.ContainsKey(id)) Dbg.Log("razer: " + m.Name + " " + h.Pid.ToString("X4") + " " + pct + "%" + (chg ? " charging" : ""));
                            lastOk[id] = DateTime.Now;
                            Vendors.Report(id, m.Name, m.Type, "razer", pct, chg);
                        }
                        else badPath[h.Path] = DateTime.Now.AddMinutes(lastOk.ContainsKey(id) ? 0 : 5);   // not the control interface
                    }
                    foreach (var id in new List<string>(lastOk.Keys))
                        if (!done.Contains(id)) Vendors.Lost(id);   // asleep, switched off or unplugged
                }
                catch (Exception ex) { Dbg.Log("razer: " + ex.Message); }
                Devices.WaitWake(60000);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Xenta / Beken BK3633 receivers (VID 1D57) — Attack Shark X11 / X3 Max / R1 / X6, Inphic, Delux.
    // The dongle sends 5-byte event reports by itself on usage page 000A: [03] [model] [40] [state] [level].
    //   state 01 = on battery, 02 = fully charged (shows 100%), 03 = charging (the level stays as it was)
    // Model shapes (decoded and confirmed on hardware by the HaloBattery project, MIT — see THIRD_PARTY_NOTICES.md):
    //   55 = Attack Shark X11 (handled by its devices.ini profile), 4E = X3 Max (there 02 means "charging"),
    //   10 = R1 / X6 generation: the level byte counts tens (0a = 100%),
    //   95 / 90 / 93 / 99 = Inphic In9 Pro (receiver FA65), 3F = Delux M900 Pro (FA65).
    // Listen-only: nothing is ever sent.
    // ---------------------------------------------------------------------------------------------
    static class Xenta
    {
        const ushort Vid = 0x1D57;

        static readonly Dictionary<int, string> Models = new Dictionary<int, string>
        {
            { 0x55, "Attack Shark X11" },
            { 0x4E, "Attack Shark X3 Max" },
            { 0x10, "Attack Shark R1 / X6" },
            { 0x95, "Inphic In9 Pro" }, { 0x90, "Inphic In9 Pro" }, { 0x93, "Inphic In9 Pro" }, { 0x99, "Inphic In9 Pro" },
            { 0x3F, "Delux M900 Pro" },
        };

        static readonly Dictionary<string, bool> listening = new Dictionary<string, bool>();
        static readonly Dictionary<string, DateTime> lastSeen = new Dictionary<string, DateTime>();

        public static void Loop()
        {
            Thread.Sleep(2000);
            while (true)
            {
                try
                {
                    foreach (var h in Hid.Enumerate())
                    {
                        if (h.Vid != Vid || h.UsagePage != 0x000A || h.InLen != 5) continue;
                        lock (listening) { if (listening.ContainsKey(h.Path)) continue; listening[h.Path] = true; }
                        var info = h;
                        var t = new Thread(() => Listen(info)) { IsBackground = true }; t.Start();
                    }
                    // a device that stopped talking for 3 minutes is asleep or off
                    lock (lastSeen)
                        foreach (var id in new List<string>(lastSeen.Keys))
                            if ((DateTime.Now - lastSeen[id]).TotalMinutes > 3) { Vendors.Lost(id); lastSeen.Remove(id); }
                }
                catch (Exception ex) { Dbg.Log("xenta: " + ex.Message); }
                Devices.WaitWake(15000);
            }
        }

        // level and charging from one event, or false when it is not a battery event
        public static bool Parse(byte[] buf, int n, out int model, out int level, out bool charging)
        {
            model = -1; level = -1; charging = false;
            if (n < 5 || buf[0] != 0x03 || buf[2] != 0x40) return false;
            model = buf[1];
            int st = buf[3], v = buf[4];
            if (st < 1 || st > 3) return false;
            if (model == 0x10) { if (st == 1 && (v < 1 || v > 10)) return false; v *= 10; }   // R1 / X6: tens
            else if (st == 1 && (v < 1 || v > 100)) return false;   // 0 or above 100 on a battery frame: refused
            if (st == 1) level = v;
            else if (st == 2 && model != 0x4E) { charging = true; level = 100; }
            else { charging = true; level = -1; }   // charging: the level from before the cable stays (as in the vendor apps)
            return true;
        }

        static readonly Dictionary<string, int> lastLevel = new Dictionary<string, int>();

        static void Listen(HidInfo h)
        {
            try
            {
                using (var rh = Native.CreateFile(h.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (rh.IsInvalid) return;
                    var buf = new byte[5];
                    while (true)
                    {
                        int n;
                        if (!Native.ReadFile(rh, buf, 5, out n, IntPtr.Zero)) break;
                        int model, level; bool chg;
                        if (!Parse(buf, n, out model, out level, out chg)) continue;
                        if (model == 0x55) continue;                  // X11: its own profile
                        string name;
                        if (!Models.TryGetValue(model, out name)) name = L.T("Беспроводная мышь") + " (Xenta " + model.ToString("X2") + ")";
                        string id = "xenta-" + model.ToString("x2");
                        lock (lastLevel)
                        {
                            if (level >= 0) lastLevel[id] = level;
                            else if (!lastLevel.TryGetValue(id, out level)) continue;   // charging, level not known yet
                        }
                        lock (lastSeen)
                        {
                            if (!lastSeen.ContainsKey(id)) Dbg.Log("xenta: model " + model.ToString("X2") + " on " + h.Pid.ToString("X4") + ": " + level + "%");
                            lastSeen[id] = DateTime.Now;
                        }
                        Vendors.Report(id, name, "mouse", "xenta", level, chg);
                    }
                }
            }
            catch { }
            finally { lock (listening) listening.Remove(h.Path); }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // CompX platform mice (VID 3554 and 373B): ATK / VXE, Kysona, Pulsar and many other brands.
    // 17-byte report 08 on the vendor interface: [08] [command] [14 bytes] [checksum = 55 - sum of bytes 0..15].
    // Command 04 = get power: answer byte 6 = percent (0..100), byte 7 = charging (0/1).
    // Command 03 = status: byte 6 = 1 when the mouse is reachable (0 = dongle without mouse).
    // Both are read-only "get" commands — the same ones the Linux kernel drivers (hid-kysona, hid-pulsar) send.
    // ---------------------------------------------------------------------------------------------
    static class Compx
    {
        static readonly ushort[] Vids = { 0x3554, 0x373B };

        class Link
        {
            public HidInfo H;
            public volatile bool Alive = true;
            readonly object sync = new object();
            readonly List<byte[]> inbox = new List<byte[]>();
            SafeFileHandle read;

            public bool Open()
            {
                read = Native.CreateFile(H.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (read.IsInvalid) return false;
                var t = new Thread(Reader) { IsBackground = true }; t.Start();
                return true;
            }

            void Reader()
            {
                var buf = new byte[Math.Max(17, H.InLen)];
                try
                {
                    while (true)
                    {
                        int n;
                        if (!Native.ReadFile(read, buf, buf.Length, out n, IntPtr.Zero)) break;
                        if (n < 17 || buf[0] != 0x08) continue;
                        var copy = new byte[n]; Array.Copy(buf, copy, n);
                        lock (sync) { inbox.Add(copy); Monitor.PulseAll(sync); }
                    }
                }
                catch { }
                Alive = false;
                lock (sync) Monitor.PulseAll(sync);
            }

            public byte[] Call(byte cmd, int timeoutMs)
            {
                var req = new byte[Math.Max(17, H.OutLen)];
                req[0] = 0x08; req[1] = cmd;
                int sum = 0;
                for (int i = 0; i < 16; i++) sum += req[i];
                req[16] = (byte)((0x55 - sum) & 0xFF);
                lock (sync) inbox.Clear();
                using (var w = Native.CreateFile(H.Path, 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (w.IsInvalid) return null;
                    int written;
                    if (!Native.HidD_SetOutputReport(w, req, req.Length) && !Native.WriteFile(w, req, req.Length, out written, IntPtr.Zero)) return null;
                }
                DateTime end = DateTime.Now.AddMilliseconds(timeoutMs);
                lock (sync)
                {
                    while (true)
                    {
                        foreach (var r in inbox)
                            if (r[1] == cmd && Valid(r)) { inbox.Clear(); return r; }
                        inbox.Clear();
                        int left = (int)(end - DateTime.Now).TotalMilliseconds;
                        if (left <= 0 || !Alive) return null;
                        Monitor.Wait(sync, left);
                    }
                }
            }

            static bool Valid(byte[] r)
            {
                int sum = 0;
                for (int i = 0; i < 16; i++) sum += r[i];
                return (byte)((0x55 - sum) & 0xFF) == r[16];
            }
        }

        static readonly Dictionary<string, Link> links = new Dictionary<string, Link>();
        static readonly Dictionary<string, DateTime> ignore = new Dictionary<string, DateTime>();

        // answer to the power query: 08 04 .. [6] level [7] cable/charging .. [16] checksum
        public static bool ParsePower(byte[] r, out int level, out bool charging)
        {
            level = -1; charging = false;
            if (r == null || r.Length < 17 || r[0] != 0x08 || r[1] != 0x04) return false;
            int sum = 0;
            for (int i = 0; i < 16; i++) sum += r[i];
            if ((byte)((0x55 - sum) & 0xFF) != r[16]) return false;
            if (r[6] > 100) return false;
            level = r[6]; charging = r[7] != 0;
            return true;
        }

        // dongles often call themselves just "2.4G receiver": then a neutral name (the user can rename it)
        static bool Generic(HidInfo h)
        {
            string p = (h.Product ?? "").Trim();
            return p.Length == 0 || Regex.IsMatch(p, "receiver|dongle|2\\.4g|wireless device|usb device", RegexOptions.IgnoreCase);
        }

        // receivers whose model is known (confirmed on hardware by HaloBattery, MIT); wired and wireless ids share a name
        static readonly Dictionary<int, string> Known = new Dictionary<int, string>
        {
            { 0x3554FB44, "Attack Shark R11 Ultra" },
            { 0x3554FB08, "IO Aurora" }, { 0x3554FB09, "IO Aurora" },
            { 0x3554F510, "LAMZU Thorn" },
            { 0x3554F57C, "Kysona M600" }, { 0x3554F57D, "Kysona M600" },
            { 0x3554F58F, "ATK VXE R1 SE+" }, { 0x373B1085, "ATK VXE R1 SE+" },
        };

        static string KnownName(HidInfo h)
        {
            string n;
            return Known.TryGetValue((h.Vid << 16) | h.Pid, out n) ? n : null;
        }

        static string NameOf(HidInfo h)
        {
            string k = KnownName(h);
            if (k != null) return k;
            return Generic(h) ? L.T("Беспроводная мышь") + " (" + h.Vid.ToString("X4") + ":" + h.Pid.ToString("X4") + ")" : h.Product.Trim();
        }

        static string IdOf(HidInfo h)
        {
            string k = KnownName(h);
            if (k != null) return "compx-" + Vendors.Slug(k);
            return "compx-" + (Generic(h) ? h.Vid.ToString("x4") + "-" + h.Pid.ToString("x4") : Vendors.Slug(h.Product));
        }

        public static void Loop()
        {
            Thread.Sleep(3500);
            while (true)
            {
                try
                {
                    foreach (var key in new List<string>(links.Keys)) if (!links[key].Alive) links.Remove(key);
                    foreach (var h in Hid.Enumerate())
                    {
                        if (Array.IndexOf(Vids, h.Vid) < 0 || h.InLen != 17 || h.OutLen != 17) continue;
                        if (links.ContainsKey(h.Path)) continue;
                        DateTime until;
                        if (ignore.TryGetValue(h.Path, out until) && DateTime.Now < until) continue;
                        var l = new Link { H = h };
                        if (l.Open()) links[h.Path] = l;
                    }
                    var done = new List<string>();
                    foreach (var l in new List<Link>(links.Values))
                    {
                        string name = NameOf(l.H);
                        string id = IdOf(l.H);
                        if (done.Contains(id)) continue;
                        // only the power query (04), as in the hardware-confirmed implementations
                        var pw = l.Call(0x04, 800);
                        int lvl; bool pchg;
                        if (pw == null || !ParsePower(pw, out lvl, out pchg))
                        {
                            Vendors.Lost(id);
                            if (pw == null && Devices.Find(id) == null) { links.Remove(l.H.Path); ignore[l.H.Path] = DateTime.Now.AddMinutes(10); }   // never answered: not this protocol
                            continue;
                        }
                        done.Add(id);
                        if (Devices.Find(id) == null) Dbg.Log("compx: " + name + " " + l.H.Vid.ToString("X4") + ":" + l.H.Pid.ToString("X4") + " " + pw[6] + "%");
                        Vendors.Report(id, name, "mouse", "compx", lvl, pchg);
                    }
                }
                catch (Exception ex) { Dbg.Log("compx: " + ex.Message); }
                Devices.WaitWake(30000);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // "DriverCore" receivers (VID 373E): Attack Shark R5 Ultra, Arbiter Studio Akitsu.
    // 65-byte feature report 0: request bytes [3]=02 [4]=02 [6]=83 (read battery), then a feature read of report 0.
    // Reply: [1] status A1/A2 = answered, A0 = mouse asleep; [4]=02 [6]=83; [7]/[8] = charging flag and level
    // (their order differs between models: the byte that is 0/1 is the flag). Read-only.
    // Facts: HaloBattery (MIT) attackshark_r5 / arbiter providers, from the vendor's WebHID driver.
    // ---------------------------------------------------------------------------------------------
    static class DriverCore
    {
        const ushort Vid = 0x373E;

        static readonly Dictionary<int, string> Models = new Dictionary<int, string>
        {
            { 0x0047, "Attack Shark R5 Ultra" },
            { 0x0009, "Arbiter Studio Akitsu" }, { 0x000A, "Arbiter Studio Akitsu" },
            { 0x0038, "Arbiter Studio Akitsu 3950" }, { 0x0039, "Arbiter Studio Akitsu 3950" },
            { 0x0066, "Arbiter Studio Akitsu Medium" }, { 0x0067, "Arbiter Studio Akitsu Medium" },
        };

        // level, charging; 0 = answered, 1 = asleep, -1 = no valid reply
        static int Ask(string path, out int level, out bool charging)
        {
            level = -1; charging = false;
            var h = Native.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) { h.Dispose(); h = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); }
            using (h)
            {
                if (h.IsInvalid) return -1;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    var req = new byte[65];
                    req[3] = 2; req[4] = 2; req[6] = 0x83;
                    if (!Native.HidD_SetFeature(h, req, req.Length)) return -1;
                    Thread.Sleep(50);
                    var r = new byte[65];
                    if (!Native.HidD_GetFeature(h, r, r.Length)) return -1;
                    int st = ParseReply(r, out level, out charging);
                    if (st >= 0) return st;
                }
            }
            return -1;
        }

        // 0 = level and charging read, 1 = mouse asleep, -1 = not a valid battery reply
        public static int ParseReply(byte[] r, out int level, out bool charging)
        {
            level = -1; charging = false;
            if (r == null || r.Length < 9 || r[4] != 2 || r[6] != 0x83) return -1;
            if (r[1] == 0xA0) return 1;
            if (r[1] != 0xA1 && r[1] != 0xA2) return -1;
            int a = r[7], b = r[8];
            if ((a == 0 || a == 1) && b <= 100) { level = b; charging = a == 1; return 0; }
            if ((b == 0 || b == 1) && a <= 100) { level = a; charging = b == 1; return 0; }
            return -1;
        }

        public static void Loop()
        {
            Thread.Sleep(4000);
            var good = new Dictionary<int, string>();   // pid -> path of the collection that answered
            var known = new List<string>();
            while (true)
            {
                try
                {
                    var done = new List<string>();
                    var byPid = new Dictionary<int, List<HidInfo>>();
                    foreach (var h in Hid.Enumerate())
                    {
                        if (h.Vid != Vid || !Models.ContainsKey(h.Pid) || h.FeatLen != 65) continue;
                        if (!byPid.ContainsKey(h.Pid)) byPid[h.Pid] = new List<HidInfo>();
                        byPid[h.Pid].Add(h);
                    }
                    foreach (var kv in byPid)
                    {
                        string name = Models[kv.Key];
                        string id = "drivercore-" + Vendors.Slug(name);
                        if (done.Contains(id)) continue;
                        var list = kv.Value;
                        string remembered;
                        if (good.TryGetValue(kv.Key, out remembered)) list.Sort((x, y) => (x.Path == remembered ? 0 : 1) - (y.Path == remembered ? 0 : 1));
                        else list.Sort((x, y) => (y.UsagePage == 0xFF00 ? 1 : 0) - (x.UsagePage == 0xFF00 ? 1 : 0));
                        int state = -1;
                        foreach (var h in list)
                        {
                            int level; bool chg;
                            state = Ask(h.Path, out level, out chg);
                            if (state == 0)
                            {
                                good[kv.Key] = h.Path;
                                done.Add(id);
                                if (!known.Contains(id)) { known.Add(id); Dbg.Log("drivercore: " + name + " " + level + "%"); }
                                Vendors.Report(id, name, "mouse", "drivercore", level, chg);
                                break;
                            }
                            if (state == 1) break;
                        }
                        if (state != 0) Vendors.Lost(id);
                    }
                    foreach (var id in known) if (!done.Contains(id)) Vendors.Lost(id);
                }
                catch (Exception ex) { Dbg.Log("drivercore: " + ex.Message); }
                Devices.WaitWake(60000);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Attack Shark X66 keyboard on its Sonix receiver (0C45:FEFE, product string "X66").
    // 33-byte output report on usage page FF60 / usage 0061: [00] [20 01] [zeros] [byte sum];
    // the answer repeats 20 01 00 and carries the level in the next byte. The keyboard answers in 2.4 GHz
    // mode only, and the first request after it sleeps may only wake it. Charging is not reported.
    // Facts: HaloBattery (MIT) attackshark_x66 provider, from the ajazz-ak980-v2-linux protocol notes.
    // ---------------------------------------------------------------------------------------------
    static class SonixX66
    {
        const ushort Vid = 0x0C45, Pid = 0xFEFE;
        const string Id = "attackshark-x66", Name = "Attack Shark X66";

        static int Ask(HidInfo info)
        {
            using (var h = Native.CreateFile(info.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return -1;
                var req = new byte[Math.Max(33, info.OutLen)];
                req[1] = 0x20; req[2] = 0x01;
                int sum = 0;
                for (int i = 0; i < 32; i++) sum += req[i];
                req[32] = (byte)sum;
                int written;
                if (!Native.WriteFile(h, req, req.Length, out written, IntPtr.Zero) && !Native.HidD_SetOutputReport(h, req, req.Length)) return -1;
                int level = -1;
                var done = new ManualResetEvent(false);
                var t = new Thread(() =>
                {
                    var buf = new byte[Math.Max(33, info.InLen)];
                    try
                    {
                        for (int k = 0; k < 8 && level < 0; k++)
                        {
                            int n;
                            if (!Native.ReadFile(h, buf, buf.Length, out n, IntPtr.Zero)) break;
                            level = ParseReply(buf, n);
                        }
                    }
                    catch { }
                    done.Set();
                }) { IsBackground = true };
                t.Start();
                done.WaitOne(2500);
                try { Native.CancelIoEx(h, IntPtr.Zero); } catch { }
                done.WaitOne(500);
                return level;
            }
        }

        // the level from an answer (with or without the report id in front), or -1
        public static int ParseReply(byte[] buf, int n)
        {
            for (int off = 0; off <= 1; off++)
                if (n >= off + 4 && buf[off] == 0x20 && buf[off + 1] == 0x01 && buf[off + 2] == 0x00 && buf[off + 3] <= 100)
                    return buf[off + 3];
            return -1;
        }

        public static void Loop()
        {
            Thread.Sleep(4500);
            bool seen = false;
            int misses = 0;
            while (true)
            {
                try
                {
                    int level = -1;
                    bool present = false;
                    foreach (var h in Hid.Enumerate())
                    {
                        if (h.Vid != Vid || h.Pid != Pid || h.UsagePage != 0xFF60 || h.Usage != 0x0061) continue;
                        if ((h.Product ?? "").IndexOf("X66", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        present = true;
                        level = Ask(h);
                        if (level >= 0) break;
                    }
                    if (level >= 0)
                    {
                        misses = 0;
                        if (!seen) { seen = true; Dbg.Log("x66: " + level + "%"); }
                        Vendors.Report(Id, Name, "keyboard", "sonix", level, false);
                    }
                    else if (!present || ++misses >= 3) Vendors.Lost(Id);   // the first silent poll may only have woken it
                }
                catch (Exception ex) { Dbg.Log("x66: " + ex.Message); }
                Devices.WaitWake(60000);
            }
        }
    }
}
