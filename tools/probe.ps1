# BatLook - step 3: ask HyperX Cloud III S for battery (command 0x06) and print the answer
# Sends only the battery-read command, in two candidate layouts.
# Output: probe_log.txt next to this script

$src = @"
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

public static class HxProbe {
  [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
  [DllImport("setupapi.dll", SetLastError=true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int flags);
  [StructLayout(LayoutKind.Sequential)] struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }
  [DllImport("setupapi.dll", SetLastError=true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid g, int idx, ref SP_DEVICE_INTERFACE_DATA d);
  [DllImport("setupapi.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int req, IntPtr devInfo);
  [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
  [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);
  [DllImport("kernel32.dll", SetLastError=true)] static extern bool ReadFile(SafeFileHandle h, byte[] buf, int len, out int read, IntPtr ov);
  [DllImport("kernel32.dll", SetLastError=true)] static extern bool WriteFile(SafeFileHandle h, byte[] buf, int len, out int written, IntPtr ov);
  [DllImport("hid.dll", SetLastError=true)] static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] buf, int len);

  static StreamWriter log; static readonly object lk = new object(); static DateTime t0;
  static volatile bool gotBattery = false;

  static void Log(string s) {
    string line = String.Format("[{0,5:0.0}s] {1}", (DateTime.Now - t0).TotalSeconds, s);
    lock (lk) { Console.WriteLine(line); if (log != null) { log.WriteLine(line); log.Flush(); } }
  }
  static void CloseLog() { lock (lk) { if (log != null) { log.Close(); log = null; } } }
  static string Hex(byte[] b, int n) {
    int last = n - 1; while (last > 0 && b[last] == 0) last--;
    var sb = new StringBuilder();
    for (int i = 0; i <= last; i++) { if (i > 0) sb.Append(' '); sb.Append(b[i].ToString("X2")); }
    return sb.ToString();
  }

  static string FindPath() {
    Guid g; HidD_GetHidGuid(out g);
    IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
    string found = null;
    for (int i = 0; found == null; i++) {
      var d = new SP_DEVICE_INTERFACE_DATA(); d.cbSize = Marshal.SizeOf(d);
      if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) break;
      int req; SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
      IntPtr det = Marshal.AllocHGlobal(req);
      try {
        Marshal.WriteInt32(det, IntPtr.Size == 8 ? 8 : 6);
        if (SetupDiGetDeviceInterfaceDetail(set, ref d, det, req, out req, IntPtr.Zero)) {
          string p = Marshal.PtrToStringUni(new IntPtr(det.ToInt64() + 4));
          string lp = p.ToLowerInvariant();
          if (lp.Contains("vid_03f0&pid_06be") && lp.Contains("mi_03&col05")) found = p;
        }
      } finally { Marshal.FreeHGlobal(det); }
    }
    SetupDiDestroyDeviceInfoList(set);
    return found;
  }

  static void Reader(SafeFileHandle h) {
    var buf = new byte[64];
    while (true) {
      int n; if (!ReadFile(h, buf, 64, out n, IntPtr.Zero)) return;
      Log("IN  " + Hex(buf, n));
      if (buf[0] == 0x0C && buf[3] == 0x01 && buf[5] == 0x06) {
        int pct = buf[6]; int mv = (buf[7] << 8) | buf[8];
        Log(String.Format("    >>> BATTERY {0}%  ({1} mV)", pct, mv));
        gotBattery = true;
      }
    }
  }

  static string pathG;

  // one attempt: open a fresh handle, send via method, with 2s timeout; then wait 1.5s for answer
  static bool Send(string label, string method, byte[] payload) {
    var b = new byte[64]; Array.Copy(payload, b, payload.Length);
    Log("OUT " + label + " via " + method + ": " + Hex(b, 64));
    string res = "timeout (device did not accept)";
    var th = new Thread(() => {
      var w = CreateFile(pathG, 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
      if (w.IsInvalid) { res = "open failed (err " + Marshal.GetLastWin32Error() + ")"; return; }
      bool ok; int n = 0;
      if (method == "SetOutputReport") ok = HidD_SetOutputReport(w, b, 64);
      else ok = WriteFile(w, b, 64, out n, IntPtr.Zero);
      res = ok ? "sent" : "failed (err " + Marshal.GetLastWin32Error() + ")";
    });
    th.IsBackground = true; th.Start();
    if (!th.Join(2000)) { Log("    " + res); return false; }
    Log("    " + res);
    for (int i = 0; i < 15 && !gotBattery; i++) Thread.Sleep(100);
    return gotBattery;
  }

  public static void Run(string logPath) {
    t0 = DateTime.Now;
    log = new StreamWriter(logPath, false, new UTF8Encoding(false));
    string path = FindPath();
    if (path == null) { Log("Headset dongle (03F0:06BE col05) not found"); CloseLog(); return; }
    var h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
    if (h.IsInvalid) { Log("Cannot open headset channel (err " + Marshal.GetLastWin32Error() + ")"); CloseLog(); return; }
    var t = new Thread(() => Reader(h)); t.IsBackground = true; t.Start();
    Thread.Sleep(300);

    pathG = path;
    var A = new byte[] { 0x0C, 0x02, 0x03, 0x00, 0x00, 0x06 };
    var B = new byte[] { 0x0C, 0x02, 0x03, 0x00, 0x06 };
    bool ok = Send("A", "SetOutputReport", A);
    if (!ok) ok = Send("B", "SetOutputReport", B);
    if (!ok) ok = Send("A", "WriteFile", A);
    if (!ok) ok = Send("B", "WriteFile", B);
    Thread.Sleep(500);
    Log(ok ? "RESULT: OK" : "RESULT: no battery answer");
    CloseLog();
    Environment.Exit(0);
  }
}
"@

Add-Type -TypeDefinition $src -Language CSharp
$out = Join-Path $PSScriptRoot "probe_log.txt"
[HxProbe]::Run($out)
Write-Host ""
Write-Host "Saved to: $out" -ForegroundColor Green
