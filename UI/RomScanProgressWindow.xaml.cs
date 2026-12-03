using System;
using System.Diagnostics;
using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using QuickPlayCSharp.Core;

namespace QuickPlayCSharp.UI
{
    public partial class RomScanProgressWindow : Window
    {
        private readonly Stopwatch _elapsed = Stopwatch.StartNew();
        private readonly DispatcherTimer _timer;
        public bool CancelRequested { get; private set; }
        private bool _completed;
        public event EventHandler? CancelRequestedChanged;
        public void MarkCompleted() => _completed = true;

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
            CancelRequested = true;
            CancelRequestedChanged?.Invoke(this, EventArgs.Empty);
            BtnCancel.IsEnabled = false;
            BtnCancel.Content = LocalizationManager.GetString("ScanProgress_Cancelling");
        }

        protected override void OnClosing(CancelEventArgs e)
        {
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
            base.OnClosed(e);
        }
    }
}
