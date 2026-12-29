// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-036C-DE77-29C4  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System;
using System.Linq;
using System.Windows;

namespace LambeeArt.Setup
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            var options = SetupOptions.Parse(e.Args);
            if (options.Silent)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                int exitCode = 0;
                try
                {
                    exitCode = InstallEngine.RunSilent(options);
                }
                catch (Exception ex)
                {
                    InstallLog.Write("静默安装失败", ex);
                    exitCode = 1;
                }
                Shutdown(exitCode);
                return;
            }

            var window = new MainWindow(options);
            MainWindow = window;
            window.Show();
        }
    }

    public sealed class SetupOptions
    {
        public bool Silent;
        public string Directory;
        public bool NoShortcuts;
        public bool NoLaunch;
        public bool NoRegistry;

        public static SetupOptions Parse(string[] args)
        {
            var o = new SetupOptions();
            for (int i = 0; i < args.Length; i++)
            {
                var a = args[i] ?? string.Empty;
                if (a.Equals("--silent", StringComparison.OrdinalIgnoreCase) || a.Equals("/S", StringComparison.OrdinalIgnoreCase))
                {
                    o.Silent = true;
                }
                else if (a.Equals("--no-shortcuts", StringComparison.OrdinalIgnoreCase))
                {
                    o.NoShortcuts = true;
                }
                else if (a.Equals("--no-launch", StringComparison.OrdinalIgnoreCase))
                {
                    o.NoLaunch = true;
                }
                else if (a.Equals("--no-registry", StringComparison.OrdinalIgnoreCase))
                {
                    o.NoRegistry = true;
                }
                else if (a.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase))
                {
                    o.Directory = a.Substring("--dir=".Length).Trim('"');
                }
                else if (a.Equals("--dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    o.Directory = args[++i];
                }
                else if ((a.StartsWith("/D=", StringComparison.OrdinalIgnoreCase)) && a.Length > 3)
                {
                    o.Directory = a.Substring(3).Trim('"');
                }
            }
            return o;
        }
    }
}