using System.Configuration;
using System.Data;
using System.Threading;
using System.Windows;

namespace QuickPlayCSharp
{
    public partial class App : Application
    {
        private static Mutex? _mutex;

        // 🌟 務必加上 "Global\"，強制跨工作階段（Session）全域鎖定
        private const string MutexName = @"Global\GamePowerCenter_SingleInstance_UniqueKey";

        protected override void OnStartup(StartupEventArgs e)
        {
            // 嘗試建立 Mutex
            _mutex = new Mutex(true, MutexName, out bool createdNew);

            if (!createdNew)
            {
                // 已經有行程在跑了，直接彈出警告並關閉
                MessageBox.Show("Game Power Center 已經在執行中，請勿重複開啟！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                Current.Shutdown();
                return;
            }

            base.OnStartup(e);

            var main = new QuickPlayCSharp.UI.MainWindow();
            this.MainWindow = main;

            var loader = new QuickPlayCSharp.UI.LoadingWindow();
            loader.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_mutex != null)
            {
                try
                {
                    _mutex.ReleaseMutex();
                }
                catch
                {
                    // 略過未擁有的例外
                }
                _mutex.Dispose();
            }
            base.OnExit(e);
        }
    }
}