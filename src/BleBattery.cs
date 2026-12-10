// BatLook — Bluetooth LE Battery Service (0x180F / Battery Level 0x2A19) read directly.
// Windows fills the battery property itself for BLE mice and keyboards, but not for every BLE
// device (many headphones, trackers, controllers on generic drivers). Those still expose the
// standard Battery Service as a device interface; BatLook reads its level characteristic through
// the Win32 GATT API (BluetoothApis.dll, Windows 8+). Read-only, never writes to the device.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace BatLook
{
    static class BleBattery
    {
        static Guid BatteryService = new Guid("0000180F-0000-1000-8000-00805F9B34FB");
        const ushort BatteryLevel = 0x2A19;
        const int CharSize = 36;                  // sizeof(BTH_LE_GATT_CHARACTERISTIC)
        const uint FlagForceReadFromDevice = 0x4;
        const int ReadEveryMinutes = 5;

        [DllImport("BluetoothApis.dll")]
        static extern int BluetoothGATTGetCharacteristics(Microsoft.Win32.SafeHandles.SafeFileHandle h, IntPtr service,
            ushort count, IntPtr buffer, out ushort actual, uint flags);

        [DllImport("BluetoothApis.dll")]
        static extern int BluetoothGATTGetCharacteristicValue(Microsoft.Win32.SafeHandles.SafeFileHandle h, IntPtr characteristic,
            uint size, IntPtr value, out ushort required, uint flags);

        static readonly Regex AddrRx = new Regex("(?<![-0-9A-F])[0-9A-F]{12}(?![0-9A-F])", RegexOptions.IgnoreCase);

        class Cached { public DateTime At; public int Pct; }
        static readonly Dictionary<string, Cached> cache = new Dictionary<string, Cached>();
        static bool unavailable;

        // battery level of the BLE device with this address (12 hex digits), -1 if it has no readable Battery Service
        public static int Read(string address)
        {
            if (unavailable || address.Length != 12) return -1;
            Cached c;
            lock (cache)
                if (cache.TryGetValue(address, out c) && (DateTime.Now - c.At).TotalMinutes < ReadEveryMinutes) return c.Pct;
            int pct = -1;
            try
            {
                foreach (var path in ServicePaths())
                {
                    var m = AddrRx.Matches(path);
                    if (m.Count == 0 || !string.Equals(m[m.Count - 1].Value, address, StringComparison.OrdinalIgnoreCase)) continue;
                    pct = ReadLevel(path);
                    if (pct >= 0) break;
                }
            }
            catch (DllNotFoundException) { unavailable = true; }
            catch (EntryPointNotFoundException) { unavailable = true; }
            catch (Exception ex) { Dbg.Log("ble battery: " + ex.Message); }
            lock (cache) cache[address] = new Cached { At = DateTime.Now, Pct = pct };
            return pct;
        }

        static List<string> ServicePaths()
        {
            var res = new List<string>();
            Guid g = BatteryService;
            IntPtr set = Native.SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12 /*PRESENT | DEVICEINTERFACE*/);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return res;
            try
            {
                for (int i = 0; ; i++)
                {
                    var d = new Native.SP_DEVICE_INTERFACE_DATA(); d.cbSize = Marshal.SizeOf(d);
                    if (!Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) break;
                    int req;
                    Native.SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    if (req <= 0) continue;
                    IntPtr det = Marshal.AllocHGlobal(req);
                    try
                    {
                        Marshal.WriteInt32(det, IntPtr.Size == 8 ? 8 : 6);
                        if (Native.SetupDiGetDeviceInterfaceDetail(set, ref d, det, req, out req, IntPtr.Zero))
                            res.Add(Marshal.PtrToStringUni(new IntPtr(det.ToInt64() + 4)));
                    }
                    finally { Marshal.FreeHGlobal(det); }
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
            return res;
        }

        static int ReadLevel(string path)
        {
            var h = Native.CreateFile(path, 0x80000000 /*GENERIC_READ*/, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            using (h)
            {
                if (h.IsInvalid) return -1;
                ushort count;
                BluetoothGATTGetCharacteristics(h, IntPtr.Zero, 0, IntPtr.Zero, out count, 0);
                if (count == 0 || count > 64) return -1;
                IntPtr chars = Marshal.AllocHGlobal(count * CharSize);
                try
                {
                    for (int i = 0; i < count * CharSize; i++) Marshal.WriteByte(chars, i, 0);
                    if (BluetoothGATTGetCharacteristics(h, IntPtr.Zero, count, chars, out count, 0) != 0) return -1;
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr ch = new IntPtr(chars.ToInt64() + i * CharSize);
                        bool shortUuid = Marshal.ReadByte(ch, 4) != 0;
                        ushort uuid = (ushort)Marshal.ReadInt16(ch, 8);
                        bool readable = Marshal.ReadByte(ch, 29) != 0;
                        if (!shortUuid || uuid != BatteryLevel || !readable) continue;
                        return ReadValue(h, ch);
                    }
                }
                finally { Marshal.FreeHGlobal(chars); }
            }
            return -1;
        }

        static int ReadValue(Microsoft.Win32.SafeHandles.SafeFileHandle h, IntPtr ch)
        {
            ushort need;
            BluetoothGATTGetCharacteristicValue(h, ch, 0, IntPtr.Zero, out need, FlagForceReadFromDevice);
            if (need < 5 || need > 256) return -1;
            IntPtr val = Marshal.AllocHGlobal(need);
            try
            {
                if (BluetoothGATTGetCharacteristicValue(h, ch, need, val, out need, FlagForceReadFromDevice) != 0) return -1;
                int size = Marshal.ReadInt32(val);                 // BTH_LE_GATT_CHARACTERISTIC_VALUE: ULONG DataSize; UCHAR Data[]
                if (size < 1) return -1;
                int level = Marshal.ReadByte(val, 4);
                return level <= 100 ? level : -1;
            }
            finally { Marshal.FreeHGlobal(val); }
        }
    }
}
