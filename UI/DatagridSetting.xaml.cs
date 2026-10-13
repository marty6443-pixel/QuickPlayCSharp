using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace QuickPlayCSharp.UI
{
    public sealed class DatagridSettingItem : INotifyPropertyChanged
    {
        private bool _isVisible = true;

        public string Header { get; set; } = string.Empty;
        public int Order { get; set; }
        public bool IsFixed { get; set; }
        public bool CanChangeVisibility => !IsFixed;
        public string OrderLabel => IsFixed ? "🔒" : (Order + 1).ToString();
        public Visibility FixedLabelVisibility => IsFixed ? Visibility.Visible : Visibility.Collapsed;

        public bool IsVisible
        {
            get => IsFixed || _isVisible;
            set
            {
                bool normalized = IsFixed || value;
                if (_isVisible == normalized)
                    return;
                _isVisible = normalized;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public partial class DatagridSetting : Window
    {
        private readonly ObservableCollection<DatagridSettingItem> _items = new ObservableCollection<DatagridSettingItem>();
        public List<DatagridSettingItem> ResultItems { get; private set; } = new List<DatagridSettingItem>();

        public DatagridSetting()
        {
            InitializeComponent();
            ColumnList.ItemsSource = _items;
        }

        public void LoadItems(IEnumerable<DatagridSettingItem> items)
        {
            _items.Clear();
            foreach (var item in items.OrderBy(i => i.Order))
            {
                item.Order = _items.Count;
                _items.Add(item);
            }
            UpdateOrderLabels();
            UpdateMoveButtons();
        }

        private void ColumnList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // 遊戲名稱固定在第一欄，不允許選取後移動。
            if (ColumnList.SelectedItem is DatagridSettingItem selected && selected.IsFixed)
                ColumnList.SelectedItem = null;
            UpdateMoveButtons();
        }

        private void BtnMoveUp_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);
        private void BtnMoveDown_Click(object sender, RoutedEventArgs e) => MoveSelected(1);

        private void MoveSelected(int delta)
        {
            if (ColumnList.SelectedItem is not DatagridSettingItem selected || selected.IsFixed)
                return;

            int oldIndex = _items.IndexOf(selected);
            int newIndex = oldIndex + delta;
            // 索引 0 永遠保留給「遊戲名稱」。
            if (oldIndex < 1 || newIndex < 1 || newIndex >= _items.Count)
                return;

            _items.Move(oldIndex, newIndex);
            ColumnList.SelectedItem = selected;
            ColumnList.ScrollIntoView(selected);
            UpdateOrderLabels();
            UpdateMoveButtons();
        }

        private void UpdateOrderLabels()
        {
            for (int i = 0; i < _items.Count; i++)
                _items[i].Order = i;
            ColumnList.Items.Refresh();
        }

        private void UpdateMoveButtons()
        {
            if (ColumnList == null)
                return;

            int index = ColumnList.SelectedIndex;
            bool canMove = index > 0 && index < _items.Count;
            BtnMoveUp.IsEnabled = canMove && index > 1;
            BtnMoveDown.IsEnabled = canMove && index < _items.Count - 1;
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            ResultItems = _items.Select((item, index) => new DatagridSettingItem
            {
                Header = item.Header,
                IsFixed = index == 0 || item.IsFixed,
                IsVisible = index == 0 || item.IsVisible,
                Order = index
            }).ToList();

            // 防止任何異常資料讓遊戲名稱離開第一欄或被隱藏。
            var gameName = ResultItems.FirstOrDefault(i => string.Equals(i.Header, "遊戲名稱", StringComparison.OrdinalIgnoreCase));
            if (gameName != null)
            {
                ResultItems.Remove(gameName);
                gameName.IsFixed = true;
                gameName.IsVisible = true;
                ResultItems.Insert(0, gameName);
                for (int i = 0; i < ResultItems.Count; i++)
                    ResultItems[i].Order = i;
            }

            DialogResult = true;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
