// BatLook — settings, saved values, debug log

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

        // forget every setting of one device (dev.<id>.*)
        public static void RemovePrefix(string prefix)
        {
            lock (KvLock)
            {
                foreach (var k in new List<string>(Kv.Keys)) if (k.StartsWith(prefix)) Kv.Remove(k);
            }
            Set("_", "");   // rewrite the file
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

        // last lines of the log that mention one of the words (for bug reports)
        public static List<string> Tail(string[] words, int max)
        {
            var res = new List<string>();
            try
            {
                string[] lines;
                lock (lk) { if (!File.Exists(PathName)) return res; lines = File.ReadAllLines(PathName); }
                for (int i = lines.Length - 1; i >= 0 && res.Count < max; i--)
                    foreach (var w in words)
                        if (w.Length > 0 && lines[i].IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) { res.Insert(0, lines[i]); break; }
            }
            catch { }
            return res;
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
}
