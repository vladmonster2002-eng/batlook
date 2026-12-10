// BatLook — entry point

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
            int st = Array.IndexOf(args, "--selftest");
            if (st >= 0)
            {
                // runs recorded device messages through the parsers, no window, no single-instance lock
                Environment.Exit(SelfTest.Run(args.Length > st + 1 ? args[st + 1] : null, args.Length > st + 2 ? args[st + 2] : null));
                return;
            }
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
