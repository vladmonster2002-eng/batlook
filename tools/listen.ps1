# BatLook - step 2: READ-ONLY probe of mouse + headset dongles
# 1) lists report IDs of every collection
# 2) asks each collection for its feature/input reports (GET only, nothing is written to devices)
# 3) listens to incoming reports for N seconds
# Output: listen_log.txt next to this script

param([int]$Seconds = 60)

$src = @"
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

public static class HidListen {
  [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
  [DllImport("setupapi.dll", SetLastError=true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int flags);
  [StructLayout(LayoutKind.Sequential)] struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }
  [DllImport("setupapi.dll", SetLastError=true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid g, int idx, ref SP_DEVICE_INTERFACE_DATA d);
  [DllImport("setupapi.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int req, IntPtr devInfo);
  [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
  [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);
  [DllImport("kernel32.dll", SetLastError=true)] static extern bool ReadFile(SafeFileHandle h, byte[] buf, int len, out int read, IntPtr ov);
  [StructLayout(LayoutKind.Sequential)] struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID; public ushort ProductID; public ushort VersionNumber; }
  [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
  [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr pd);
  [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr pd);
  [DllImport("hid.dll", SetLastError=true)] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buf, int len);
  [DllImport("hid.dll", SetLastError=true)] static extern bool HidD_GetInputReport(SafeFileHandle h, byte[] buf, int len);
  [StructLayout(LayoutKind.Sequential)] struct HIDP_CAPS {
    public ushort Usage; public ushort UsagePage;
    public ushort InputReportByteLength; public ushort OutputReportByteLength; public ushort FeatureReportByteLength;
    [MarshalAs(UnmanagedType.ByValArray, SizeConst=17)] public ushort[] Reserved;
    public ushort NumberLinkCollectionNodes;
    public ushort NumberInputButtonCaps; public ushort NumberInputValueCaps; public ushort NumberInputDataIndices;
    public ushort NumberOutputButtonCaps; public ushort NumberOutputValueCaps; public ushort NumberOutputDataIndices;
    public ushort NumberFeatureButtonCaps; public ushort NumberFeatureValueCaps; public ushort NumberFeatureDataIndices;
  }
  [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr pd, ref HIDP_CAPS caps);
  [DllImport("hid.dll")] static extern int HidP_GetButtonCaps(int type, IntPtr caps, ref ushort len, IntPtr pd);
  [DllImport("hid.dll")] static extern int HidP_GetValueCaps(int type, IntPtr caps, ref ushort len, IntPtr pd);

  const int CAPS_SIZE = 72;   // sizeof(HIDP_BUTTON_CAPS) == sizeof(HIDP_VALUE_CAPS); ReportID at offset 2
  static StreamWriter log;
  static readonly object lk = new object();
  static readonly List<SafeFileHandle> keep = new List<SafeFileHandle>();
  static DateTime t0;

  static void Log(string s) {
    string line = String.Format("[{0,6:0.0}s] {1}", (DateTime.Now - t0).TotalSeconds, s);
    lock (lk) { Console.WriteLine(line); log.WriteLine(line); log.Flush(); }
  }

  static string Hex(byte[] b, int n) {
    int last = n - 1;
    while (last > 0 && b[last] == 0) last--;
    var sb = new StringBuilder();
    for (int i = 0; i <= last; i++) { if (i > 0) sb.Append(' '); sb.Append(b[i].ToString("X2")); }
    if (last < n - 1) sb.Append(String.Format("  (+{0} zeros)", n - 1 - last));
    return sb.ToString();
  }

  static SortedSet<byte> Ids(IntPtr pd, int type, int nBtn, int nVal) {
    var s = new SortedSet<byte>();
    if (nBtn > 0) {
      ushort n = (ushort)nBtn; IntPtr m = Marshal.AllocHGlobal(nBtn * CAPS_SIZE);
      if (HidP_GetButtonCaps(type, m, ref n, pd) == 0x00110000) for (int i = 0; i < n; i++) s.Add(Marshal.ReadByte(m, i * CAPS_SIZE + 2));
      Marshal.FreeHGlobal(m);
    }
    if (nVal > 0) {
      ushort n = (ushort)nVal; IntPtr m = Marshal.AllocHGlobal(nVal * CAPS_SIZE);
      if (HidP_GetValueCaps(type, m, ref n, pd) == 0x00110000) for (int i = 0; i < n; i++) s.Add(Marshal.ReadByte(m, i * CAPS_SIZE + 2));
      Marshal.FreeHGlobal(m);
    }
    return s;
  }

  static string J(SortedSet<byte> s) {
    var p = new List<string>(); foreach (var b in s) p.Add(b.ToString("X2"));
    return p.Count == 0 ? "-" : String.Join(",", p.ToArray());
  }

  static void Listen(string name, SafeFileHandle h, int len) {
    var buf = new byte[len]; string last = null;
    while (true) {
      int n;
      if (!ReadFile(h, buf, len, out n, IntPtr.Zero)) { Log("    read stopped on " + name + " (err " + Marshal.GetLastWin32Error() + ")"); return; }
      string hx = Hex(buf, n);
      if (hx == last) continue;
      last = hx;
      Log("IN  " + name + " | " + hx);
    }
  }

  static List<string> Paths() {
    var r = new List<string>();
    Guid g; HidD_GetHidGuid(out g);
    IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
    for (int i = 0; ; i++) {
      var d = new SP_DEVICE_INTERFACE_DATA(); d.cbSize = Marshal.SizeOf(d);
      if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) break;
      int req;
      SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
      IntPtr det = Marshal.AllocHGlobal(req);
      try {
        Marshal.WriteInt32(det, IntPtr.Size == 8 ? 8 : 6);
        if (SetupDiGetDeviceInterfaceDetail(set, ref d, det, req, out req, IntPtr.Zero))
          r.Add(Marshal.PtrToStringUni(new IntPtr(det.ToInt64() + 4)));
      } finally { Marshal.FreeHGlobal(det); }
    }
    SetupDiDestroyDeviceInfoList(set);
    r.Sort();
    return r;
  }

  public static void Run(string logPath, int seconds, ushort[] vids, ushort[] pids) {
    t0 = DateTime.Now;
    log = new StreamWriter(logPath, false, new UTF8Encoding(false));
    Log("BatLook listen  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

    foreach (string path in Paths()) {
      SafeFileHandle q = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
      if (q.IsInvalid) continue;
      var a = new HIDD_ATTRIBUTES(); a.Size = Marshal.SizeOf(a);
      HidD_GetAttributes(q, ref a);
      bool want = false;
      for (int i = 0; i < vids.Length; i++) if (a.VendorID == vids[i] && a.ProductID == pids[i]) want = true;
      if (!want) { q.Dispose(); continue; }

      IntPtr pd; if (!HidD_GetPreparsedData(q, out pd)) { q.Dispose(); continue; }
      var c = new HIDP_CAPS(); HidP_GetCaps(pd, ref c);
      var inIds = Ids(pd, 0, c.NumberInputButtonCaps, c.NumberInputValueCaps);
      var outIds = Ids(pd, 1, c.NumberOutputButtonCaps, c.NumberOutputValueCaps);
      var featIds = Ids(pd, 2, c.NumberFeatureButtonCaps, c.NumberFeatureValueCaps);
      HidD_FreePreparsedData(pd);
      q.Dispose();

      Match m = Regex.Match(path, "(mi_[0-9a-f]+(&col[0-9a-f]+)?)", RegexOptions.IgnoreCase);
      string name = String.Format("{0:X4}:{1:X4} {2} [{3:X4}/{4:X4}]", a.VendorID, a.ProductID, m.Success ? m.Value : "-", c.UsagePage, c.Usage);
      Log("");
      Log("== " + name + "  in " + c.InputReportByteLength + " ids " + J(inIds) + " | out " + c.OutputReportByteLength + " ids " + J(outIds) + " | feat " + c.FeatureReportByteLength + " ids " + J(featIds));

      SafeFileHandle h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
      if (h.IsInvalid) h = CreateFile(path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
      if (h.IsInvalid) { Log("    locked by Windows (normal for mouse/keyboard input), skipped"); continue; }
      keep.Add(h);

      if (c.FeatureReportByteLength > 0) foreach (byte id in featIds) {
        var b = new byte[c.FeatureReportByteLength]; b[0] = id;
        if (HidD_GetFeature(h, b, b.Length)) Log("    GET FEAT " + id.ToString("X2") + ": " + Hex(b, b.Length));
        else Log("    GET FEAT " + id.ToString("X2") + ": failed (err " + Marshal.GetLastWin32Error() + ")");
      }
      if (c.InputReportByteLength > 0) {
        foreach (byte id in inIds) {
          var b = new byte[c.InputReportByteLength]; b[0] = id;
          if (HidD_GetInputReport(h, b, b.Length)) Log("    GET IN   " + id.ToString("X2") + ": " + Hex(b, b.Length));
          else Log("    GET IN   " + id.ToString("X2") + ": failed (err " + Marshal.GetLastWin32Error() + ")");
        }
        string nm = name; SafeFileHandle hh = h; int len = c.InputReportByteLength;
        var t = new Thread(() => Listen(nm, hh, len)); t.IsBackground = true; t.Start();
      }
    }

    Log("");
    Log(">>> LISTENING " + seconds + "s. Now: turn headset OFF and ON, press its mute; put mouse on the dock and take it off.");
    for (int s = seconds; s > 0; s -= 10) { Thread.Sleep(Math.Min(10, s) * 1000); Log("... " + Math.Max(0, s - 10) + "s left"); }
    Log(">>> DONE");
    log.Flush(); log.Close();
  }
}
"@

Add-Type -TypeDefinition $src -Language CSharp
$out = Join-Path $PSScriptRoot "listen_log.txt"
[HidListen]::Run($out, $Seconds, [uint16[]]@(0x03F0, 0x1D57), [uint16[]]@(0x06BE, 0xFA60))
Write-Host ""
Write-Host "Saved to: $out" -ForegroundColor Green
