// BatLook — vendor apps that may keep a device busy.
// G HUB, Synapse, SteelSeries GG and the like talk to their devices all the time. Usually BatLook
// works next to them, but some firmware answers only one program at a time, or the vendor app
// switches the device into its own mode. When a device stays silent and its maker's app is
// running, BatLook says so (it never closes anything itself).

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace BatLook
{
    static class VendorApps
    {
        class App
        {
            public string Name;
            public string[] Processes;   // process names without .exe, lower case
            public ushort[] Vids;        // devices of these makers can be affected
        }

        static readonly App[] Apps =
        {
            new App { Name = "Logitech G HUB", Processes = new[] { "lghub", "lghub_agent", "lghub_system_tray", "lghub_updater" }, Vids = new ushort[] { 0x046D } },
            new App { Name = "Logi Options+", Processes = new[] { "logioptionsplus_agent", "logioptionsplus_appbroker" }, Vids = new ushort[] { 0x046D } },
            new App { Name = "Razer Synapse", Processes = new[] { "razer synapse service", "razer synapse service process", "razer synapse 3", "razercentralservice", "razerappengine" }, Vids = new ushort[] { 0x1532 } },
            new App { Name = "SteelSeries GG", Processes = new[] { "steelseriesgg", "steelseriesengine", "steelseriesggclient" }, Vids = new ushort[] { 0x1038 } },
            new App { Name = "Armoury Crate", Processes = new[] { "armourycrate", "armourycrate.service", "armourycrate.usersessionhelper", "armourysocketserver" }, Vids = new ushort[] { 0x0B05 } },
            new App { Name = "HyperX NGENUITY", Processes = new[] { "ngenuity2", "ngenuity", "hyperx ngenuity" }, Vids = new ushort[] { 0x0951, 0x03F0 } },
            new App { Name = "Corsair iCUE", Processes = new[] { "icue", "corsair.service", "icuedevicepluginhost" }, Vids = new ushort[] { 0x1B1C } },
        };

        // names of the vendor apps running right now that can affect a device with this VID
        public static List<string> For(ushort vid, HashSet<string> running)
        {
            var res = new List<string>();
            foreach (var a in Apps)
            {
                if (Array.IndexOf(a.Vids, vid) < 0) continue;
                foreach (var p in a.Processes)
                    if (running.Contains(p)) { if (!res.Contains(a.Name)) res.Add(a.Name); break; }
            }
            return res;
        }

        public static HashSet<string> Running()
        {
            var set = new HashSet<string>();
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    try { set.Add(p.ProcessName.ToLowerInvariant()); } catch { }
                    finally { p.Dispose(); }
                }
            }
            catch (Exception ex) { Dbg.Log("vendor apps: " + ex.Message); }
            return set;
        }
    }
}
