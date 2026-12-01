// BatLook — battery % of Attack Shark X11 (2.4G dongle 1D57:FA60) on the left side of the Windows 11 taskbar.
// Build: build.bat (uses the C# compiler that ships with Windows / .NET Framework 4).

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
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
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool ReadFile(SafeFileHandle h, byte[] buf, int len, out int read, IntPtr ov);
        [StructLayout(LayoutKind.Sequential)] public struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID; public ushort ProductID; public ushort VersionNumber; }
        [DllImport("hid.dll")] public static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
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
    }

    // Listens to the Attack Shark dongle. The dongle pushes reports: 03 55 40 <state> <percent>
    // state: 01 = on battery, 03 = charging (bit 0x02)
    static class MouseReader
    {
        const ushort VID = 0x1D57, PID = 0xFA60;
        public static volatile int Percent = -1;
        public static volatile bool Charging = false;
        public static volatile bool Connected = false;
        public static DateTime LastUpdate = DateTime.MinValue;
        public static event Action Changed;

        static bool started = false;

        public static void Start()
        {
            if (started) return;
            started = true;
            var t = new Thread(Loop); t.IsBackground = true; t.Start();
        }

        static void Fire() { var c = Changed; if (c != null) c(); }

        static void Loop()
        {
            while (true)
            {
                try
                {
                    int len;
                    string path = FindPath(out len);
                    if (path != null)
                    {
                        using (var h = Native.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                        {
                            if (!h.IsInvalid)
                            {
                                Connected = true; Fire();
                                var buf = new byte[Math.Max(len, 5)];
                                while (true)
                                {
                                    int n;
                                    if (!Native.ReadFile(h, buf, buf.Length, out n, IntPtr.Zero)) break;
                                    if (n >= 5 && buf[0] == 0x03 && buf[1] == 0x55 && buf[2] == 0x40 && buf[4] <= 100)
                                    {
                                        Percent = buf[4];
                                        Charging = (buf[3] & 0x02) != 0;
                                        LastUpdate = DateTime.Now;
                                        Fire();
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }
                if (Connected) { Connected = false; Fire(); }
                Thread.Sleep(3000);
            }
        }

        static string FindPath(out int inputLen)
        {
            inputLen = 5;
            string fallback = null; int fallbackLen = 5;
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
                    string lp = path.ToLowerInvariant();
                    if (!lp.Contains("vid_1d57&pid_fa60")) continue;

                    using (var q = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                    {
                        if (q.IsInvalid) continue;
                        IntPtr pd;
                        if (!Native.HidD_GetPreparsedData(q, out pd)) continue;
                        var c = new Native.HIDP_CAPS();
                        Native.HidP_GetCaps(pd, ref c);
                        Native.HidD_FreePreparsedData(pd);
                        if (c.UsagePage == 0x000A && c.InputReportByteLength == 5) { inputLen = 5; return path; }
                        if (lp.Contains("mi_02&col03")) { fallback = path; fallbackLen = c.InputReportByteLength; }
                    }
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
            inputLen = fallbackLen;
            return fallback;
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

        public static bool FirstRun { get { return !File.Exists(LastFile); } }

        public static void SaveLast(int pct, bool charging)
        {
            try { Directory.CreateDirectory(Dir); File.WriteAllText(LastFile, pct + ";" + (charging ? 1 : 0) + ";" + DateTime.Now.Ticks); } catch { }
        }

        public static void LoadLast()
        {
            try
            {
                if (!File.Exists(LastFile)) { Directory.CreateDirectory(Dir); File.WriteAllText(LastFile, "-1;0;0"); return; }
                var p = File.ReadAllText(LastFile).Split(';');
                int pct = int.Parse(p[0]);
                if (pct >= 0 && pct <= 100) MouseReader.Percent = pct;
                if (p.Length > 2) MouseReader.LastUpdate = new DateTime(long.Parse(p[2]));
            }
            catch { }
        }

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
        public const string Current = "1.3.0";
        const string Raw = "https://raw.githubusercontent.com/vladmonster2002-eng/batlook/main/";
        static readonly string[] Files = { "BatLook.cs", "BatLook.manifest", "build.bat", "uninstall.bat" };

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

        static byte[] Download(string file)
        {
            using (var wc = Client()) return wc.DownloadData(Raw + file + "?t=" + DateTime.UtcNow.Ticks);
        }

        // runs in background; onDone gets null on success or an error message
        public static void CheckAsync(Action<string> onDone)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err = null;
                try
                {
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
        readonly ToolStripMenuItem infoItem = new ToolStripMenuItem();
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

            infoItem.Enabled = false;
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
            menu.Items.AddRange(new ToolStripItem[] { infoItem, updateItem, new ToolStripSeparator(), autoItem, resetItem, checkItem,
                new ToolStripSeparator(), exitItem, uninstallItem });

            onUpdateChanged = () => Ui(() => Redraw(true));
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
                if (down && !menu.Bounds.Contains(Cursor.Position)) CloseMenu();
                else if ((Native.GetAsyncKeyState(0x1B) & 0x8000) != 0) CloseMenu();
            };
            menu.Closed += (s, e) => { lastMenuClose = DateTime.Now; menuWatch.Stop(); };

            onMouseChanged = () =>
            {
                try
                {
                    if (IsHandleCreated) BeginInvoke((Action)(() =>
                    {
                        if (MouseReader.Percent >= 0) Settings.SaveLast(MouseReader.Percent, MouseReader.Charging);
                        Redraw(true);
                    }));
                }
                catch { }
            };
            MouseReader.Changed += onMouseChanged;
        }

        protected override void Dispose(bool disposing)
        {
            MouseReader.Changed -= onMouseChanged;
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
            MouseReader.Start();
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
            menu.Show(Cursor.Position);
            try { Native.SetForegroundWindow(menu.Handle); } catch { }
            menuWatch.Start();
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
            string t;
            if (MouseReader.Percent < 0) t = "Attack Shark X11: нет данных";
            else
            {
                t = "Attack Shark X11: " + MouseReader.Percent + "%";
                if (MouseReader.Charging) t += " (заряжается)";
                if (MouseReader.LastUpdate != DateTime.MinValue && MouseReader.LastUpdate.Year > 2000)
                    t += "  ·  обновлено " + MouseReader.LastUpdate.ToString("HH:mm");
            }
            if (!MouseReader.Connected) t += "  ·  донгл не найден";
            infoItem.Text = t;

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
            else if (!fs && hiddenForFullscreen) { Native.ShowWindow(Handle, 4); hiddenForFullscreen = false; lastKey = ""; }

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

        int ContentWidth(int h)
        {
            float ih = h * 0.42f, iw = ih * 0.64f;
            int pct = MouseReader.Percent;
            string txt = pct < 0 ? "--" : pct + "%";
            float tw;
            using (var tmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(tmp))
            using (var font = new Font("Segoe UI Semibold", 14f * scale, FontStyle.Regular, GraphicsUnit.Pixel))
                tw = g.MeasureString(txt, font, PointF.Empty, StringFormat.GenericTypographic).Width;
            float total = 4 * scale + iw + 7 * scale + tw + 6 * scale;
            if (MouseReader.Charging && pct >= 0) total += 4 * scale + ih * 0.62f * 0.55f;
            return (int)Math.Ceiling(total);
        }

        void Redraw(bool force)
        {
            Rectangle b = Screen.PrimaryScreen.Bounds, wa = Screen.PrimaryScreen.WorkingArea;
            int h = b.Bottom - wa.Bottom;
            if (h <= 0) h = (int)(48 * scale);
            int w = ContentWidth(h);

            int tray = TrayLeft(b);
            int anchorRight = tray > 0 ? tray - (int)Math.Round(4 * scale) : b.Right - (int)Math.Round(250 * scale);
            int x = anchorRight - w + offset;
            if (x < b.Left) x = b.Left;
            if (x + w > b.Right) x = b.Right - w;
            int y = b.Bottom - h;

            string key = string.Join("|", new string[] {
                x.ToString(), y.ToString(), w.ToString(), h.ToString(), light.ToString(),
                MouseReader.Percent.ToString(), MouseReader.Charging.ToString(), MouseReader.Connected.ToString(), (Updater.Available != null).ToString() });
            if (!force && key == lastKey) return;
            lastKey = key;

            using (var bmp = Render(w, h)) SetBitmap(bmp, x, y);
        }

        Bitmap Render(int w, int h)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(1, 0, 0, 0)); // almost invisible, but catches clicks
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                int pct = MouseReader.Percent;
                bool charging = MouseReader.Charging;
                bool fresh = MouseReader.Connected;

                Color fg = light ? Color.FromArgb(28, 28, 28) : Color.FromArgb(245, 245, 245);
                Color col = fg;
                if (pct >= 0 && charging) col = light ? Color.FromArgb(16, 124, 56) : Color.FromArgb(108, 220, 140);
                else if (pct >= 0 && pct <= 20) col = light ? Color.FromArgb(196, 43, 28) : Color.FromArgb(255, 105, 95);
                int alpha = (fresh && pct >= 0) ? 255 : 130;
                col = Color.FromArgb(alpha, col);

                // minimal mouse icon, filled from the bottom according to charge
                float ih = h * 0.42f, iw = ih * 0.64f;
                float ix = 4 * scale, iy = (h - ih) / 2f;
                float stroke = Math.Max(1.3f, 1.5f * scale);
                using (var body = RoundRect(ix, iy, iw, ih, iw / 2f))
                {
                    if (pct > 0)
                    {
                        var oldClip = g.Clip;
                        g.SetClip(body);
                        float fillH = ih * pct / 100f;
                        using (var br = new SolidBrush(Color.FromArgb(alpha * 90 / 255, col)))
                            g.FillRectangle(br, ix, iy + ih - fillH, iw, fillH);
                        g.Clip = oldClip;
                    }
                    using (var pen = new Pen(col, stroke)) g.DrawPath(pen, body);
                }
                using (var pen = new Pen(col, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(pen, ix + iw / 2f, iy + ih * 0.14f, ix + iw / 2f, iy + ih * 0.32f);

                // update available: small blue dot at the top-right of the mouse icon
                if (Updater.Available != null)
                {
                    float d = 5.5f * scale;
                    using (var br = new SolidBrush(Color.FromArgb(255, 60, 150, 255)))
                        g.FillEllipse(br, ix + iw - d * 0.4f, iy - d * 0.5f, d, d);
                }

                // percent text
                string txt = pct < 0 ? "--" : pct + "%";
                using (var font = new Font("Segoe UI Semibold", 14f * scale, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var br = new SolidBrush(col))
                {
                    SizeF sz = g.MeasureString(txt, font, PointF.Empty, StringFormat.GenericTypographic);
                    float tx = ix + iw + 7 * scale;
                    float ty = (h - sz.Height) / 2f;
                    g.DrawString(txt, font, br, tx, ty, StringFormat.GenericTypographic);

                    if (charging && pct >= 0)
                    {
                        float bh = ih * 0.62f, bw = bh * 0.55f;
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
            }
            return bmp;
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
                    bool first = Settings.FirstRun;
                    Settings.LoadLast();
                    if (first) { try { Settings.Autostart = true; } catch { } }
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
