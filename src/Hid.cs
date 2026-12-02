// BatLook — HID enumeration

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
}
