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
        public GameRom? SelectedAnchorRom { get; private set; }

        private readonly bool _anchorSelectionMode;

        public GroupWindow(List<GameRom> selectedRoms)
            : this(selectedRoms, false, null)
        {
        }

        // 群組建立以外的「重新指定 Anchor」模式。
        // 仍沿用同一個 GroupWindow，只把 UI 切換成選擇預設遊戲。
        public GroupWindow(GameRom parentRom, List<GameRom> children, GameRom? currentAnchor)
            : this(children, true, currentAnchor)
        {
            TxtGroupName.Text = parentRom?.RomName ?? "未命名群組";
        }

        private GroupWindow(List<GameRom> selectedRoms, bool anchorSelectionMode, GameRom? currentAnchor)
        {
            InitializeComponent();
            _selectedRoms = selectedRoms ?? new List<GameRom>();
            _anchorSelectionMode = anchorSelectionMode;

            TxtGroupName.Text = _selectedRoms.FirstOrDefault()?.RomName ?? "未命名群組";

            CboDefaultRom.ItemsSource = _selectedRoms;

            if (_anchorSelectionMode)
            {
                Title = "變更群組預設遊戲";
                TxtGroupNameLabel.Text = "目前群組:";
                TxtGroupName.IsReadOnly = true;
                TxtGroupName.Margin = new Thickness(0, 0, 0, 15);
                BtnConfirm.Content = "確定變更預設遊戲";

                int anchorIndex = currentAnchor == null
                    ? 0
                    : _selectedRoms.FindIndex(r => ReferenceEquals(r, currentAnchor));

                CboDefaultRom.SelectedIndex = anchorIndex >= 0 ? anchorIndex : 0;
            }
            else
            {
                CboDefaultRom.SelectedIndex = 0;
            }
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            string groupId = Guid.NewGuid().ToString();
            var defaultRom = CboDefaultRom.SelectedItem as GameRom;

            if (defaultRom == null)
            {
                MessageBox.Show("請選擇一個預設啟動的遊戲！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (_anchorSelectionMode)
            {
                SelectedAnchorRom = defaultRom;
                DialogResult = true;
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
