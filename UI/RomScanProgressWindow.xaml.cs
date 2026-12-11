using System;
using System.Diagnostics;
using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using System.Threading.Tasks;
using QuickPlayCSharp.Core;

namespace QuickPlayCSharp.UI
{
    public partial class RomScanProgressWindow : Window
    {
        private readonly Stopwatch _elapsed = Stopwatch.StartNew();
        private readonly DispatcherTimer _timer;
        public bool CancelRequested { get; private set; }
        public bool StopAfterCurrentRequested { get; private set; }
        private bool _batchMode;
        private bool _completed;
        private readonly TaskCompletionSource<bool> _closedCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public event EventHandler? CancelRequestedChanged;
        public void SetBusy()
        {
            Dispatcher.Invoke(() =>
            {
                BtnCancel.IsEnabled = false;
                BtnCancel.Content = LocalizationManager.GetString("ScanProgress_Busy");
            });
        }

        public void MarkCompleted() => _completed = true;

        public void MarkCompleted(string phase, string message)
        {
            Dispatcher.Invoke(() =>
            {
                _completed = true;
                TxtPhase.Text = phase;
                if (_batchMode)
                    TxtBatchPaths.Visibility = Visibility.Collapsed;
                TxtCurrent.Text = message;
                BarProgress.IsIndeterminate = false;
                BarProgress.Minimum = 0;
                BarProgress.Maximum = 100;
                BarProgress.Value = 100;
                BtnCancel.IsEnabled = true;
                BtnCancel.Content = LocalizationManager.GetString("ScanProgress_Confirm");
                BtnCancel.IsDefault = true;
            });
        }

        public void EnableBatchMode()
        {
            Dispatcher.Invoke(() =>
            {
                _batchMode = true;

                // 批次掃描完成摘要包含多行統計資訊，使用較大的視窗避免底部文字被裁切。
                // 此尺寸只套用於批次模式，不影響一般單一 ROM 掃描視窗。
                Width = 620;
                Height = 440;

                TxtBatchProgress.Visibility = Visibility.Visible;
                TxtBatchPaths.Visibility = Visibility.Visible;
                TxtBatchCounts.Visibility = Visibility.Visible;
                BtnCancel.Content = LocalizationManager.GetString("ScanProgress_BatchStopAfterCurrent");
            });
        }

        public void SetBatchProgress(int current, int total, string platform, string romPath, string chdPath)
        {
            Dispatcher.Invoke(() =>
            {
                TxtBatchProgress.Text = string.Format(LocalizationManager.GetString("ScanProgress_BatchPlatform"), current, total, platform);
                TxtBatchPaths.Text = string.Format(LocalizationManager.GetString("ScanProgress_BatchPaths"), romPath, chdPath);
                TxtCurrent.Text = string.Empty;
            });
        }

        public void SetBatchCounts(int processed, int total, int succeeded, int failed, int notStarted)
        {
            Dispatcher.Invoke(() =>
            {
                TxtBatchCounts.Text = string.Format(LocalizationManager.GetString("ScanProgress_BatchCounts"), processed, total, succeeded, failed, notStarted);
            });
        }

        public Task WaitForClosedAsync() => _closedCompletion.Task;

        public void CloseWithoutCancellation()
        {
            _completed = true;
            Dispatcher.Invoke(Close);
        }

        public RomScanProgressWindow()
        {
            InitializeComponent();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (_, _) => UpdateElapsed();
            _timer.Start();
        }

        public void SetPhase(string phase, string current = "")
        {
            Dispatcher.Invoke(() =>
            {
                TxtPhase.Text = phase ?? string.Empty;
                TxtCurrent.Text = current ?? string.Empty;
            });
        }

        public void SetCurrent(string? current) => Dispatcher.Invoke(() => TxtCurrent.Text = current ?? string.Empty);

        public void SetCounts(int processed, int good, int failed)
        {
            Dispatcher.Invoke(() =>
            {
                TxtCounts.Text = string.Format(
                    LocalizationManager.GetString("ScanProgress_Counts"), processed, good, failed);
            });
        }

        public void SetDeterminateProgress(double value)
        {
            Dispatcher.Invoke(() =>
            {
                BarProgress.IsIndeterminate = false;
                BarProgress.Minimum = 0;
                BarProgress.Maximum = 100;
                BarProgress.Value = Math.Max(0, Math.Min(100, value));
            });
        }

        public void SetIndeterminate() => Dispatcher.Invoke(() => BarProgress.IsIndeterminate = true);

        private void UpdateElapsed()
        {
            TxtElapsed.Text = string.Format(
                LocalizationManager.GetString("ScanProgress_Elapsed"), _elapsed.Elapsed.ToString(@"hh\:mm\:ss"));
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            if (_completed)
            {
                Close();
                return;
            }

            if (_batchMode)
            {
                StopAfterCurrentRequested = true;
                BtnCancel.IsEnabled = false;
                BtnCancel.Content = LocalizationManager.GetString("ScanProgress_BatchStopping");
                TxtPhase.Text = LocalizationManager.GetString("ScanProgress_BatchStopRequested");
                return;
            }

            CancelRequested = true;
            CancelRequestedChanged?.Invoke(this, EventArgs.Empty);
            BtnCancel.IsEnabled = false;
            BtnCancel.Content = LocalizationManager.GetString("ScanProgress_Cancelling");
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_completed && _batchMode)
            {
                StopAfterCurrentRequested = true;
                e.Cancel = true;
                BtnCancel.IsEnabled = false;
                BtnCancel.Content = LocalizationManager.GetString("ScanProgress_BatchStopping");
                TxtPhase.Text = LocalizationManager.GetString("ScanProgress_BatchStopRequested");
                return;
            }

            if (!_completed && !CancelRequested)
            {
                CancelRequested = true;
                CancelRequestedChanged?.Invoke(this, EventArgs.Empty);
            }
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            _timer.Stop();
            _closedCompletion.TrySetResult(true);
            base.OnClosed(e);
        }
    }
}
