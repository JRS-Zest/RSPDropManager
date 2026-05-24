using System;
using System.IO;
using System.Text;
using System.Windows;

namespace RSPDropManagerApp
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
            this.DispatcherUnhandledException += App_DispatcherUnhandledException;

            // Register code page provider so Encoding.GetEncoding("shift_jis") works on all runtimes
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            }
            catch { }

            try
            {
                base.OnStartup(e);
                var main = new MainWindow();
                main.Show();
            }
            catch (Exception ex)
            {
                WriteLog("OnStartup exception: " + ex.ToString());
                MessageBox.Show("アプリ起動中にエラーが発生しました。ログを確認してください。", "起動エラー", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
            }
        }

        private void App_DispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            WriteLog("DispatcherUnhandledException: " + e.Exception.ToString());
            e.Handled = true;
        }

        private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            WriteLog("UnhandledException: " + (e.ExceptionObject as Exception)?.ToString());
        }

        private void WriteLog(string text)
        {
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RSPDropManagerApp");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "error.log");
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\t" + text + Environment.NewLine);
            }
            catch
            {
                // suppress any logging errors
            }
        }
    }
}
