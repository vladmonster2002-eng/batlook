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
        }

        // devices found by the built-in drivers (no profile, no calibration)
        public static bool IsBuiltIn(string protocol)
        {
            return protocol == "logitech" || protocol == "razer" || protocol == "xenta" || protocol == "compx";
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
            var d = Devices.Dynamic(id, () => new Profile { Id = id, Name = name, Type = type, Protocol = source, Source = source });
            bool changed = d.Percent != pct || d.Charging != charging || !d.Connected;
            if (!d.Charging && charging) { d.ChargeBasePct = d.Percent; d.ChargeBaseTime = DateTime.Now; }
            if (d.Charging && !charging) d.UnplugAt = DateTime.Now;
            d.Percent = Math.Max(0, Math.Min(100, pct));
            d.Raw = d.Percent;
            d.Charging = charging;
            d.Connected = true;
            d.LastUpdate = DateTime.Now;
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
    // Battery: 0x1004 unified battery, 0x1000 battery status, 0x1001 battery voltage. Name: 0x0005.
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
            public int BatFeature;      // 0x1004 / 0x1000 / 0x1001
            public byte BatIndex;
            public int Fails;
        }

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
                default: return "other";
            }
        }

        // pct, charging; false if the device didn't answer
        static bool ReadBattery(Dev d, out int pct, out bool charging)
        {
            pct = -1; charging = false;
            var r = d.L.Call(d.Index, d.BatIndex, d.BatFeature == 0x1004 ? (byte)1 : (byte)0, null, 800);
            if (r == null) return false;
            if (d.BatFeature == 0x1004)
            {
                // state of charge %, level flags (1 critical, 2 low, 4 good, 8 full), charging status
                pct = r[4];
                if (pct == 0) pct = (r[5] & 8) != 0 ? 90 : (r[5] & 4) != 0 ? 50 : (r[5] & 2) != 0 ? 20 : (r[5] & 1) != 0 ? 5 : 0;
                int st = r[6];
                charging = st >= 1 && st <= 3;
                if (st == 3) pct = 100;
            }
            else if (d.BatFeature == 0x1000)
            {
                // discharge level %, next level, status (0 discharging, 1 recharging, 2 almost full, 3 full, 4 slow recharge)
                pct = r[4];
                int st = r[6];
                charging = st >= 1 && st <= 4;
                if (st == 3) pct = 100;
                if (pct == 0 && !charging) return false;
            }
            else
            {
                // voltage in mV (big endian) + flags (bit 7 = on charger)
                int mv = (r[4] << 8) | r[5];
                pct = FromVoltage(mv);
                charging = (r[6] & 0x80) != 0;
            }
            return true;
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
            foreach (int f in new[] { 0x1004, 0x1000, 0x1001 })
            {
                byte fi = FeatureIndex(l, index, f);
                if (fi == 0) continue;
                var d = new Dev { L = l, Index = index, BatFeature = f, BatIndex = fi };
                d.Name = ReadName(l, index) ?? ("Logitech #" + index);
                d.Type = ReadType(l, index);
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
                        nextScan = DateTime.Now.AddSeconds(60);
                        Scan();
                    }
                    foreach (var d in devs.ToArray())
                    {
                        int pct; bool chg;
                        if (d.L.Alive && ReadBattery(d, out pct, out chg))
                        {
                            d.Fails = 0;
                            Vendors.Report(d.Id, d.Name, d.Type, "logitech", pct, chg);
                        }
                        else if (++d.Fails >= 2 || !d.L.Alive)
                        {
                            Vendors.Lost(d.Id);
                            devs.Remove(d);   // found again by the next scan when it wakes up
                        }
                    }
                }
                catch (Exception ex) { Dbg.Log("logitech: " + ex.Message); }
                Thread.Sleep(30000);
            }
        }

        static void Scan()
        {
            foreach (var key in new List<string>(links.Keys)) if (!links[key].Alive) links.Remove(key);
            foreach (var h in Hid.Enumerate())
            {
                if (h.Vid != Vid || h.UsagePage != 0xFF00 || h.Usage != 0x0002 || h.InLen != 20) continue;
                Link l;
                if (!links.TryGetValue(h.Path, out l))
                {
                    l = new Link { Path = h.Path, OutLen = h.OutLen };
                    if (!l.Open()) continue;
                    links[h.Path] = l;
                    Dbg.Log("logitech: HID++ channel " + h.Pid.ToString("X4") + " " + h.Product);
                }
                // 0xFF = the device itself (cable / Bluetooth), 1..6 = devices paired to a receiver
                foreach (byte idx in new byte[] { 0xFF, 1, 2, 3, 4, 5, 6 })
                {
                    if (devs.Exists(x => x.L == l && x.Index == idx)) continue;
                    var d = Probe(l, idx);
                    if (d == null) continue;
                    if (devs.Exists(x => x.Id == d.Id)) continue;   // same device seen through another channel
                    Dbg.Log("logitech: found " + d.Name + " (" + d.Type + ") index " + idx.ToString("X2") + " battery feature " + d.BatFeature.ToString("X4"));
                    devs.Add(d);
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
                byte status = resp[1];
                if (status == 0x01) continue;                                 // busy: ask again
                if (status != 0x02 || resp[7] != cls || resp[8] != cmd) return -1;   // failed / timeout / not supported
                return resp[10];
            }
            return -1;
        }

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
                    pct = (int)Math.Round(lvl * 100.0 / 255);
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
                Thread.Sleep(60000);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Xenta / Beken BK3633 mice (VID 1D57) — Attack Shark X11 and other models on the same platform.
    // The dongle sends 5-byte event reports by itself on usage page 000A: [03] [model id] [event] [p1] [p2].
    // Event 40/41 = battery: p1 = state (1 on battery, 2 fully charged, 3 charging), p2 = percent.
    // Listen-only: nothing is ever sent. Model 55 (X11) is handled by its own profile in devices.ini.
    // Facts: attack-shark-x11-driver docs (github.com/HarukaYamamoto0/attack-shark-x11-driver).
    // ---------------------------------------------------------------------------------------------
    static class Xenta
    {
        const ushort Vid = 0x1D57;

        static readonly Dictionary<int, string> Models = new Dictionary<int, string>
        {
            { 0x55, "Attack Shark X11" },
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
                Thread.Sleep(15000);
            }
        }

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
                        if (n < 5 || buf[0] != 0x03 || (buf[2] != 0x40 && buf[2] != 0x41)) continue;
                        int model = buf[1];
                        if (model == 0x55) continue;                  // X11: its own profile
                        if (buf[3] < 1 || buf[3] > 3 || buf[4] > 100) continue;
                        string name;
                        if (!Models.TryGetValue(model, out name)) name = L.T("Беспроводная мышь") + " (Xenta " + model.ToString("X2") + ")";
                        string id = "xenta-" + model.ToString("x2");
                        bool chg = buf[3] == 2 || buf[3] == 3;
                        int pct = buf[3] == 2 ? 100 : buf[4];
                        lock (lastSeen)
                        {
                            if (!lastSeen.ContainsKey(id)) Dbg.Log("xenta: model " + model.ToString("X2") + " on " + h.Pid.ToString("X4") + ": " + pct + "%");
                            lastSeen[id] = DateTime.Now;
                        }
                        Vendors.Report(id, name, "mouse", "xenta", pct, chg);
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

        // dongles often call themselves just "2.4G receiver": then a neutral name (the user can rename it)
        static bool Generic(HidInfo h)
        {
            string p = (h.Product ?? "").Trim();
            return p.Length == 0 || Regex.IsMatch(p, "receiver|dongle|2\\.4g|wireless device|usb device", RegexOptions.IgnoreCase);
        }

        static string NameOf(HidInfo h)
        {
            return Generic(h) ? L.T("Беспроводная мышь") + " (" + h.Vid.ToString("X4") + ":" + h.Pid.ToString("X4") + ")" : h.Product.Trim();
        }

        static string IdOf(HidInfo h)
        {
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
                        var st = l.Call(0x03, 600);
                        var pw = l.Call(0x04, 600);
                        if (pw == null || pw[6] > 100)
                        {
                            Vendors.Lost(id);
                            if (st == null && pw == null) { links.Remove(l.H.Path); ignore[l.H.Path] = DateTime.Now.AddMinutes(10); }   // silent: asleep or not this protocol
                            continue;
                        }
                        if (st != null && st[6] == 0) { Vendors.Lost(id); done.Add(id); continue; }   // dongle without the mouse
                        done.Add(id);
                        if (Devices.Find(id) == null) Dbg.Log("compx: " + name + " " + l.H.Vid.ToString("X4") + ":" + l.H.Pid.ToString("X4") + " " + pw[6] + "%");
                        Vendors.Report(id, name, "mouse", "compx", pw[6], pw[7] == 1);
                    }
                }
                catch (Exception ex) { Dbg.Log("compx: " + ex.Message); }
                Thread.Sleep(30000);
            }
        }
    }
}
