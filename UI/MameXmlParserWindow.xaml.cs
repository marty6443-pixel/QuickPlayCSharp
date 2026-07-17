using Microsoft.Win32;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace QuickPlayCSharp.UI
{
    public partial class MameXmlParserWindow : Window
    {
        private string _jsonPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "mame_db.json");
        private CancellationTokenSource? _cts;

        public MameXmlParserWindow() => InitializeComponent();

        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog ofd = new OpenFileDialog { Filter = "XML files (*.xml)|*.xml" };
            if (ofd.ShowDialog() == true) TxtXmlPath.Text = ofd.FileName;
        }

        private async void BtnGenerate_Click(object sender, RoutedEventArgs e)
        {
            if (!File.Exists(TxtXmlPath.Text)) { MessageBox.Show("請選擇有效的 XML 檔案！"); return; }

            // 切換按鈕狀態
            BtnGenerate.Visibility = Visibility.Collapsed;
            PbParse.Visibility = Visibility.Visible;
            _cts = new CancellationTokenSource();

            try
            {
                // 傳遞 CancellationToken 進去解析邏輯
                await Task.Run(() => ParseMameXml(TxtXmlPath.Text, _cts.Token));
                MessageBox.Show("資料庫產生完成！");
                this.Close();
            }
            catch (OperationCanceledException)
            {
                // 當取消時處理邏輯
                if (File.Exists(_jsonPath)) File.Delete(_jsonPath);
                PbParse.Visibility = Visibility.Collapsed;
                BtnGenerate.Visibility = Visibility.Visible;
                TxtParserStatus.Text = "作業已取消。";
            }
            finally { _cts = null; }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            if (BtnGenerate.Visibility == Visibility.Collapsed)
            {
                var result = MessageBox.Show("確定終止產生 MAME 資料庫？", "確認", MessageBoxButton.YesNo);
                if (result == MessageBoxResult.Yes)
                {
                    _cts?.Cancel(); // 觸發中斷
                }
            }
            else
            {
                this.Close();
            }
        }

        private void ParseMameXml(string xmlPath, CancellationToken token)
        {
            // 在這裡解析
            // 若要中斷，請在迴圈中檢查：token.ThrowIfCancellationRequested();
        }
        private void BtnBrowseFile_Click(object sender, RoutedEventArgs e)
        {
            var ofd = new Microsoft.Win32.OpenFileDialog { Filter = "XML files (*.xml)|*.xml" };
            if (ofd.ShowDialog() == true) TxtXmlPath.Text = ofd.FileName;
        }

        private void BtnBrowseFolder_Click(object sender, RoutedEventArgs e)
        {
            // 使用 Windows Forms 的 FolderBrowserDialog
            using (var fbd = new System.Windows.Forms.FolderBrowserDialog())
            {
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    TxtSoftlistFolder.Text = fbd.SelectedPath;
                }
            }
        }
    }
}