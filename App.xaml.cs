using System.Configuration;
using System.Data;
using System.IO;
using System.Threading;
using System.Windows;
using QuickPlayCSharp.Core;

namespace QuickPlayCSharp
{
    public partial class App : Application
    {
        private static Mutex? _mutex;
        private static EventWaitHandle? _showExistingEvent;
        private static Thread? _showExistingThread;

        private const string MutexName =
            @"Global\GamePowerCenter_SingleInstance_UniqueKey";

        private const string ShowExistingEventName =
            @"Global\GamePowerCenter_ShowExistingWindow";

        protected override void OnStartup(StartupEventArgs e)
        {
            // ============================================================
            // 單一實例：
            // 第一個 GPC 取得 Mutex；後續啟動只通知第一個 GPC 並立即結束。
            // ============================================================
            _mutex = new Mutex(true, MutexName, out bool createdNew);

            if (!createdNew)
            {
                try
                {
                    using var showEvent =
                        EventWaitHandle.OpenExisting(ShowExistingEventName);
                    showEvent.Set();
                }
                catch
                {
                    // 第一個 GPC 可能仍在啟動或正在關閉。
                }

                Shutdown();
                return;
            }

            // 先決定唯一使用者資料目錄，再載入語系與其他設定。
            try
            {
                AppDataPathManager.Initialize();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "GamePowerCenter - 資料目錄初始化失敗",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            // 語系必須先初始化，確保啟動階段的錯誤訊息也使用使用者選定語言。
            LocalizationManager.Initialize();

            // 啟動時先確認 GPC 必要資料夾存在，避免後續功能因目錄不存在而失敗。
            // 所有目錄統一使用小寫名稱；只建立缺少的目錄，不清除既有內容。
            try
            {
                Directory.CreateDirectory(AppDataPathManager.IconsDirectory);
                Directory.CreateDirectory(AppDataPathManager.BackupDirectory);
                Directory.CreateDirectory(AppDataPathManager.ExportsDirectory);
                Directory.CreateDirectory(AppDataPathManager.LogsDirectory);
                Directory.CreateDirectory(AppDataPathManager.ScreenshotsDirectory);
                Directory.CreateDirectory(AppDataPathManager.TempDirectory);
                Directory.CreateDirectory(AppDataPathManager.TranslationsDirectory);
                Directory.CreateDirectory(PlatformDatabaseManager.PlatformsDirectory);
                PlatformDatabaseManager.MigrateLegacyMameDatabase();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    string.Format(LocalizationManager.GetString("AppStartupFolderFailureBody"), ex.Message),
                    LocalizationManager.GetString("AppStartupFolderFailureTitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown();
                return;
            }

            base.OnStartup(e);

            // ============================================================
            // 重要：
            // 不在這裡手動 new MainWindow。
            //
            // App.xaml 的 StartupUri 會照原本 WPF 啟動流程建立並顯示
            // MainWindow。原本 MainWindow 的初始化/Loading 流程依賴
            // 正常的 Window 啟動生命週期，不能只 new 而不讓 StartupUri
            // 建立視窗。
            // ============================================================

            try
            {
                _showExistingEvent = new EventWaitHandle(
                    false,
                    EventResetMode.AutoReset,
                    ShowExistingEventName);
            }
            catch
            {
                _showExistingEvent = null;
            }

            if (_showExistingEvent != null)
            {
                _showExistingThread = new Thread(() =>
                {
                    try
                    {
                        while (_showExistingEvent != null &&
                               _showExistingEvent.WaitOne())
                        {
                            Dispatcher.BeginInvoke(new Action(() =>
                            {
                                try
                                {
                                    var main = MainWindow;

                                    if (main == null)
                                        return;

                                    if (main.WindowState == WindowState.Minimized)
                                        main.WindowState = WindowState.Normal;

                                    main.Show();
                                    main.Activate();

                                    // WPF 有時候單純 Activate 不一定能立即回前景。
                                    main.Topmost = true;
                                    main.Topmost = false;
                                    main.Focus();
                                }
                                catch
                                {
                                    // 視窗正在關閉時忽略即可。
                                }
                            }));
                        }
                    }
                    catch (ObjectDisposedException)
                    {
                        // 程式結束時正常發生。
                    }
                    catch
                    {
                        // 不讓通知執行緒影響主程式。
                    }
                })
                {
                    IsBackground = true,
                    Name = "GamePowerCenter_ShowExistingWindow"
                };

                _showExistingThread.Start();
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_showExistingEvent != null)
            {
                try
                {
                    _showExistingEvent.Set();
                }
                catch
                {
                }

                try
                {
                    _showExistingEvent.Dispose();
                }
                catch
                {
                }

                _showExistingEvent = null;
            }

            if (_mutex != null)
            {
                try
                {
                    _mutex.ReleaseMutex();
                }
                catch
                {
                }

                _mutex.Dispose();
                _mutex = null;
            }

            base.OnExit(e);
        }
    }
}
