// BatLook — self-update from GitHub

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
    // Self-update from GitHub: compares version.txt, downloads the source, compiles it with the
    // C# compiler that ships with Windows, swaps the exe and restarts.
    static class Updater
    {
        public const string Current = "2.8.10";
        const string Repo = "vladmonster2002-eng/batlook";
        const string RawMain = "https://raw.githubusercontent.com/" + Repo + "/main/";
        static volatile string latestSha;   // commit the last check saw; files are downloaded from exactly this commit
        // what to download is listed in files.txt in the repo; .cs files under src/ are compiled
        static readonly string[] DefaultFiles = { "BatLook.manifest", "devices.ini", "build.bat", "uninstall.bat" };

        static List<string> FileList()
        {
            var list = new List<string>();
            try
            {
                foreach (var raw in Encoding.UTF8.GetString(Download("files.txt")).Replace("\r", "").Split('\n'))
                {
                    string l = raw.Trim().TrimStart('\uFEFF');
                    if (l.Length == 0 || l.StartsWith("#")) continue;
                    if (l.Contains("..") || Path.IsPathRooted(l)) continue;   // stay inside the app folder
                    list.Add(l);
                }
            }
            catch (Exception ex) { Dbg.Log("update: files.txt: " + ex.Message); }
            if (list.Count == 0) list.AddRange(DefaultFiles);
            return list;
        }

        static string Local(string root, string f) { return Path.Combine(root, f.Replace('/', Path.DirectorySeparatorChar)); }

        public static volatile string Available;   // newer version on GitHub, or null
        public static event Action Changed;

        static string AppDir { get { return Path.GetDirectoryName(Application.ExecutablePath); } }
        static string TempDir { get { return Path.Combine(Path.GetTempPath(), "BatLookUpdate"); } }

        public static WebClient Client()
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
            var wc = new WebClient();
            wc.Headers[HttpRequestHeader.CacheControl] = "no-cache";
            wc.Headers[HttpRequestHeader.UserAgent] = "BatLook/" + Current;
            return wc;
        }

        // raw.githubusercontent.com caches branch URLs for ~5 minutes, commit URLs never go stale:
        // ask the API for the newest commit of main, then read files from that commit
        static string LatestSha()
        {
            try
            {
                using (var wc = Client())
                {
                    wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github.sha";
                    string sha = wc.DownloadString("https://api.github.com/repos/" + Repo + "/commits/main").Trim();
                    return Regex.IsMatch(sha, "^[0-9a-f]{40}$") ? sha : null;
                }
            }
            catch (Exception ex) { Dbg.Log("update: commit lookup failed (" + ex.Message + "), using branch URL"); return null; }
        }

        // a data file from the newest commit of main (used for the daily devices.ini refresh)
        public static byte[] Fetch(string file)
        {
            latestSha = LatestSha();
            return Download(file);
        }

        static byte[] Download(string file)
        {
            string sha = latestSha;
            string url = sha != null ? "https://raw.githubusercontent.com/" + Repo + "/" + sha + "/" + file
                                     : RawMain + file + "?t=" + DateTime.UtcNow.Ticks;
            using (var wc = Client()) return wc.DownloadData(url);
        }

        // runs in background; onDone gets null on success or an error message
        public static void CheckAsync(Action<string> onDone)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err = null;
                try
                {
                    latestSha = LatestSha();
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
                var files = FileList();
                var sources = new List<string>();
                foreach (string f in files)
                {
                    string local = Local(tmp, f);
                    Directory.CreateDirectory(Path.GetDirectoryName(local));
                    File.WriteAllBytes(local, Download(f));
                    if (f.StartsWith("src/") && f.EndsWith(".cs")) sources.Add("\"" + local + "\"");
                }
                if (sources.Count == 0) return L.T("В files.txt нет исходников (src/*.cs).");

                string csc = FindCsc();
                if (csc == null) return L.T("Не найден компилятор C# (.NET Framework 4).");
                string newExe = Path.Combine(tmp, "BatLook.exe");
                string ico = Path.Combine(tmp, "BatLook.ico");
                string icoArg = File.Exists(ico) ? "/win32icon:\"" + ico + "\" " : "";
                var psi = new ProcessStartInfo(csc,
                    "/nologo /target:winexe /optimize+ /codepage:65001 " + icoArg + "/win32manifest:\"" + Path.Combine(tmp, "BatLook.manifest") + "\" /out:\"" + newExe + "\" /r:System.Windows.Forms.dll /r:System.Drawing.dll " + string.Join(" ", sources.ToArray()));
                psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true;
                psi.WorkingDirectory = tmp;
                using (var p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(120000)) return L.T("Сборка не завершилась за 2 минуты.");
                    if (p.ExitCode != 0 || !File.Exists(newExe))
                        return L.T("Ошибка сборки новой версии:\n\n") + (output.Length > 1500 ? output.Substring(0, 1500) : output);
                }

                // a running exe can't be overwritten, but it can be renamed
                string exe = Application.ExecutablePath;
                string old = Path.Combine(AppDir, "BatLook.old.exe");
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                try { File.Copy(newExe, exe); }
                catch { File.Move(old, exe); throw; }
                foreach (string f in files)
                {
                    string dest = Local(AppDir, f);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.Copy(Local(tmp, f), dest, true);
                }

                Process.Start(exe, "--updated");
                return null;
            }
            catch (Exception ex) { return L.T("Не удалось обновить: ") + ex.Message; }
        }

        public static void Cleanup()
        {
            try { string old = Path.Combine(AppDir, "BatLook.old.exe"); if (File.Exists(old)) File.Delete(old); } catch { }
            try { if (Directory.Exists(TempDir)) Directory.Delete(TempDir, true); } catch { }
        }
    }
}
