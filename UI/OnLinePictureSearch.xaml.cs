using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickPlayCSharp.Core;

namespace QuickPlayCSharp.UI
{
    /// <summary>
    /// 線上圖片候選選擇視窗。
    /// 預覽與實際套用分開：PreviewRequested 只負責預覽；
    /// 按下「選擇」後以 DialogResult=true 和 SelectedCandidate 回傳候選圖。
    /// </summary>
    public partial class OnLinePictureSearch : Window
    {
        public OnlinePictureCandidate? SelectedCandidate { get; private set; }

        public bool IsRetryRequested { get; private set; }

        public IReadOnlyList<OnlinePictureCandidate> Candidates { get; }

        /// <summary>
        /// 由呼叫端提供既有的圖片預覽方式，例如 MainWindow 的 LaunchConfiguredImagePreview。
        /// 若未提供，預覽按鈕會使用 Windows 預設圖片程式開啟暫存圖片。
        /// </summary>
        public Action<OnlinePictureCandidate>? PreviewRequested { get; set; }

        public ObservableCollection<OnlinePictureCandidateSlot> Slots { get; } = new ObservableCollection<OnlinePictureCandidateSlot>();

        // 供 XAML 設計器載入使用。
        public OnLinePictureSearch()
        {
            InitializeComponent();
            Candidates = Array.Empty<OnlinePictureCandidate>();
            BuildSlots(Candidates);
            DataContext = this;
        }

        public OnLinePictureSearch(
            string gameName,
            string platform,
            string imageTypeDescription,
            string priorityLanguage,
            IEnumerable<OnlinePictureCandidate> candidates,
            Action<OnlinePictureCandidate>? previewRequested = null,
            string errorMessage = "",
            bool gamePageFound = false,
            string gamePageUrl = "")
            : this()
        {
            var candidateList = (candidates ?? Enumerable.Empty<OnlinePictureCandidate>())
                .Where(c => c != null && !string.IsNullOrWhiteSpace(c.ImagePath) && File.Exists(c.ImagePath))
                .Take(6)
                .ToList();

            Candidates = candidateList.AsReadOnly();
            PreviewRequested = previewRequested;

            TxtGame.Text = LocalizationManager.GetString("OnlineSearchGame") + (gameName ?? string.Empty);
            TxtPlatform.Text = LocalizationManager.GetString("OnlineSearchPlatform") + (platform ?? string.Empty);
            TxtImageType.Text = LocalizationManager.GetString("OnlineSearchImageType") + (imageTypeDescription ?? string.Empty);
            TxtPriorityLanguage.Text = LocalizationManager.GetString("OnlineSearchPriorityLanguage") + (string.IsNullOrWhiteSpace(priorityLanguage) ? LocalizationManager.GetString("OnlineSearchNotSpecified") : priorityLanguage);
            TxtFoundCount.Text = string.Format(
                LocalizationManager.GetString("OnlineSearchFoundCount"),
                candidateList.Count);

            TxtGamePageLink.Visibility = Visibility.Collapsed;
            if (gamePageFound &&
                Uri.TryCreate(gamePageUrl, UriKind.Absolute, out Uri? gamePageUri) &&
                (gamePageUri.Scheme == Uri.UriSchemeHttp || gamePageUri.Scheme == Uri.UriSchemeHttps))
            {
                var link = new Hyperlink(new Run(LocalizationManager.GetString("OnlineSearchOpenGamePage")))
                {
                    NavigateUri = gamePageUri
                };
                link.RequestNavigate += (sender, e) =>
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri)
                        {
                            UseShellExecute = true
                        });
                    }
                    catch (Exception ex)
                    {
                        TopmostMessageBox.Show(
                            this,
                            string.Format(LocalizationManager.GetString("OnlineSearchOpenGamePageFailed"), ex.Message),
                            LocalizationManager.GetString("OnlineSearchDialogTitle"),
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    }
                    e.Handled = true;
                };
                TxtGamePageLink.Inlines.Clear();
                TxtGamePageLink.Inlines.Add(link);
                TxtGamePageLink.Visibility = Visibility.Visible;
            }

            BuildSlots(Candidates);
            CandidatesItemsControl.ItemsSource = Slots;
            if (candidateList.Count == 0)
            {
                CandidatesItemsControl.Visibility = Visibility.Collapsed;
                EmptyResultPanel.Visibility = Visibility.Visible;
                if (!string.IsNullOrWhiteSpace(errorMessage))
                {
                    TxtEmptyResult.Text = string.Format(
                        LocalizationManager.GetString("OnlineSearchError"), errorMessage);
                }
                else
                {
                    TxtEmptyResult.Text = gamePageFound
                        ? string.Format(
                            LocalizationManager.GetString("OnlineSearchNoImagesGameFound"),
                            imageTypeDescription ?? string.Empty)
                        : LocalizationManager.GetString("OnlineSearchGameNotFound");
                }

                // 兩種無結果狀態各自提供對應的操作提示。
                EmptyResultHint.Text = LocalizationManager.GetString(
                    gamePageFound
                        ? "OnlineSearchNoImagesGameFoundHint"
                        : "OnlineSearchGameNotFoundHint");
            }
            else
            {
                CandidatesItemsControl.Visibility = Visibility.Visible;
                EmptyResultPanel.Visibility = Visibility.Collapsed;
            }
        }

        private void BuildSlots(IEnumerable<OnlinePictureCandidate> candidates)
        {
            Slots.Clear();

            List<OnlinePictureCandidate> list = candidates.Take(6).ToList();
            foreach (OnlinePictureCandidate candidate in list)
            {
                Slots.Add(new OnlinePictureCandidateSlot
                {
                    Candidate = candidate,
                    Thumbnail = LoadThumbnail(candidate.ImagePath),
                    ButtonVisibility = Visibility.Visible
                });
            }

            while (Slots.Count < 6)
            {
                Slots.Add(new OnlinePictureCandidateSlot
                {
                    Candidate = null,
                    Thumbnail = null,
                    ButtonVisibility = Visibility.Collapsed
                });
            }
        }

        private static ImageSource? LoadThumbnail(string imagePath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
                    return null;

                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bitmap.UriSource = new Uri(Path.GetFullPath(imagePath), UriKind.Absolute);
                bitmap.DecodePixelWidth = 420;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch
            {
                // 單張圖片讀取失敗時保留該格底色，不讓整個視窗中斷。
                return null;
            }
        }

        private void PreviewButton_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Button)?.Tag is not OnlinePictureCandidate candidate)
                return;

            try
            {
                if (PreviewRequested != null)
                {
                    PreviewRequested(candidate);
                }
                else if (File.Exists(candidate.ImagePath))
                {
                    Process.Start(new ProcessStartInfo(candidate.ImagePath)
                    {
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                TopmostMessageBox.Show(
                    this,
                    string.Format(LocalizationManager.GetString("OnlineSearchPreviewFailed"), ex.Message),
                    LocalizationManager.GetString("OnlineSearchDialogTitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void SelectButton_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Button)?.Tag is not OnlinePictureCandidate candidate)
                return;

            SelectedCandidate = candidate;
            DialogResult = true;
        }

        private void RetryButton_Click(object sender, RoutedEventArgs e)
        {
            IsRetryRequested = true;
            SelectedCandidate = null;
            DialogResult = false;
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            IsRetryRequested = false;
            SelectedCandidate = null;
            DialogResult = false;
        }
    }

    /// <summary>
    /// 一張已下載到暫存區的線上圖片候選項目。
    /// ImagePath 應為實際下載圖片的本機完整路徑。
    /// </summary>
    public sealed class OnlinePictureCandidate
    {
        public string ImagePath { get; set; } = string.Empty;
        public string SourceUri { get; set; } = string.Empty;
        public string ImageUri { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Domain { get; set; } = string.Empty;
    }

    /// <summary>候選視窗中的固定格子；空格 Candidate 為 null，按鈕會隱藏。</summary>
    public sealed class OnlinePictureCandidateSlot
    {
        public OnlinePictureCandidate? Candidate { get; set; }
        public ImageSource? Thumbnail { get; set; }
        public Visibility ButtonVisibility { get; set; } = Visibility.Collapsed;
    }
}
