# BatLook - step 1: list all HID interfaces (VID/PID, usage page, report sizes)
# Output: hid_report.txt next to this script

$src = @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

public static class HidDiag {
  [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
  [DllImport("setupapi.dll", SetLastError=true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int flags);
  [StructLayout(LayoutKind.Sequential)] struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }
  [DllImport("setupapi.dll", SetLastError=true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid g, int idx, ref SP_DEVICE_INTERFACE_DATA d);
  [DllImport("setupapi.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int req, IntPtr devInfo);
  [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
  [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);
  [StructLayout(LayoutKind.Sequential)] struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID; public ushort ProductID; public ushort VersionNumber; }
  [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
  [DllImport("hid.dll")] static extern bool HidD_GetProductString(SafeFileHandle h, byte[] buf, int len);
  [DllImport("hid.dll")] static extern bool HidD_GetManufacturerString(SafeFileHandle h, byte[] buf, int len);
  [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr pd);
  [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr pd);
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

  static string Str(byte[] b) { return Encoding.Unicode.GetString(b).TrimEnd('\0').Trim(); }

  public static List<string> Run() {
    var result = new List<string>();
    Guid g; HidD_GetHidGuid(out g);
    IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
    for (int i = 0; ; i++) {
      var d = new SP_DEVICE_INTERFACE_DATA(); d.cbSize = Marshal.SizeOf(d);
      if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) break;
      int req;
      SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
      IntPtr det = Marshal.AllocHGlobal(req);
      string path = null;
      try {
        Marshal.WriteInt32(det, IntPtr.Size == 8 ? 8 : 6);
        if (SetupDiGetDeviceInterfaceDetail(set, ref d, det, req, out req, IntPtr.Zero))
          path = Marshal.PtrToStringUni(new IntPtr(det.ToInt64() + 4));
      } finally { Marshal.FreeHGlobal(det); }
      if (path == null) continue;

      using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
        if (h.IsInvalid) { result.Add("CANNOT OPEN | " + path); continue; }
        var a = new HIDD_ATTRIBUTES(); a.Size = Marshal.SizeOf(a);
        HidD_GetAttributes(h, ref a);
        var pb = new byte[512]; var mb = new byte[512];
        string prod = HidD_GetProductString(h, pb, pb.Length) ? Str(pb) : "";
        string man = HidD_GetManufacturerString(h, mb, mb.Length) ? Str(mb) : "";
        string capsStr = "caps ?";
        IntPtr pd;
        if (HidD_GetPreparsedData(h, out pd)) {
          var c = new HIDP_CAPS();
          HidP_GetCaps(pd, ref c);
          capsStr = String.Format("page {0:X4} usage {1:X4} | in {2} out {3} feat {4}{5}",
            c.UsagePage, c.Usage, c.InputReportByteLength, c.OutputReportByteLength, c.FeatureReportByteLength,
            c.UsagePage >= 0xFF00 ? "  <== VENDOR" : "");
          HidD_FreePreparsedData(pd);
        }
        result.Add(String.Format("{0:X4}:{1:X4} | {2} | {3} | {4} | {5}",
          a.VendorID, a.ProductID, capsStr, man, prod, path));
      }
    }
    SetupDiDestroyDeviceInfoList(set);
    result.Sort();
    return result;
  }
}
"@

Add-Type -TypeDefinition $src -Language CSharp
$lines = [HidDiag]::Run()
$out = Join-Path $PSScriptRoot "hid_report.txt"
$header = "BatLook HID report  " + (Get-Date -Format "yyyy-MM-dd HH:mm:ss") + "  (" + $lines.Count + " interfaces)"
@($header, "VID:PID | usage page / report sizes | manufacturer | product | path", "") + $lines | Set-Content -Path $out -Encoding UTF8
$lines | ForEach-Object { Write-Host $_ }
Write-Host ""
Write-Host "Saved to: $out" -ForegroundColor Green
