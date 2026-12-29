// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-8122-DE81-B03D  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;

namespace LambeeArt.Uninstaller
{
    public sealed class UninstallOutcome
    {
        public string InstallDirectory { get; set; }
        public bool DataDeleted { get; set; }
        public string Error { get; set; }
    }

    public static class UninstallEngine
    {
        private const string UninstallRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LambeeArt";
        private const string AppRegistryKey = @"Software\LambeeArt";

        public static string GetInstallDirectory()
        {
            var exe = Assembly.GetExecutingAssembly().Location;
            if (!string.IsNullOrEmpty(exe))
            {
                var dir = Path.GetDirectoryName(exe);
                if (!string.IsNullOrEmpty(dir)) return dir;
            }
            return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        }

        public static bool IsSubPath(string path, string parentDirectory)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(parentDirectory)) return false;
            try
            {
                var p = Path.GetFullPath(path);
                var root = Path.GetFullPath(parentDirectory).TrimEnd('\\');
                return p.Equals(root, StringComparison.OrdinalIgnoreCase) ||
                       p.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static bool IsAppRunning(string installDirectory)
        {
            string dir;
            try { dir = Path.GetFullPath(installDirectory); }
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
            try { dir = Path.GetFullPath(installDirectory); }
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

        public static UninstallOutcome Uninstall(string installDirectory, bool deleteData)
        {
            var dir = Path.GetFullPath(installDirectory);
            if (!Directory.Exists(dir))
            {
                RemoveRegistryAndShortcuts(out _, out _);
                return new UninstallOutcome { InstallDirectory = dir, DataDeleted = deleteData };
            }

            string currentExe = null;
            try { currentExe = Process.GetCurrentProcess().MainModule.FileName; } catch { }
            var workData = Path.Combine(dir, "WorkData");

            RemoveRegistryAndShortcuts(out _, out _);

            var errors = new List<string>();
            foreach (var entry in Directory.GetFileSystemEntries(dir))
            {
                var name = Path.GetFileName(entry);
                if (string.IsNullOrEmpty(name)) continue;

                // 卸载程序自身正在运行，退出后由清理命令删除
                if (string.Equals(name, "uninstall.exe", StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(currentExe) &&
                     string.Equals(Path.GetFullPath(entry), Path.GetFullPath(currentExe), StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (!deleteData && string.Equals(name, "WorkData", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    if (Directory.Exists(entry)) Directory.Delete(entry, true);
                    else
                    {
                        var attrs = File.GetAttributes(entry);
                        if ((attrs & FileAttributes.ReadOnly) != 0)
                            File.SetAttributes(entry, attrs & ~FileAttributes.ReadOnly);
                        File.Delete(entry);
                    }
                }
                catch (Exception ex)
                {
                    errors.Add(name + "：" + ex.Message);
                    UninstallLog.Write("删除失败：" + entry, ex);
                }
            }

            bool dataDeleted = deleteData && !Directory.Exists(workData);
            if (deleteData && !dataDeleted)
            {
                // 仍残留 WorkData 时由延迟清理命令兜底
                try
                {
                    if (Directory.Exists(workData)) Directory.Delete(workData, true);
                    dataDeleted = !Directory.Exists(workData);
                }
                catch (Exception ex)
                {
                    UninstallLog.Write("删除 WorkData 失败", ex);
                }
            }

            if (errors.Count > 0)
            {
                throw new InvalidOperationException("部分文件无法删除，请关闭占用这些文件的程序后重试：\n" +
                                                    string.Join("\n", errors));
            }

            return new UninstallOutcome
            {
                InstallDirectory = dir,
                DataDeleted = dataDeleted
            };
        }

        private static void RemoveRegistryAndShortcuts(out bool registryOk, out bool shortcutsOk)
        {
            registryOk = true;
            shortcutsOk = true;
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallRegistryKey, false); }
            catch (Exception ex) { registryOk = false; UninstallLog.Write("删除卸载登记失败", ex); }
            try { Registry.CurrentUser.DeleteSubKeyTree(AppRegistryKey, false); }
            catch (Exception ex) { registryOk = false; UninstallLog.Write("删除应用登记失败", ex); }

            try
            {
                var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var lnk = Path.Combine(desktop, "Lambee Art.lnk");
                if (File.Exists(lnk)) File.Delete(lnk);
            }
            catch (Exception ex) { shortcutsOk = false; UninstallLog.Write("删除桌面快捷方式失败", ex); }

            try
            {
                var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                var lnk = Path.Combine(programs, "Lambee Art.lnk");
                if (File.Exists(lnk)) File.Delete(lnk);
            }
            catch (Exception ex) { shortcutsOk = false; UninstallLog.Write("删除开始菜单快捷方式失败", ex); }
        }

        public static void ScheduleSelfCleanup(string installDirectory, bool deleteData)
        {
            try
            {
                var dir = Path.GetFullPath(installDirectory);
                string exe = null;
                try { exe = Process.GetCurrentProcess().MainModule.FileName; } catch { }

                // 安全校验：只允许清理卸载程序所在的安装目录
                if (string.IsNullOrEmpty(exe) || !IsSubPath(exe, dir)) return;
                var root = Path.GetPathRoot(dir);
                if (string.Equals(dir.TrimEnd('\\'), root == null ? null : root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return;

                var commands = new List<string>();
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                {
                    commands.Add("del /f /q \"" + exe + "\" >nul 2>nul");
                }
                if (deleteData)
                {
                    commands.Add("rd /s /q \"" + dir + "\" >nul 2>nul");
                }
                else
                {
                    commands.Add("rd \"" + dir + "\" >nul 2>nul");
                }

                var args = "/c timeout /t 1 /nobreak >nul & " + string.Join(" & ", commands);
                Process.Start(new ProcessStartInfo("cmd.exe", args)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
            }
            catch (Exception ex)
            {
                UninstallLog.Write("安排残留文件清理失败", ex);
            }
        }

        public static int RunSilent(bool deleteData)
        {
            try
            {
                var dir = GetInstallDirectory();
                if (IsAppRunning(dir) && !TryCloseRunningApps(dir, out var closeError))
                {
                    UninstallLog.Write("静默卸载前关闭程序失败：" + closeError, null);
                    return 1;
                }

                var outcome = Uninstall(dir, deleteData);
                UninstallLog.Write("静默卸载完成：" + dir + "（" + (deleteData ? "删除数据" : "保留数据") + "）", null);
                ScheduleSelfCleanup(dir, deleteData);
                return 0;
            }
            catch (Exception ex)
            {
                UninstallLog.Write("静默卸载失败", ex);
                return 1;
            }
        }
    }
}