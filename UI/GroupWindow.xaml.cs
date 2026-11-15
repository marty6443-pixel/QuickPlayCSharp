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

using QuickPlayCSharp.Core;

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
            : this(
                BuildAnchorFirstList(parentRom, children, currentAnchor),
                true,
                null)
        {
            TxtGroupName.Text = parentRom?.RomName ?? LocalizationManager.GetString("GW_UndefinedGroup");
            TxtGroupAlternativeName.Text = parentRom?.AlternativeName ?? string.Empty;
        }

        // 變更群組預設遊戲時，Parent 自己就是「目前 Anchor」的唯一依據。
        // 這裡不要依賴 children 原本的排序，也不要用 children.FirstOrDefault()
        // 當成 Anchor；否則群組一旦經過排序 / 重新整理，第一筆可能不是目前 Anchor。
        // 找到後直接建立一份「Anchor 在第 1 筆」的新清單，並將這份清單交給 ComboBox。
        private static List<GameRom> BuildAnchorFirstList(
            GameRom? parentRom,
            IEnumerable<GameRom> children,
            GameRom? currentAnchor)
        {
            var ordered = (children ?? Enumerable.Empty<GameRom>()).ToList();

            GameRom? resolvedAnchor = currentAnchor != null && ordered.Any(r => ReferenceEquals(r, currentAnchor))
                ? currentAnchor
                : FindCurrentAnchor(parentRom, ordered);

            if (resolvedAnchor == null)
                return ordered;

            // 先用物件參考定位；若呼叫端傳入的是不同 instance，
            // 再用 RomPath / RomFileName 找到同一個 Child，確保一定能移到第 1 筆。
            int index = ordered.FindIndex(r => ReferenceEquals(r, resolvedAnchor));
            if (index < 0)
            {
                index = ordered.FindIndex(r => IsSameRomIdentity(r, resolvedAnchor));
                if (index >= 0)
                    resolvedAnchor = ordered[index];
            }

            if (index > 0)
            {
                var anchor = ordered[index];
                ordered.RemoveAt(index);
                ordered.Insert(0, anchor);
            }

            return ordered;
        }

        private static GameRom? FindCurrentAnchor(GameRom? parentRom, IEnumerable<GameRom> children)
        {
            var list = (children ?? Enumerable.Empty<GameRom>()).ToList();
            if (parentRom == null || list.Count == 0)
                return null;

            string anchorPath = parentRom.RomPath ?? string.Empty;
            string anchorFileName = parentRom.RomFileName ?? string.Empty;

            // 正常群組：Parent 的 RomPath / RomFileName 就是目前 Anchor Child。
            // 優先使用「Path + FileName」完整比對，避免同名或舊資料誤認。
            if (!string.IsNullOrWhiteSpace(anchorPath) && !string.IsNullOrWhiteSpace(anchorFileName))
            {
                var byPathAndFile = list.FirstOrDefault(r =>
                    string.Equals(r.RomPath ?? string.Empty, anchorPath, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(r.RomFileName ?? string.Empty, anchorFileName, StringComparison.OrdinalIgnoreCase));
                if (byPathAndFile != null)
                    return byPathAndFile;
            }

            if (!string.IsNullOrWhiteSpace(anchorPath))
            {
                var byPath = list.FirstOrDefault(r =>
                    string.Equals(r.RomPath ?? string.Empty, anchorPath, StringComparison.OrdinalIgnoreCase));
                if (byPath != null)
                    return byPath;
            }

            if (!string.IsNullOrWhiteSpace(anchorFileName))
            {
                var byFileName = list.FirstOrDefault(r =>
                    string.Equals(r.RomFileName ?? string.Empty, anchorFileName, StringComparison.OrdinalIgnoreCase));
                if (byFileName != null)
                    return byFileName;
            }

            // 找不到 Parent 指向的 Child 時，不要假裝第一筆就是 Anchor。
            // 這種情況屬於舊資料 / 資料不一致，只能保留原順序讓使用者自行選擇。
            return null;
        }

        private static bool IsSameRomIdentity(GameRom left, GameRom right)
        {
            if (left == null || right == null)
                return false;

            bool samePath = !string.IsNullOrWhiteSpace(left.RomPath) &&
                            !string.IsNullOrWhiteSpace(right.RomPath) &&
                            string.Equals(left.RomPath, right.RomPath, StringComparison.OrdinalIgnoreCase);

            bool sameFileName = !string.IsNullOrWhiteSpace(left.RomFileName) &&
                                !string.IsNullOrWhiteSpace(right.RomFileName) &&
                                string.Equals(left.RomFileName, right.RomFileName, StringComparison.OrdinalIgnoreCase);

            return samePath && sameFileName || samePath || sameFileName;
        }

        private GroupWindow(List<GameRom> selectedRoms, bool anchorSelectionMode, GameRom? currentAnchor)
        {
            InitializeComponent();
            _selectedRoms = selectedRoms ?? new List<GameRom>();
            _anchorSelectionMode = anchorSelectionMode;

            var firstSelectedRom = _selectedRoms.FirstOrDefault();
            TxtGroupName.Text = firstSelectedRom?.RomName ?? LocalizationManager.GetString("GW_UndefinedGroup");
            TxtGroupAlternativeName.Text = firstSelectedRom?.AlternativeName ?? string.Empty;

            CboDefaultRom.ItemsSource = _selectedRoms;

            if (_anchorSelectionMode)
            {
                Title = LocalizationManager.GetString("GW_ChangeAnchorTitle");
                TxtGroupNameLabel.Text = LocalizationManager.GetString("GW_CurrentGroup");
                TxtGroupName.IsReadOnly = true;
                TxtGroupAlternativeName.IsReadOnly = true;
                BtnConfirm.Content = LocalizationManager.GetString("GW_ChangeAnchor");

                // BuildAnchorFirstList 已經把目前 Anchor 放在第 1 筆。
                // 因此這裡直接選第一筆，完全不再依賴原始 children 排序。
                CboDefaultRom.SelectedIndex = _selectedRoms.Count > 0 ? 0 : -1;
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
                TopmostMessageBox.Show(LocalizationManager.GetString("GW_SelectDefault"), LocalizationManager.GetString("DialogTitleNotice"), MessageBoxButton.OK, MessageBoxImage.Warning);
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
                AlternativeName = TxtGroupAlternativeName.Text.Trim(),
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
                // Group Parent 的遊戲媒體種類必須繼承 Anchor Child。
                GameMediaType = string.IsNullOrWhiteSpace(defaultRom.GameMediaType)
                    ? "Default" : defaultRom.GameMediaType,
                Is18Plus = defaultRom.Is18Plus,
                IsCompleted = defaultRom.IsCompleted,
                Comment = defaultRom.Comment,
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
