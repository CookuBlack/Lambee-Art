// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-D7CA-BB18-6C0B  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace LambeeArt.Setup
{
    public sealed class InstallProgressInfo
    {
        public double Percent { get; set; }
        public string Stage { get; set; }
        public string Detail { get; set; }
        public string CountText { get; set; }
        public long TotalBytes { get; set; }
    }

    public sealed class InstallResult
    {
        public string InstallDirectory { get; set; }
        public int FileCount { get; set; }
        public long InstalledBytes { get; set; }
    }

    public static class InstallEngine
    {
        public const string AppExeName = "LambeeArt.exe";
        public const string UninstallerName = "uninstall.exe";
        public const string AppFolderName = "Lambee Art";
        private const string PayloadResourceName = "LambeeArt.payload.zip";
        private const string UninstallRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LambeeArt";
        private const string AppRegistryKey = @"Software\LambeeArt";
        private static HashSet<string> _payloadTopLevelNames;

        public static string Version
        {
            get
            {
                var v = typeof(InstallEngine).Assembly.GetName().Version;
                return v == null ? "1.0.0" : v.Major + "." + v.Minor + "." + v.Build;
            }
        }

        public static string GetDefaultInstallDirectory()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "Lambee Art");
        }

        public static string NormalizeDirectoryPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            var cleaned = path.Trim().Trim('"');
            if (cleaned.Length == 0) return string.Empty;
            var full = Path.GetFullPath(cleaned);
            var root = Path.GetPathRoot(full);
            if (!string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full;
        }

        public static bool IsSubPath(string path, string parentDirectory)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(parentDirectory)) return false;
            try
            {
                var p = NormalizeDirectoryPath(path);
                var root = NormalizeDirectoryPath(parentDirectory);
                if (string.Equals(p, root, StringComparison.OrdinalIgnoreCase)) return true;
                return p.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static bool IsDirectoryEmpty(string directory)
        {
            try
            {
                if (!Directory.Exists(directory)) return true;
                using (var enumerator = Directory.EnumerateFileSystemEntries(directory).GetEnumerator())
                {
                    return !enumerator.MoveNext();
                }
            }
            catch
            {
                // 无法读取目录时按非空处理，避免把文件混进不可预期的位置
                return false;
            }
        }

        private static HashSet<string> GetPayloadTopLevelNames()
        {
            if (_payloadTopLevelNames != null) return _payloadTopLevelNames;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResourceName))
                {
                    if (stream != null)
                    {
                        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, false))
                        {
                            foreach (var entry in archive.Entries)
                            {
                                var fullName = entry.FullName.Replace('\\', '/').TrimStart('/');
                                if (fullName.Length == 0) continue;
                                int slash = fullName.IndexOf('/');
                                names.Add(slash < 0 ? fullName : fullName.Substring(0, slash));
                            }
                        }
                    }
                }
            }
            catch
            {
                // 读取失败时保持空集合，后续会按“非专属目录”保守处理
            }
            _payloadTopLevelNames = names;
            return names;
        }

        public static bool IsRegisteredInstallDirectory(string directory)
        {
            try
            {
                var normalized = NormalizeDirectoryPath(directory);
                using (var key = Registry.CurrentUser.OpenSubKey(UninstallRegistryKey))
                {
                    var loc = key == null ? null : key.GetValue("InstallLocation") as string;
                    if (string.IsNullOrWhiteSpace(loc)) return false;
                    return string.Equals(NormalizeDirectoryPath(loc), normalized, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>判断目录是否为只包含 Lambee Art 自身文件（以及 WorkData）的专属安装目录。</summary>
        public static bool IsDedicatedInstallDirectory(string directory)
        {
            string dir;
            try { dir = NormalizeDirectoryPath(directory); }
            catch { return false; }
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            if (!File.Exists(Path.Combine(dir, AppExeName))) return false;

            var allowed = GetPayloadTopLevelNames();
            if (allowed.Count == 0) return false;

            try
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
                {
                    var name = Path.GetFileName(entry);
                    if (string.IsNullOrEmpty(name)) continue;
                    if (string.Equals(name, "WorkData", StringComparison.OrdinalIgnoreCase)) continue;
                    if (allowed.Contains(name)) continue;
                    return false;
                }
            }
            catch
            {
                return false;
            }
            return true;
        }

        /// <summary>是否为可安全覆盖升级的已有安装（专属目录，且已登记或位于默认安装位置）。</summary>
        public static bool IsExistingInstallDirectory(string directory)
        {
            if (!IsDedicatedInstallDirectory(directory)) return false;
            if (IsRegisteredInstallDirectory(directory)) return true;
            try
            {
                return string.Equals(
                    NormalizeDirectoryPath(directory),
                    NormalizeDirectoryPath(GetDefaultInstallDirectory()),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static string PickInstallSubdirectory(string parent)
        {
            int index = 1;
            while (true)
            {
                var name = index == 1 ? AppFolderName : AppFolderName + " " + index;
                var candidate = Path.Combine(parent, name);
                if (!Directory.Exists(candidate) || IsDirectoryEmpty(candidate) || IsExistingInstallDirectory(candidate))
                    return candidate;
                index++;
            }
        }

        /// <summary>
        /// 用户在界面中选择文件夹后的路径解析：
        /// 空目录直接使用；根目录或非空目录则在其下自动创建 "Lambee Art" 子目录；
        /// 已登记的专属安装目录（或默认安装目录）保持原路径用于覆盖升级。
        /// </summary>
        public static string ResolveSelectedDirectory(string selected, out bool adjusted)
        {
            adjusted = false;
            var full = NormalizeDirectoryPath(selected);
            if (full.Length == 0) return full;

            var root = Path.GetPathRoot(full);
            bool isRoot = string.Equals(full, root, StringComparison.OrdinalIgnoreCase);

            if (!isRoot && IsExistingInstallDirectory(full)) return full;

            if (isRoot || !IsDirectoryEmpty(full))
            {
                adjusted = true;
                return PickInstallSubdirectory(full);
            }

            return full;
        }

        public static bool ValidateTargetDirectory(string input, out string normalized, out string error)
        {
            normalized = string.Empty;
            error = null;
            if (string.IsNullOrWhiteSpace(input))
            {
                error = "请选择安装位置。";
                return false;
            }

            try
            {
                normalized = NormalizeDirectoryPath(input);
            }
            catch
            {
                error = "安装路径格式不正确，请重新选择。";
                return false;
            }

            if (string.IsNullOrEmpty(normalized))
            {
                error = "请选择安装位置。";
                return false;
            }

            var root = Path.GetPathRoot(normalized);
            if (string.Equals(normalized, root, StringComparison.OrdinalIgnoreCase))
            {
                error = "请不要直接安装到磁盘根目录，请选择其下的子文件夹。";
                return false;
            }

            var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrEmpty(windowsDir) &&
                (string.Equals(normalized, windowsDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
                 IsSubPath(normalized, windowsDir)))
            {
                error = "不能安装到 Windows 系统目录，请选择其他位置。";
                return false;
            }

            if (File.Exists(normalized))
            {
                error = "该路径是一个已存在的文件，请选择文件夹作为安装位置。";
                return false;
            }

            try
            {
                Directory.CreateDirectory(normalized);
                var probe = Path.Combine(normalized, ".lambee-setup-write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "test");
                File.Delete(probe);
            }
            catch (UnauthorizedAccessException)
            {
                error = "当前用户没有写入该文件夹的权限，请选择其他位置（推荐使用默认安装位置）。";
                return false;
            }
            catch (Exception ex)
            {
                error = "无法使用该安装位置：" + ex.Message;
                return false;
            }

            return true;
        }

        public static bool TryGetExistingInstall(out string installDirectory, out string version)
        {
            installDirectory = null;
            version = null;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(UninstallRegistryKey))
                {
                    var loc = key == null ? null : key.GetValue("InstallLocation") as string;
                    if (!string.IsNullOrWhiteSpace(loc) && IsExistingInstallDirectory(loc))
                    {
                        installDirectory = NormalizeDirectoryPath(loc);
                        version = key.GetValue("DisplayVersion") as string;
                        return true;
                    }
                }
            }
            catch
            {
                // 注册表不可读时回退到默认安装位置判断
            }

            try
            {
                var fallback = GetDefaultInstallDirectory();
                if (IsExistingInstallDirectory(fallback))
                {
                    installDirectory = fallback;
                    return true;
                }
            }
            catch
            {
            }
            return false;
        }

        public static bool IsAppRunningFrom(string installDirectory)
        {
            string dir;
            try { dir = NormalizeDirectoryPath(installDirectory); }
            catch { return false; }

            foreach (var process in Process.GetProcessesByName("LambeeArt"))
            {
                try
                {
                    var path = process.MainModule == null ? null : process.MainModule.FileName;
                    if (!string.IsNullOrEmpty(path) && IsSubPath(path, dir)) return true;
                }
                catch
                {
                    // 无法读取模块路径时跳过
                }
                finally
                {
                    process.Dispose();
                }
            }
            return false;
        }

        public static bool TryCloseRunningApps(string installDirectory, out string error)
        {
            error = null;
            string dir;
            try { dir = NormalizeDirectoryPath(installDirectory); }
            catch { return true; }

            var targets = new List<Process>();
            foreach (var process in Process.GetProcessesByName("LambeeArt"))
            {
                bool match = false;
                try
                {
                    var path = process.MainModule == null ? null : process.MainModule.FileName;
                    match = !string.IsNullOrEmpty(path) && IsSubPath(path, dir);
                }
                catch
                {
                }

                if (match) targets.Add(process);
                else process.Dispose();
            }

            foreach (var process in targets)
            {
                try { process.CloseMainWindow(); } catch { }
            }

            foreach (var process in targets)
            {
                try
                {
                    if (!process.HasExited) process.WaitForExit(1200);
                    if (!process.HasExited) process.Kill();
                    process.WaitForExit(2500);
                }
                catch
                {
                }
            }

            foreach (var process in targets)
            {
                bool alive = false;
                try { alive = !process.HasExited; } catch { }
                process.Dispose();
                if (alive)
                {
                    error = "无法关闭正在运行的 Lambee Art，请手动退出程序后重试。";
                    return false;
                }
            }
            return true;
        }

        public static InstallResult Install(string installDirectory, IProgress<InstallProgressInfo> progress)
        {
            var dir = NormalizeDirectoryPath(installDirectory);
            Directory.CreateDirectory(dir);

            // 每次安装/升级都重建 plugins 目录，避免旧版本插件文件残留
            var pluginsDir = Path.Combine(dir, "plugins");
            try
            {
                if (Directory.Exists(pluginsDir)) Directory.Delete(pluginsDir, true);
            }
            catch (Exception ex)
            {
                throw new IOException("无法替换旧的插件文件，请确认 Lambee Art 已关闭后重试。", ex);
            }

            var oldUninstaller = Path.Combine(dir, UninstallerName);
            try
            {
                if (File.Exists(oldUninstaller)) File.Delete(oldUninstaller);
            }
            catch (Exception ex)
            {
                throw new IOException("无法更新卸载程序，请确认 Lambee Art 已关闭后重试。", ex);
            }

            var assembly = Assembly.GetExecutingAssembly();
            using (var stream = assembly.GetManifestResourceStream(PayloadResourceName))
            {
                if (stream == null)
                    throw new InvalidOperationException("安装包数据缺失，请重新下载完整的安装程序。");

                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, false))
                {
                    var entries = new List<ZipArchiveEntry>();
                    foreach (var entry in archive.Entries)
                    {
                        if (!string.IsNullOrEmpty(entry.Name)) entries.Add(entry);
                    }
                    if (entries.Count == 0)
                        throw new InvalidOperationException("安装包内容为空，请重新下载安装程序。");

                    long totalBytes = 0;
                    foreach (var entry in entries)
                    {
                        try { totalBytes += entry.Length; } catch { }
                    }

                    try
                    {
                        var driveRoot = Path.GetPathRoot(dir);
                        if (!string.IsNullOrEmpty(driveRoot))
                        {
                            var drive = new DriveInfo(driveRoot);
                            if (drive.IsReady && drive.AvailableFreeSpace < totalBytes + 32L * 1024 * 1024)
                                throw new IOException("磁盘空间不足，请至少保留 " +
                                    ((totalBytes + 32L * 1024 * 1024) / 1048576.0).ToString("0") + " MB 可用空间后重试。");
                        }
                    }
                    catch (IOException)
                    {
                        throw;
                    }
                    catch
                    {
                        // 无法读取磁盘信息时不阻断安装
                    }

                    progress?.Report(new InstallProgressInfo
                    {
                        Percent = 0,
                        Stage = "正在准备安装文件",
                        Detail = "正在初始化安装",
                        CountText = "0 / " + entries.Count + " 个文件",
                        TotalBytes = totalBytes
                    });

                    int doneCount = 0;
                    long doneBytes = 0;
                    double lastReported = -10;
                    var stopwatch = Stopwatch.StartNew();

                    foreach (var entry in entries)
                    {
                        var relative = entry.FullName
                            .Replace('/', Path.DirectorySeparatorChar)
                            .Replace('\\', Path.DirectorySeparatorChar);
                        string destination;
                        try
                        {
                            destination = Path.GetFullPath(Path.Combine(dir, relative));
                        }
                        catch
                        {
                            throw new InvalidOperationException("安装包包含无效路径：" + entry.FullName);
                        }

                        if (!IsSubPath(destination, dir) ||
                            string.Equals(destination, dir, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidOperationException("安装包包含非法路径：" + entry.FullName);
                        }

                        var parent = Path.GetDirectoryName(destination);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                        try
                        {
                            entry.ExtractToFile(destination, true);
                        }
                        catch (UnauthorizedAccessException ex)
                        {
                            throw new IOException("没有权限写入文件 " + entry.Name + "，请选择有写入权限的安装位置。", ex);
                        }
                        catch (IOException ex)
                        {
                            throw new IOException("无法写入文件 " + entry.Name + "，请确认 Lambee Art 已关闭且磁盘可写。", ex);
                        }

                        long length = 0;
                        try { length = entry.Length; } catch { }
                        doneCount++;
                        doneBytes += length;

                        double percent = totalBytes > 0
                            ? Math.Min(99.4, doneBytes * 100.0 / totalBytes)
                            : doneCount * 99.4 / entries.Count;

                        if (progress != null &&
                            (percent - lastReported >= 0.7 || doneCount == entries.Count || stopwatch.ElapsedMilliseconds >= 80))
                        {
                            lastReported = percent;
                            stopwatch.Restart();
                            bool isPlugin = entry.FullName.StartsWith("plugins/", StringComparison.OrdinalIgnoreCase) ||
                                            entry.FullName.StartsWith("plugins\\", StringComparison.OrdinalIgnoreCase);
                            string stage = doneCount == entries.Count
                                ? "正在检查安装文件"
                                : isPlugin ? "正在部署创作工具插件" : "正在安装核心组件";
                            string detail = string.Equals(entry.Name, UninstallerName, StringComparison.OrdinalIgnoreCase)
                                ? "正在写入卸载程序"
                                : entry.Name;
                            progress.Report(new InstallProgressInfo
                            {
                                Percent = percent,
                                Stage = stage,
                                Detail = detail,
                                CountText = doneCount + " / " + entries.Count + " 个文件",
                                TotalBytes = totalBytes
                            });
                        }
                    }

                    var exePath = Path.Combine(dir, AppExeName);
                    var uninstallPath = Path.Combine(dir, UninstallerName);
                    if (!File.Exists(exePath))
                        throw new InvalidOperationException("安装包缺少主程序 " + AppExeName + "，请重新下载安装程序。");
                    if (!File.Exists(uninstallPath))
                        throw new InvalidOperationException("安装包缺少卸载程序，请重新下载安装程序。");

                    progress?.Report(new InstallProgressInfo
                    {
                        Percent = 100,
                        Stage = "安装文件已准备完成",
                        Detail = "全部文件已写入",
                        CountText = doneCount + " / " + entries.Count + " 个文件",
                        TotalBytes = totalBytes
                    });

                    return new InstallResult
                    {
                        InstallDirectory = dir,
                        FileCount = doneCount,
                        InstalledBytes = totalBytes
                    };
                }
            }
        }

        public static void CreateDesktopShortcut(string installDirectory)
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            CreateShortcut(Path.Combine(desktop, "Lambee Art.lnk"), installDirectory,
                "Lambee Art · 羊仔本地 AI 创作台");
        }

        public static void CreateStartMenuShortcut(string installDirectory)
        {
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            CreateShortcut(Path.Combine(programs, "Lambee Art.lnk"), installDirectory,
                "Lambee Art · 羊仔本地 AI 创作台");
        }

        private static void CreateShortcut(string shortcutPath, string installDirectory, string description)
        {
            var target = Path.Combine(installDirectory, AppExeName);
            if (!File.Exists(target)) throw new FileNotFoundException("找不到主程序，无法创建快捷方式。", target);

            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new InvalidOperationException("系统不支持创建快捷方式。");

            object shell = Activator.CreateInstance(shellType);
            if (shell == null) throw new InvalidOperationException("无法创建快捷方式。");
            object shortcut = null;
            try
            {
                shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null,
                    shell, new object[] { shortcutPath });
                if (shortcut == null) throw new InvalidOperationException("无法创建快捷方式。");

                var shortcutType = shortcut.GetType();
                Action<string, object> set = (name, value) =>
                    shortcutType.InvokeMember(name, BindingFlags.SetProperty, null, shortcut, new[] { value });
                set("TargetPath", target);
                set("WorkingDirectory", installDirectory);
                set("Description", description);
                set("IconLocation", target + ",0");
                shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                if (shortcut != null)
                {
                    try { Marshal.FinalReleaseComObject(shortcut); } catch { }
                }
                try { Marshal.FinalReleaseComObject(shell); } catch { }
            }
        }

        public static void WriteUninstallRegistry(string installDirectory, string version, long installedBytes)
        {
            var dir = NormalizeDirectoryPath(installDirectory);
            var exe = Path.Combine(dir, AppExeName);
            var uninstaller = Path.Combine(dir, UninstallerName);

            using (var key = Registry.CurrentUser.CreateSubKey(UninstallRegistryKey))
            {
                if (key == null) throw new InvalidOperationException("无法写入系统卸载信息。");
                key.SetValue("DisplayName", "Lambee Art");
                key.SetValue("DisplayVersion", version ?? Version);
                key.SetValue("Publisher", "Lambee Art");
                key.SetValue("Comments", "Lambee Art · 羊仔本地 AI 创作台");
                key.SetValue("DisplayIcon", exe + ",0");
                key.SetValue("InstallLocation", dir);
                key.SetValue("UninstallString", "\"" + uninstaller + "\"");
                key.SetValue("QuietUninstallString", "\"" + uninstaller + "\" --silent");
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                long kb = installedBytes / 1024;
                int sizeKb = kb > int.MaxValue ? int.MaxValue : (int)Math.Max(1, kb);
                key.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
            }

            using (var key = Registry.CurrentUser.CreateSubKey(AppRegistryKey))
            {
                if (key != null)
                {
                    key.SetValue("InstallPath", dir);
                    key.SetValue("Version", version ?? Version);
                }
            }
        }

        public static int RunSilent(SetupOptions options)
        {
            try
            {
                var input = string.IsNullOrWhiteSpace(options.Directory)
                    ? GetDefaultInstallDirectory()
                    : options.Directory;

                if (!ValidateTargetDirectory(input, out var dir, out var error))
                {
                    InstallLog.Write("静默安装校验失败：" + error, null);
                    return 1;
                }

                if (IsAppRunningFrom(dir) && !TryCloseRunningApps(dir, out var closeError))
                {
                    InstallLog.Write("静默安装前关闭程序失败：" + closeError, null);
                    return 1;
                }

                var result = Install(dir, null);

                if (!options.NoShortcuts)
                {
                    try { CreateDesktopShortcut(dir); }
                    catch (Exception ex) { InstallLog.Write("静默安装创建桌面快捷方式失败", ex); }
                    try { CreateStartMenuShortcut(dir); }
                    catch (Exception ex) { InstallLog.Write("静默安装创建开始菜单快捷方式失败", ex); }
                }

                if (!options.NoRegistry)
                {
                    WriteUninstallRegistry(dir, Version, result.InstalledBytes);
                }

                InstallLog.Write("静默安装完成：" + dir + "（" + result.FileCount + " 个文件）", null);
                return 0;
            }
            catch (Exception ex)
            {
                InstallLog.Write("静默安装失败", ex);
                return 1;
            }
        }
    }
}