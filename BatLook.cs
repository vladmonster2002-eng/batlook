﻿// BatLook — update bridge for versions up to 2.3.0.
//
// The real source code lives in src/ (see files.txt). Versions up to 2.3.0 update by downloading
// and compiling only this one file, so this file is a tiny program that finishes the job:
// it downloads every file listed in files.txt, compiles src/*.cs, replaces itself with the full
// BatLook and starts it. To build BatLook yourself, run build.bat - it does not use this file.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace BatLookBridge
{
    static class Program
    {
        const string Repo = "vladmonster2002-eng/batlook";
        static string sha;

        static string AppDir { get { return Path.GetDirectoryName(Application.ExecutablePath); } }

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
            var wc = new WebClient();
            wc.Headers[HttpRequestHeader.CacheControl] = "no-cache";
            wc.Headers[HttpRequestHeader.UserAgent] = "BatLook-bridge";
            return wc;
        }

        static byte[] Download(string file)
        {
            string url = sha != null ? "https://raw.githubusercontent.com/" + Repo + "/" + sha + "/" + file
                                     : "https://raw.githubusercontent.com/" + Repo + "/main/" + file + "?t=" + DateTime.UtcNow.Ticks;
            using (var wc = Client()) return wc.DownloadData(url);
        }

        static string Local(string root, string f) { return Path.Combine(root, f.Replace('/', Path.DirectorySeparatorChar)); }

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            // the previous BatLook may still be closing
            using (var m = new Mutex(false, "BatLook_single_instance"))
            {
                bool got;
                try { got = m.WaitOne(20000); } catch (AbandonedMutexException) { got = true; }
                string err = null;
                var form = new Form
                {
                    Text = "BatLook",
                    FormBorderStyle = FormBorderStyle.FixedToolWindow,
                    StartPosition = FormStartPosition.CenterScreen,
                    ClientSize = new Size(380, 90),
                    BackColor = Color.FromArgb(20, 17, 15),
                    TopMost = true
                };
                form.Controls.Add(new Label
                {
                    Text = "BatLook: завершаю обновление…\nЭто займёт несколько секунд.",
                    ForeColor = Color.FromArgb(255, 140, 40),
                    Font = new Font("Segoe UI", 10.5f),
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleCenter
                });
                string newExe = null;
                form.Shown += (s, e) => ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { newExe = Run(); } catch (Exception ex) { err = ex.Message; }
                    try { form.BeginInvoke((Action)form.Close); } catch { }
                });
                Application.Run(form);
                if (newExe == null && err == null) err = "неизвестная ошибка";

                if (err != null)
                {
                    if (MessageBox.Show("Не удалось завершить обновление BatLook:\n" + err +
                                        "\n\nМожно обновиться вручную: скачать репозиторий и запустить build.bat.\nОткрыть страницу на GitHub?",
                                        "BatLook", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                        try { Process.Start("https://github.com/" + Repo); } catch { }
                    return;
                }
                if (got) try { m.ReleaseMutex(); } catch { }
            }
            Process.Start(Application.ExecutablePath, "--updated");
        }

        // returns null on failure (throws), the new exe on success
        static string Run()
        {
            try
            {
                using (var wc = Client())
                {
                    wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github.sha";
                    string s = wc.DownloadString("https://api.github.com/repos/" + Repo + "/commits/main").Trim();
                    if (Regex.IsMatch(s, "^[0-9a-f]{40}$")) sha = s;
                }
            }
            catch { sha = null; }

            var files = new List<string>();
            foreach (var raw in Encoding.UTF8.GetString(Download("files.txt")).Replace("\r", "").Split('\n'))
            {
                string l = raw.Trim().TrimStart('﻿');
                if (l.Length == 0 || l.StartsWith("#") || l.Contains("..") || Path.IsPathRooted(l)) continue;
                files.Add(l);
            }
            if (files.Count == 0) throw new Exception("пустой files.txt");

            string tmp = Path.Combine(Path.GetTempPath(), "BatLookUpdate");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            var sources = new List<string>();
            foreach (var f in files)
            {
                string local = Local(tmp, f);
                Directory.CreateDirectory(Path.GetDirectoryName(local));
                File.WriteAllBytes(local, Download(f));
                if (f.StartsWith("src/") && f.EndsWith(".cs")) sources.Add("\"" + local + "\"");
            }
            if (sources.Count == 0) throw new Exception("в files.txt нет исходников");

            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string csc = Path.Combine(win, @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
            if (!File.Exists(csc)) csc = Path.Combine(win, @"Microsoft.NET\Framework\v4.0.30319\csc.exe");
            if (!File.Exists(csc)) throw new Exception("не найден компилятор C# (.NET Framework 4)");

            string exe = Path.Combine(tmp, "BatLook.exe");
            string manifest = Path.Combine(tmp, "BatLook.manifest");
            string ico = Path.Combine(tmp, "BatLook.ico");
            var psi = new ProcessStartInfo(csc,
                "/nologo /target:winexe /optimize+ /codepage:65001 " + (File.Exists(manifest) ? "/win32manifest:\"" + manifest + "\" " : "") +
                (File.Exists(ico) ? "/win32icon:\"" + ico + "\" " : "") +
                "/out:\"" + exe + "\" /r:System.Windows.Forms.dll /r:System.Drawing.dll " + string.Join(" ", sources.ToArray()));
            psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true;
            psi.WorkingDirectory = tmp;
            using (var p = Process.Start(psi))
            {
                string output = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(180000)) throw new Exception("сборка не завершилась за 3 минуты");
                if (p.ExitCode != 0 || !File.Exists(exe))
                    throw new Exception("ошибка сборки:\n" + (output.Length > 1200 ? output.Substring(0, 1200) : output));
            }

            // a running exe can't be overwritten, but it can be renamed
            string me = Application.ExecutablePath;
            string old = Path.Combine(AppDir, "BatLook.old.exe");
            if (File.Exists(old)) File.Delete(old);
            File.Move(me, old);
            try { File.Copy(exe, me); }
            catch { File.Move(old, me); throw; }
            foreach (var f in files)
            {
                string dest = Local(AppDir, f);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(Local(tmp, f), dest, true);
            }
            return me;
        }
    }
}
