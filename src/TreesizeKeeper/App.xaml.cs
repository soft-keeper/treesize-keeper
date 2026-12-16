using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using TreesizeKeeper.Services;

namespace TreesizeKeeper
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                TryLog(args.ExceptionObject as Exception);
            };
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            TryLog(e.Exception);
            MessageBox.Show(
                "程序遇到意外错误，但已阻止其导致崩溃。\n\n" + e.Exception.Message +
                "\n\n详细信息已写入日志：\n" + SettingsService.LogFilePath,
                "TreesizeKeeper", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        }

        private static void TryLog(Exception ex)
        {
            if (ex == null) return;
            try
            {
                Directory.CreateDirectory(SettingsService.DataDirectory);
                File.AppendAllText(SettingsService.LogFilePath,
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + ex + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch
            {
                // Logging must never take the app down.
            }
        }
    }
}
