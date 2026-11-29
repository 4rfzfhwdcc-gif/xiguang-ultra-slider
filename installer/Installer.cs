using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using FILETIME = System.Runtime.InteropServices.ComTypes.FILETIME;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--self-test")
        {
            try { PackageInstaller.SelfTest(); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var mutex = new Mutex(false, @"Local\XiguangUltraSliderSetup"))
        {
            bool owned;
            try { owned = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { owned = true; }
            if (!owned)
            {
                MessageBox.Show("安装器已经打开。", "汐光 Ultra", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 1;
            }
            try { Application.Run(new InstallerWindow()); }
            finally { mutex.ReleaseMutex(); }
        }
        return 0;
    }
}

internal sealed class InstallerWindow : Form
{
    private readonly TextBox exePath;
    private readonly TextBox homePath;
    private readonly Button browseExe;
    private readonly Button browseHome;
    private readonly Button install;
    private readonly Label status;
    private bool busy;

    public InstallerWindow()
    {
        Text = "汐光 Ultra 推理滑条安装器";
        Font = new Font("Microsoft YaHei UI", 9F);
        ClientSize = new Size(570, 258);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Font;

        var title = new Label { Text = "汐光 Ultra 推理滑条", AutoSize = true, Font = new Font(Font.FontFamily, 16F, FontStyle.Bold), Location = new Point(20, 16) };
        var intro = new Label { Text = "安装到 DeepSeek Harness 桌面版", AutoSize = true, Location = new Point(22, 53) };
        Controls.Add(title);
        Controls.Add(intro);

        exePath = AddPath(86, "DSH 程序", out browseExe);
        homePath = AddPath(124, "DSH 配置", out browseHome);
        status = new Label { Text = "安装会备份插件配置。重启可能中断 DSH 中正在运行的任务。", Location = new Point(22, 165), Size = new Size(520, 38) };
        install = new Button { Text = "安装并重启", Location = new Point(408, 205), Size = new Size(140, 34) };
        Controls.Add(status);
        Controls.Add(install);
        AcceptButton = install;

        exePath.Text = PackageInstaller.FindExecutable() ?? "";
        homePath.Text = PackageInstaller.FindHome(exePath.Text);
        browseExe.Click += delegate
        {
            using (var picker = new OpenFileDialog { Filter = "DeepSeek Harness.exe|DeepSeek Harness.exe|程序 (*.exe)|*.exe", CheckFileExists = true, Title = "选择 DeepSeek Harness.exe" })
                if (picker.ShowDialog(this) == DialogResult.OK)
                {
                    exePath.Text = picker.FileName;
                    homePath.Text = PackageInstaller.FindHome(picker.FileName);
                }
        };
        browseHome.Click += delegate
        {
            using (var picker = new FolderBrowserDialog { Description = "选择包含 profiles\\desktop 的 DSH 配置文件夹", SelectedPath = homePath.Text, ShowNewFolderButton = false })
                if (picker.ShowDialog(this) == DialogResult.OK) homePath.Text = picker.SelectedPath;
        };
        install.Click += Install;
        FormClosing += (sender, args) => { if (busy) args.Cancel = true; };
    }

    private TextBox AddPath(int y, string caption, out Button browse)
    {
        Controls.Add(new Label { Text = caption, AutoSize = true, Location = new Point(22, y + 5) });
        var box = new TextBox { Location = new Point(104, y + 1), Width = 362, AccessibleName = caption };
        browse = new Button { Text = "浏览…", Location = new Point(475, y), Size = new Size(73, 26) };
        Controls.Add(box);
        Controls.Add(browse);
        return box;
    }

    private async void Install(object sender, EventArgs args)
    {
        string executable = exePath.Text.Trim().Trim('"');
        string home = homePath.Text.Trim().Trim('"');
        busy = true;
        SetControls(false);
        var progress = new Progress<string>(message => status.Text = message);
        try
        {
            await Task.Run(() => PackageInstaller.InstallAndRestart(executable, home, progress));
            status.Text = "安装完成，DSH 已重新打开。";
            install.Text = "完成";
            install.Click -= Install;
            install.Click += delegate { Close(); };
            install.Enabled = true;
        }
        catch (Exception error)
        {
            status.Text = "安装未完成。";
            SetControls(true);
            MessageBox.Show(this, error.Message, "汐光 Ultra", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { busy = false; }
    }

    private void SetControls(bool enabled)
    {
        exePath.Enabled = homePath.Enabled = browseExe.Enabled = browseHome.Enabled = install.Enabled = enabled;
    }
}

internal static class PackageInstaller
{
    private const string Plugin = "xiguang-ultra-slider";
    private const string Version = "1.0.0";
    private const string ExecutableName = "DeepSeek Harness.exe";
    private static readonly string[] OldPackages = { "dsh-reasoning-effort-slider", "xiguang-dsh-ultra-smart" };
    private static readonly Regex OldRow = new Regex(
        @"(?m)^- insert:[ \t]*\r?\n[ \t]+- id:[ \t]*xiguang-ultra-smart-local[ \t]*\r?\n[ \t]+name:[ \t]*[""']?[^\r\n""']*[/\\]xiguang-ultra-smart[/\\](?:ultra-smart|ultra-model-efforts)\.mjs[""']?[ \t]*(?:\r?\n|$)");
    private static readonly Regex AnyOldRow = new Regex(@"(?m)^[ \t]*-[ \t]*id:[ \t]*xiguang-ultra-smart-local[ \t]*(?:#.*)?\r?$");
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
    private static readonly string[] PluginFiles = { "LICENSE", "README.md", "client.js", "cordis.patch.yml", "icon.svg", "index.js", "locale/en.json", "locale/zh.json", "package.json" };
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    internal static string FindExecutable()
    {
        foreach (var path in DshProcesses(null).Select(ExecutableOf).Where(name => name != null))
            if (File.Exists(path)) return path;

        foreach (var keyName in new[] { @"Software\Microsoft\Windows\CurrentVersion\Uninstall", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        using (var root = hive.OpenSubKey(keyName))
        {
            if (root == null) continue;
            foreach (var child in root.GetSubKeyNames())
            using (var entry = root.OpenSubKey(child))
            {
                if (entry == null || !String.Equals(entry.GetValue("DisplayName") as string, "DeepSeek Harness", StringComparison.OrdinalIgnoreCase)) continue;
                string directory = entry.GetValue("InstallLocation") as string;
                if (String.IsNullOrWhiteSpace(directory)) continue;
                string path = Path.Combine(directory.Trim('"'), ExecutableName);
                if (File.Exists(path)) return path;
            }
        }

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        foreach (var directory in new[] { Path.Combine(local, "Programs", "DeepSeek Harness"), Path.Combine(local, "Programs", "dsh-desktop"), Path.Combine(programFiles, "DeepSeek Harness") })
        {
            string path = Path.Combine(directory, ExecutableName);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    internal static string FindHome(string executable)
    {
        string configured = Environment.GetEnvironmentVariable("DSH_HOME");
        if (!String.IsNullOrWhiteSpace(configured)) return Path.GetFullPath(configured);
        string directory = String.IsNullOrWhiteSpace(executable) ? null : Path.GetDirectoryName(executable);
        if (!String.IsNullOrWhiteSpace(directory))
        {
            string portable = Path.Combine(directory, ".dsh");
            if (File.Exists(ManifestOf(portable))) return portable;
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh");
    }

    private static string ManifestOf(string home)
    {
        return Path.Combine(home, "profiles", "desktop", "package.json");
    }

    internal static void InstallAndRestart(string executable, string home, IProgress<string> progress)
    {
        if (!File.Exists(executable) || !String.Equals(Path.GetFileName(executable), ExecutableName, StringComparison.OrdinalIgnoreCase)
            || !String.Equals(FileVersionInfo.GetVersionInfo(executable).ProductName, "DeepSeek Harness", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请选择有效的 DeepSeek Harness.exe。");

        executable = Path.GetFullPath(executable);
        if (String.IsNullOrWhiteSpace(home) || !Path.IsPathRooted(home))
            throw new InvalidOperationException("请选择完整的 DSH 配置文件夹路径。");
        home = Path.GetFullPath(home);

        var plan = new InstallPlan(home);
        bool wasRunning = DshProcesses(executable).Length > 0;
        if (DshProcesses(null).Any(process => !String.Equals(ExecutableOf(process), executable, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("另一个位置的 DSH 正在运行。请选中当前正在使用的 DSH 程序，或退出另一份 DSH 后重试。");

        progress.Report("正在退出 DSH…");
        StopDsh(executable);
        try
        {
            progress.Report("正在备份配置并安装插件…");
            plan.Apply();
        }
        catch
        {
            if (wasRunning)
            {
                try { StartDsh(executable, home); }
                catch { }
            }
            throw;
        }

        progress.Report("正在重新打开 DSH…");
        try
        {
            using (var process = StartDsh(executable, home))
            {
                if (process == null || process.WaitForExit(2000))
                    throw new InvalidOperationException();
                var deadline = DateTime.UtcNow.AddSeconds(25);
                do
                {
                    process.Refresh();
                    if (process.HasExited) break;
                    if (process.MainWindowHandle != IntPtr.Zero) return;
                    Thread.Sleep(250);
                } while (DateTime.UtcNow < deadline);
            }
        }
        catch (Exception error)
        {
            throw new InvalidOperationException("插件已安装，但未能确认 DSH 已打开。请用原来的方式打开 DSH。", error);
        }

        throw new InvalidOperationException("插件已安装，但未能确认 DSH 已打开。请用原来的方式打开 DSH。");
    }

    private static Process StartDsh(string executable, string home)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(executable) };
        info.EnvironmentVariables["DSH_HOME"] = home;
        return Process.Start(info);
    }

    private static string ExecutableOf(Process process)
    {
        try { return process.MainModule.FileName; }
        catch (System.ComponentModel.Win32Exception) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static Process[] DshProcesses(string executable)
    {
        int session = Process.GetCurrentProcess().SessionId;
        return Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExecutableName))
            .Where(process =>
            {
                try
                {
                    return process.SessionId == session && !process.HasExited
                        && (executable == null || String.Equals(ExecutableOf(process), executable, StringComparison.OrdinalIgnoreCase));
                }
                catch (System.ComponentModel.Win32Exception) { return false; }
                catch (InvalidOperationException) { return false; }
            }).ToArray();
    }

    private static void StopDsh(string executable)
    {
        Process[] running = DshProcesses(executable);
        if (running.Length == 0) return;

        WindowsRestartManager.TryClose(running);
        if (WaitStopped(executable, 4000)) return;

        // DSH can stay in the tray when a window closes. Limit the fallback to
        // this exact executable and the current Windows sign-in session.
        foreach (var process in DshProcesses(executable))
        {
            try { process.Kill(); }
            catch (InvalidOperationException) { }
        }
        if (!WaitStopped(executable, 10000))
            throw new InvalidOperationException("DSH 仍在运行。请从 DSH 的「应用 → 退出」关闭它，再试一次。");
    }

    private static bool WaitStopped(string executable, int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        do
        {
            if (DshProcesses(executable).Length == 0) return true;
            Thread.Sleep(200);
        } while (watch.ElapsedMilliseconds < milliseconds);
        return DshProcesses(executable).Length == 0;
    }

    private sealed class InstallPlan
    {
        private readonly string home;
        private readonly string profile;
        private readonly string manifest;
        private readonly string patch;
        private readonly string installed;
        private readonly string archive;
        private readonly string oldManifest;
        private readonly string oldPatch;
        private readonly string newManifest;
        private readonly string newPatch;

        public InstallPlan(string homePath)
        {
            home = homePath;
            manifest = ManifestOf(home);
            profile = Path.GetDirectoryName(manifest);
            patch = Path.Combine(profile, "cordis.patch.yml");
            installed = Path.Combine(profile, "node_modules", Plugin);
            archive = Path.Combine(home, "plugins", Plugin + "-" + Version + ".tgz");

            if (!File.Exists(manifest))
                throw new InvalidOperationException("这个文件夹没有已初始化的 DSH 桌面配置。请先打开 DSH 完成首次设置，或在安装器里选择正确的 DSH 配置文件夹。");
            oldManifest = File.ReadAllText(manifest);
            oldPatch = File.Exists(patch) ? File.ReadAllText(patch) : null;
            newPatch = oldPatch == null ? null : OldRow.Replace(oldPatch, "");
            if (newPatch != null && AnyOldRow.IsMatch(newPatch))
                throw new InvalidOperationException("检测到自定义的旧汐光 Ultra 加载条目。请先停用该条目，以免新旧版本同时加载。");

            if (Directory.Exists(installed) && !InstalledPayloadMatches(installed))
                throw new InvalidOperationException("已存在内容不同的合并版插件。请先在 DSH 的插件页卸载该版本，再运行安装器。");
            if (File.Exists(archive) && !ResourceMatchesFile("plugin.tgz", archive))
                throw new InvalidOperationException("DSH 插件目录里已有同名但内容不同的安装包，无法覆盖。");

            newManifest = BuildManifest(oldManifest, archive, Directory.Exists(installed));
        }

        public void Apply()
        {
            if (File.ReadAllText(manifest) != oldManifest || (File.Exists(patch) ? File.ReadAllText(patch) : null) != oldPatch)
                throw new InvalidOperationException("DSH 配置在安装期间发生了变化。请重新运行安装器。");

            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            string backup = Path.Combine(home, "plugin-backups", Plugin, stamp);
            Directory.CreateDirectory(backup);
            File.Copy(manifest, Path.Combine(backup, "package.json"));
            if (oldPatch != null) File.Copy(patch, Path.Combine(backup, "cordis.patch.yml"));

            bool patchUpdated = false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(archive));
                if (!File.Exists(archive))
                {
                    string stagedArchive = archive + "." + stamp + ".tmp";
                    try
                    {
                        using (var source = Resource("plugin.tgz"))
                        using (var target = new FileStream(stagedArchive, FileMode.CreateNew, FileAccess.Write))
                            source.CopyTo(target);
                        File.Move(stagedArchive, archive);
                    }
                    finally { if (File.Exists(stagedArchive)) File.Delete(stagedArchive); }
                }

                string parent = Path.GetDirectoryName(installed);
                Directory.CreateDirectory(parent);
                if (!Directory.Exists(installed))
                {
                    string stage = Path.Combine(parent, ".xiguang-stage-" + stamp);
                    Directory.CreateDirectory(stage);
                    Extract(stage);
                    Directory.Move(stage, installed);
                }

                if (newPatch != oldPatch)
                {
                    ReplaceText(patch, newPatch, stamp);
                    patchUpdated = true;
                }
                if (newManifest != oldManifest) ReplaceText(manifest, newManifest, stamp);
            }
            catch
            {
                if (patchUpdated) ReplaceText(patch, oldPatch, stamp + "-restore");
                throw;
            }
        }

        private static string BuildManifest(string source, string archive, bool installed)
        {
            var document = Json.Deserialize<Dictionary<string, object>>(source);
            var dsh = ObjectField(document, "dsh");
            var profile = ObjectField(dsh, "profile");
            object value;
            var bundles = profile.TryGetValue("bundles", out value) ? value as IEnumerable : null;
            if (bundles == null || value is string)
                throw new InvalidOperationException("无法识别 DSH 桌面配置的插件列表。");

            var selected = bundles.Cast<object>().Select(item => item as string).ToList();
            if (selected.Any(String.IsNullOrEmpty))
                throw new InvalidOperationException("DSH 插件列表包含无效的条目。");
            bool alreadyConfigured = selected.Contains(Plugin);
            selected.RemoveAll(package => OldPackages.Contains(package) || package == Plugin);
            selected.Add(Plugin);
            profile["bundles"] = selected;
            var dependencies = ObjectField(document, "dependencies");
            foreach (string old in OldPackages) dependencies.Remove(old);
            if (!alreadyConfigured || !installed || !dependencies.ContainsKey(Plugin))
                dependencies[Plugin] = "file:" + archive.Replace('\\', '/');

            return PrettyJson(Json.Serialize(document));
        }

        private static IDictionary<string, object> ObjectField(IDictionary<string, object> parent, string key)
        {
            object value;
            if (!parent.TryGetValue(key, out value)) parent[key] = value = new Dictionary<string, object>();
            var result = value as IDictionary<string, object>;
            if (result == null) throw new InvalidOperationException("无法读取 DSH 配置中的 " + key + "。");
            return result;
        }
    }

    private static string PrettyJson(string compact)
    {
        var result = new StringBuilder();
        int depth = 0;
        bool quoted = false;
        bool escaped = false;
        for (int i = 0; i < compact.Length; ++i)
        {
            char c = compact[i];
            if (quoted)
            {
                result.Append(c);
                if (escaped) escaped = false;
                else if (c == '\\') escaped = true;
                else if (c == '"') quoted = false;
                continue;
            }

            if (c == '"') { quoted = true; result.Append(c); }
            else if (c == '{' || c == '[')
            {
                result.Append(c);
                ++depth;
                if (compact[i + 1] != '}' && compact[i + 1] != ']') Indent(result, depth);
            }
            else if (c == '}' || c == ']')
            {
                --depth;
                if (compact[i - 1] != '{' && compact[i - 1] != '[') Indent(result, depth);
                result.Append(c);
            }
            else if (c == ',') { result.Append(c); Indent(result, depth); }
            else if (c == ':') result.Append(": ");
            else result.Append(c);
        }
        return result.Append('\n').ToString();
    }

    private static void Indent(StringBuilder result, int depth)
    {
        result.Append('\n').Append(' ', depth * 2);
    }

    private static void ReplaceText(string path, string value, string stamp)
    {
        string temp = path + "." + stamp + ".tmp";
        File.WriteAllText(temp, value, Utf8);
        try { File.Replace(temp, path, null); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static Stream Resource(string name)
    {
        Stream source = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if (source == null) throw new InvalidOperationException("安装文件不完整。");
        return source;
    }

    private static void Extract(string directory)
    {
        using (var source = Resource("payload.zip"))
        using (var zip = new ZipArchive(source, ZipArchiveMode.Read))
        {
            foreach (string name in PluginFiles)
            {
                var entry = zip.GetEntry(name);
                if (entry == null) throw new InvalidOperationException("安装包缺少 " + name + "。");
                string target = Path.Combine(directory, name.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (Stream input = entry.Open())
                using (Stream output = new FileStream(target, FileMode.CreateNew, FileAccess.Write))
                    input.CopyTo(output);
            }
        }
    }

    private static bool InstalledPayloadMatches(string directory)
    {
        using (var source = Resource("payload.zip"))
        using (var zip = new ZipArchive(source, ZipArchiveMode.Read))
        {
            foreach (string name in PluginFiles)
            {
                string target = Path.Combine(directory, name.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(target)) return false;
                using (Stream expected = zip.GetEntry(name).Open())
                    if (!MatchesFile(expected, target)) return false;
            }
            return true;
        }
    }

    private static bool ResourceMatchesFile(string resource, string path)
    {
        using (var expected = Resource(resource)) return MatchesFile(expected, path);
    }

    private static bool MatchesFile(Stream expected, string path)
    {
        using (var hash = System.Security.Cryptography.SHA256.Create())
        using (var existing = File.OpenRead(path))
            return hash.ComputeHash(existing).SequenceEqual(hash.ComputeHash(expected));
    }

    internal static void SelfTest()
    {
        var home = Path.Combine(Path.GetTempPath(), "XiguangUltraInstallerTest-" + Guid.NewGuid().ToString("N"));
        string profile = Path.Combine(home, "profiles", "desktop");
        Directory.CreateDirectory(profile);
        try
        {
            var manifest = ManifestOf(home);
            File.WriteAllText(manifest, @"{""name"":""dsh-profile-desktop"",""dependencies"":{""demo"":""1"",""dsh-reasoning-effort-slider"":""2"",""xiguang-dsh-ultra-smart"":""3""},""dsh"":{""profile"":{""bundles"":[""demo"",""dsh-reasoning-effort-slider"",""xiguang-dsh-ultra-smart""]}}}");
            string patch = Path.Combine(profile, "cordis.patch.yml");
            string unrelated = "- id: demo\r\n  name: demo\r\n";
            File.WriteAllText(patch, "- insert:\r\n    - id: xiguang-ultra-smart-local\r\n      name: D:/DSH/.dsh/local-plugins/xiguang-ultra-smart/ultra-model-efforts.mjs\r\n" + unrelated);
            new InstallPlan(home).Apply();
            string result = File.ReadAllText(manifest);
            if (File.ReadAllText(patch) != unrelated || !result.Contains("\"demo\": \"1\"") || result.Contains("dsh-reasoning-effort-slider") || result.Contains("xiguang-dsh-ultra-smart"))
                throw new Exception("Migration check failed.");
            string installed = Path.Combine(profile, "node_modules", Plugin);
            if (!InstalledPayloadMatches(installed) || !File.ReadAllText(Path.Combine(installed, "index.js")).Contains("Ultra Smart"))
                throw new Exception("Payload check failed.");
            new InstallPlan(home).Apply();
            if (File.ReadAllText(manifest) != result) throw new Exception("Repeat install changed the manifest.");
            string backup = Path.Combine(home, "plugin-backups", Plugin);
            if (Directory.GetFiles(backup, "package.json", SearchOption.AllDirectories).Length != 2)
                throw new Exception("Backup check failed.");

            var freshHome = Path.Combine(home, "fresh");
            var freshManifest = ManifestOf(freshHome);
            Directory.CreateDirectory(Path.GetDirectoryName(freshManifest));
            File.WriteAllText(freshManifest, @"{""dsh"":{""profile"":{""bundles"":[""@deepseek-ai/dsh-base"",""@deepseek-ai/dsh-web-app""]}}}");
            new InstallPlan(freshHome).Apply();
            if (!File.ReadAllText(freshManifest).Contains(Plugin)
                || !InstalledPayloadMatches(Path.Combine(Path.GetDirectoryName(freshManifest), "node_modules", Plugin)))
                throw new Exception("Fresh install check failed.");
        }
        finally
        {
            // Only a directory just created by this test, with no junctions.
            if (Path.GetDirectoryName(Path.GetFullPath(home)).TrimEnd('\\') == Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\'))
                Directory.Delete(home, true);
        }
    }
}

internal static class WindowsRestartManager
{
    [StructLayout(LayoutKind.Sequential)]
    private struct UniqueProcess
    {
        public int Id;
        public FILETIME StartTime;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern uint RmStartSession(out uint handle, int flags, StringBuilder key);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern uint RmRegisterResources(uint handle, uint fileCount, string[] files, uint processCount, UniqueProcess[] processes, uint serviceCount, string[] services);
    [DllImport("rstrtmgr.dll")]
    private static extern uint RmShutdown(uint handle, uint flags, IntPtr callback);
    [DllImport("rstrtmgr.dll")]
    private static extern uint RmEndSession(uint handle);

    internal static void TryClose(Process[] processes)
    {
        uint handle;
        if (RmStartSession(out handle, 0, new StringBuilder(33)) != 0) return;
        try
        {
            var targets = new List<UniqueProcess>();
            foreach (var process in processes)
            {
                try
                {
                    long fileTime = process.StartTime.ToFileTimeUtc();
                    targets.Add(new UniqueProcess
                    {
                        Id = process.Id,
                        StartTime = new FILETIME { dwLowDateTime = unchecked((int)fileTime), dwHighDateTime = (int)(fileTime >> 32) },
                    });
                }
                catch (InvalidOperationException) { }
            }
            if (targets.Count > 0 && RmRegisterResources(handle, 0, null, (uint)targets.Count, targets.ToArray(), 0, null) == 0)
                RmShutdown(handle, 0, IntPtr.Zero);
        }
        finally { RmEndSession(handle); }
    }
}
