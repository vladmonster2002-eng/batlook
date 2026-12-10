// BatLook — Bluetooth battery from Windows device properties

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
            // no battery property from Windows: read the standard BLE Battery Service ourselves (connected devices only)
            foreach (var f in byKey.Values)
                if (f.Percent < 0 && f.Address.Length == 12 && f.HasConnectedFlag && f.Connected && f.Name.Length > 0)
                    f.Percent = BleBattery.Read(f.Address);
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
}
