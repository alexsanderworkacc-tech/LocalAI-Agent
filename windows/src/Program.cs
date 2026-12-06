using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace LocalAI
{
    static class Program
    {
        private static Mutex _singleMutex;

        private static void LogError(string where, Exception ex)
        {
            try
            {
                string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log");
                File.AppendAllText(logPath, string.Format("[{0}] {1}: {2}\r\n", DateTime.Now, where, ex));
            }
            catch { }
        }

        [STAThread]
        static void Main(string[] args)
        {
            bool migrateOnly = args.Length == 1 && args[0] == "--encrypt-existing-data";
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                LogError("UnhandledException", e.ExceptionObject as Exception);
            };

            DesktopTools.EnsureDpiAware();

            bool createdNew;
            _singleMutex = new Mutex(true, "LocalAI_NativeWPF_SingleInstance", out createdNew);
            if (!createdNew)
            {
                if (migrateOnly) Environment.ExitCode = 2;
                return;
            }

            Paths.EnsureInitialized();
            try { LocalSecurity.ProtectLegacyFiles(); }
            catch (Exception ex)
            {
                LogError("ProtectLegacyFiles", ex);
                if (migrateOnly) { Environment.ExitCode = 1; return; }
                MessageBox.Show("Не удалось зашифровать или открыть часть локальных данных. Проверьте crash.log.",
                    "Хранилище LocalAI", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            if (migrateOnly) return;

            var app = new Application();
            app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
            {
                LogError("DispatcherUnhandledException", e.Exception);
                e.Handled = true;
            };

            try
            {
                var win = new MainWindow();
                app.Run(win);
            }
            finally
            {
                if (_singleMutex != null && createdNew)
                {
                    try { _singleMutex.ReleaseMutex(); } catch { }
                }
            }
        }
    }
}
