// BatLook — battery % of Attack Shark X11 (2.4G dongle 1D57:FA60) on the left side of the Windows 11 taskbar.
// Build: build.bat (uses the C# compiler that ships with Windows / .NET Framework 4).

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
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; public POINT(int x, int y) { this.x = x; this.y = y; } }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; public SIZE(int cx, int cy) { this.cx = cx; this.cy = cy; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
        [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int index);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hWnd, int index, int value);
        [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr hWnd, ref POINT p);
        [DllImport("user32.dll", EntryPoint = "UpdateLayeredWindow", SetLastError = true)]
        public static extern bool UpdateLayeredWindowNoMove(IntPtr hwnd, IntPtr hdcDst, IntPtr pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);

        public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint evMin, uint evMax, IntPtr hmod, WinEventProc proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);

        // HID
        [DllImport("hid.dll")] public static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("setupapi.dll", SetLastError = true)] public static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int flags);
        [StructLayout(LayoutKind.Sequential)] public struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }
        [DllImport("setupapi.dll", SetLastError = true)] public static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid g, int idx, ref SP_DEVICE_INTERFACE_DATA d);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int req, IntPtr devInfo);
        [DllImport("setupapi.dll")] public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr SetupDiGetClassDevsEnum(IntPtr classGuid, string enumerator, IntPtr hwnd, int flags);
        [StructLayout(LayoutKind.Sequential)] public struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] public struct DEVPROPKEY
        {
            public Guid fmtid; public uint pid;
            public DEVPROPKEY(string guid, uint p) { fmtid = new Guid(guid); pid = p; }
        }
        [DllImport("setupapi.dll", SetLastError = true)] public static extern bool SetupDiEnumDeviceInfo(IntPtr set, int idx, ref SP_DEVINFO_DATA d);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref SP_DEVINFO_DATA d, ref DEVPROPKEY key, out uint type, byte[] buf, int size, out int required, int flags);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref SP_DEVINFO_DATA d, StringBuilder id, int size, out int required);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool ReadFile(SafeFileHandle h, byte[] buf, int len, out int read, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool WriteFile(SafeFileHandle h, byte[] buf, int len, out int written, IntPtr ov);
        [StructLayout(LayoutKind.Sequential)] public struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID; public ushort ProductID; public ushort VersionNumber; }
        [DllImport("hid.dll")] public static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
        [DllImport("hid.dll")] public static extern bool HidD_GetProductString(SafeFileHandle h, byte[] buf, int len);
        [DllImport("hid.dll")] public static extern bool HidD_GetManufacturerString(SafeFileHandle h, byte[] buf, int len);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CancelIoEx(SafeFileHandle h, IntPtr overlapped);
        [DllImport("hid.dll")] public static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr pd);
        [DllImport("hid.dll")] public static extern bool HidD_FreePreparsedData(IntPtr pd);
        [StructLayout(LayoutKind.Sequential)] public struct HIDP_CAPS
        {
            public ushort Usage; public ushort UsagePage;
            public ushort InputReportByteLength; public ushort OutputReportByteLength; public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps; public ushort NumberInputValueCaps; public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps; public ushort NumberOutputValueCaps; public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps; public ushort NumberFeatureValueCaps; public ushort NumberFeatureDataIndices;
        }
        [DllImport("hid.dll")] public static extern int HidP_GetCaps(IntPtr pd, ref HIDP_CAPS caps);
        [DllImport("hid.dll")] public static extern int HidP_GetButtonCaps(int type, IntPtr caps, ref ushort len, IntPtr pd);
        [DllImport("hid.dll")] public static extern int HidP_GetValueCaps(int type, IntPtr caps, ref ushort len, IntPtr pd);
        [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buf, int len);
        [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_SetFeature(SafeFileHandle h, byte[] buf, int len);
        [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] buf, int len);
        [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetInputReport(SafeFileHandle h, byte[] buf, int len);
    }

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
        public int[] ChargingMatch = null;  // charging flag comes in a different report (null = same report)
        public int[] ChargingValues = null; // exact byte values meaning "charging" (instead of a bit mask)
        public int[] FullValues = null;     // charging byte values meaning "fully charged" (for calibration)
        public bool AutoCalibrate = false;  // calibrate = auto: adopt the raw value seen at full charge as 100%
        public int CalibratedMax = 0;       // raw value that means 100% after calibration (0 = not calibrated)
        public double MaxChargeRate = 1.5;  // %/min: shown level can't rise faster while charging (0 = off)
        public int OfflineByte = -1, OfflineValue = 0;   // e.g. "headset off" while the dongle is plugged in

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

        static List<Profile> Parse(string text, string source)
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
            bool ok = p.Id.Length > 0 && p.Vid != 0 && p.Pids.Count > 0 && proto && p.PercentByte >= 0 && p.MaxValue > 0;
            if (!ok) Dbg.Log(source + ": profile [" + p.Id + "] skipped (incomplete or unsupported protocol '" + p.Protocol + "')");
            if (p.Name.Length == 0) p.Name = p.Id;
            return ok;
        }
    }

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
                if (AcceptPercent(d, pct)) { d.Percent = LimitChargeRise(d, pct); d.Raw = raw; d.LastUpdate = DateTime.Now; }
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
                for (int i = 0; i < p.PollSeconds * 10 && alive[0]; i++) Thread.Sleep(100);
                // no answers for a while -> device switched off
                if (d.Connected && (DateTime.Now - d.LastUpdate).TotalSeconds > p.PollSeconds * 2.5 + 5)
                {
                    d.Connected = false;
                    Fire();
                }
            }
        }

        static void SendRequest(Profile p, string path, byte[] req, int outLen, int featLen)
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
                raw = buf[p.PercentByte];
                if (raw > Math.Max(p.MaxValue, p.CalibratedMax)) return 0;
                int max = p.CalibratedMax > 0 ? p.CalibratedMax : p.MaxValue;
                pct = Math.Min(100, max == 100 ? raw : (int)Math.Round(raw * 100.0 / max));
                if (p.ChargingByte >= 0 && p.ChargingMatch == null)
                {
                    chgRaw = buf[p.ChargingByte];
                    charging = IsCharging(p, buf[p.ChargingByte]);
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

    // ---------------------------------------------------------------------------------------------
    // HID enumeration (used by the analysis wizard)
    // ---------------------------------------------------------------------------------------------
    class HidInfo
    {
        public string Path = "", Product = "", Manufacturer = "";
        public ushort Vid, Pid;
        public int UsagePage, Usage, InLen, OutLen, FeatLen;
        public List<int> FeatureIds = new List<int>();

        public string Iface
        {
            get
            {
                var m = Regex.Match(Path, "mi_[0-9a-f]+(&col[0-9a-f]+)?", RegexOptions.IgnoreCase);
                return m.Success ? m.Value.ToLowerInvariant() : "";
            }
        }
    }

    static class Hid
    {
        static string Str(byte[] b) { return Encoding.Unicode.GetString(b).TrimEnd('\0').Trim(); }

        // report IDs used by one report type (0 input, 1 output, 2 feature); HIDP_*_CAPS are 72 bytes, ReportID at offset 2
        public static List<int> ReportIds(IntPtr pd, int type, int nButton, int nValue)
        {
            var ids = new List<int>();
            Action<int, bool> read = (count, buttons) =>
            {
                if (count <= 0) return;
                ushort n = (ushort)count;
                IntPtr m = Marshal.AllocHGlobal(count * 72);
                try
                {
                    int st = buttons ? Native.HidP_GetButtonCaps(type, m, ref n, pd) : Native.HidP_GetValueCaps(type, m, ref n, pd);
                    if (st == 0x00110000)
                        for (int i = 0; i < n; i++) { int id = Marshal.ReadByte(m, i * 72 + 2); if (!ids.Contains(id)) ids.Add(id); }
                }
                finally { Marshal.FreeHGlobal(m); }
            };
            read(nButton, true);
            read(nValue, false);
            ids.Sort();
            return ids;
        }

        public static List<HidInfo> Enumerate()
        {
            var result = new List<HidInfo>();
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

                    using (var q = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                    {
                        if (q.IsInvalid) continue;
                        var info = new HidInfo { Path = path };
                        var a = new Native.HIDD_ATTRIBUTES(); a.Size = Marshal.SizeOf(a);
                        if (Native.HidD_GetAttributes(q, ref a)) { info.Vid = a.VendorID; info.Pid = a.ProductID; }
                        var pb = new byte[512];
                        if (Native.HidD_GetProductString(q, pb, pb.Length)) info.Product = Str(pb);
                        var mb = new byte[512];
                        if (Native.HidD_GetManufacturerString(q, mb, mb.Length)) info.Manufacturer = Str(mb);
                        IntPtr pd;
                        if (Native.HidD_GetPreparsedData(q, out pd))
                        {
                            var c = new Native.HIDP_CAPS();
                            Native.HidP_GetCaps(pd, ref c);
                            info.UsagePage = c.UsagePage; info.Usage = c.Usage; info.InLen = c.InputReportByteLength;
                            info.OutLen = c.OutputReportByteLength; info.FeatLen = c.FeatureReportByteLength;
                            info.FeatureIds = ReportIds(pd, 2, c.NumberFeatureButtonCaps, c.NumberFeatureValueCaps);
                            Native.HidD_FreePreparsedData(pd);
                        }
                        result.Add(info);
                    }
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
            return result;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Bluetooth: Windows itself reads the battery of most Bluetooth devices (standard Battery
    // Service on BLE, HFP battery reports on classic headsets) and stores it as a device property.
    // We just read that property - no profiles, no analysis needed.
    // ---------------------------------------------------------------------------------------------
    static class Bluetooth
    {
        static Native.DEVPROPKEY KeyBattery = new Native.DEVPROPKEY("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);    // byte, percent
        static Native.DEVPROPKEY KeyConnected = new Native.DEVPROPKEY("83DA6326-97A6-4088-9453-A1923F573B29", 15); // boolean
        static Native.DEVPROPKEY KeyFriendly = new Native.DEVPROPKEY("A45C254E-DF1C-4EFD-8020-67D146A850E0", 14);  // string
        static Native.DEVPROPKEY KeyDesc = new Native.DEVPROPKEY("A45C254E-DF1C-4EFD-8020-67D146A850E0", 2);       // string

        public class Found
        {
            public string Address = "", Name = "";
            public int Percent = -1;
            public bool Connected = true, HasConnectedFlag = false, NameFromDeviceNode = false;
        }

        static readonly Regex AddrRx = new Regex("(?<![-0-9A-F])[0-9A-F]{12}(?![0-9A-F])", RegexOptions.IgnoreCase);

        public static List<Found> Scan()
        {
            var byKey = new Dictionary<string, Found>();
            foreach (string enumerator in new[] { "BTHENUM", "BTHLE", "BTHLEDEVICE" })
            {
                IntPtr set = Native.SetupDiGetClassDevsEnum(IntPtr.Zero, enumerator, IntPtr.Zero, 0x2 /*PRESENT*/ | 0x4 /*ALLCLASSES*/);
                if (set == IntPtr.Zero || set == new IntPtr(-1)) continue;
                try
                {
                    for (int i = 0; ; i++)
                    {
                        var d = new Native.SP_DEVINFO_DATA(); d.cbSize = Marshal.SizeOf(d);
                        if (!Native.SetupDiEnumDeviceInfo(set, i, ref d)) break;

                        string id = InstanceId(set, ref d);
                        var mAll = AddrRx.Matches(id);
                        string addr = mAll.Count > 0 ? mAll[mAll.Count - 1].Value.ToUpperInvariant() : "";

                        byte[] bat = Prop(set, ref d, KeyBattery);
                        byte[] con = Prop(set, ref d, KeyConnected);
                        string name = PropString(set, ref d, KeyFriendly);
                        if (name.Length == 0) name = PropString(set, ref d, KeyDesc);

                        string key = addr.Length > 0 ? addr : name;
                        if (key.Length == 0) continue;
                        Found f;
                        if (!byKey.TryGetValue(key, out f)) { f = new Found { Address = addr }; byKey[key] = f; }

                        bool deviceNode = id.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase) ||
                                          id.StartsWith(@"BTHLE\DEV_", StringComparison.OrdinalIgnoreCase);
                        if (name.Length > 0 && (f.Name.Length == 0 || (deviceNode && !f.NameFromDeviceNode)))
                        {
                            f.Name = name;
                            f.NameFromDeviceNode = deviceNode;
                        }
                        if (bat != null && bat.Length >= 1 && bat[0] <= 100) f.Percent = Math.Max(f.Percent, bat[0]);
                        if (con != null && con.Length >= 1)
                        {
                            if (!f.HasConnectedFlag) { f.HasConnectedFlag = true; f.Connected = false; }
                            if (con[0] != 0) f.Connected = true;
                        }
                    }
                }
                finally { Native.SetupDiDestroyDeviceInfoList(set); }
            }
            var result = new List<Found>();
            foreach (var f in byKey.Values) if (f.Percent >= 0 && f.Name.Length > 0) result.Add(f);
            return result;
        }

        static string InstanceId(IntPtr set, ref Native.SP_DEVINFO_DATA d)
        {
            var sb = new StringBuilder(512);
            int req;
            return Native.SetupDiGetDeviceInstanceId(set, ref d, sb, sb.Capacity, out req) ? sb.ToString() : "";
        }

        static byte[] Prop(IntPtr set, ref Native.SP_DEVINFO_DATA d, Native.DEVPROPKEY key)
        {
            uint type; int req;
            var buf = new byte[512];
            if (!Native.SetupDiGetDevicePropertyW(set, ref d, ref key, out type, buf, buf.Length, out req, 0)) return null;
            var r = new byte[Math.Min(req, buf.Length)];
            Array.Copy(buf, r, r.Length);
            return r;
        }

        static string PropString(IntPtr set, ref Native.SP_DEVINFO_DATA d, Native.DEVPROPKEY key)
        {
            var b = Prop(set, ref d, key);
            return b == null ? "" : Encoding.Unicode.GetString(b).TrimEnd('\0').Trim();
        }

        // best guess of the icon from the device name
        public static string GuessType(string name)
        {
            string n = name.ToLowerInvariant();
            Func<string[], bool> any = words => { foreach (var w in words) if (n.Contains(w)) return true; return false; };
            if (any(new[] { "mouse", "мыш", "trackball", "mx master", "mx anywhere" })) return "mouse";
            if (any(new[] { "keyboard", "keys", "клавиат", "keychron", "k380", "mx keys" })) return "keyboard";
            if (any(new[] { "controller", "gamepad", "xbox", "dualsense", "dualshock", "joy-con", "pro controller", "геймпад" })) return "gamepad";
            if (any(new[] { "head", "buds", "earbud", "airpods", "pods", "wh-", "wf-", "jbl", "audio", "наушник", "гарнитур", "speaker", "колонк", "bose", "sony", "beats", "hyperx", "arctis" })) return "headset";
            return "other";
        }
    }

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
            if (p.Protocol == "bluetooth") return;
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
            if (d.Raw >= 0) d.Percent = Math.Min(100, (int)Math.Round(d.Raw * 100.0 / d.P.MaxValue));
            Dbg.Log(d.P.Id + ": calibration reset");
        }
    }

    static class Settings
    {
        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BatLook"); } }
        static string LastFile { get { return Path.Combine(Dir, "last.txt"); } }
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static string DataDir { get { return Dir; } }
        static string OffsetFile { get { return Path.Combine(Dir, "offset.txt"); } }

        public static int LoadOffset()
        {
            try { return File.Exists(OffsetFile) ? int.Parse(File.ReadAllText(OffsetFile).Trim()) : 0; } catch { return 0; }
        }

        public static void SaveOffset(int v)
        {
            try { Directory.CreateDirectory(Dir); File.WriteAllText(OffsetFile, v.ToString()); } catch { }
        }

        static string ValuesFile { get { return Path.Combine(Dir, "last_values.txt"); } }

        public static bool FirstRun { get { return !File.Exists(LastFile) && !File.Exists(ValuesFile); } }

        public static void MarkInstalled()
        {
            try { Directory.CreateDirectory(Dir); if (!File.Exists(ValuesFile)) File.WriteAllText(ValuesFile, ""); } catch { }
        }

        // one line per device: id|percent|charging|ticks
        public static void SaveValues(List<DeviceState> all)
        {
            try
            {
                var sb = new StringBuilder();
                lock (all)
                    foreach (var d in all)
                        if (d.Percent >= 0)
                            sb.Append(d.P.Id).Append('|').Append(d.Percent).Append('|').Append(d.Charging ? 1 : 0).Append('|').Append(d.LastUpdate.Ticks).Append("\r\n");
                Directory.CreateDirectory(Dir);
                File.WriteAllText(ValuesFile, sb.ToString());
            }
            catch { }
        }

        public static void LoadValues(List<DeviceState> all)
        {
            try
            {
                if (File.Exists(ValuesFile))
                {
                    foreach (string line in File.ReadAllLines(ValuesFile))
                    {
                        var p = line.Split('|');
                        if (p.Length < 4) continue;
                        var d = all.Find(x => x.P.Id == p[0]);
                        if (d == null) continue;
                        int pct = int.Parse(p[1]);
                        if (pct >= 0 && pct <= 100) d.Percent = pct;
                        d.LastUpdate = new DateTime(long.Parse(p[3]));
                    }
                }
                else if (File.Exists(LastFile))
                {
                    // v1.x kept a single value for the Attack Shark mouse
                    var p = File.ReadAllText(LastFile).Split(';');
                    var d = all.Find(x => x.P.Id == "attack-shark-x11");
                    int pct = int.Parse(p[0]);
                    if (d != null && pct >= 0 && pct <= 100)
                    {
                        d.Percent = pct;
                        if (p.Length > 2) d.LastUpdate = new DateTime(long.Parse(p[2]));
                    }
                }
            }
            catch { }
        }

        // simple key=value settings (settings.ini)
        static Dictionary<string, string> kv;
        static string KvFile { get { return Path.Combine(Dir, "settings.ini"); } }

        static Dictionary<string, string> Kv
        {
            get
            {
                if (kv != null) return kv;
                kv = new Dictionary<string, string>();
                try
                {
                    if (File.Exists(KvFile))
                        foreach (string line in File.ReadAllLines(KvFile))
                        {
                            int eq = line.IndexOf('=');
                            if (eq > 0) kv[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                        }
                }
                catch { }
                return kv;
            }
        }

        public static string Get(string key, string def)
        {
            lock (KvLock) { string v; return Kv.TryGetValue(key, out v) ? v : def; }
        }

        public static void Set(string key, string value)
        {
            lock (KvLock)
            {
                Kv[key] = value;
                try
                {
                    Directory.CreateDirectory(Dir);
                    var lines = new List<string>();
                    foreach (var p in Kv) lines.Add(p.Key + "=" + p.Value);
                    File.WriteAllLines(KvFile, lines.ToArray());
                }
                catch { }
            }
        }

        static readonly object KvLock = new object();
        public static bool GetBool(string key, bool def) { return Get(key, def ? "1" : "0") == "1"; }
        public static void SetBool(string key, bool v) { Set(key, v ? "1" : "0"); }
        public static int GetInt(string key, int def) { int v; return int.TryParse(Get(key, def.ToString()), out v) ? v : def; }

        public static bool Autostart
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue("BatLook") != null;
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue("BatLook", "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue("BatLook", false);
                }
            }
        }

        public static bool LightTaskbar
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    {
                        object v = k == null ? null : k.GetValue("SystemUsesLightTheme");
                        return v is int && (int)v == 1;
                    }
                }
                catch { return false; }
            }
        }
    }

    // Diagnostic log next to the exe (batlook_debug.txt), capped in size
    static class Dbg
    {
        static readonly object lk = new object();
        static string PathName { get { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "batlook_debug.txt"); } }

        public static void Log(string msg)
        {
            try
            {
                lock (lk)
                {
                    var fi = new FileInfo(PathName);
                    if (fi.Exists && fi.Length > 200000) fi.Delete();
                    File.AppendAllText(PathName, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + "\r\n");
                }
            }
            catch { }
        }

        public static string Cls(IntPtr h)
        {
            if (h == IntPtr.Zero) return "null";
            var sb = new StringBuilder(128); Native.GetClassName(h, sb, 128);
            return "0x" + h.ToString("X") + "(" + sb + ")";
        }

        public static string Rect(IntPtr h)
        {
            Native.RECT r; if (!Native.GetWindowRect(h, out r)) return "?";
            return r.Left + "," + r.Top + " - " + r.Right + "," + r.Bottom;
        }
    }

    // Self-update from GitHub: compares version.txt, downloads the source, compiles it with the
    // C# compiler that ships with Windows, swaps the exe and restarts.
    static class Updater
    {
        public const string Current = "2.3.0";
        const string Repo = "vladmonster2002-eng/batlook";
        const string RawMain = "https://raw.githubusercontent.com/" + Repo + "/main/";
        static volatile string latestSha;   // commit the last check saw; files are downloaded from exactly this commit
        static readonly string[] Files = { "BatLook.cs", "BatLook.manifest", "devices.ini", "build.bat", "uninstall.bat" };

        public static volatile string Available;   // newer version on GitHub, or null
        public static event Action Changed;

        static string AppDir { get { return Path.GetDirectoryName(Application.ExecutablePath); } }
        static string TempDir { get { return Path.Combine(Path.GetTempPath(), "BatLookUpdate"); } }

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
            var wc = new WebClient();
            wc.Headers[HttpRequestHeader.CacheControl] = "no-cache";
            wc.Headers[HttpRequestHeader.UserAgent] = "BatLook/" + Current;
            return wc;
        }

        // raw.githubusercontent.com caches branch URLs for ~5 minutes, commit URLs never go stale:
        // ask the API for the newest commit of main, then read files from that commit
        static string LatestSha()
        {
            try
            {
                using (var wc = Client())
                {
                    wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github.sha";
                    string sha = wc.DownloadString("https://api.github.com/repos/" + Repo + "/commits/main").Trim();
                    return Regex.IsMatch(sha, "^[0-9a-f]{40}$") ? sha : null;
                }
            }
            catch (Exception ex) { Dbg.Log("update: commit lookup failed (" + ex.Message + "), using branch URL"); return null; }
        }

        static byte[] Download(string file)
        {
            string sha = latestSha;
            string url = sha != null ? "https://raw.githubusercontent.com/" + Repo + "/" + sha + "/" + file
                                     : RawMain + file + "?t=" + DateTime.UtcNow.Ticks;
            using (var wc = Client()) return wc.DownloadData(url);
        }

        // runs in background; onDone gets null on success or an error message
        public static void CheckAsync(Action<string> onDone)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err = null;
                try
                {
                    latestSha = LatestSha();
                    string v = Encoding.UTF8.GetString(Download("version.txt")).Trim().TrimStart('\uFEFF');
                    Available = new Version(v) > new Version(Current) ? v : null;
                }
                catch (Exception ex) { err = ex.Message; }
                var c = Changed; if (c != null) c();
                if (onDone != null) onDone(err);
            });
        }

        static string FindCsc()
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string a = Path.Combine(win, @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
            string b = Path.Combine(win, @"Microsoft.NET\Framework\v4.0.30319\csc.exe");
            return File.Exists(a) ? a : (File.Exists(b) ? b : null);
        }

        // blocking; returns null when the new version was started (caller must exit), otherwise an error text
        public static string Apply()
        {
            try
            {
                string tmp = TempDir;
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                Directory.CreateDirectory(tmp);
                foreach (string f in Files) File.WriteAllBytes(Path.Combine(tmp, f), Download(f));

                string csc = FindCsc();
                if (csc == null) return "Не найден компилятор C# (.NET Framework 4).";
                string newExe = Path.Combine(tmp, "BatLook.exe");
                var psi = new ProcessStartInfo(csc,
                    "/nologo /target:winexe /optimize+ /codepage:65001 /win32manifest:\"" + Path.Combine(tmp, "BatLook.manifest") + "\" /out:\"" + newExe + "\" /r:System.Windows.Forms.dll /r:System.Drawing.dll \"" + Path.Combine(tmp, "BatLook.cs") + "\"");
                psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true;
                psi.WorkingDirectory = tmp;
                using (var p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(120000)) return "Сборка не завершилась за 2 минуты.";
                    if (p.ExitCode != 0 || !File.Exists(newExe))
                        return "Ошибка сборки новой версии:\n\n" + (output.Length > 1500 ? output.Substring(0, 1500) : output);
                }

                // a running exe can't be overwritten, but it can be renamed
                string exe = Application.ExecutablePath;
                string old = Path.Combine(AppDir, "BatLook.old.exe");
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                try { File.Copy(newExe, exe); }
                catch { File.Move(old, exe); throw; }
                foreach (string f in Files) File.Copy(Path.Combine(tmp, f), Path.Combine(AppDir, f), true);

                Process.Start(exe, "--updated");
                return null;
            }
            catch (Exception ex) { return "Не удалось обновить: " + ex.Message; }
        }

        public static void Cleanup()
        {
            try { string old = Path.Combine(AppDir, "BatLook.old.exe"); if (File.Exists(old)) File.Delete(old); } catch { }
            try { if (Directory.Exists(TempDir)) Directory.Delete(TempDir, true); } catch { }
        }
    }

    class Widget : Form
    {
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly List<ToolStripItem> deviceItems = new List<ToolStripItem>();
        WizardForm wizard;
        readonly Notifier notifier = new Notifier();
        InspectorForm inspectorForm;
        ToolStripMenuItem showOffItem;
        readonly List<KeyValuePair<ToolStripMenuItem, string>> notifyItems = new List<KeyValuePair<ToolStripMenuItem, string>>();
        readonly System.Windows.Forms.Timer histTimer = new System.Windows.Forms.Timer();
        public static bool OfferWizard = false;
        readonly ToolStripMenuItem autoItem = new ToolStripMenuItem("Запускать вместе с Windows");
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        float scale = 1f;
        string lastKey = "";
        bool hiddenForFullscreen = false;
        DateTime lastThemeCheck = DateTime.MinValue;
        bool light = false;
        int offset = 0;              // user drag offset in pixels (negative = further left)
        bool dragging = false, dragMoved = false;
        int dragStartX = 0, dragStartOffset = 0;
        readonly System.Windows.Forms.Timer menuWatch = new System.Windows.Forms.Timer();
        DateTime lastMenuClose = DateTime.MinValue;
        Native.WinEventProc fgProc;   // kept in a field so the GC doesn't collect the callback
        IntPtr fgHook = IntPtr.Zero;
        readonly ToolStripMenuItem updateItem = new ToolStripMenuItem();
        readonly ToolStripMenuItem checkItem = new ToolStripMenuItem("Проверить обновления");
        readonly System.Windows.Forms.Timer updTimer = new System.Windows.Forms.Timer();
        bool updating = false;

        IntPtr lastAppWindow = IntPtr.Zero;   // last normal app window that was active (to return focus after Start)
        bool prevFgWasStart = false;
        Native.WinEventProc locProc;
        IntPtr locHook = IntPtr.Zero;
        Action onMouseChanged, onUpdateChanged;

        public Widget()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Text = "BatLook";

            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;

            autoItem.Checked = Settings.Autostart;
            autoItem.Click += (s, e) => { Settings.Autostart = !Settings.Autostart; autoItem.Checked = Settings.Autostart; };
            var resetItem = new ToolStripMenuItem("Вернуть на место по умолчанию");
            resetItem.Click += (s, e) => { offset = 0; Settings.SaveOffset(0); Redraw(true); };
            var exitItem = new ToolStripMenuItem("Выход");
            exitItem.Click += (s, e) => Application.Exit();
            var uninstallItem = new ToolStripMenuItem("Удалить BatLook…");
            uninstallItem.Click += (s, e) => Uninstall();
            updateItem.Font = new Font(menu.Font, FontStyle.Bold);
            updateItem.Visible = false;
            updateItem.Click += (s, e) => StartUpdate();
            checkItem.Click += (s, e) => Updater.CheckAsync(err => Ui(() =>
            {
                if (err != null) MessageBox.Show("Не удалось проверить обновления:\n" + err, "BatLook");
                else if (Updater.Available == null) MessageBox.Show("У вас последняя версия (" + Updater.Current + ").", "BatLook");
                else ShowMenu();
            }));
            var notifyMenu = new ToolStripMenuItem("Уведомления");
            Func<string, string, bool, ToolStripMenuItem> opt = (text, key, def) =>
            {
                var it = new ToolStripMenuItem(text) { Checked = Settings.GetBool(key, def), CheckOnClick = true };
                it.CheckedChanged += (s2, e2) => Settings.SetBool(key, it.Checked);
                notifyItems.Add(new KeyValuePair<ToolStripMenuItem, string>(it, key + (def ? "|1" : "|0")));
                return it;
            };
            var testItem = new ToolStripMenuItem("Показать пример");
            testItem.Click += (s, e) => notifier.Show("Attack Shark X11", "Мало заряда: осталось " + Notifier.LowLevel + "%", Color.FromArgb(240, 160, 40));
            notifyMenu.DropDownItems.AddRange(new ToolStripItem[] {
                opt("Мало заряда (" + Notifier.LowLevel + "%)", "notify_low", true),
                opt("Критически мало (" + Notifier.CritLevel + "%)", "notify_critical", true),
                opt("Зарядка завершена", "notify_full", true),
                opt("Подключение и отключение", "notify_connect", false),
                new ToolStripSeparator(), testItem });
            notifier.Suppressed = () => hiddenForFullscreen;
            notifier.Light = () => light;

            var openItem = new ToolStripMenuItem("Открыть BatLook") { Font = new Font(Theme.F(10f, true), FontStyle.Bold) };
            openItem.Click += (s, e) => MainForm.Open("devices");

            var historyItem = new ToolStripMenuItem("История заряда…");
            historyItem.Click += (s, e) => MainForm.Open("history");
            histTimer.Interval = 5 * 60 * 1000;
            histTimer.Tick += (s, e) => { Calibration.Tick(); History.Record(false); };

            var devMenu = new ToolStripMenuItem("Для разработчиков");
            var inspItem = new ToolStripMenuItem("Просмотр сообщений устройств…");
            inspItem.Click += (s, e) => OpenInspector();
            var dataItem = new ToolStripMenuItem("Открыть папку данных");
            dataItem.Click += (s, e) => { try { Directory.CreateDirectory(Settings.DataDir); Process.Start("explorer.exe", "\"" + Settings.DataDir + "\""); } catch { } };
            devMenu.DropDownItems.AddRange(new ToolStripItem[] { inspItem, dataItem });

            var wizardItem = new ToolStripMenuItem("Найти новое устройство…");
            wizardItem.Click += (s, e) => OpenWizard();
            showOffItem = new ToolStripMenuItem("Показывать отключённые устройства")
            {
                Checked = Settings.GetBool("show_disconnected", true),
                CheckOnClick = true
            };
            showOffItem.CheckedChanged += (s, e) => { Settings.SetBool("show_disconnected", showOffItem.Checked); lastKey = ""; Redraw(true); };
            menu.Items.AddRange(new ToolStripItem[] { openItem, updateItem, historyItem, wizardItem, notifyMenu, devMenu, new ToolStripSeparator(), autoItem, showOffItem, resetItem, checkItem,
                new ToolStripSeparator(), exitItem, uninstallItem });

            onUpdateChanged = () => Ui(() => { Redraw(true); MainForm.NotifyChanged(); });

            // what the main window can ask the widget to do
            AppActions.OpenWizard = OpenWizard;
            AppActions.OpenInspector = OpenInspector;
            AppActions.StartUpdate = StartUpdate;
            AppActions.Uninstall = Uninstall;
            AppActions.RedrawWidget = () => { lastKey = ""; Redraw(true); };
            AppActions.ResetPosition = () => { offset = 0; Settings.SaveOffset(0); lastKey = ""; Redraw(true); };
            AppActions.NotifySample = () => notifier.Show("Attack Shark X11", "Мало заряда: осталось " + Notifier.LowLevel + "%", Color.FromArgb(240, 160, 40));
            AppActions.CheckUpdates = () => Updater.CheckAsync(err => Ui(() =>
            {
                if (err != null) MessageBox.Show("Не удалось проверить обновления:\n" + err, "BatLook");
                else if (Updater.Available == null) MessageBox.Show("У вас последняя версия (" + Updater.Current + ").", "BatLook");
                MainForm.NotifyChanged();
            }));
            Updater.Changed += onUpdateChanged;
            updTimer.Interval = 8000;   // first check shortly after start, then every 3 hours
            updTimer.Tick += (s, e) => { updTimer.Interval = 3 * 60 * 60 * 1000; Updater.CheckAsync(null); };

            offset = Settings.LoadOffset();

            MouseDown += (s, e) =>
            {
                if (menu.Visible) { CloseMenu(); return; }
                if (e.Button != MouseButtons.Left) return;
                dragging = true; dragMoved = false;
                dragStartX = Cursor.Position.X; dragStartOffset = offset;
            };
            MouseMove += (s, e) =>
            {
                if (!dragging) return;
                int dx = Cursor.Position.X - dragStartX;
                if (!dragMoved && Math.Abs(dx) < 4) return;
                dragMoved = true;
                offset = dragStartOffset + dx;
                Redraw(false);
            };
            MouseUp += (s, e) =>
            {
                bool wasDrag = dragging && dragMoved;
                dragging = false;
                if (wasDrag) { Settings.SaveOffset(offset); return; }
                if ((DateTime.Now - lastMenuClose).TotalMilliseconds < 400) return; // this click just closed the menu
                ShowMenu();
            };

            timer.Interval = 500;
            timer.Tick += (s, e) => Tick();

            // the widget never takes focus, so the menu can't see outside clicks by itself — watch the mouse while it's open
            menuWatch.Interval = 40;
            menuWatch.Tick += (s, e) =>
            {
                if (!menu.Visible) { menuWatch.Stop(); return; }
                bool down = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x02) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x04) & 0x8000) != 0;
                if (down && !CursorInMenu(menu, Cursor.Position)) CloseMenu();
                else if ((Native.GetAsyncKeyState(0x1B) & 0x8000) != 0) CloseMenu();
            };
            menu.Closed += (s, e) => { lastMenuClose = DateTime.Now; menuWatch.Stop(); };

            onMouseChanged = () =>
            {
                try
                {
                    if (IsHandleCreated) BeginInvoke((Action)(() =>
                    {
                        Settings.SaveValues(Devices.All);
                        notifier.Check();
                        History.Record(true);
                        Redraw(true);
                        MainForm.NotifyChanged();
                    }));
                }
                catch { }
            };
            Devices.Changed += onMouseChanged;
        }

        protected override void Dispose(bool disposing)
        {
            Devices.Changed -= onMouseChanged;
            Updater.Changed -= onUpdateChanged;
            if (fgHook != IntPtr.Zero) { Native.UnhookWinEvent(fgHook); fgHook = IntPtr.Zero; }
            if (locHook != IntPtr.Zero) { Native.UnhookWinEvent(locHook); locHook = IntPtr.Zero; }
            base.Dispose(disposing);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00080000 /*LAYERED*/ | 0x00000080 /*TOOLWINDOW*/ | 0x00000008 /*TOPMOST*/ | 0x08000000 /*NOACTIVATE*/;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            light = Settings.LightTaskbar;
            Redraw(true);
            timer.Start();
            updTimer.Start();
            histTimer.Start();
            Devices.Start();
            if (OfferWizard)
            {
                OfferWizard = false;
                var offer = new System.Windows.Forms.Timer { Interval = 2500 };
                offer.Tick += (s2, e2) =>
                {
                    offer.Stop(); offer.Dispose();
                    if (MessageBox.Show("BatLook будет показывать заряд беспроводных устройств на панели задач.\n\nНайти и настроить ваши устройства сейчас?",
                                        "BatLook", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        OpenWizard();
                };
                offer.Start();
            }
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(3000); Updater.Cleanup(); });

            // react instantly when the active window changes (Start menu, alt-tab, games) instead of waiting for the timer
            // out-of-context hooks are delivered on this (UI) thread
            fgProc = (hook, ev, hwnd, idObj, idChild, thread, time) => { try { OnForeground(hwnd); } catch (Exception ex) { Dbg.Log("OnForeground: " + ex.Message); } };
            fgHook = Native.SetWinEventHook(3 /*EVENT_SYSTEM_FOREGROUND*/, 3, IntPtr.Zero, fgProc, 0, 0, 0 /*OUTOFCONTEXT*/);

            // the active window changed size/position (e.g. a YouTube video going fullscreen) -> re-check immediately
            locProc = (hook, ev, hwnd, idObj, idChild, thread, time) =>
            {
                if (idObj != 0 /*OBJID_WINDOW*/ || hwnd == IntPtr.Zero || hwnd == Handle) return;
                if (hwnd != Native.GetForegroundWindow()) return;
                try { Tick(); } catch { }
            };
            locHook = Native.SetWinEventHook(0x800B /*EVENT_OBJECT_LOCATIONCHANGE*/, 0x800B, IntPtr.Zero, locProc, 0, 0, 0);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (fgHook != IntPtr.Zero) { Native.UnhookWinEvent(fgHook); fgHook = IntPtr.Zero; }
            base.OnFormClosed(e);
        }

        void OpenInspector()
        {
            if (inspectorForm == null || inspectorForm.IsDisposed) { inspectorForm = new InspectorForm(); inspectorForm.Show(); }
            else { if (inspectorForm.WindowState == FormWindowState.Minimized) inspectorForm.WindowState = FormWindowState.Normal; inspectorForm.Activate(); }
        }

        void OpenWizard()
        {
            if (wizard == null || wizard.IsDisposed) { wizard = new WizardForm(); wizard.Show(); }
            else { if (wizard.WindowState == FormWindowState.Minimized) wizard.WindowState = FormWindowState.Normal; wizard.Activate(); }
        }

        void Ui(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { }
        }

        void StartUpdate()
        {
            if (updating) return;
            updating = true;
            CloseMenu();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err = Updater.Apply();
                Ui(() =>
                {
                    if (err == null) { Application.Exit(); return; }
                    updating = false;
                    MessageBox.Show(err, "BatLook — обновление");
                });
            });
        }

        void ShowMenu()
        {
            UpdateInfo();
            Theme.Tall(menu);
            menu.Show(Cursor.Position);
            try { Native.SetForegroundWindow(menu.Handle); } catch { }
            menuWatch.Start();
        }

        // the main menu and every open submenu (submenus are separate windows next to it)
        static bool CursorInMenu(ToolStrip strip, Point pt)
        {
            if (strip.Visible && strip.Bounds.Contains(pt)) return true;
            foreach (ToolStripItem it in strip.Items)
            {
                var dd = it as ToolStripDropDownItem;
                if (dd != null && dd.HasDropDownItems && dd.DropDown.Visible && CursorInMenu(dd.DropDown, pt)) return true;
            }
            return false;
        }

        void CloseMenu()
        {
            menu.Close();
            lastMenuClose = DateTime.Now;
            menuWatch.Stop();
        }

        void Uninstall()
        {
            string bat = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "uninstall.bat");
            if (!File.Exists(bat))
            {
                MessageBox.Show("Не найден uninstall.bat рядом с BatLook.exe", "BatLook");
                return;
            }
            System.Diagnostics.Process.Start(bat);
        }

        void UpdateInfo()
        {
            foreach (var it in deviceItems) { menu.Items.Remove(it); it.Dispose(); }
            deviceItems.Clear();

            var list = Devices.Visible;
            if (list.Count == 0) deviceItems.Add(new ToolStripMenuItem("Устройства не найдены") { Enabled = false });
            foreach (var d in list)
            {
                string t = d.P.Name + ": ";
                if (d.Percent < 0) t += "нет данных";
                else
                {
                    t += d.Percent + "%";
                    if (d.Charging) t += " (заряжается)";
                    if (d.LastUpdate.Year > 2000) t += "  ·  обновлено " + d.LastUpdate.ToString("HH:mm");
                }
                if (!d.Connected) t += "  ·  не подключено";
                deviceItems.Add(new ToolStripMenuItem(t) { Enabled = false });
            }
            deviceItems.Add(new ToolStripSeparator());
            for (int i = 0; i < deviceItems.Count; i++) menu.Items.Insert(i, deviceItems[i]);

            // the main window can change these too
            autoItem.Checked = Settings.Autostart;
            if (showOffItem != null) showOffItem.Checked = Settings.GetBool("show_disconnected", true);
            foreach (var kv in notifyItems)
            {
                var parts = kv.Value.Split('|');
                kv.Key.Checked = Settings.GetBool(parts[0], parts[1] == "1");
            }

            string av = Updater.Available;
            updateItem.Visible = av != null;
            updateItem.Enabled = !updating;
            updateItem.Text = updating ? "Обновляется…" : "Обновить до версии " + av;
            checkItem.Text = "Проверить обновления (сейчас " + Updater.Current + ")";
        }

        void Tick()
        {
            if ((DateTime.Now - lastThemeCheck).TotalSeconds >= 3) { lastThemeCheck = DateTime.Now; light = Settings.LightTaskbar; }

            bool fs = ForegroundIsFullscreen();
            if (fs && !hiddenForFullscreen) { Native.ShowWindow(Handle, 0); hiddenForFullscreen = true; }
            else if (!fs && hiddenForFullscreen) { Native.ShowWindow(Handle, 4); hiddenForFullscreen = false; lastKey = ""; notifier.FlushPending(); }

            if (!hiddenForFullscreen)
            {
                Redraw(false);
                // the Windows 11 taskbar pulls itself to the front when clicked — push us back on top
                Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            }
        }

        static readonly string[] ShellClasses = {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
            "XamlExplorerHostIslandWindow", "ForegroundStaging", "MultitaskingViewFrame", "TaskListThumbnailWnd",
            "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland", "Xaml_WindowedPopupClass" };
        static readonly string[] ShellProcesses = {
            "explorer", "startmenuexperiencehost", "searchhost", "searchapp", "shellexperiencehost", "shellhost", "textinputhost" };

        // ---- shell window detection (cached per window handle: process lookup is relatively slow)
        readonly System.Collections.Generic.Dictionary<IntPtr, string> procCache = new System.Collections.Generic.Dictionary<IntPtr, string>();

        static string ClassOf(IntPtr h)
        {
            var sb = new StringBuilder(128); Native.GetClassName(h, sb, 128); return sb.ToString();
        }

        string ProcessOf(IntPtr h)
        {
            string name;
            if (procCache.TryGetValue(h, out name)) return name;
            name = "";
            try
            {
                uint pid; Native.GetWindowThreadProcessId(h, out pid);
                using (var pr = Process.GetProcessById((int)pid)) name = pr.ProcessName.ToLowerInvariant();
            }
            catch { }
            if (procCache.Count > 300) procCache.Clear();
            procCache[h] = name;
            return name;
        }

        bool IsShellWindow(IntPtr h)
        {
            return Array.IndexOf(ShellClasses, ClassOf(h)) >= 0 || Array.IndexOf(ShellProcesses, ProcessOf(h)) >= 0;
        }

        bool IsStartSurface(IntPtr h)
        {
            string p = ProcessOf(h);
            return p == "startmenuexperiencehost" || p == "searchhost" || p == "searchapp";
        }

        bool IsOwnWindow(IntPtr h)
        {
            return h == Handle || (menu.IsHandleCreated && h == menu.Handle);
        }

        void OnForeground(IntPtr hwnd)
        {
            if (hwnd != IntPtr.Zero && !IsOwnWindow(hwnd))
            {
                bool start = IsStartSurface(hwnd);
                if (ClassOf(hwnd) == "Shell_TrayWnd" && prevFgWasStart)
                    RestoreFocusSoon();   // Start was closed by a click on the taskbar
                else if (!start && Native.IsWindowVisible(hwnd) && !IsShellWindow(hwnd))
                    lastAppWindow = hwnd;
                prevFgWasStart = start;
            }
            Tick();
        }

        // After Start is closed with the mouse, Windows leaves the taskbar active and lifted above every normal window
        // (our widget included) until something else is activated. Closing Start with the Win key returns focus
        // to the previous app — do the same thing here.
        void RestoreFocusSoon()
        {
            var t = new System.Windows.Forms.Timer { Interval = 150 };
            t.Tick += (s, e) =>
            {
                t.Stop(); t.Dispose();
                IntPtr fg = Native.GetForegroundWindow();
                if (ClassOf(fg) != "Shell_TrayWnd") return;   // user already opened something else (flyout, app)
                IntPtr target = lastAppWindow;
                if (target == IntPtr.Zero || !Native.IsWindow(target) || !Native.IsWindowVisible(target) || Native.IsIconic(target))
                    target = Native.FindWindow("Progman", null);
                if (target == IntPtr.Zero) return;

                uint pid;
                uint fgThread = Native.GetWindowThreadProcessId(fg, out pid);
                uint me = Native.GetCurrentThreadId();
                bool attached = fgThread != 0 && fgThread != me && Native.AttachThreadInput(me, fgThread, true);
                Native.SetForegroundWindow(target);
                if (attached) Native.AttachThreadInput(me, fgThread, false);
                Dbg.Log("Start closed by mouse -> focus returned to " + Dbg.Cls(target) + ", now fg=" + Dbg.Cls(Native.GetForegroundWindow()));
                Tick();
            };
            t.Start();
        }

        bool ForegroundIsFullscreen()
        {
            // Windows' own answer first: a Direct3D game in exclusive fullscreen
            int quns;
            if (Native.SHQueryUserNotificationState(out quns) == 0 && quns == 3 /*QUNS_RUNNING_D3D_FULL_SCREEN*/) return true;

            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero || IsOwnWindow(fg)) return false;
            if (!Native.IsWindowVisible(fg)) return false;

            // shell surfaces (Start, search...) can stay "foreground" while cloaked (invisible)
            int cloaked;
            if (Native.DwmGetWindowAttribute(fg, 14 /*DWMWA_CLOAKED*/, out cloaked, 4) == 0 && cloaked != 0) return false;

            Native.RECT r;
            if (!Native.GetWindowRect(fg, out r)) return false;
            Rectangle b = Screen.PrimaryScreen.Bounds;
            if (!(r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom)) return false;

            return !IsShellWindow(fg);
        }

        // left edge of the notification area (the "^" chevron), or -1 if not found
        int TrayLeft(Rectangle screen)
        {
            try
            {
                IntPtr tb = Native.FindWindow("Shell_TrayWnd", null);
                if (tb == IntPtr.Zero) return -1;
                IntPtr tn = Native.FindWindowEx(tb, IntPtr.Zero, "TrayNotifyWnd", null);
                if (tn == IntPtr.Zero) return -1;
                Native.RECT r;
                if (!Native.GetWindowRect(tn, out r)) return -1;
                int wdt = r.Right - r.Left;
                if (wdt < 40 || wdt > screen.Width / 2 || r.Left < screen.Left + screen.Width / 2) return -1;
                return r.Left;
            }
            catch { return -1; }
        }

        // what the widget shows: every device we have heard from, or a "--" placeholder
        List<DeviceState> ShownDevices()
        {
            var v = Devices.Visible;
            if (v.Count == 0) v.Add(new DeviceState { P = new Profile { Id = "none", Name = "-", Type = "mouse" } });
            return v;
        }

        // icon box for a device type, relative to the taskbar height
        public static void IconSize(string type, int h, out float iw, out float ih)
        {
            float bh = h * 0.42f;
            switch (type)
            {
                case "mouse": ih = bh; iw = bh * 0.64f; break;
                case "headset": ih = bh; iw = bh * 0.95f; break;
                case "keyboard": ih = bh * 0.62f; iw = bh * 1.35f; break;
                case "gamepad": ih = bh * 0.68f; iw = bh * 1.25f; break;
                default: ih = bh * 0.56f; iw = bh * 1.05f; break;   // generic battery
            }
        }

        // a device that is not connected right now shows a dash, not its last known value
        static string Label(DeviceState d) { return (!d.Connected || d.Percent < 0) ? "--" : d.Percent + "%"; }
        static bool Live(DeviceState d) { return d.Connected && d.Percent >= 0; }

        Font MakeFont() { return new Font("Segoe UI Semibold", 14f * scale, FontStyle.Regular, GraphicsUnit.Pixel); }

        float BoltHeight(int h) { return h * 0.42f * 0.62f; }

        float ItemWidth(Graphics g, Font font, DeviceState d, int h)
        {
            float iw, ih; IconSize(d.P.Type, h, out iw, out ih);
            float tw = g.MeasureString(Label(d), font, PointF.Empty, StringFormat.GenericTypographic).Width;
            float w = iw + 7 * scale + tw;
            if (d.Charging && Live(d)) w += 4 * scale + BoltHeight(h) * 0.55f;
            return w;
        }

        float ItemGap { get { return 12 * scale; } }

        int ContentWidth(int h, List<DeviceState> items)
        {
            float total = 4 * scale + 6 * scale + (items.Count - 1) * ItemGap;
            using (var tmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(tmp))
            using (var font = MakeFont())
                foreach (var d in items) total += ItemWidth(g, font, d, h);
            return (int)Math.Ceiling(total);
        }

        void Redraw(bool force)
        {
            Rectangle b = Screen.PrimaryScreen.Bounds, wa = Screen.PrimaryScreen.WorkingArea;
            int h = b.Bottom - wa.Bottom;
            if (h <= 0) h = (int)(48 * scale);
            var items = ShownDevices();
            int w = ContentWidth(h, items);

            int tray = TrayLeft(b);
            int anchorRight = tray > 0 ? tray - (int)Math.Round(4 * scale) : b.Right - (int)Math.Round(250 * scale);
            int x = anchorRight - w + offset;
            if (x < b.Left) x = b.Left;
            if (x + w > b.Right) x = b.Right - w;
            int y = b.Bottom - h;

            var parts = new List<string> { x.ToString(), y.ToString(), w.ToString(), h.ToString(), light.ToString(), (Updater.Available != null).ToString() };
            foreach (var d in items) parts.Add(d.P.Id + ":" + d.Percent + ":" + d.Charging + ":" + d.Connected);
            string key = string.Join("|", parts.ToArray());
            if (!force && key == lastKey) return;
            lastKey = key;

            using (var bmp = Render(w, h, items)) SetBitmap(bmp, x, y);
        }

        Bitmap Render(int w, int h, List<DeviceState> items)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            using (var font = MakeFont())
            {
                g.Clear(Color.FromArgb(1, 0, 0, 0)); // almost invisible, but catches clicks
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                float stroke = Math.Max(1.3f, 1.5f * scale);
                float x = 4 * scale;
                bool first = true;

                foreach (var d in items)
                {
                    int pct = Live(d) ? d.Percent : -1;
                    bool charging = d.Charging && Live(d);
                    bool fresh = d.Connected;

                    Color fg = light ? Color.FromArgb(28, 28, 28) : Color.FromArgb(245, 245, 245);
                    Color col = fg;
                    if (pct >= 0 && charging) col = light ? Color.FromArgb(16, 124, 56) : Color.FromArgb(108, 220, 140);
                    else if (pct >= 0 && pct <= 20) col = light ? Color.FromArgb(196, 43, 28) : Color.FromArgb(255, 105, 95);
                    int alpha = (fresh && pct >= 0) ? 255 : 130;
                    col = Color.FromArgb(alpha, col);

                    float iw, ih; IconSize(d.P.Type, h, out iw, out ih);
                    float ix = x, iy = (h - ih) / 2f;
                    DrawIcon(g, d.P.Type, ix, iy, iw, ih, pct, col, alpha, stroke);

                    // update available: small blue dot at the top-right of the first icon
                    if (first && Updater.Available != null)
                    {
                        float dd = 5.5f * scale;
                        using (var br = new SolidBrush(Color.FromArgb(255, 60, 150, 255)))
                            g.FillEllipse(br, ix + iw - dd * 0.4f, iy - dd * 0.5f, dd, dd);
                    }
                    first = false;

                    string txt = Label(d);
                    using (var br = new SolidBrush(col))
                    {
                        SizeF sz = g.MeasureString(txt, font, PointF.Empty, StringFormat.GenericTypographic);
                        float tx = ix + iw + 7 * scale;
                        float ty = (h - sz.Height) / 2f;
                        g.DrawString(txt, font, br, tx, ty, StringFormat.GenericTypographic);

                        if (charging && pct >= 0)
                        {
                            float bh = BoltHeight(h), bw = bh * 0.55f;
                            float bx = tx + sz.Width + 4 * scale, by = (h - bh) / 2f;
                            var bolt = new PointF[] {
                                new PointF(bx + bw * 0.62f, by),
                                new PointF(bx,              by + bh * 0.56f),
                                new PointF(bx + bw * 0.45f, by + bh * 0.56f),
                                new PointF(bx + bw * 0.36f, by + bh),
                                new PointF(bx + bw,         by + bh * 0.42f),
                                new PointF(bx + bw * 0.55f, by + bh * 0.42f) };
                            g.FillPolygon(br, bolt);
                        }
                    }

                    x += ItemWidth(g, font, d, h) + ItemGap;
                }
            }
            return bmp;
        }

        // outline of the part of the icon that "fills up" with charge
        static GraphicsPath IconBody(string type, float x, float y, float w, float h)
        {
            switch (type)
            {
                case "mouse": return RoundRect(x, y, w, h, w / 2f);
                case "headset":
                    {
                        float cw = w * 0.28f, ch = h * 0.5f;
                        var p = new GraphicsPath();
                        using (var l = RoundRect(x, y + h - ch, cw, ch, cw * 0.4f)) p.AddPath(l, false);
                        using (var r = RoundRect(x + w - cw, y + h - ch, cw, ch, cw * 0.4f)) p.AddPath(r, false);
                        return p;
                    }
                case "keyboard": return RoundRect(x, y, w, h, h * 0.25f);
                case "gamepad": return RoundRect(x, y, w, h, h * 0.5f);
                default: return RoundRect(x, y, w, h, h * 0.22f);
            }
        }

        public static void DrawIcon(Graphics g, string type, float x, float y, float w, float h, int pct, Color col, int alpha, float stroke)
        {
            using (var body = IconBody(type, x, y, w, h))
            using (var pen = new Pen(col, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (pct > 0)
                {
                    RectangleF bb = body.GetBounds();
                    var oldClip = g.Clip;
                    g.SetClip(body);
                    float fillH = bb.Height * pct / 100f;
                    using (var br = new SolidBrush(Color.FromArgb(alpha * 90 / 255, col)))
                        g.FillRectangle(br, bb.X, bb.Bottom - fillH, bb.Width, fillH);
                    g.Clip = oldClip;
                }
                g.DrawPath(pen, body);

                switch (type)
                {
                    case "mouse":
                        g.DrawLine(pen, x + w / 2f, y + h * 0.14f, x + w / 2f, y + h * 0.32f);
                        break;
                    case "headset":
                        {
                            float cw = w * 0.28f, ch = h * 0.5f;
                            g.DrawArc(pen, x + cw * 0.5f, y, w - cw, 2 * (h - ch), 180, 180);
                        }
                        break;
                    case "keyboard":
                        g.DrawLine(pen, x + w * 0.3f, y + h * 0.68f, x + w * 0.7f, y + h * 0.68f);
                        break;
                    case "gamepad":
                        {
                            float cx = x + w * 0.3f, cy = y + h * 0.5f, s = h * 0.2f;
                            g.DrawLine(pen, cx - s, cy, cx + s, cy);
                            g.DrawLine(pen, cx, cy - s, cx, cy + s);
                        }
                        break;
                    default:
                        g.DrawLine(pen, x + w + stroke * 1.5f, y + h * 0.32f, x + w + stroke * 1.5f, y + h * 0.68f);
                        break;
                }
            }
        }

        static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
        {
            var p = new GraphicsPath();
            float d = Math.Min(r * 2, Math.Min(w, h));
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void SetBitmap(Bitmap bmp, int x, int y)
        {
            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            IntPtr memDc = Native.CreateCompatibleDC(screenDc);
            IntPtr hBmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hBmp = bmp.GetHbitmap(Color.FromArgb(0));
                old = Native.SelectObject(memDc, hBmp);
                var size = new Native.SIZE(bmp.Width, bmp.Height);
                var src = new Native.POINT(0, 0);
                var dst = new Native.POINT(x, y);
                var blend = new Native.BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
            }
            finally
            {
                Native.ReleaseDC(IntPtr.Zero, screenDc);
                if (hBmp != IntPtr.Zero) { Native.SelectObject(memDc, old); Native.DeleteObject(hBmp); }
                Native.DeleteDC(memDc);
            }
        }
    }

    // =============================================================================================
    // Analysis wizard: records what a dongle sends while the user charges / unplugs / restarts the
    // device, then looks for a byte that behaves like a battery percentage. Read-only: nothing is
    // ever sent to the device.
    // =============================================================================================
    class Rep
    {
        public int Src, Phase;
        public byte[] D;
        public DateTime T;
    }

    class Recorder
    {
        public readonly List<HidInfo> Srcs;
        public readonly List<Rep> Reps = new List<Rep>();
        public volatile int Phase = 0;
        public int Opened = 0;
        readonly List<SafeFileHandle> handles = new List<SafeFileHandle>();
        volatile bool stop = false;

        public Recorder(List<HidInfo> srcs) { Srcs = srcs; }

        public void Start()
        {
            for (int i = 0; i < Srcs.Count; i++)
            {
                var s = Srcs[i];
                if (s.InLen <= 0) continue;
                var h = Native.CreateFile(s.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h.IsInvalid) h = Native.CreateFile(s.Path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h.IsInvalid) continue;   // mouse/keyboard input collections are locked by Windows - normal
                handles.Add(h);
                Opened++;
                int idx = i, len = s.InLen;
                var hh = h;
                var t = new Thread(() => Read(idx, hh, len)); t.IsBackground = true; t.Start();
            }
        }

        void Read(int src, SafeFileHandle h, int len)
        {
            var buf = new byte[len];
            try
            {
                while (!stop)
                {
                    int n;
                    if (!Native.ReadFile(h, buf, len, out n, IntPtr.Zero)) return;
                    if (stop) return;
                    if (n <= 0) continue;
                    var d = new byte[n];
                    Array.Copy(buf, d, n);
                    lock (Reps) Reps.Add(new Rep { Src = src, Phase = Phase, D = d, T = DateTime.Now });
                }
            }
            catch { }
        }

        public void Stop()
        {
            stop = true;
            foreach (var h in handles)
            {
                try { Native.CancelIoEx(h, IntPtr.Zero); } catch { }
                try { h.Dispose(); } catch { }
            }
            handles.Clear();
        }

        public int Count { get { lock (Reps) return Reps.Count; } }
        public byte[] LastData { get { lock (Reps) return Reps.Count == 0 ? null : Reps[Reps.Count - 1].D; } }
        public List<Rep> Snapshot() { lock (Reps) return new List<Rep>(Reps); }
    }

    class Candidate
    {
        public HidInfo Src;
        public int SrcIndex, Len, PctByte, Score, Current, Reports;
        public int[] Match;
        public int ChgByte = -1, ChgMask = 0;
        public bool MatchesUser;
        public int Top;   // biggest value seen

        public override string ToString()
        {
            string m = string.Join(" ", Array.ConvertAll(Match, v => v < 0 ? "??" : v.ToString("X2")));
            string s = (Top <= 100 ? "Заряд " + Current + "%" : "Значение " + Current + " из 255") + (MatchesUser ? "" : " (не совпадает с указанным)") +
                       "   —   байт " + PctByte + " в сообщении [" + m + " …]";
            if (ChgByte >= 0) s += ",  зарядка: байт " + ChgByte + " (бит " + ChgMask.ToString("X2") + ")";
            return s + "   · сообщений: " + Reports;
        }
    }

    static class Analyzer
    {
        // phases: 1 quiet, 2 charging, 3 unplugged, 4 power cycle, 5 entering the percentage
        public static List<Candidate> Analyze(Recorder rec, int userPct)
        {
            var reps = rec.Snapshot();
            var groups = new Dictionary<string, List<Rep>>();
            foreach (var r in reps)
            {
                if (r.D.Length < 2) continue;
                string key = r.Src + ":" + r.D.Length + ":" + r.D[0];
                List<Rep> g;
                if (!groups.TryGetValue(key, out g)) { g = new List<Rep>(); groups[key] = g; }
                g.Add(r);
            }

            var res = new List<Candidate>();
            foreach (var g in groups.Values)
            {
                int len = g[0].D.Length;
                var on = g.FindAll(q => q.Phase == 2);
                var off = g.FindAll(q => q.Phase != 2);

                for (int i = 1; i < len; i++)
                {
                    bool ok = true, allZero = true;
                    int exact = 0, near = 0, mn = 255, mx = 0, top = 0;
                    foreach (var r in g)
                    {
                        int v = r.D[i];
                        top = Math.Max(top, v);
                        if (v != 0) allZero = false;
                        if (v == userPct) exact++;
                        if (userPct >= 0 && Math.Abs(v - userPct) <= 2) near++;
                        if (r.Phase != 2) { mn = Math.Min(mn, v); mx = Math.Max(mx, v); }
                    }
                    if (!ok || allZero) continue;

                    if (mx >= mn && mx - mn > 25) continue;   // jumps around too much for a battery
                    int score;
                    bool matchesUser = userPct >= 0 && near > 0 && top <= 100;
                    if (matchesUser) score = 10 + exact * 3 + near;
                    else if (top <= 100) score = 1;   // could still be the level if the entered percentage was off
                    else score = 0;                   // 0..255 scale: calibration at the first full charge will fix it

                    // the bytes before the percentage that never change become the "match" signature
                    var match = new int[i];
                    for (int j = 0; j < i; j++)
                    {
                        int v0 = g[0].D[j];
                        bool same = true;
                        foreach (var r in g) if (r.D[j] != v0) { same = false; break; }
                        match[j] = same ? v0 : -1;
                    }

                    var c = new Candidate
                    {
                        Src = rec.Srcs[g[0].Src], SrcIndex = g[0].Src, Len = len, PctByte = i, Match = match,
                        Score = score, Current = g[g.Count - 1].D[i], Reports = g.Count,
                        MatchesUser = matchesUser, Top = top
                    };

                    // charging flag: a bit that is set while charging and never set otherwise
                    if (on.Count > 0 && off.Count > 0)
                    {
                        for (int j = 1; j < len && c.ChgByte < 0; j++)
                        {
                            if (j == i) continue;
                            for (int b = 0; b < 8; b++)
                            {
                                int mask = 1 << b;
                                int onSet = 0;
                                foreach (var r in on) if ((r.D[j] & mask) != 0) onSet++;
                                bool offClear = true;
                                foreach (var r in off) if ((r.D[j] & mask) != 0) { offClear = false; break; }
                                if (offClear && onSet > 0 && onSet * 2 >= on.Count) { c.ChgByte = j; c.ChgMask = mask; break; }
                            }
                        }
                    }
                    if (c.ChgByte >= 0) c.Score += 2;
                    res.Add(c);
                }
            }

            res.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : b.PctByte.CompareTo(a.PctByte));
            if (res.Count > 10) res.RemoveRange(10, res.Count - 10);
            return res;
        }
    }

    class DevGroup
    {
        public ushort Vid, Pid;
        public string Product = "", Manufacturer = "";
        public bool Known;
        public readonly List<HidInfo> Cols = new List<HidInfo>();

        public string Title
        {
            get
            {
                string n = Product.Length > 0 ? Product : "Неизвестное устройство";
                if (Manufacturer.Length > 0 && !n.ToLowerInvariant().Contains(Manufacturer.ToLowerInvariant())) n = Manufacturer + " " + n;
                return n;
            }
        }

        // all HID devices that have at least one readable input channel, grouped by VID:PID
        public static List<DevGroup> Scan()
        {
            var map = new Dictionary<string, DevGroup>();
            var order = new List<DevGroup>();
            foreach (var h in Hid.Enumerate())
            {
                if ((h.InLen <= 0 && h.FeatLen <= 0) || h.Vid == 0) continue;
                string k = h.Vid.ToString("X4") + ":" + h.Pid.ToString("X4");
                DevGroup g;
                if (!map.TryGetValue(k, out g))
                {
                    g = new DevGroup { Vid = h.Vid, Pid = h.Pid };
                    map[k] = g; order.Add(g);
                }
                g.Cols.Add(h);
                if (g.Product.Length == 0 && h.Product.Length > 0) g.Product = h.Product;
                if (g.Manufacturer.Length == 0 && h.Manufacturer.Length > 0) g.Manufacturer = h.Manufacturer;
            }
            foreach (var g in order)
            {
                var gg = g;
                lock (Devices.All) g.Known = Devices.All.Exists(d => d.P.Vid == gg.Vid && d.P.Pids.Contains(gg.Pid));
            }
            order.Sort((a, b) => a.Known != b.Known ? a.Known.CompareTo(b.Known) : string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase));
            return order;
        }

        public override string ToString()
        {
            return Title + "   (" + Vid.ToString("X4") + ":" + Pid.ToString("X4") + ", каналов: " + Cols.Count + ")" + (Known ? "   — уже поддерживается" : "");
        }
    }

    class WizardForm : Form
    {
        readonly Label title = new Label(), info = new Label(), status = new Label();
        readonly Panel body = new Panel();
        readonly Button backBtn = new Button(), nextBtn = new Button(), extraBtn = new Button();
        readonly ListBox devList = new ListBox();
        readonly TextBox nameBox = new TextBox();
        readonly ComboBox typeBox = new ComboBox();
        readonly NumericUpDown pctBox = new NumericUpDown();
        readonly CheckBox pctUnknown = new CheckBox();
        readonly ListBox candList = new ListBox();
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();

        static readonly string[] TypeIds = { "mouse", "headset", "keyboard", "gamepad", "other" };
        static readonly string[] TypeNames = { "Мышь", "Наушники", "Клавиатура", "Геймпад", "Другое" };

        int step = 0, countdown = 0, userPct = -1;
        DevGroup sel;
        Recorder rec;
        List<Candidate> cands = new List<Candidate>();
        Candidate chosen;
        string savedId = "", savedIni = "", logPath = "";

        public WizardForm()
        {
            Text = "BatLook — поиск устройства";
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9.75f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(640, 480);

            title.SetBounds(20, 16, 600, 32);
            title.Font = new Font("Segoe UI Semibold", 13f);
            info.SetBounds(20, 54, 600, 84);
            body.SetBounds(20, 142, 600, 250);
            status.SetBounds(20, 398, 600, 24);
            status.ForeColor = Color.DimGray;
            extraBtn.SetBounds(20, 434, 220, 32);
            backBtn.SetBounds(330, 434, 100, 32);
            nextBtn.SetBounds(440, 434, 180, 32);
            backBtn.Text = "Назад";
            Controls.AddRange(new Control[] { title, info, body, status, extraBtn, backBtn, nextBtn });

            backBtn.Click += (s, e) => GoBack();
            nextBtn.Click += (s, e) => GoNext();
            extraBtn.Click += (s, e) => Extra();

            devList.SetBounds(0, 0, 600, 190);
            devList.HorizontalScrollbar = true;
            devList.SelectedIndexChanged += (s, e) =>
            {
                var g = devList.SelectedItem as DevGroup;
                if (g != null) nameBox.Text = g.Title;
            };
            typeBox.DropDownStyle = ComboBoxStyle.DropDownList;
            typeBox.Items.AddRange(TypeNames);
            typeBox.SelectedIndex = 0;
            pctBox.Minimum = 0; pctBox.Maximum = 100; pctBox.Value = 80;
            pctUnknown.Text = "Не знаю";
            pctUnknown.CheckedChanged += (s, e) => pctBox.Enabled = !pctUnknown.Checked;
            candList.SetBounds(0, 0, 600, 240);
            candList.HorizontalScrollbar = true;

            tick.Interval = 250;
            tick.Tick += (s, e) => OnTick();
            tick.Start();
            ShowStep();
            Theme.Apply(this);
            title.ForeColor = Theme.Accent;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            tick.Stop();
            if (rec != null) rec.Stop();
            base.OnFormClosed(e);
        }

        void AddLabel(string t, int x, int y)
        {
            body.Controls.Add(new Label { Text = t, AutoSize = true, Location = new Point(x, y) });
        }

        void ShowStep()
        {
            body.Controls.Clear();
            extraBtn.Visible = false;
            backBtn.Enabled = step > 0 && step < 7;
            nextBtn.Enabled = true;
            nextBtn.Text = "Далее";
            if (rec != null && step >= 1 && step <= 5) rec.Phase = step;

            switch (step)
            {
                case 0:
                    title.Text = "Какое устройство настроить?";
                    info.Text = "Вставьте донгл и включите само устройство. Выберите его в списке — обычно в названии есть производитель или слова «Wireless», «2.4G», «Receiver». " +
                                "BatLook только слушает устройство и ничего ему не отправляет.";
                    if (devList.Items.Count == 0) LoadDevices();
                    body.Controls.Add(devList);
                    AddLabel("Название:", 0, 206);
                    nameBox.SetBounds(80, 202, 270, 26);
                    body.Controls.Add(nameBox);
                    AddLabel("Тип:", 370, 206);
                    typeBox.SetBounds(410, 202, 190, 26);
                    body.Controls.Add(typeBox);
                    extraBtn.Text = "Обновить список";
                    extraBtn.Visible = true;
                    status.Text = "";
                    break;
                case 1:
                    title.Text = "Шаг 1 из 4 — спокойная запись";
                    info.Text = "Не трогайте устройство 15 секунд. BatLook записывает всё, что присылает донгл.";
                    countdown = 60;
                    nextBtn.Enabled = false;
                    break;
                case 2:
                    title.Text = "Шаг 2 из 4 — зарядка";
                    info.Text = "Подключите устройство к зарядке (кабель или док-станция). Подождите 5 секунд и нажмите «Далее».\n\nЕсли зарядить сейчас нельзя — нажмите «Пропустить».";
                    extraBtn.Text = "Пропустить"; extraBtn.Visible = true;
                    break;
                case 3:
                    title.Text = "Шаг 3 из 4 — без зарядки";
                    info.Text = "Отключите зарядку. Подождите 5 секунд и нажмите «Далее».";
                    extraBtn.Text = "Пропустить"; extraBtn.Visible = true;
                    break;
                case 4:
                    title.Text = "Шаг 4 из 4 — выключение";
                    info.Text = "Выключите устройство, подождите пару секунд и включите снова. Когда оно заработает, подождите 5 секунд и нажмите «Далее».";
                    extraBtn.Text = "Пропустить"; extraBtn.Visible = true;
                    break;
                case 5:
                    title.Text = "Сколько сейчас заряда?";
                    info.Text = "Посмотрите процент в фирменной программе устройства или на его индикаторе. По этому числу BatLook найдёт нужный байт среди записанных данных.\n\n" +
                                "Если не знаете — отметьте «Не знаю», но тогда результат будет менее надёжным.";
                    AddLabel("Заряд, %:", 0, 8);
                    pctBox.SetBounds(80, 4, 80, 26);
                    pctUnknown.SetBounds(180, 6, 150, 24);
                    body.Controls.Add(pctBox);
                    body.Controls.Add(pctUnknown);
                    break;
                case 6:
                    title.Text = "Результат";
                    body.Controls.Add(candList);
                    nextBtn.Text = "Сохранить профиль";
                    nextBtn.Enabled = cands.Count > 0;
                    extraBtn.Text = "Открыть журнал записи"; extraBtn.Visible = logPath.Length > 0;
                    break;
                case 7:
                    title.Text = "Готово";
                    info.Text = "Профиль «" + nameBox.Text.Trim() + "» сохранён. После перезапуска BatLook начнёт показывать заряд этого устройства — " +
                                "значение появится, когда донгл пришлёт следующее сообщение.\n\n" +
                                "Чтобы устройство заработало у всех пользователей BatLook, отправьте профиль на GitHub.";
                    nextBtn.Text = "Перезапустить BatLook";
                    extraBtn.Text = "Поделиться на GitHub"; extraBtn.Visible = true;
                    backBtn.Enabled = false;
                    break;
            }
        }

        void LoadDevices()
        {
            devList.Items.Clear();
            devList.Items.AddRange(DevGroup.Scan().ToArray());
        }

        void GoNext()
        {
            switch (step)
            {
                case 0:
                    sel = devList.SelectedItem as DevGroup;
                    if (sel == null) { MessageBox.Show(this, "Выберите устройство в списке.", "BatLook"); return; }
                    if (nameBox.Text.Trim().Length == 0) nameBox.Text = sel.Title;
                    if (rec != null) rec.Stop();
                    rec = new Recorder(sel.Cols);
                    rec.Start();
                    if (rec.Opened == 0)
                    {
                        rec.Stop(); rec = null;
                        MessageBox.Show(this, "Windows не даёт читать ни один канал этого устройства. Так бывает с обычными мышами и клавиатурами. Выберите другое устройство — обычно это донгл.", "BatLook");
                        return;
                    }
                    step = 1;
                    break;
                case 5:
                    userPct = pctUnknown.Checked ? -1 : (int)pctBox.Value;
                    rec.Stop();
                    RunAnalysis();
                    step = 6;
                    break;
                case 6:
                    if (!SaveProfile()) return;
                    step = 7;
                    break;
                case 7:
                    Process.Start(Application.ExecutablePath, "--updated");
                    Application.Exit();
                    return;
                default:
                    step++;
                    break;
            }
            ShowStep();
        }

        void GoBack()
        {
            if (step == 1)
            {
                if (rec != null) { rec.Stop(); rec = null; }
                step = 0;
            }
            else if (step > 0) step--;
            ShowStep();
        }

        void Extra()
        {
            switch (step)
            {
                case 0: LoadDevices(); break;
                case 2: case 3: case 4: step++; ShowStep(); break;
                case 6: if (logPath.Length > 0) Process.Start("notepad.exe", "\"" + logPath + "\""); break;
                case 7: Share(); break;
            }
        }

        void OnTick()
        {
            if (rec != null && step >= 1 && step <= 5)
            {
                var last = rec.LastData;
                status.Text = "Записано сообщений: " + rec.Count + (last != null ? "    последнее: " + Hex(last, 16) : "");
            }
            if (step == 1 && countdown > 0)
            {
                countdown--;
                nextBtn.Text = countdown > 0 ? "Далее (" + (countdown / 4 + 1) + ")" : "Далее";
                if (countdown == 0) nextBtn.Enabled = true;
            }
        }

        static string Hex(byte[] d, int max)
        {
            int n = Math.Min(d.Length, max);
            var sb = new StringBuilder();
            for (int i = 0; i < n; i++) { if (i > 0) sb.Append(' '); sb.Append(d[i].ToString("X2")); }
            if (d.Length > max) sb.Append(" …");
            return sb.ToString();
        }

        static string Slug(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in s.ToLowerInvariant()) sb.Append(ch < 128 && char.IsLetterOrDigit(ch) ? ch : '-');
            string r = Regex.Replace(sb.ToString(), "-+", "-").Trim('-');
            return r.Length == 0 ? "device" : r;
        }

        void RunAnalysis()
        {
            cands = Analyzer.Analyze(rec, userPct);
            logPath = WriteLog();
            candList.Items.Clear();
            foreach (var c in cands) candList.Items.Add(c);
            if (cands.Count > 0) candList.SelectedIndex = 0;

            if (rec.Count == 0)
                info.Text = "За время записи устройство не прислало ни одного сообщения. Скорее всего, оно сообщает заряд только по запросу фирменной программы — " +
                            "такие устройства BatLook пока не поддерживает.\n\nЖурнал записи сохранён, его можно приложить к заявке на GitHub.";
            else if (cands.Count == 0)
                info.Text = "Сообщения есть (" + rec.Count + "), но значения, похожего на заряд" + (userPct >= 0 ? " " + userPct + "%" : "") +
                            ", в них не нашлось. Проверьте процент или пройдите запись ещё раз — особенно шаги с зарядкой и выключением.";
            else if (cands[0].MatchesUser)
                info.Text = "Похоже, нашли! Выберите вариант, в котором процент совпадает с настоящим — обычно это первый. " +
                            "Если в варианте указана зарядка — BatLook будет показывать и её. При первой полной зарядке BatLook сам уточнит шкалу.";
            else if (userPct < 0)
                info.Text = "Ниже — значения, похожие на заряд. Выберите правдоподобный вариант: при первой полной зарядке BatLook сам откалибрует шкалу " +
                            "(или нажмите «Сейчас заряжено на 100%» в «Устройствах»).";
            else
                info.Text = "Точного совпадения с указанным процентом нет — возможно, процент был указан неточно. Ниже — значения, похожие на заряд. " +
                            "Выберите правдоподобный вариант: при первой полной зарядке BatLook сам откалибрует шкалу (или нажмите «Сейчас заряжено на 100%» в «Устройствах»).";
        }

        string WriteLog()
        {
            try
            {
                string dir = Path.Combine(Settings.DataDir, "wizard");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, Slug(nameBox.Text) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");
                var sb = new StringBuilder();
                sb.AppendLine("BatLook " + Updater.Current + " — журнал мастера, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("Устройство: " + nameBox.Text + "   " + sel.Vid.ToString("X4") + ":" + sel.Pid.ToString("X4"));
                sb.AppendLine("Заряд со слов пользователя: " + (userPct >= 0 ? userPct + "%" : "неизвестно"));
                sb.AppendLine("Фазы: 1 тишина, 2 на зарядке, 3 без зарядки, 4 выкл/вкл, 5 ввод процента");
                sb.AppendLine();
                for (int i = 0; i < rec.Srcs.Count; i++)
                {
                    var s = rec.Srcs[i];
                    sb.AppendLine("канал " + i + ": page " + s.UsagePage.ToString("X4") + " usage " + s.Usage.ToString("X4") + " in " + s.InLen + "  " + s.Iface);
                }
                sb.AppendLine();
                foreach (var r in rec.Snapshot())
                    sb.AppendLine(r.T.ToString("HH:mm:ss.fff") + "  фаза " + r.Phase + "  канал " + r.Src + "  " + Hex(r.D, 64));
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
                return path;
            }
            catch (Exception ex) { Dbg.Log("wizard log: " + ex.Message); return ""; }
        }

        bool SaveProfile()
        {
            chosen = candList.SelectedItem as Candidate;
            if (chosen == null && cands.Count > 0) chosen = cands[0];
            if (chosen == null) return false;

            string name = nameBox.Text.Trim();
            if (name.Length == 0) name = sel.Title;
            savedId = Slug(name);
            var c = chosen;
            var sb = new StringBuilder();
            sb.AppendLine("[" + savedId + "]");
            sb.AppendLine("name = " + name);
            sb.AppendLine("type = " + TypeIds[Math.Max(0, typeBox.SelectedIndex)]);
            sb.AppendLine("protocol = push");
            sb.AppendLine("vid = " + sel.Vid.ToString("X4"));
            sb.AppendLine("pid = " + sel.Pid.ToString("X4"));
            sb.AppendLine("usage_page = " + c.Src.UsagePage.ToString("X4"));
            sb.AppendLine("input_len = " + c.Src.InLen);
            if (c.Src.Iface.Length > 0) sb.AppendLine("interface = " + c.Src.Iface);
            sb.AppendLine("match = " + string.Join(" ", Array.ConvertAll(c.Match, v => v < 0 ? "??" : v.ToString("X2"))));
            sb.AppendLine("percent_byte = " + c.PctByte);
            if (c.Top > 100) sb.AppendLine("max_value = 255");
            sb.AppendLine("calibrate = auto");
            if (c.ChgByte >= 0)
            {
                sb.AppendLine("charging_byte = " + c.ChgByte);
                sb.AppendLine("charging_mask = " + c.ChgMask.ToString("X2"));
            }
            savedIni = sb.ToString();

            try { Profiles.SaveUser(savedId, savedIni); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось сохранить профиль: " + ex.Message, "BatLook");
                return false;
            }
            Dbg.Log("wizard saved profile:\r\n" + savedIni);
            return true;
        }

        void Share()
        {
            var sb = new StringBuilder();
            sb.Append("**Устройство:** ").Append(nameBox.Text.Trim()).Append("\n");
            sb.Append("**USB:** ").Append(sel.Vid.ToString("X4")).Append(":").Append(sel.Pid.ToString("X4")).Append("\n");
            sb.Append("**Заряд при записи:** ").Append(userPct >= 0 ? userPct + "%" : "неизвестно").Append("\n\n");
            sb.Append("```ini\n").Append(savedIni.Replace("\r", "")).Append("```\n\n");
            sb.Append("Примеры сообщений (фаза: 1 тишина, 2 зарядка, 3 без зарядки, 4 выкл/вкл):\n```\n");
            int n = 0;
            foreach (var r in rec.Snapshot())
            {
                if (chosen == null || r.Src != chosen.SrcIndex || r.D.Length != chosen.Len) continue;
                sb.Append("фаза ").Append(r.Phase).Append(":  ").Append(Hex(r.D, 32)).Append("\n");
                if (++n >= 20) break;
            }
            sb.Append("```\n\n_Создано мастером BatLook ").Append(Updater.Current).Append("_\n");
            string url = "https://github.com/vladmonster2002-eng/batlook/issues/new?title=" +
                         Uri.EscapeDataString("Профиль устройства: " + nameBox.Text.Trim()) + "&body=" + Uri.EscapeDataString(sb.ToString());
            try { Process.Start(url); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "BatLook"); }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Notifications: low / critical battery, charging finished, connected / disconnected.
    // Own small popup above the taskbar (no tray icon or toast registration needed).
    // ---------------------------------------------------------------------------------------------
    class ToastForm : Form
    {
        static readonly List<ToastForm> open = new List<ToastForm>();
        readonly string head, text;
        readonly Color accent;
        readonly bool light;
        readonly System.Windows.Forms.Timer life = new System.Windows.Forms.Timer();

        public ToastForm(string head, string text, Color accent, bool light)
        {
            this.head = head; this.text = text; this.accent = accent; this.light = light;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = light ? Color.FromArgb(249, 249, 249) : Color.FromArgb(38, 38, 38);
            float scale;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            Size = new Size((int)(340 * scale), (int)(78 * scale));
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int gap = (int)(10 * scale);
            int stack = 0;
            lock (open) foreach (var t in open) if (!t.IsDisposed) stack += t.Height + gap;
            Location = new Point(wa.Right - Width - gap, wa.Bottom - Height - gap - stack);
            try { Region = Region.FromHrgn(Native.CreateRoundRectRgn(0, 0, Width + 1, Height + 1, (int)(14 * scale), (int)(14 * scale))); } catch { }
            Click += (s, e) => Close();
            life.Interval = 7000;
            life.Tick += (s, e) => { life.Stop(); Close(); };
            lock (open) open.Add(this);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00000080 /*TOOLWINDOW*/ | 0x00000008 /*TOPMOST*/ | 0x08000000 /*NOACTIVATE*/;
                return cp;
            }
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); life.Start(); }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            lock (open) open.Remove(this);
            life.Dispose();
            base.OnFormClosed(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float s = ScreenDpi() / 96f;
            using (var br = new SolidBrush(accent)) g.FillRectangle(br, 0, 0, 5 * s, Height);
            Color fg = light ? Color.FromArgb(25, 25, 25) : Color.FromArgb(240, 240, 240);
            Color sub = light ? Color.FromArgb(90, 90, 90) : Color.FromArgb(185, 185, 185);
            using (var f1 = new Font("Segoe UI Semibold", 11f))
            using (var f2 = new Font("Segoe UI", 9.5f))
            using (var b1 = new SolidBrush(fg))
            using (var b2 = new SolidBrush(sub))
            {
                g.DrawString(head, f1, b1, new RectangleF(18 * s, 12 * s, Width - 30 * s, 24 * s));
                g.DrawString(text, f2, b2, new RectangleF(18 * s, 38 * s, Width - 30 * s, Height - 42 * s));
            }
        }

        static float ScreenDpi()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX;
        }
    }

    class Notifier
    {
        class Track
        {
            public bool Known, LowSent, CritSent, FullSent, WasConnected;
        }

        readonly Dictionary<string, Track> tracks = new Dictionary<string, Track>();
        readonly List<ToastForm> pending = new List<ToastForm>();
        public Func<bool> Suppressed = () => false;   // true while a fullscreen app is active
        public Func<bool> Light = () => false;

        public static int LowLevel { get { return Settings.GetInt("notify_low_level", 20); } }
        public static int CritLevel { get { return Settings.GetInt("notify_critical_level", 10); } }

        static readonly Color Red = Color.FromArgb(232, 72, 60);
        static readonly Color Amber = Color.FromArgb(240, 160, 40);
        static readonly Color Green = Color.FromArgb(60, 190, 110);
        static readonly Color Gray = Color.FromArgb(130, 130, 130);

        // call on the UI thread whenever device states change
        public void Check()
        {
            List<DeviceState> all;
            lock (Devices.All) all = new List<DeviceState>(Devices.All);
            foreach (var d in all)
            {
                Track t;
                if (!tracks.TryGetValue(d.P.Id, out t)) { t = new Track(); tracks[d.P.Id] = t; }
                int pct = d.Percent;
                bool chg = d.Charging, con = d.Connected;

                // connected / disconnected (not on the very first observation)
                if (t.Known && con != t.WasConnected && Settings.GetBool("notify_connect", false))
                    Show(d.P.Name, con ? "Подключено" : "Отключено", Gray);
                t.WasConnected = con;
                t.Known = true;
                if (d.CalibratedNotice)
                {
                    d.CalibratedNotice = false;
                    Show(d.P.Name, "Откалибровано по полной зарядке: теперь полный заряд = 100%", Green);
                }
                if (!con || pct < 0) continue;   // stale values from the last session don't count

                if (chg)
                {
                    t.LowSent = false; t.CritSent = false;
                    if (pct >= 100 && !t.FullSent)
                    {
                        t.FullSent = true;
                        if (Settings.GetBool("notify_full", true)) Show(d.P.Name, "Заряжено полностью — можно отключать", Green);
                    }
                    continue;
                }
                t.FullSent = false;

                if (pct <= CritLevel && !t.CritSent)
                {
                    t.CritSent = true; t.LowSent = true;
                    if (Settings.GetBool("notify_critical", true)) Show(d.P.Name, "Критически мало заряда: " + pct + "%. Поставьте на зарядку.", Red);
                }
                else if (pct <= LowLevel && !t.LowSent)
                {
                    t.LowSent = true;
                    if (Settings.GetBool("notify_low", true)) Show(d.P.Name, "Мало заряда: осталось " + pct + "%", Amber);
                }
                if (pct >= LowLevel + 5) t.LowSent = false;
                if (pct >= CritLevel + 5) t.CritSent = false;
            }
            FlushPending();
        }

        public void Show(string head, string text, Color accent)
        {
            var f = new ToastForm(head, text, accent, Light());
            if (Suppressed()) { pending.Add(f); return; }
            f.Show();
        }

        // show what was held back during a fullscreen app
        public void FlushPending()
        {
            if (pending.Count == 0 || Suppressed()) return;
            foreach (var f in pending) if (!f.IsDisposed) f.Show();
            pending.Clear();
        }
    }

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


        public static string FormatHours(double h)
        {
            if (h < 1) return (int)Math.Round(h * 60) + " мин";
            if (h < 48) return Math.Round(h, 1).ToString("0.#") + " ч";
            return Math.Round(h / 24, 1).ToString("0.#") + " дн";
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


    // ---------------------------------------------------------------------------------------------
    // Developer tool: live view of everything a HID device sends (+ reading feature reports).
    // Read-only: GET requests only, nothing is written to the device.
    // ---------------------------------------------------------------------------------------------
    class InspectorForm : Form
    {
        readonly ListBox devList = new ListBox();
        readonly TextBox outBox = new TextBox();
        readonly Button startBtn = new Button(), clearBtn = new Button(), copyBtn = new Button(), saveBtn = new Button(),
                        featBtn = new Button(), refreshBtn = new Button();
        readonly CheckBox dedupe = new CheckBox();
        readonly Label status = new Label();
        readonly System.Windows.Forms.Timer pump = new System.Windows.Forms.Timer();
        Recorder rec;
        DevGroup cur;
        int shown = 0;
        readonly Dictionary<int, string> lastPerChannel = new Dictionary<int, string>();

        public InspectorForm()
        {
            Text = "BatLook — просмотр сообщений устройств";
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9.75f);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1000, 600);
            MinimumSize = new Size(760, 420);

            devList.SetBounds(12, 12, 330, 540);
            devList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
            devList.HorizontalScrollbar = true;
            devList.DoubleClick += (s, e) => StartStop();

            refreshBtn.Text = "Обновить список";
            refreshBtn.SetBounds(12, 558, 330, 30);
            refreshBtn.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            refreshBtn.Click += (s, e) => LoadDevices();

            int x = 354;
            foreach (var b in new[] { startBtn, featBtn, clearBtn, copyBtn, saveBtn })
            {
                b.SetBounds(x, 12, b == featBtn ? 190 : 120, 30);
                x += b.Width + 8;
                Controls.Add(b);
            }
            startBtn.Text = "Слушать"; startBtn.Click += (s, e) => StartStop();
            featBtn.Text = "Прочитать feature-отчёты"; featBtn.Click += (s, e) => ReadFeatures();
            clearBtn.Text = "Очистить"; clearBtn.Click += (s, e) => { outBox.Clear(); lastPerChannel.Clear(); };
            copyBtn.Text = "Копировать"; copyBtn.Click += (s, e) => { if (outBox.TextLength > 0) Clipboard.SetText(outBox.Text); };
            saveBtn.Text = "Сохранить…"; saveBtn.Click += (s, e) => Save();

            dedupe.Text = "Скрывать повторы";
            dedupe.Checked = true;
            dedupe.AutoSize = true;
            dedupe.Location = new Point(354, 50);
            dedupe.Anchor = AnchorStyles.Top | AnchorStyles.Left;

            outBox.Multiline = true;
            outBox.ReadOnly = true;
            outBox.ScrollBars = ScrollBars.Both;
            outBox.WordWrap = false;
            outBox.Font = new Font("Consolas", 9.5f);
            outBox.BackColor = Color.FromArgb(250, 250, 250);
            outBox.SetBounds(354, 78, 634, 474);
            outBox.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            status.SetBounds(354, 562, 634, 24);
            status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            status.ForeColor = Color.DimGray;
            status.Text = "Выберите устройство и нажмите «Слушать». Окно только читает данные и ничего не отправляет устройству.";

            Controls.AddRange(new Control[] { devList, refreshBtn, dedupe, outBox, status });

            pump.Interval = 200;
            pump.Tick += (s, e) => Pump();
            pump.Start();
            LoadDevices();
            Theme.Apply(this);
            outBox.BackColor = Theme.Card;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            pump.Stop();
            if (rec != null) rec.Stop();
            base.OnFormClosed(e);
        }

        void LoadDevices()
        {
            devList.Items.Clear();
            devList.Items.AddRange(DevGroup.Scan().ToArray());
        }

        void Append(string line)
        {
            if (outBox.TextLength > 400000) outBox.Text = outBox.Text.Substring(outBox.TextLength - 200000);
            outBox.AppendText(line + "\r\n");
        }

        void StartStop()
        {
            if (rec != null)
            {
                rec.Stop(); rec = null;
                startBtn.Text = "Слушать";
                Append("— остановлено —");
                return;
            }
            cur = devList.SelectedItem as DevGroup;
            if (cur == null) { status.Text = "Сначала выберите устройство в списке слева."; return; }
            rec = new Recorder(cur.Cols);
            rec.Start();
            shown = 0;
            lastPerChannel.Clear();
            Append("— " + cur + " —");
            for (int i = 0; i < cur.Cols.Count; i++)
            {
                var c = cur.Cols[i];
                Append(string.Format("  канал {0}: page {1:X4} usage {2:X4}  in {3}  feat {4}  {5}", i, c.UsagePage, c.Usage, c.InLen, c.FeatLen, c.Iface));
            }
            if (rec.Opened == 0)
            {
                Append("  Windows не даёт читать ни один канал (так бывает с обычными мышами/клавиатурами).");
                rec.Stop(); rec = null;
                return;
            }
            Append("  открыто каналов: " + rec.Opened + ". Ждём сообщения…");
            startBtn.Text = "Стоп";
        }

        void Pump()
        {
            if (rec == null) return;
            var all = rec.Snapshot();
            for (; shown < all.Count; shown++)
            {
                var r = all[shown];
                string hex = Hex(r.D);
                string prev;
                if (dedupe.Checked && lastPerChannel.TryGetValue(r.Src, out prev) && prev == hex) continue;
                lastPerChannel[r.Src] = hex;
                Append(r.T.ToString("HH:mm:ss.fff") + "  кан." + r.Src + "  " + hex);
            }
            status.Text = "Сообщений получено: " + all.Count;
        }

        void ReadFeatures()
        {
            var g = devList.SelectedItem as DevGroup;
            if (g == null) { status.Text = "Сначала выберите устройство в списке слева."; return; }
            Append("— feature-отчёты: " + g + " —");
            for (int i = 0; i < g.Cols.Count; i++)
            {
                var c = g.Cols[i];
                if (c.FeatLen <= 0) continue;
                using (var h = Native.CreateFile(c.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) { Append("  канал " + i + ": нельзя открыть"); continue; }
                    var ids = c.FeatureIds.Count > 0 ? c.FeatureIds : new List<int> { 0 };
                    foreach (int id in ids)
                    {
                        var buf = new byte[c.FeatLen];
                        buf[0] = (byte)id;
                        if (Native.HidD_GetFeature(h, buf, buf.Length)) Append("  канал " + i + "  id " + id.ToString("X2") + ":  " + Hex(buf));
                        else Append("  канал " + i + "  id " + id.ToString("X2") + ":  ошибка " + Marshal.GetLastWin32Error());
                    }
                }
            }
        }

        void Save()
        {
            using (var dlg = new SaveFileDialog { Filter = "Текст (*.txt)|*.txt", FileName = "batlook_hid_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt" })
                if (dlg.ShowDialog(this) == DialogResult.OK) File.WriteAllText(dlg.FileName, outBox.Text, Encoding.UTF8);
        }

        static string Hex(byte[] d)
        {
            int last = d.Length - 1;
            while (last > 0 && d[last] == 0) last--;
            var sb = new StringBuilder();
            for (int i = 0; i <= last; i++) { if (i > 0) sb.Append(' '); sb.Append(d[i].ToString("X2")); }
            if (last < d.Length - 1) sb.Append("  (+" + (d.Length - 1 - last) + " нулей)");
            return sb.ToString();
        }
    }


    // =============================================================================================
    // Dark neon theme: colours, helpers, menu renderer and small custom-drawn controls
    // =============================================================================================
    static class Theme
    {
        // warm dark backgrounds
        public static readonly Color Bg = Color.FromArgb(14, 12, 11);
        public static readonly Color Side = Color.FromArgb(20, 17, 15);
        public static readonly Color Card = Color.FromArgb(27, 23, 20);
        public static readonly Color CardHover = Color.FromArgb(36, 30, 26);
        public static readonly Color Border = Color.FromArgb(52, 44, 38);
        public static readonly Color Text = Color.FromArgb(245, 239, 233);
        public static readonly Color Sub = Color.FromArgb(168, 154, 142);
        public static readonly Color Dim = Color.FromArgb(112, 101, 92);
        // warm neon accent: orange -> red-orange, golden highlight
        public static readonly Color Accent = Color.FromArgb(255, 140, 40);
        public static readonly Color Accent2 = Color.FromArgb(255, 84, 46);
        public static readonly Color Accent3 = Color.FromArgb(255, 198, 92);
        // level colours
        public static readonly Color Green = Color.FromArgb(76, 230, 140);
        public static readonly Color Amber = Color.FromArgb(250, 210, 40);
        public static readonly Color Red = Color.FromArgb(255, 70, 70);

        public const string IconFont = "Segoe MDL2 Assets";
        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        static float scale = 0;

        public static float Scale
        {
            get
            {
                if (scale <= 0) using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
                return scale;
            }
        }

        public static int Px(float v) { return (int)Math.Round(v * Scale); }

        // fonts are cached: they are created a lot while painting
        public static Font F(float size, bool bold)
        {
            string key = size + (bold ? "b" : "");
            Font f;
            if (!fonts.TryGetValue(key, out f)) { f = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size); fonts[key] = f; }
            return f;
        }

        public static Font Icons(float size)
        {
            string key = "i" + size;
            Font f;
            if (!fonts.TryGetValue(key, out f)) { f = new Font(IconFont, size); fonts[key] = f; }
            return f;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // soft neon halo: a few wide, very transparent strokes under the real outline
        public static void Glow(Graphics g, GraphicsPath path, Color c, float strength)
        {
            for (int i = 4; i >= 1; i--)
                using (var p = new Pen(Color.FromArgb((int)(18 * strength * (5 - i)), c), i * 2.2f * Scale) { LineJoin = LineJoin.Round })
                    g.DrawPath(p, path);
        }

        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static Color LevelColor(DeviceState d)
        {
            if (!d.Connected || d.Percent < 0) return Dim;
            if (d.Charging) return Green;
            if (d.Percent <= Notifier.CritLevel) return Red;
            if (d.Percent <= Notifier.LowLevel) return Amber;
            return Accent;
        }

        public static string TypeName(string type)
        {
            switch (type)
            {
                case "mouse": return "Мышь";
                case "headset": return "Наушники";
                case "keyboard": return "Клавиатура";
                case "gamepad": return "Геймпад";
                default: return "Устройство";
            }
        }

        // dark title bar and border on Windows 11 (ignored on older systems)
        public static void DarkTitle(Form f)
        {
            try
            {
                int on = 1;
                Native.DwmSetWindowAttribute(f.Handle, 20, ref on, 4);           // immersive dark mode
                int caption = Side.R | (Side.G << 8) | (Side.B << 16);
                Native.DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);      // caption colour
                int border = Border.R | (Border.G << 8) | (Border.B << 16);
                Native.DwmSetWindowAttribute(f.Handle, 34, ref border, 4);       // border colour
                int text = Text.R | (Text.G << 8) | (Text.B << 16);
                Native.DwmSetWindowAttribute(f.Handle, 36, ref text, 4);         // caption text colour
            }
            catch { }
        }

        // quick dark restyle for the older standard-control windows (wizard, inspector, dialogs)
        public static void Apply(Control root)
        {
            var f = root as Form;
            if (f != null)
            {
                f.BackColor = Bg; f.ForeColor = Text;
                f.HandleCreated += (s, e) => DarkTitle(f);
                if (f.IsHandleCreated) DarkTitle(f);
            }
            foreach (Control c in root.Controls) ApplyOne(c);
            root.ControlAdded += (s, e) => ApplyOne(e.Control);
        }

        static void ApplyOne(Control c)
        {
            if (c is TextBox || c is ListBox || c is ComboBox || c is NumericUpDown || c is ListView)
            {
                c.BackColor = Card; c.ForeColor = Text;
                var tb = c as TextBox; if (tb != null) tb.BorderStyle = BorderStyle.FixedSingle;
                var lb = c as ListBox; if (lb != null) lb.BorderStyle = BorderStyle.FixedSingle;
                var cb = c as ComboBox; if (cb != null) cb.FlatStyle = FlatStyle.Flat;
            }
            else if (c is Button)
            {
                var b = (Button)c;
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = Card; b.ForeColor = Text;
                b.FlatAppearance.BorderColor = Border;
                b.FlatAppearance.MouseOverBackColor = CardHover;
                b.FlatAppearance.MouseDownBackColor = Border;
            }
            else if (c is CheckBox || c is RadioButton || c is Label)
            {
                c.ForeColor = c.ForeColor == Color.DimGray ? Sub : Text;
                if (!(c.BackColor == Color.Transparent)) c.BackColor = Color.Transparent;
            }
            else if (c is Panel)
            {
                if (c.BackColor == SystemColors.Control || c.BackColor == Color.White) c.BackColor = Bg;
            }
            foreach (Control ch in c.Controls) ApplyOne(ch);
            c.ControlAdded += (s, e) => ApplyOne(e.Control);
        }

        // roomier menu items (recursively, submenus included)
        public static void Tall(ToolStrip strip)
        {
            strip.Font = F(10f, false);
            foreach (ToolStripItem it in strip.Items)
            {
                if (it is ToolStripSeparator) continue;
                it.Padding = new Padding(2, Px(5), 2, Px(5));
                var dd = it as ToolStripDropDownItem;
                if (dd != null && dd.HasDropDownItems) Tall(dd.DropDown);
            }
        }

        // shared icon drawing for the taskbar widget and the window
        public static void DeviceIcon(Graphics g, string type, RectangleF box, int pct, Color col, float stroke)
        {
            float iw, ih;
            Widget.IconSize(type, (int)(box.Height / 0.42f), out iw, out ih);
            float x = box.X + (box.Width - iw) / 2, y = box.Y + (box.Height - ih) / 2;
            Widget.DrawIcon(g, type, x, y, iw, ih, pct, col, col.A, stroke);
        }
    }

    class NeonColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Side; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Side; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Side; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Side; } }
        public override Color MenuBorder { get { return Theme.Border; } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color MenuItemSelected { get { return Theme.CardHover; } }
        public override Color SeparatorDark { get { return Theme.Border; } }
        public override Color SeparatorLight { get { return Theme.Border; } }
    }

    class NeonMenuRenderer : ToolStripProfessionalRenderer
    {
        public NeonMenuRenderer() : base(new NeonColors()) { RoundedEdges = false; }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(Theme.Side)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            using (var b = new LinearGradientBrush(new Rectangle(0, 0, Math.Max(1, e.ToolStrip.Width), 1), Color.FromArgb(150, Theme.Accent), Color.FromArgb(150, Theme.Accent3), 0f))
            using (var p = new Pen(b))
                e.Graphics.DrawRectangle(p, r);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(Theme.Side)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2);
            using (var path = Theme.Round(r, 6 * Theme.Scale))
            {
                using (var b = new LinearGradientBrush(r, Color.FromArgb(70, Theme.Accent), Color.FromArgb(55, Theme.Accent2), 0f))
                    g.FillPath(b, path);
                using (var p = new Pen(Color.FromArgb(170, Theme.Accent)))
                    g.DrawPath(p, path);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Theme.Sub : (e.Item.Selected ? Color.White : Theme.Text);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 10, y, e.Item.Width - 10, y);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.Accent;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ImageRectangle;
            using (var p = new Pen(Theme.Accent, 2f * Theme.Scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[] {
                    new PointF(r.Left + r.Width * 0.18f, r.Top + r.Height * 0.55f),
                    new PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.78f),
                    new PointF(r.Left + r.Width * 0.84f, r.Top + r.Height * 0.28f) });
        }
    }

    // base for custom-drawn controls: double buffered, transparent-friendly, hover tracking
    class NeonControl : Control
    {
        protected bool hover, down;

        public NeonControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            ForeColor = Theme.Text;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected Graphics Prep(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            return g;
        }
    }

    class NeonButton : NeonControl
    {
        public enum Kind { Normal, Primary, Danger }
        public Kind Style = Kind.Normal;
        public string Glyph = "";

        public NeonButton(string text, Kind style)
        {
            Text = text;
            Style = style;
            Size = new Size(Theme.Px(200), Theme.Px(38));
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = new RectangleF(1.5f, 1.5f, Width - 3, Height - 3);
            float rad = 9 * Theme.Scale;
            Color edge = Style == Kind.Danger ? Theme.Red : Theme.Accent;
            using (var path = Theme.Round(r, rad))
            {
                if (!Enabled)
                {
                    using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
                    using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
                }
                else if (Style == Kind.Primary)
                {
                    if (hover) Theme.Glow(g, path, Theme.Accent, 1f);
                    using (var b = new LinearGradientBrush(r, down ? Theme.Mix(Theme.Accent, Color.Black, 0.2f) : Theme.Accent, Theme.Accent2, 0f))
                        g.FillPath(b, path);
                }
                else
                {
                    if (hover) Theme.Glow(g, path, edge, 0.7f);
                    using (var b = new SolidBrush(hover ? Theme.CardHover : Theme.Card)) g.FillPath(b, path);
                    using (var p = new Pen(hover ? edge : Theme.Border, 1.2f * Theme.Scale)) g.DrawPath(p, path);
                }
            }
            Color fg = !Enabled ? Theme.Dim : Style == Kind.Primary ? Color.FromArgb(10, 12, 20) : Style == Kind.Danger ? Theme.Red : Theme.Text;
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            string t = Text;
            if (Glyph.Length > 0)
            {
                var font = Theme.F(10f, true);
                var tsz = g.MeasureString(t, font);
                float gw = 22 * Theme.Scale;
                float x0 = (Width - tsz.Width - gw) / 2;
                using (var b = new SolidBrush(fg))
                {
                    g.DrawString(Glyph, Theme.Icons(11f), b, new RectangleF(x0, 0, gw, Height), sf);
                    g.DrawString(t, font, b, new RectangleF(x0 + gw, 0, tsz.Width + 4, Height), sf);
                }
            }
            else using (var b = new SolidBrush(fg)) g.DrawString(t, Theme.F(10f, true), b, new RectangleF(0, 0, Width, Height), sf);
        }
    }

    class NeonToggle : NeonControl
    {
        bool on;
        public event EventHandler Changed;

        public NeonToggle(bool value)
        {
            on = value;
            Size = new Size(Theme.Px(48), Theme.Px(26));
        }

        public bool On
        {
            get { return on; }
            set { if (on == value) return; on = value; Invalidate(); }
        }

        protected override void OnClick(EventArgs e)
        {
            on = !on;
            Invalidate();
            var c = Changed; if (c != null) c(this, EventArgs.Empty);
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = new RectangleF(2, 2, Width - 4, Height - 4);
            using (var path = Theme.Round(r, r.Height / 2))
            {
                if (on)
                {
                    Theme.Glow(g, path, Theme.Accent, hover ? 1f : 0.6f);
                    using (var b = new LinearGradientBrush(r, Theme.Accent, Theme.Accent2, 0f)) g.FillPath(b, path);
                }
                else
                {
                    using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
                    using (var p = new Pen(hover ? Theme.Sub : Theme.Border, 1.4f * Theme.Scale)) g.DrawPath(p, path);
                }
            }
            float k = r.Height - 6 * Theme.Scale;
            float kx = on ? r.Right - k - 3 * Theme.Scale : r.X + 3 * Theme.Scale;
            using (var b = new SolidBrush(on ? Color.White : Theme.Sub)) g.FillEllipse(b, kx, r.Y + 3 * Theme.Scale, k, k);
        }
    }

    // selectable chip ("24 часа", device names on the history page)
    class NeonPill : NeonControl
    {
        public bool Selected;
        public object Tag2;

        public NeonPill(string text)
        {
            Text = text;
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
            {
                var sz = g.MeasureString(text, Theme.F(9.5f, true));
                Size = new Size((int)sz.Width + Theme.Px(28), Theme.Px(32));
            }
            Margin = new Padding(0, 0, Theme.Px(8), Theme.Px(8));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            var r = new RectangleF(1, 1, Width - 2, Height - 2);
            using (var path = Theme.Round(r, r.Height / 2))
            {
                if (Selected)
                {
                    using (var b = new LinearGradientBrush(r, Color.FromArgb(70, Theme.Accent), Color.FromArgb(70, Theme.Accent2), 0f)) g.FillPath(b, path);
                    using (var p = new Pen(Theme.Accent, 1.3f * Theme.Scale)) g.DrawPath(p, path);
                }
                else
                {
                    using (var b = new SolidBrush(hover ? Theme.CardHover : Theme.Card)) g.FillPath(b, path);
                    using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
                }
            }
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var b = new SolidBrush(Selected ? Color.White : Theme.Sub)) g.DrawString(Text, Theme.F(9.5f, true), b, new RectangleF(0, 0, Width, Height), sf);
        }
    }

    // actions of the taskbar widget that the main window can trigger
    static class AppActions
    {
        public static Action OpenWizard, OpenInspector, CheckUpdates, StartUpdate, ResetPosition, RedrawWidget, NotifySample, Uninstall;

        public static void Run(Action a) { if (a != null) a(); }
    }

    // ---------------------------------------------------------------------------------------------
    // Device tile on the main page
    // ---------------------------------------------------------------------------------------------
    class DeviceTile : NeonControl
    {
        public readonly DeviceState D;
        public Action<DeviceTile> MenuRequested;
        RectangleF moreRect;
        bool hoverMore;

        public DeviceTile(DeviceState d)
        {
            D = d;
            Size = new Size(Theme.Px(300), Theme.Px(184));
            Margin = new Padding(0, 0, Theme.Px(16), Theme.Px(16));
            Cursor = Cursors.Default;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool h = moreRect.Contains(e.Location);
            if (h != hoverMore) { hoverMore = h; Cursor = h ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right || moreRect.Contains(e.Location))
            {
                var m = MenuRequested; if (m != null) m(this);
            }
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            float s = Theme.Scale;
            var d = D;
            Color lc = Theme.LevelColor(d);
            bool live = d.Connected && d.Percent >= 0;
            var card = new RectangleF(6 * s, 6 * s, Width - 12 * s, Height - 12 * s);

            using (var path = Theme.Round(card, 16 * s))
            {
                if (hover && live) Theme.Glow(g, path, lc, 0.55f);
                using (var b = new LinearGradientBrush(card, hover ? Theme.CardHover : Theme.Card, Theme.Mix(Theme.Card, Theme.Bg, 0.4f), 90f))
                    g.FillPath(b, path);
                using (var p = new Pen(hover ? Color.FromArgb(150, lc) : Theme.Border, 1.2f * s)) g.DrawPath(p, path);
            }

            // icon badge
            var badge = new RectangleF(card.X + 16 * s, card.Y + 16 * s, 44 * s, 44 * s);
            using (var bp = Theme.Round(badge, 12 * s))
            {
                using (var b = new SolidBrush(Color.FromArgb(live ? 40 : 18, lc))) g.FillPath(b, bp);
                using (var p = new Pen(Color.FromArgb(live ? 120 : 60, lc))) g.DrawPath(p, bp);
            }
            var iconBox = new RectangleF(badge.X + 9 * s, badge.Y + 9 * s, badge.Width - 18 * s, badge.Height - 18 * s);
            Theme.DeviceIcon(g, d.P.Type, iconBox, live ? d.Percent : -1, live ? lc : Theme.Sub, 1.6f * s);

            // name + subtitle
            float tx = badge.Right + 12 * s, tw = card.Right - tx - 40 * s;
            var sfL = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            using (var b = new SolidBrush(Theme.Text)) g.DrawString(d.P.Name, Theme.F(11f, true), b, new RectangleF(tx, badge.Y + 1 * s, tw, 24 * s), sfL);
            string sub = Theme.TypeName(d.P.Type) + (d.P.Protocol == "bluetooth" ? " · Bluetooth" : "") + (d.Hidden ? " · скрыто с панели" : "");
            using (var b = new SolidBrush(Theme.Sub)) g.DrawString(sub, Theme.F(9f, false), b, new RectangleF(tx, badge.Y + 24 * s, tw, 20 * s), sfL);

            // "more" button
            moreRect = new RectangleF(card.Right - 38 * s, card.Y + 12 * s, 28 * s, 28 * s);
            if (hoverMore)
                using (var mp = Theme.Round(moreRect, 8 * s))
                using (var b = new SolidBrush(Theme.Border)) g.FillPath(b, mp);
            var sfC = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var b = new SolidBrush(hoverMore ? Theme.Accent : Theme.Sub)) g.DrawString("", Theme.Icons(11f), b, moreRect, sfC);

            // big percentage
            string big = live ? d.Percent + "%" : "—";
            var bigFont = Theme.F(26f, true);
            var bigPos = new PointF(card.X + 14 * s, badge.Bottom + 6 * s);
            if (live)
                using (var glow = new SolidBrush(Color.FromArgb(45, lc)))
                {
                    g.DrawString(big, bigFont, glow, bigPos.X - 1, bigPos.Y - 1);
                    g.DrawString(big, bigFont, glow, bigPos.X + 1, bigPos.Y + 1);
                }
            using (var b = new SolidBrush(live ? lc : Theme.Dim)) g.DrawString(big, bigFont, b, bigPos);
            if (live && d.Charging)
            {
                var bsz = g.MeasureString(big, bigFont);
                using (var b = new SolidBrush(Theme.Green)) g.DrawString("", Theme.Icons(16f), b, bigPos.X + bsz.Width - 4 * s, bigPos.Y + 12 * s);
            }

            // battery bar
            var bar = new RectangleF(card.X + 16 * s, card.Bottom - 44 * s, card.Width - 32 * s, 8 * s);
            using (var tp = Theme.Round(bar, bar.Height / 2))
            using (var b = new SolidBrush(Theme.Border)) g.FillPath(b, tp);
            if (live && d.Percent > 0)
            {
                var fill = new RectangleF(bar.X, bar.Y, Math.Max(bar.Height, bar.Width * d.Percent / 100f), bar.Height);
                using (var fp = Theme.Round(fill, bar.Height / 2))
                {
                    Theme.Glow(g, fp, lc, 0.8f);
                    using (var b = new LinearGradientBrush(new RectangleF(bar.X, bar.Y, bar.Width, bar.Height), lc,
                                                           lc == Theme.Accent ? Theme.Accent3 : Theme.Mix(lc, Color.White, 0.35f), 0f))
                        g.FillPath(b, fp);
                }
            }

            // status line
            string st;
            Color dot;
            if (!d.Connected) { st = "Не подключено" + (d.LastUpdate.Year > 2000 ? " · было " + d.LastUpdate.ToString("dd.MM HH:mm") : ""); dot = Theme.Dim; }
            else if (d.Percent < 0) { st = "Подключено · ждём данные"; dot = Theme.Amber; }
            else if (d.Charging) { st = "Заряжается · " + d.LastUpdate.ToString("HH:mm"); dot = Theme.Green; }
            else { st = "Подключено · обновлено " + d.LastUpdate.ToString("HH:mm"); dot = Theme.Accent; }
            if (d.P.CalibratedMax > 0) st += " · калибр.";
            float sy = card.Bottom - 28 * s;
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, card.X + 17 * s, sy + 5 * s, 7 * s, 7 * s);
            using (var b = new SolidBrush(Theme.Sub)) g.DrawString(st, Theme.F(8.5f, false), b, new RectangleF(card.X + 30 * s, sy, card.Width - 40 * s, 18 * s), sfL);
        }
    }

    class AddTile : NeonControl
    {
        public AddTile()
        {
            Size = new Size(Theme.Px(300), Theme.Px(184));
            Margin = new Padding(0, 0, Theme.Px(16), Theme.Px(16));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            float s = Theme.Scale;
            var card = new RectangleF(6 * s, 6 * s, Width - 12 * s, Height - 12 * s);
            using (var path = Theme.Round(card, 16 * s))
            {
                if (hover) Theme.Glow(g, path, Theme.Accent2, 0.6f);
                using (var b = new SolidBrush(hover ? Theme.Card : Theme.Bg)) g.FillPath(b, path);
                using (var p = new Pen(hover ? Theme.Accent2 : Theme.Border, 1.4f * s) { DashStyle = DashStyle.Dash }) g.DrawPath(p, path);
            }
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var b = new SolidBrush(hover ? Theme.Accent2 : Theme.Sub))
            {
                g.DrawString("", Theme.Icons(20f), b, new RectangleF(card.X, card.Y + card.Height * 0.22f, card.Width, 40 * s), sf);
                g.DrawString("Найти новое устройство", Theme.F(10.5f, true), b, new RectangleF(card.X, card.Y + card.Height * 0.5f, card.Width, 26 * s), sf);
            }
            using (var b = new SolidBrush(Theme.Dim))
                g.DrawString("мастер подберёт профиль для донгла", Theme.F(8.5f, false), b, new RectangleF(card.X, card.Y + card.Height * 0.66f, card.Width, 22 * s), sf);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // History chart (dark)
    // ---------------------------------------------------------------------------------------------
    class HistoryChart : NeonControl
    {
        public List<HistPoint> Points = new List<HistPoint>();
        public DateTime From, To;

        public HistoryChart() { Cursor = Cursors.Default; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            float s = Theme.Scale;
            var card = new RectangleF(0, 0, Width - 1, Height - 1);
            using (var path = Theme.Round(card, 16 * s))
            {
                using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
                using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
            }
            float left = 52 * s, right = Width - 22 * s, top = 22 * s, bottom = Height - 36 * s;
            DateTime t0 = From, t1 = To <= From ? From.AddHours(1) : To;
            Func<DateTime, float> X = tt => left + (float)((tt - t0).TotalSeconds / (t1 - t0).TotalSeconds) * (right - left);
            Func<int, float> Y = vv => bottom - vv / 100f * (bottom - top);

            using (var grid = new Pen(Color.FromArgb(44, 38, 33)))
            using (var axis = new SolidBrush(Theme.Dim))
            {
                foreach (int v in new[] { 0, 25, 50, 75, 100 })
                {
                    g.DrawLine(grid, left, Y(v), right, Y(v));
                    g.DrawString(v + "%", Theme.F(8f, false), axis, 12 * s, Y(v) - 8 * s);
                }
                for (int i = 0; i <= 4; i++)
                {
                    DateTime t = t0.AddSeconds((t1 - t0).TotalSeconds * i / 4);
                    string lbl = (t1 - t0).TotalHours <= 36 ? t.ToString("HH:mm") : t.ToString("dd.MM");
                    var sz = g.MeasureString(lbl, Theme.F(8f, false));
                    g.DrawString(lbl, Theme.F(8f, false), axis, Math.Min(Math.Max(X(t) - sz.Width / 2, left - sz.Width / 2), right - sz.Width), bottom + 8 * s);
                }
            }
            if (Points.Count == 0)
            {
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                using (var b = new SolidBrush(Theme.Sub)) g.DrawString("За этот период данных нет", Theme.F(10f, false), b, new RectangleF(left, top, right - left, bottom - top), sf);
                return;
            }

            // split into segments at gaps > 30 min; each gets a neon line and a soft area fill
            var seg = new List<PointF>();
            Action flush = () =>
            {
                if (seg.Count >= 2)
                {
                    var area = new List<PointF>(seg);
                    area.Add(new PointF(seg[seg.Count - 1].X, bottom));
                    area.Add(new PointF(seg[0].X, bottom));
                    using (var b = new LinearGradientBrush(new RectangleF(left, top, right - left, bottom - top + 1), Color.FromArgb(70, Theme.Accent), Color.FromArgb(0, Theme.Accent2), 90f))
                        g.FillPolygon(b, area.ToArray());
                    using (var gp = new GraphicsPath())
                    {
                        gp.AddLines(seg.ToArray());
                        Theme.Glow(g, gp, Theme.Accent, 0.9f);
                        using (var p = new Pen(Theme.Accent, 2.2f * s) { LineJoin = LineJoin.Round }) g.DrawPath(p, gp);
                    }
                }
                seg.Clear();
            };
            for (int i = 0; i < Points.Count; i++)
            {
                if (i > 0 && (Points[i].T - Points[i - 1].T).TotalMinutes > 30) flush();
                seg.Add(new PointF(X(Points[i].T), Y(Points[i].Pct)));
            }
            flush();
            // charging parts on top in green
            using (var pc = new Pen(Theme.Green, 2.4f * s) { LineJoin = LineJoin.Round })
                for (int i = 1; i < Points.Count; i++)
                {
                    var a = Points[i - 1]; var b2 = Points[i];
                    if ((b2.T - a.T).TotalMinutes > 30 || !(a.Charging || b2.Charging)) continue;
                    g.DrawLine(pc, X(a.T), Y(a.Pct), X(b2.T), Y(b2.Pct));
                }
            var last = Points[Points.Count - 1];
            float lx = X(last.T), ly = Y(last.Pct);
            using (var b = new SolidBrush(Color.FromArgb(60, Theme.Accent))) g.FillEllipse(b, lx - 8 * s, ly - 8 * s, 16 * s, 16 * s);
            using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, lx - 4 * s, ly - 4 * s, 8 * s, 8 * s);
        }
    }

    // small stat card on the history page
    class StatCard : NeonControl
    {
        public string Title = "", Value = "", Note = "";
        public Color Accent = Theme.Accent;

        public StatCard() { Size = new Size(Theme.Px(220), Theme.Px(86)); Margin = new Padding(0, 0, Theme.Px(14), 0); Cursor = Cursors.Default; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = Prep(e);
            float s = Theme.Scale;
            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            using (var path = Theme.Round(r, 14 * s))
            {
                using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
                using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
            }
            using (var b = new SolidBrush(Accent)) g.FillRectangle(b, 0, 16 * s, 3 * s, Height - 32 * s);
            using (var b = new SolidBrush(Theme.Sub)) g.DrawString(Title, Theme.F(8.5f, false), b, 16 * s, 12 * s);
            using (var b = new SolidBrush(Theme.Text)) g.DrawString(Value, Theme.F(16f, true), b, 14 * s, 30 * s);
            if (Note.Length > 0) using (var b = new SolidBrush(Theme.Dim)) g.DrawString(Note, Theme.F(8f, false), b, 16 * s, Height - 22 * s);
        }
    }

    // a settings row: title, description, control on the right
    class SettingRow : Panel
    {
        public SettingRow(string title, string desc, Control right, int width)
        {
            float s = Theme.Scale;
            DoubleBuffered = true;
            BackColor = Color.Transparent;
            Size = new Size(width, Theme.Px(desc.Length > 0 ? 72 : 56));
            Margin = new Padding(0, 0, 0, Theme.Px(10));
            Paint += (o, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                var r = new RectangleF(0, 0, Width - 1, Height - 1);
                using (var path = Theme.Round(r, 12 * s))
                {
                    using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
                    using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
                }
                float ty = desc.Length > 0 ? 14 * s : (Height - 20 * s) / 2;
                using (var b = new SolidBrush(Theme.Text)) g.DrawString(title, Theme.F(10.5f, true), b, 18 * s, ty);
                if (desc.Length > 0) using (var b = new SolidBrush(Theme.Sub)) g.DrawString(desc, Theme.F(8.5f, false), b, new RectangleF(18 * s, 38 * s, Width - 40 * s - (right != null ? right.Width : 0), 30 * s));
            };
            if (right != null)
            {
                right.Location = new Point(Width - right.Width - Theme.Px(18), (Height - right.Height) / 2);
                right.Anchor = AnchorStyles.Right;
                Controls.Add(right);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Main window
    // ---------------------------------------------------------------------------------------------
    class MainForm : Form
    {
        static MainForm instance;

        public static void Open(string page)
        {
            if (instance == null || instance.IsDisposed) { instance = new MainForm(); instance.Show(); }
            if (instance.WindowState == FormWindowState.Minimized) instance.WindowState = FormWindowState.Normal;
            if (page != null) instance.Go(page);
            instance.Activate();
            instance.BringToFront();
        }

        public static void NotifyChanged()
        {
            var f = instance;
            if (f == null || f.IsDisposed || !f.IsHandleCreated) return;
            try { f.BeginInvoke((Action)f.OnDevicesChanged); } catch { }
        }

        class NavItem
        {
            public string Id, Title, Glyph;
            public RectangleF Rect;
        }

        readonly List<NavItem> nav = new List<NavItem>();
        readonly Panel side = new Panel(), content = new Panel();
        string page = "devices";
        int hoverNav = -1;
        readonly FlowLayoutPanel tiles = new FlowLayoutPanel();
        string tileKey = "";
        readonly ContextMenuStrip tileMenu = new ContextMenuStrip();
        // history page state
        string histDevice;
        int histRange = 0;   // 0 = 24 h, 1 = 7 d, 2 = 30 d, 3 = all
        HistoryChart chart;
        StatCard statNow, statRate, statLeft;
        readonly System.Windows.Forms.Timer refresh = new System.Windows.Forms.Timer();

        public MainForm()
        {
            Text = "BatLook";
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.F(9.5f, false);
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            ClientSize = new Size(Theme.Px(1080), Theme.Px(700));
            MinimumSize = new Size(Theme.Px(860), Theme.Px(560));
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            nav.Add(new NavItem { Id = "devices", Title = "Устройства", Glyph = "" });
            nav.Add(new NavItem { Id = "history", Title = "История заряда", Glyph = "" });
            nav.Add(new NavItem { Id = "notify", Title = "Уведомления", Glyph = "" });
            nav.Add(new NavItem { Id = "settings", Title = "Настройки", Glyph = "" });
            nav.Add(new NavItem { Id = "dev", Title = "Разработчикам", Glyph = "" });
            nav.Add(new NavItem { Id = "about", Title = "О программе", Glyph = "" });

            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(side, true, null);
            side.Dock = DockStyle.Left;
            side.Width = Theme.Px(232);
            side.BackColor = Theme.Side;
            side.Paint += PaintSide;
            side.MouseMove += (s, e) =>
            {
                int h = -1;
                for (int i = 0; i < nav.Count; i++) if (nav[i].Rect.Contains(e.Location)) h = i;
                if (h != hoverNav) { hoverNav = h; side.Cursor = h >= 0 || UpdateRect().Contains(e.Location) ? Cursors.Hand : Cursors.Default; side.Invalidate(); }
                else side.Cursor = h >= 0 || UpdateRect().Contains(e.Location) ? Cursors.Hand : Cursors.Default;
            };
            side.MouseLeave += (s, e) => { hoverNav = -1; side.Invalidate(); };
            side.MouseClick += (s, e) =>
            {
                foreach (var n in nav) if (n.Rect.Contains(e.Location)) { Go(n.Id); return; }
                if (Updater.Available != null && UpdateRect().Contains(e.Location)) AppActions.Run(AppActions.StartUpdate);
            };

            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(content, true, null);
            content.Dock = DockStyle.Fill;
            content.BackColor = Theme.Bg;
            content.AutoScroll = true;
            content.Padding = new Padding(Theme.Px(36), Theme.Px(28), Theme.Px(28), Theme.Px(28));

            Controls.Add(content);
            Controls.Add(side);

            tiles.BackColor = Theme.Bg;
            tiles.AutoSize = true;
            tiles.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            tiles.WrapContents = true;

            refresh.Interval = 30000;
            refresh.Tick += (s, e) => { if (page == "devices") { foreach (Control c in tiles.Controls) c.Invalidate(); } else if (page == "history") LoadHistory(); };
            refresh.Start();
            // pages are laid out for the current width: rebuild after resizing / maximizing
            ResizeEnd += (s, e) => Go(page);
            SizeChanged += (s, e) => { if (WindowState != lastState) { lastState = WindowState; if (WindowState != FormWindowState.Minimized) Go(page); } };
        }

        FormWindowState lastState = FormWindowState.Normal;

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Go(page);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitle(this);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            refresh.Stop();
            base.OnFormClosed(e);
        }

        RectangleF UpdateRect()
        {
            float s = Theme.Scale;
            return new RectangleF(16 * s, side.Height - 92 * s, side.Width - 32 * s, 40 * s);
        }

        void PaintSide(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float s = Theme.Scale;

            // logo
            var logo = new RectangleF(22 * s, 26 * s, 34 * s, 34 * s);
            using (var lp = Theme.Round(logo, 10 * s))
            {
                Theme.Glow(g, lp, Theme.Accent, 0.7f);
                using (var b = new LinearGradientBrush(logo, Theme.Accent, Theme.Accent3, 45f)) g.FillPath(b, lp);
            }
            var sfC = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var b = new SolidBrush(Theme.Bg)) g.DrawString("", Theme.Icons(14f), b, logo, sfC);
            using (var b = new SolidBrush(Theme.Text)) g.DrawString("BatLook", Theme.F(15f, true), b, logo.Right + 10 * s, logo.Y - 2 * s);
            using (var b = new SolidBrush(Theme.Dim)) g.DrawString("версия " + Updater.Current, Theme.F(8f, false), b, logo.Right + 12 * s, logo.Y + 22 * s);

            float y = 96 * s;
            for (int i = 0; i < nav.Count; i++)
            {
                var n = nav[i];
                n.Rect = new RectangleF(12 * s, y, side.Width - 24 * s, 44 * s);
                bool sel = n.Id == page;
                if (sel || i == hoverNav)
                    using (var p = Theme.Round(n.Rect, 10 * s))
                    {
                        if (sel)
                        {
                            using (var b = new LinearGradientBrush(n.Rect, Color.FromArgb(60, Theme.Accent), Color.FromArgb(10, Theme.Accent2), 0f)) g.FillPath(b, p);
                        }
                        else using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
                    }
                if (sel)
                {
                    var bar = new RectangleF(n.Rect.X, n.Rect.Y + 10 * s, 3 * s, n.Rect.Height - 20 * s);
                    using (var bp = Theme.Round(bar, 1.5f * s))
                    {
                        Theme.Glow(g, bp, Theme.Accent, 1f);
                        using (var b = new SolidBrush(Theme.Accent)) g.FillPath(b, bp);
                    }
                }
                Color fg = sel ? Theme.Text : (i == hoverNav ? Theme.Text : Theme.Sub);
                using (var b = new SolidBrush(sel ? Theme.Accent : fg))
                    g.DrawString(n.Glyph, Theme.Icons(12f), b, new RectangleF(n.Rect.X + 12 * s, n.Rect.Y, 26 * s, n.Rect.Height), sfC);
                var sfL = new StringFormat { LineAlignment = StringAlignment.Center };
                using (var b = new SolidBrush(fg))
                    g.DrawString(n.Title, Theme.F(10f, sel), b, new RectangleF(n.Rect.X + 46 * s, n.Rect.Y, n.Rect.Width - 50 * s, n.Rect.Height), sfL);
                y += 48 * s;
            }

            // update badge
            if (Updater.Available != null)
            {
                var r = UpdateRect();
                using (var p = Theme.Round(r, 10 * s))
                {
                    Theme.Glow(g, p, Theme.Accent2, 0.8f);
                    using (var b = new LinearGradientBrush(r, Theme.Accent, Theme.Accent2, 0f)) g.FillPath(b, p);
                }
                using (var b = new SolidBrush(Theme.Bg)) g.DrawString("Обновить до " + Updater.Available, Theme.F(9.5f, true), b, r, sfC);
            }
            using (var b = new SolidBrush(Theme.Dim))
                g.DrawString("github.com/vladmonster2002-eng/batlook", Theme.F(7.5f, false), b, 18 * s, side.Height - 34 * s);
        }

        // ---------------------------------------------------------------- pages

        public void Go(string id)
        {
            page = id;
            side.Invalidate();
            content.SuspendLayout();
            // the tile panel is reused between visits: take it out before the old page is disposed
            if (tiles.Parent != null) tiles.Parent.Controls.Remove(tiles);
            var old = new List<Control>();
            foreach (Control c in content.Controls) old.Add(c);
            content.Controls.Clear();
            foreach (var c in old) c.Dispose();
            content.AutoScrollPosition = new Point(0, 0);
            chart = null;
            switch (id)
            {
                case "devices": BuildDevices(); break;
                case "history": BuildHistory(); break;
                case "notify": BuildNotify(); break;
                case "settings": BuildSettings(); break;
                case "dev": BuildDev(); break;
                default: BuildAbout(); break;
            }
            content.ResumeLayout();
        }

        int Inner { get { return Math.Max(Theme.Px(400), content.ClientSize.Width - content.Padding.Horizontal - Theme.Px(8)); } }

        // vertical stack inside the content area
        FlowLayoutPanel Stack()
        {
            var f = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Theme.Bg,
                Location = new Point(content.Padding.Left, content.Padding.Top),
                Margin = new Padding(0)
            };
            content.Controls.Add(f);
            return f;
        }

        Control Header(string title, string sub)
        {
            var p = new Panel { Size = new Size(Inner, Theme.Px(sub.Length > 0 ? 78 : 56)), BackColor = Theme.Bg, Margin = new Padding(0, 0, 0, Theme.Px(12)) };
            p.Paint += (o, e) =>
            {
                var g = e.Graphics;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                using (var b = new SolidBrush(Theme.Text)) g.DrawString(title, Theme.F(20f, true), b, -2, 0);
                if (sub.Length > 0) using (var b = new SolidBrush(Theme.Sub)) g.DrawString(sub, Theme.F(10f, false), b, 0, Theme.Px(44));
            };
            return p;
        }

        Control SectionTitle(string t)
        {
            var l = new Label { Text = t.ToUpperInvariant(), AutoSize = true, ForeColor = Theme.Dim, Font = Theme.F(8.5f, true), Margin = new Padding(2, Theme.Px(14), 0, Theme.Px(8)) };
            return l;
        }

        // ---- devices
        void BuildDevices()
        {
            var st = Stack();
            int connected = 0;
            var list = Devices.Ordered(false);
            foreach (var d in list) if (d.Connected) connected++;
            st.Controls.Add(Header("Устройства", list.Count == 0 ? "Пока ничего не найдено — подключите донгл или найдите устройство мастером"
                                                                  : "Подключено " + connected + " из " + list.Count + "   ·   щёлкните «⋯» или правой кнопкой по плитке, чтобы настроить"));
            st.Controls.Add(tiles);
            tileKey = "";
            RebuildTiles();
        }

        void RebuildTiles()
        {
            var list = Devices.Ordered(false);
            var ids = new List<string>();
            foreach (var d in list) ids.Add(d.P.Id);
            string key = string.Join("|", ids.ToArray());
            if (key == tileKey) { foreach (Control c in tiles.Controls) c.Invalidate(); return; }
            tileKey = key;
            tiles.SuspendLayout();
            var oldTiles = new List<Control>();
            foreach (Control c in tiles.Controls) oldTiles.Add(c);
            tiles.Controls.Clear();
            foreach (var c in oldTiles) c.Dispose();
            foreach (var d in list)
            {
                var t = new DeviceTile(d);
                t.MenuRequested = ShowTileMenu;
                t.DoubleClick += (s, e) => { histDevice = ((DeviceTile)s).D.P.Id; Go("history"); };
                tiles.Controls.Add(t);
            }
            var add = new AddTile();
            add.Click += (s, e) => AppActions.Run(AppActions.OpenWizard);
            tiles.Controls.Add(add);
            LayoutTiles();
            tiles.ResumeLayout();
        }

        void LayoutTiles()
        {
            tiles.MaximumSize = new Size(Inner + Theme.Px(16), 0);
            tiles.MinimumSize = new Size(Inner, 0);
        }

        void OnDevicesChanged()
        {
            if (page == "devices") RebuildTiles();
            side.Invalidate();
        }

        void ShowTileMenu(DeviceTile t)
        {
            var d = t.D;
            tileMenu.Items.Clear();
            var rename = new ToolStripMenuItem("Переименовать…");
            rename.Click += (s, e) =>
            {
                string n = DarkPrompt.Ask(this, "Название устройства", d.P.Name);
                if (n != null && n.Trim().Length > 0) { Devices.SetName(d, n.Trim()); t.Invalidate(); AppActions.Run(AppActions.RedrawWidget); }
            };
            var icon = new ToolStripMenuItem("Иконка");
            foreach (var ty in new[] { "mouse", "headset", "keyboard", "gamepad", "other" })
            {
                var tt = ty;
                var it = new ToolStripMenuItem(Theme.TypeName(ty)) { Checked = d.P.Type == ty };
                it.Click += (s, e) => { Devices.SetType(d, tt); t.Invalidate(); AppActions.Run(AppActions.RedrawWidget); };
                icon.DropDownItems.Add(it);
            }
            var show = new ToolStripMenuItem("Показывать на панели задач") { Checked = !d.Hidden };
            show.Click += (s, e) => { Devices.SetHidden(d, !d.Hidden); t.Invalidate(); AppActions.Run(AppActions.RedrawWidget); };
            var hist = new ToolStripMenuItem("История заряда");
            hist.Click += (s, e) => { histDevice = d.P.Id; Go("history"); };
            var left = new ToolStripMenuItem("Левее на плитках");
            left.Click += (s, e) => { Devices.MoveInOrder(d, -1); tileKey = ""; RebuildTiles(); };
            var right = new ToolStripMenuItem("Правее на плитках");
            right.Click += (s, e) => { Devices.MoveInOrder(d, 1); tileKey = ""; RebuildTiles(); };
            var cal = new ToolStripMenuItem("Сейчас заряжено на 100% (калибровка)") { Enabled = d.P.Protocol != "bluetooth" && d.Connected && d.Raw > 0 };
            cal.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "Устройство «" + d.P.Name + "» сейчас заряжено полностью?\n\nBatLook запомнит текущее значение (" + d.Raw + ") как 100%.",
                                    "BatLook — калибровка", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                { Calibration.Set(d, d.Raw, false); t.Invalidate(); }
            };
            var calReset = new ToolStripMenuItem("Сбросить калибровку") { Enabled = d.P.CalibratedMax > 0 };
            calReset.Click += (s, e) => { Calibration.Reset(d); t.Invalidate(); };
            tileMenu.Items.AddRange(new ToolStripItem[] { rename, icon, show, new ToolStripSeparator(), hist, left, right, new ToolStripSeparator(), cal, calReset });
            if (d.P.Source == "profiles.ini")
            {
                var del = new ToolStripMenuItem("Удалить профиль…");
                del.Click += (s, e) =>
                {
                    if (MessageBox.Show(this, "Удалить профиль «" + d.P.Name + "»?\n\nBatLook перезапустится.", "BatLook", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    try { Profiles.DeleteUser(d.P.Id); History.Forget(d.P.Id); }
                    catch (Exception ex) { MessageBox.Show(this, "Не удалось удалить: " + ex.Message, "BatLook"); return; }
                    Process.Start(Application.ExecutablePath, "--updated");
                    Application.Exit();
                };
                tileMenu.Items.Add(new ToolStripSeparator());
                tileMenu.Items.Add(del);
            }
            Theme.Tall(tileMenu);
            tileMenu.Show(Cursor.Position);
        }

        // ---- history
        void BuildHistory()
        {
            var st = Stack();
            st.Controls.Add(Header("История заряда", "Записывается каждые 5 минут, пока устройство подключено. Зелёным — зарядка."));

            var devs = new List<DeviceState>();
            var names = new Dictionary<string, string>();
            var data = History.Load(names);
            foreach (var d in Devices.Ordered(true)) if (data.ContainsKey(d.P.Id)) devs.Add(d);
            if (devs.Count == 0)
            {
                st.Controls.Add(new SettingRow("Пока нет данных", "Загляните сюда через полчаса — BatLook начнёт рисовать график, как только накопит несколько точек.", null, Inner));
                return;
            }
            if (histDevice == null || !devs.Exists(x => x.P.Id == histDevice)) histDevice = devs[0].P.Id;

            var devRow = new FlowLayoutPanel { AutoSize = true, BackColor = Theme.Bg, Margin = new Padding(0, 0, 0, Theme.Px(4)), MaximumSize = new Size(Inner, 0) };
            foreach (var d in devs)
            {
                var pill = new NeonPill(d.P.Name) { Selected = d.P.Id == histDevice, Tag2 = d.P.Id };
                pill.Click += (s, e) => { histDevice = (string)((NeonPill)s).Tag2; Go("history"); };
                devRow.Controls.Add(pill);
            }
            st.Controls.Add(devRow);
            var rangeRow = new FlowLayoutPanel { AutoSize = true, BackColor = Theme.Bg, Margin = new Padding(0, 0, 0, Theme.Px(10)) };
            string[] rn = { "24 часа", "7 дней", "30 дней", "Всё время" };
            for (int i = 0; i < rn.Length; i++)
            {
                var pill = new NeonPill(rn[i]) { Selected = i == histRange, Tag2 = i };
                pill.Click += (s, e) => { histRange = (int)((NeonPill)s).Tag2; Go("history"); };
                rangeRow.Controls.Add(pill);
            }
            st.Controls.Add(rangeRow);

            chart = new HistoryChart { Size = new Size(Inner, Theme.Px(320)), Margin = new Padding(0, 0, 0, Theme.Px(14)) };
            st.Controls.Add(chart);
            var stats = new FlowLayoutPanel { AutoSize = true, BackColor = Theme.Bg };
            statNow = new StatCard { Title = "Сейчас" };
            statRate = new StatCard { Title = "Средний расход", Accent = Theme.Accent2 };
            statLeft = new StatCard { Title = "Хватит примерно на", Accent = Theme.Accent3 };
            stats.Controls.AddRange(new Control[] { statNow, statRate, statLeft });
            st.Controls.Add(stats);
            LoadHistory();
        }

        void LoadHistory()
        {
            if (chart == null || histDevice == null) return;
            var names = new Dictionary<string, string>();
            var data = History.Load(names);
            List<HistPoint> all;
            if (!data.TryGetValue(histDevice, out all)) all = new List<HistPoint>();
            DateTime t1 = DateTime.Now, t0;
            switch (histRange)
            {
                case 0: t0 = t1.AddHours(-24); break;
                case 1: t0 = t1.AddDays(-7); break;
                case 2: t0 = t1.AddDays(-30); break;
                default: t0 = all.Count > 0 ? all[0].T : t1.AddHours(-24); break;
            }
            var pts = History.RemoveSpikes(all.FindAll(p => p.T >= t0 && p.T <= t1));
            chart.From = t0; chart.To = t1; chart.Points = pts;
            chart.Invalidate();

            double drop = 0, hours = 0;
            for (int i = 1; i < pts.Count; i++)
            {
                var a = pts[i - 1]; var b = pts[i];
                double dh = (b.T - a.T).TotalHours;
                if (a.Charging || b.Charging || dh <= 0 || dh > 0.5 || b.Pct > a.Pct) continue;
                drop += a.Pct - b.Pct; hours += dh;
            }
            if (pts.Count > 0)
            {
                var cur = pts[pts.Count - 1];
                statNow.Value = cur.Pct + "%";
                statNow.Note = cur.Charging ? "заряжается" : "записано " + cur.T.ToString("HH:mm");
            }
            else { statNow.Value = "—"; statNow.Note = ""; }
            if (hours >= 1 && drop > 0)
            {
                double rate = drop / hours;
                statRate.Value = rate.ToString("0.0") + "% / ч";
                statRate.Note = "без учёта зарядки";
                statLeft.Value = pts.Count > 0 && !pts[pts.Count - 1].Charging ? History.FormatHours(pts[pts.Count - 1].Pct / rate) : "—";
                statLeft.Note = "при таком расходе";
            }
            else
            {
                statRate.Value = "—"; statRate.Note = "нужен час данных без зарядки";
                statLeft.Value = "—"; statLeft.Note = "";
            }
            statNow.Invalidate(); statRate.Invalidate(); statLeft.Invalidate();
        }

        // ---- notifications
        NeonToggle BoolToggle(string key, bool def, Action after)
        {
            var t = new NeonToggle(Settings.GetBool(key, def));
            t.Changed += (s, e) => { Settings.SetBool(key, ((NeonToggle)s).On); if (after != null) after(); };
            return t;
        }

        ComboBox LevelBox(string key, int def, int[] values)
        {
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Width = Theme.Px(80), Font = Theme.F(10f, false) };
            int cur = Settings.GetInt(key, def);
            foreach (int v in values) cb.Items.Add(v + "%");
            int idx = Array.IndexOf(values, cur);
            cb.SelectedIndex = idx >= 0 ? idx : 0;
            cb.SelectedIndexChanged += (s, e) => Settings.Set(key, values[cb.SelectedIndex].ToString());
            return cb;
        }

        void BuildNotify()
        {
            var st = Stack();
            st.Controls.Add(Header("Уведомления", "Всплывают справа над панелью задач. Во время игр и видео на весь экран — ждут, пока вы выйдете."));
            int w = Inner;
            st.Controls.Add(SectionTitle("Когда показывать"));
            st.Controls.Add(new SettingRow("Мало заряда", "Один раз, когда заряд опустится до порога", BoolToggle("notify_low", true, null), w));
            st.Controls.Add(new SettingRow("Порог «мало заряда»", "", LevelBox("notify_low_level", 20, new[] { 10, 15, 20, 25, 30, 40 }), w));
            st.Controls.Add(new SettingRow("Критически мало", "Напоминание поставить на зарядку", BoolToggle("notify_critical", true, null), w));
            st.Controls.Add(new SettingRow("Порог «критически мало»", "", LevelBox("notify_critical_level", 10, new[] { 3, 5, 7, 10, 15 }), w));
            st.Controls.Add(new SettingRow("Заряжено полностью", "Когда устройство на зарядке дошло до 100%", BoolToggle("notify_full", true, null), w));
            st.Controls.Add(new SettingRow("Подключение и отключение", "Когда устройство появилось или пропало", BoolToggle("notify_connect", false, null), w));
            st.Controls.Add(SectionTitle("Проверка"));
            var sample = new NeonButton("Показать пример", NeonButton.Kind.Primary) { Glyph = "" };
            sample.Click += (s, e) => AppActions.Run(AppActions.NotifySample);
            st.Controls.Add(sample);
        }

        // ---- settings
        void BuildSettings()
        {
            var st = Stack();
            st.Controls.Add(Header("Настройки", ""));
            int w = Inner;
            st.Controls.Add(SectionTitle("Общие"));
            var auto = new NeonToggle(Settings.Autostart);
            auto.Changed += (s, e) => { try { Settings.Autostart = ((NeonToggle)s).On; } catch { } ((NeonToggle)s).On = Settings.Autostart; };
            st.Controls.Add(new SettingRow("Запускать вместе с Windows", "BatLook появится на панели задач сразу после входа в систему", auto, w));
            st.Controls.Add(new SettingRow("Показывать отключённые устройства", "Выключите, чтобы значки выключенных устройств пропадали с панели задач",
                                           BoolToggle("show_disconnected", true, () => AppActions.Run(AppActions.RedrawWidget)), w));
            var reset = new NeonButton("Вернуть", NeonButton.Kind.Normal) { Width = Theme.Px(120) };
            reset.Click += (s, e) => AppActions.Run(AppActions.ResetPosition);
            st.Controls.Add(new SettingRow("Положение на панели задач", "Плашку можно перетащить мышкой; эта кнопка вернёт её к стрелке трея", reset, w));

            st.Controls.Add(SectionTitle("Обновления"));
            var check = new NeonButton(Updater.Available != null ? "Обновить до " + Updater.Available : "Проверить", Updater.Available != null ? NeonButton.Kind.Primary : NeonButton.Kind.Normal) { Width = Theme.Px(170) };
            check.Click += (s, e) => AppActions.Run(Updater.Available != null ? AppActions.StartUpdate : AppActions.CheckUpdates);
            st.Controls.Add(new SettingRow("Версия " + Updater.Current, "Обновления приходят из репозитория на GitHub и ставятся одной кнопкой", check, w));
        }

        // ---- developer
        void BuildDev()
        {
            var st = Stack();
            st.Controls.Add(Header("Разработчикам", "Инструменты, которыми разбирались протоколы устройств. Всё только читает данные — устройствам ничего не отправляется."));
            int w = Inner;
            Func<string, NeonButton.Kind, Action, NeonButton> btn = (t, k, a) =>
            {
                var b = new NeonButton(t, k) { Width = Theme.Px(170) };
                b.Click += (s, e) => a();
                return b;
            };
            st.Controls.Add(new SettingRow("Просмотр сообщений устройств", "Живой поток HID-сообщений любого устройства, чтение feature-отчётов",
                btn("Открыть", NeonButton.Kind.Primary, () => AppActions.Run(AppActions.OpenInspector)), w));
            st.Controls.Add(new SettingRow("Мастер поиска устройства", "Запись сообщений донгла и поиск байта с зарядом",
                btn("Запустить", NeonButton.Kind.Normal, () => AppActions.Run(AppActions.OpenWizard)), w));
            st.Controls.Add(new SettingRow("Папка данных", "Настройки, свои профили, история, журналы мастера",
                btn("Открыть", NeonButton.Kind.Normal, () => { try { Directory.CreateDirectory(Settings.DataDir); Process.Start("explorer.exe", "\"" + Settings.DataDir + "\""); } catch { } }), w));
            st.Controls.Add(new SettingRow("Журнал работы", "batlook_debug.txt рядом с программой",
                btn("Открыть", NeonButton.Kind.Normal, () =>
                {
                    string f = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "batlook_debug.txt");
                    try { if (File.Exists(f)) Process.Start("notepad.exe", "\"" + f + "\""); } catch { }
                }), w));
        }

        // ---- about
        void BuildAbout()
        {
            var st = Stack();
            st.Controls.Add(Header("О программе", "BatLook " + Updater.Current + " — заряд беспроводных устройств на панели задач"));
            int w = Inner;
            var gh = new NeonButton("Открыть", NeonButton.Kind.Normal) { Width = Theme.Px(150), Glyph = "" };
            gh.Click += (s, e) => { try { Process.Start("https://github.com/vladmonster2002-eng/batlook"); } catch { } };
            st.Controls.Add(new SettingRow("Репозиторий на GitHub", "Исходный код, профили устройств, сообщить о проблеме", gh, w));
            st.Controls.Add(new SettingRow("Спасибо", "Протоколы гарнитур — по открытым описаниям HeadsetControl и cloud3s-web-control (только факты о протоколах, без чужого кода).", null, w));
            st.Controls.Add(SectionTitle("Удаление"));
            var un = new NeonButton("Удалить BatLook", NeonButton.Kind.Danger) { Width = Theme.Px(170) };
            un.Click += (s, e) => AppActions.Run(AppActions.Uninstall);
            st.Controls.Add(new SettingRow("Удалить программу", "Уберёт автозапуск, настройки и папку программы", un, w));
        }
    }

    // small dark input dialog
    static class DarkPrompt
    {
        public static string Ask(IWin32Window owner, string label, string value)
        {
            using (var f = new Form())
            {
                f.Text = "BatLook";
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = f.MaximizeBox = false;
                f.ShowInTaskbar = false;
                f.AutoScaleMode = AutoScaleMode.None;
                f.ClientSize = new Size(Theme.Px(420), Theme.Px(150));
                f.BackColor = Theme.Bg;
                f.HandleCreated += (s, e) => Theme.DarkTitle(f);
                var l = new Label { Text = label, AutoSize = true, Location = new Point(Theme.Px(18), Theme.Px(16)), ForeColor = Theme.Sub, Font = Theme.F(9.5f, false) };
                var t = new TextBox { Text = value, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Theme.F(11f, false) };
                t.SetBounds(Theme.Px(18), Theme.Px(44), Theme.Px(384), Theme.Px(30));
                var ok = new NeonButton("Сохранить", NeonButton.Kind.Primary);
                ok.SetBounds(Theme.Px(178), Theme.Px(96), Theme.Px(120), Theme.Px(36));
                ok.Click += (s, e) => { f.DialogResult = DialogResult.OK; f.Close(); };
                var cancel = new NeonButton("Отмена", NeonButton.Kind.Normal);
                cancel.SetBounds(Theme.Px(306), Theme.Px(96), Theme.Px(96), Theme.Px(36));
                cancel.Click += (s, e) => { f.DialogResult = DialogResult.Cancel; f.Close(); };
                t.KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Enter) { f.DialogResult = DialogResult.OK; f.Close(); }
                    else if (e.KeyCode == Keys.Escape) { f.DialogResult = DialogResult.Cancel; f.Close(); }
                };
                f.Controls.AddRange(new Control[] { l, t, ok, cancel });
                return f.ShowDialog(owner) == DialogResult.OK ? t.Text : null;
            }
        }
    }

    // keeps the app alive and recreates the widget if Windows destroys it (e.g. Explorer restarts and takes the taskbar with it)
    class AppContext : ApplicationContext
    {
        Widget w;
        readonly System.Windows.Forms.Timer dog = new System.Windows.Forms.Timer();

        public AppContext()
        {
            Create();
            dog.Interval = 2000;
            dog.Tick += (s, e) =>
            {
                bool alive = w != null && !w.IsDisposed && w.IsHandleCreated && Native.IsWindow(w.Handle);
                if (alive) return;
                try { if (w != null && !w.IsDisposed) w.Dispose(); } catch { }
                Create();
            };
            dog.Start();
        }

        void Create() { w = new Widget(); w.Show(); }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool afterUpdate = Array.IndexOf(args, "--updated") >= 0;
            using (var m = new Mutex(false, "BatLook_single_instance"))
            {
                bool got;
                // after an update the old instance may still be closing — wait for it
                try { got = m.WaitOne(afterUpdate ? 15000 : 0); }
                catch (AbandonedMutexException) { got = true; }
                if (!got) return;
                try
                {
                    Native.SetProcessDPIAware();
                    Application.EnableVisualStyles();
                    ToolStripManager.Renderer = new NeonMenuRenderer();
                    bool first = Settings.FirstRun;
                    Settings.MarkInstalled();
                    if (first) { try { Settings.Autostart = true; } catch { } Widget.OfferWizard = true; }
                    Dbg.Log("=== start v" + Updater.Current + " os=" + Environment.OSVersion.Version + " args=" + string.Join(" ", args) + " screen=" + Screen.PrimaryScreen.Bounds + " work=" + Screen.PrimaryScreen.WorkingArea);
                    Application.ThreadException += (s, e) => Dbg.Log("UI exception: " + e.Exception);
                    AppDomain.CurrentDomain.UnhandledException += (s, e) => Dbg.Log("FATAL: " + e.ExceptionObject);
                    Application.Run(new AppContext());
                }
                finally { try { m.ReleaseMutex(); } catch { } }
            }
        }
    }
}
