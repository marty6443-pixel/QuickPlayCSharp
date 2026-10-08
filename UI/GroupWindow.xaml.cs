using QuickPlayCSharp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using static QuickPlayCSharp.UI.MainWindow;

namespace QuickPlayCSharp.UI
{

    public partial class GroupWindow : Window
    {
        private List<GameRom> _selectedRoms;
        public GameRom? GroupResult { get; private set; }
        public List<GameRom>? UpdatedChildren { get; private set; }

        // 重新指定既有群組的 Anchor Child 時使用。
        public GameRom? SelectedAnchorRom { get; private set; }

        private bool _anchorSelectionMode = false;

        public GroupWindow(List<GameRom> selectedRoms)
        {
            InitializeComponent();
            _selectedRoms = selectedRoms;

            // 預設第一個遊戲名稱
            TxtGroupName.Text = _selectedRoms.FirstOrDefault()?.RomName ?? "未命名群組";

            // 綁定下拉選單
            CboDefaultRom.ItemsSource = _selectedRoms;
            CboDefaultRom.SelectedIndex = 0;
        }


        // ==========================================================
        // ⭐ 重新指定 Anchor Child 模式
        // 沿用既有 GroupWindow.xaml，不另開新視窗。
        // ==========================================================
        public GroupWindow(
            GameRom parentRom,
            List<GameRom> candidateChildren,
            GameRom? currentAnchor = null)
        {
            InitializeComponent();

            _anchorSelectionMode = true;
            _selectedRoms = candidateChildren ?? new List<GameRom>();

            Title = "指定新的 Anchor Child";
            LblGroupName.Text = "目前群組：";
            TxtGroupName.Text = parentRom?.RomName ?? string.Empty;
            TxtGroupName.IsReadOnly = true;

            LblDefaultRom.Text = "新的 Anchor Child:";
            CboDefaultRom.ItemsSource = _selectedRoms;
            CboDefaultRom.SelectedItem =
                currentAnchor != null && _selectedRoms.Contains(currentAnchor)
                    ? currentAnchor
                    : _selectedRoms.FirstOrDefault();

            BtnConfirm.Content = "確定指定";
            BtnCancel.Content = "取消";
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            if (_anchorSelectionMode)
            {
                SelectedAnchorRom = CboDefaultRom.SelectedItem as GameRom;

                if (SelectedAnchorRom == null)
                {
                    MessageBox.Show(
                        "請選擇新的 Anchor Child！",
                        "提示",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                DialogResult = true;
                return;
            }

            string groupId = Guid.NewGuid().ToString();
            var defaultRom = CboDefaultRom.SelectedItem as GameRom;

            if (defaultRom == null)
            {
                MessageBox.Show("請選擇一個預設啟動的遊戲！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // ==========================================================
            // 🌟【完全體認親防線】：透過複製預設遊戲，100% 完整繼承所有欄位資料
            // ==========================================================
            GroupResult = new GameRom
            {
                // 1. 🎯 改用你指定的群組名稱與群組標記
                RomName = TxtGroupName.Text.Trim(),
                // ⭐ 名稱互換狀態必須原樣繼承預設遊戲。
                // IsNameExchanged=true 時，RomName / AlternativeName 本身
                // 就已經是目前 UI 的互換順序，這裡不能再次手動反轉。
                IsNameExchanged = defaultRom.IsNameExchanged,
                IsGroupParent = true,
                GroupId = groupId,
                IconPath = "UI\\icons\\500.ico", // 🎯 指定專屬 500.ico
                IsVisibleOnList = true,

                // 2. 🎮【核心修正】：將預設執行遊戲的所有實體物件欄位完整拓印過來！
                RomPath = defaultRom.RomPath,
                RomFileName = defaultRom.RomFileName,
                Platform = defaultRom.Platform,
                Emulator = defaultRom.Emulator, // 💡 關鍵：把實體模擬器物件塞過去，欄位就不會再反白失蹤！

                // 3. 📝 其餘多維度遊戲核心參數完美對齊
                Company = defaultRom.Company,
                PublishYear = defaultRom.PublishYear,
                GameType = defaultRom.GameType,
                Language = defaultRom.Language,
                MaxPlayers = defaultRom.MaxPlayers,
                Is18Plus = defaultRom.Is18Plus,
                IsCompleted = defaultRom.IsCompleted,
                Comment = defaultRom.Comment,
                AlternativeName = defaultRom.AlternativeName,
                Parameters = defaultRom.Parameters,
                IsExecutable = defaultRom.IsExecutable,
                IsFavorite = defaultRom.IsFavorite
            };

            // (前段建立 GroupResult 邏輯維持不變)

            // ==========================================================
            // 4. 將原本選取的遊戲全部打上子群組標籤，並隱藏
            // ==========================================================
            string parentName = TxtGroupName.Text.Trim(); // 抓取老大名字
            foreach (var rom in _selectedRoms)
            {
                rom.IsGroupChild = true;
                rom.GroupId = groupId;
                rom.ParentGroupName = parentName; // 🌟【核心指派】：讓孩子記住老大的名字！
                rom.IsVisibleOnList = false;
                rom.DisplayMargin = "24,0,0,0";
            }
            UpdatedChildren = _selectedRoms;

            DialogResult = true;
        }
        private void BtnCancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    }
}
