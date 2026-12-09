
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Signal Portable")]
[assembly: System.Reflection.AssemblyDescription("Lanceur portable non officiel pour Signal Desktop")]
[assembly: System.Reflection.AssemblyProduct("Signal Portable")]
[assembly: System.Reflection.AssemblyVersion("2.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.0.0.0")]

namespace SignalPortable
{
    internal sealed class Settings
    {
        public bool AutoUpdate = true;
        public string ExtraArgs = "";

        public static Settings Load(string path)
        {
            var s = new Settings();
            if (!File.Exists(path)) { s.Save(path); return s; }
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                string v = line.Substring(eq + 1).Trim();
                if (k == "autoupdate") s.AutoUpdate = !(v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase));
                else if (k == "args") s.ExtraArgs = v;
            }
            return s;
        }

        public void Save(string path)
        {
            try
            {
                File.WriteAllText(path,
                    "[SignalPortable]\r\n" +
                    "AutoUpdate=" + (AutoUpdate ? "true" : "false") + "\r\n" +
                    "Args=" + ExtraArgs + "\r\n", Encoding.ASCII);
            }
            catch { }
        }
    }

    internal sealed class Release
    {
        public string Version;
        public string FileName;
        public string Sha512;
        public long Size;
    }

    internal static class Log
    {
        public static string FilePath;
        public static void Write(string msg)
        {
            if (FilePath == null) return;
            try
            {
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + "\r\n");
            }
            catch { }
        }
    }

    internal static class Updater
    {
        public const string BaseUrl = "https://updates.signal.org/";

        public static string Arch()
        {
            string a = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ??
                       Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "";
            return a.Equals("ARM64", StringComparison.OrdinalIgnoreCase) ? "arm64" : "x64";
        }

        public static Release FetchLatest()
        {
            string yml;
            using (var wc = new TimeoutWebClient(15000))
                yml = wc.DownloadString(BaseUrl + "desktop/latest.yml");

            var r = new Release();
            string wanted = "-win-" + Arch() + "-";
            string[] lines = yml.Replace("\r", "").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string l = lines[i].Trim();
                if (l.StartsWith("version:")) r.Version = Unquote(l.Substring(8));
                if (l.StartsWith("- url:") && l.Contains(wanted) && l.EndsWith(".exe"))
                {
                    r.FileName = Unquote(l.Substring(6));
                    for (int j = i + 1; j < lines.Length && !lines[j].Trim().StartsWith("-"); j++)
                    {
                        string m = lines[j].Trim();
                        if (m.StartsWith("sha512:")) r.Sha512 = Unquote(m.Substring(7));
                        else if (m.StartsWith("size:")) r.Size = long.Parse(m.Substring(5).Trim());
                    }
                }
            }
            if (r.Version == null || r.FileName == null || r.Sha512 == null)
                throw new InvalidDataException("Manifeste de mise a jour Signal inattendu.");
            if (r.FileName.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || r.FileName.Contains(".."))
                throw new InvalidDataException("Nom de fichier suspect dans le manifeste.");
            return r;
        }

        private static string Unquote(string s)
        {
            s = s.Trim();
            if (s.Length >= 2 && (s[0] == '\'' || s[0] == '"')) s = s.Substring(1, s.Length - 2);
            return s;
        }

        public static int Compare(string a, string b)
        {
            Func<string, int[]> parse = delegate(string v)
            {
                string core = v.Split('-')[0];
                return core.Split('.').Select(delegate(string p) { int n; int.TryParse(p, out n); return n; }).ToArray();
            };
            int[] x = parse(a), y = parse(b);
            for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
            {
                int xi = i < x.Length ? x[i] : 0, yi = i < y.Length ? y[i] : 0;
                if (xi != yi) return xi.CompareTo(yi);
            }
            bool pa = a.Contains("-"), pb = b.Contains("-");
            if (pa != pb) return pa ? -1 : 1;
            return string.CompareOrdinal(a, b);
        }

        public static void Install(Release r, string appDir, string tempDir, Action<string, int> progress)
        {
            Directory.CreateDirectory(tempDir);
            string installer = Path.Combine(tempDir, r.FileName);
            string archive = Path.Combine(tempDir, "app.7z");
            string staging = appDir + ".new";
            string old = appDir + ".old";

            try
            {
                progress("Telechargement de Signal " + r.Version + "...", 0);
                Download(BaseUrl + "desktop/" + r.FileName, installer, r.Size, progress);

                progress("Verification de l'integrite (SHA-512)...", -1);
                string actual;
                using (var sha = SHA512.Create())
                using (var fs = File.OpenRead(installer))
                    actual = Convert.ToBase64String(sha.ComputeHash(fs));
                if (actual != r.Sha512)
                    throw new InvalidDataException("Le fichier telecharge est corrompu (SHA-512 invalide).");

                string signer = SignerOf(installer);
                Log.Write("Signataire de l'installeur : " + (signer ?? "(aucun)"));
                if (signer == null || signer.IndexOf("Signal Messenger", StringComparison.OrdinalIgnoreCase) < 0)
                    throw new InvalidDataException("L'installeur n'est pas signe par Signal Messenger.");

                progress("Extraction...", -1);
                ExtractEmbedded7z(installer, archive);
                File.Delete(installer);

                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                Directory.CreateDirectory(staging);
                RunTar(archive, staging);
                File.Delete(archive);
                if (!File.Exists(Path.Combine(staging, "Signal.exe")))
                    throw new InvalidDataException("Signal.exe absent de l'archive.");
                File.WriteAllText(Path.Combine(staging, "portable-version.txt"), r.Version);

                progress("Installation...", -1);
                if (Directory.Exists(old)) Directory.Delete(old, true);
                if (Directory.Exists(appDir)) Directory.Move(appDir, old);
                Directory.Move(staging, appDir);
                try { if (Directory.Exists(old)) Directory.Delete(old, true); } catch { }
            }
            finally
            {
                TryDelete(installer); TryDelete(archive);
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
                if (!Directory.Exists(appDir) && Directory.Exists(old))
                    try { Directory.Move(old, appDir); } catch { }
            }
        }

        private static void TryDelete(string f) { try { if (File.Exists(f)) File.Delete(f); } catch { } }

        private static void Download(string url, string dest, long expected, Action<string, int> progress)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "SignalPortable/2.0";
            req.Timeout = 30000; req.ReadWriteTimeout = 60000;
            using (var resp = req.GetResponse())
            using (var input = resp.GetResponseStream())
            using (var output = File.Create(dest))
            {
                long total = expected > 0 ? expected : resp.ContentLength;
                var buf = new byte[1 << 16];
                long done = 0; int last = -1, n;
                while ((n = input.Read(buf, 0, buf.Length)) > 0)
                {
                    output.Write(buf, 0, n);
                    done += n;
                    int pct = total > 0 ? (int)(done * 100 / total) : -1;
                    if (pct != last)
                    {
                        last = pct;
                        progress(string.Format("Telechargement de Signal... {0:0} / {1:0} Mo", done / 1048576.0, total / 1048576.0), pct);
                    }
                }
            }
        }

        private static void ExtractEmbedded7z(string installer, string archive)
        {
            byte[] sig = { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C };
            using (var fs = File.OpenRead(installer))
            {
                long limit = Math.Min(fs.Length, 64L << 20);
                var buf = new byte[limit];
                int read = 0;
                while (read < limit) { int n = fs.Read(buf, read, (int)limit - read); if (n <= 0) break; read += n; }
                long found = -1;
                for (int i = 0; i + sig.Length + 6 < read && found < 0; i++)
                {
                    if (buf[i] != sig[0]) continue;
                    bool ok = true;
                    for (int k = 1; k < sig.Length; k++) if (buf[i + k] != sig[k]) { ok = false; break; }
                    if (ok && buf[i + 6] == 0) found = i;
                }
                if (found < 0) throw new InvalidDataException("Archive de l'application introuvable dans l'installeur.");
                fs.Position = found;
                using (var o = File.Create(archive)) fs.CopyTo(o);
            }
        }

        private static void RunTar(string archive, string dest)
        {
            string tar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
            if (!File.Exists(tar)) throw new FileNotFoundException("tar.exe introuvable (Windows 10 1803 ou plus recent requis).");
            var psi = new ProcessStartInfo(tar, "-xf \"" + archive + "\" -C \"" + dest + "\"");
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            psi.RedirectStandardError = true;
            using (var p = Process.Start(psi))
            {
                string err = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) throw new IOException("Echec de l'extraction : " + err.Trim());
            }
        }

        private static string SignerOf(string file)
        {
            try
            {
                var cert = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(file);
                var c2 = new System.Security.Cryptography.X509Certificates.X509Certificate2(cert);
                var chain = new System.Security.Cryptography.X509Certificates.X509Chain();
                chain.ChainPolicy.RevocationMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck;
                if (!chain.Build(c2)) return null;
                return c2.Subject;
            }
            catch { return null; }
        }
    }

    internal sealed class TimeoutWebClient : WebClient
    {
        private readonly int timeout;
        public TimeoutWebClient(int ms) { timeout = ms; Headers[HttpRequestHeader.UserAgent] = "SignalPortable/2.0"; }
        protected override WebRequest GetWebRequest(Uri address)
        {
            var r = base.GetWebRequest(address);
            r.Timeout = timeout;
            return r;
        }
    }

    internal sealed class ProgressForm : Form
    {
        private readonly Label label = new Label();
        private readonly ProgressBar bar = new ProgressBar();

        public ProgressForm()
        {
            Text = "Signal Portable";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(420, 96);
            Font = SystemFonts.MessageBoxFont;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            label.SetBounds(16, 16, 388, 24);
            bar.SetBounds(16, 50, 388, 22);
            bar.Style = ProgressBarStyle.Marquee;
            Controls.Add(label); Controls.Add(bar);
        }

        public void Report(string text, int pct)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke((Action)delegate { Report(text, pct); }); return; }
            label.Text = text;
            if (pct < 0) bar.Style = ProgressBarStyle.Marquee;
            else { bar.Style = ProgressBarStyle.Continuous; bar.Value = Math.Max(0, Math.Min(100, pct)); }
        }
    }

    internal static class Program
    {
        private const string Title = "Signal Portable";

        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;

            string root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string appDir = Path.Combine(root, @"App\Signal");
            string dataDir = Path.Combine(root, "Data");
            string tempDir = Path.Combine(dataDir, "Temp");
            string exe = Path.Combine(appDir, "Signal.exe");

            bool forceUpdate = args.Any(delegate(string a) { return a.Equals("--portable-update", StringComparison.OrdinalIgnoreCase); });
            args = args.Where(delegate(string a) { return !a.StartsWith("--portable-", StringComparison.OrdinalIgnoreCase); }).ToArray();

            try { Directory.CreateDirectory(dataDir); }
            catch (Exception ex)
            {
                MessageBox.Show("Le dossier n'est pas accessible en ecriture :\n" + ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            Log.FilePath = Path.Combine(dataDir, "SignalPortable.log");
            var settings = Settings.Load(Path.Combine(root, "SignalPortable.ini"));

            string mutexName = "SignalPortable_" + root.ToLowerInvariant().GetHashCode().ToString("X8");
            bool created;
            using (var mutex = new Mutex(true, mutexName, out created))
            {
                if (!created || SignalRunning(exe))
                {
                    if (File.Exists(exe)) StartSignal(exe, appDir, dataDir, tempDir, settings, args, false);
                    return 0;
                }

                Log.Write("Demarrage (" + Updater.Arch() + ")");
                bool installed = File.Exists(exe);
                if (!installed || settings.AutoUpdate || forceUpdate)
                {
                    if (!CheckAndUpdate(appDir, tempDir, settings, installed) && !installed) return 1;
                }
                if (!File.Exists(exe)) return 1;

                int code;
                while (true)
                {
                    Directory.CreateDirectory(tempDir);
                    interceptedUpdate = false;
                    code = StartSignal(exe, appDir, dataDir, tempDir, settings, args, true);
                    Log.Write("Signal ferme (code " + code + ")");
                    try { Directory.Delete(Path.Combine(dataDir, "update-cache"), true); } catch { }
                    if (!interceptedUpdate) break;

                    Log.Write("Mise a jour demandee par Signal : installation portable");
                    CheckAndUpdate(appDir, tempDir, settings, true);
                    args = new string[0];
                }
                try { Directory.Delete(tempDir, true); } catch { }
                return code;
            }
        }

        private static string InstalledVersion(string appDir)
        {
            try { return File.ReadAllText(Path.Combine(appDir, "portable-version.txt")).Trim(); }
            catch { }
            try { return FileVersionInfo.GetVersionInfo(Path.Combine(appDir, "Signal.exe")).ProductVersion; }
            catch { return null; }
        }

        private static bool CheckAndUpdate(string appDir, string tempDir, Settings settings, bool installed)
        {
            string current = installed ? InstalledVersion(appDir) : null;
            Release latest;
            try
            {
                latest = Updater.FetchLatest();
                Log.Write("Version installee : " + (current ?? "aucune") + ", derniere : " + latest.Version);
            }
            catch (Exception ex)
            {
                Log.Write("Verification des mises a jour impossible : " + ex.Message);
                if (!installed)
                    MessageBox.Show("Impossible de telecharger Signal.\nVerifiez votre connexion Internet.\n\n" + ex.Message,
                        Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return installed;
            }

            if (installed && current != null && Updater.Compare(latest.Version, current) <= 0) return true;

            Exception error = null;
            using (var form = new ProgressForm())
            {
                form.Shown += delegate
                {
                    var t = new Thread(delegate()
                    {
                        try { Updater.Install(latest, appDir, tempDir, form.Report); }
                        catch (Exception ex) { error = ex; }
                        form.BeginInvoke((Action)form.Close);
                    });
                    t.IsBackground = true;
                    t.Start();
                };
                Application.Run(form);
            }

            if (error != null)
            {
                Log.Write("Echec de l'installation : " + error);
                MessageBox.Show((installed ? "La mise a jour de Signal a echoue. L'ancienne version va demarrer.\n\n"
                                           : "L'installation de Signal a echoue.\n\n") + error.Message,
                    Title, MessageBoxButtons.OK, installed ? MessageBoxIcon.Warning : MessageBoxIcon.Error);
                return installed;
            }
            Log.Write("Signal " + latest.Version + " installe");
            return true;
        }

        private static int StartSignal(string exe, string appDir, string dataDir, string tempDir,
                                       Settings settings, string[] userArgs, bool wait)
        {
            var sb = new StringBuilder();
            sb.Append("--user-data-dir=\"").Append(dataDir).Append("\"");
            if (settings.ExtraArgs.Length > 0) sb.Append(' ').Append(settings.ExtraArgs);
            foreach (string a in userArgs) sb.Append(" \"").Append(a.Replace("\"", "\\\"")).Append('"');

            var psi = new ProcessStartInfo(exe, sb.ToString());
            psi.WorkingDirectory = appDir;
            psi.UseShellExecute = false;
            psi.EnvironmentVariables["TEMP"] = tempDir;
            psi.EnvironmentVariables["TMP"] = tempDir;
            try
            {
                using (Process p = Process.Start(psi))
                {
                    if (!wait) return 0;
                    var stop = new ManualResetEvent(false);
                    var guard = new Thread(delegate() { GuardInstaller(appDir, dataDir, stop); });
                    guard.IsBackground = true;
                    guard.Start();

                    p.WaitForExit();
                    WaitWhileRunning(exe);
                    Thread.Sleep(5000);
                    stop.Set();
                    guard.Join();
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                Log.Write("Lancement impossible : " + ex);
                MessageBox.Show("Impossible de lancer Signal :\n" + ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 2;
            }
        }

        private static bool SignalRunning(string exe)
        {
            string full = Path.GetFullPath(exe);
            return Process.GetProcessesByName("Signal").Any(delegate(Process pr)
            {
                try { return string.Equals(pr.MainModule.FileName, full, StringComparison.OrdinalIgnoreCase); }
                catch { return false; }
            });
        }

        private static volatile bool interceptedUpdate;

        private static void GuardInstaller(string appDir, string dataDir, ManualResetEvent stop)
        {
            string data = Path.GetFullPath(dataDir).TrimEnd('\\') + "\\";
            string app = Path.GetFullPath(appDir).TrimEnd('\\') + "\\";
            int self = Process.GetCurrentProcess().Id;
            do
            {
                foreach (Process pr in Process.GetProcesses())
                {
                    try
                    {
                        if (pr.Id == self || pr.Id == 0 || pr.Id == 4) continue;
                        string path = pr.MainModule.FileName;
                        bool underData = path.StartsWith(data, StringComparison.OrdinalIgnoreCase);
                        bool elevate = path.StartsWith(app, StringComparison.OrdinalIgnoreCase) &&
                                       Path.GetFileName(path).Equals("elevate.exe", StringComparison.OrdinalIgnoreCase);
                        if (underData || elevate)
                        {
                            pr.Kill();
                            interceptedUpdate = true;
                            Log.Write("Installeur de Signal bloque : " + path);
                        }
                    }
                    catch { }
                    finally { pr.Dispose(); }
                }
            } while (!stop.WaitOne(300));
        }

        private static void WaitWhileRunning(string exe)
        {
            while (SignalRunning(exe)) Thread.Sleep(1000);
        }
    }
}
