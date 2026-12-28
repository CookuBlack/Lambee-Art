using System;
using System.Linq;
using System.Windows;

namespace LambeeArt.Uninstaller
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            bool silent = e.Args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase) ||
                                          a.Equals("/S", StringComparison.OrdinalIgnoreCase));
            bool deleteData = e.Args.Any(a => a.Equals("--delete-data", StringComparison.OrdinalIgnoreCase));

            if (silent)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                int code = 0;
                try
                {
                    code = UninstallEngine.RunSilent(deleteData);
                }
                catch (Exception ex)
                {
                    UninstallLog.Write("静默卸载失败", ex);
                    code = 1;
                }
                Shutdown(code);
                return;
            }

            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }
    }
}