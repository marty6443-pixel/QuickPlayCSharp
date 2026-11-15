using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QuickPlayCSharp.Core;

namespace QuickPlayCSharp.UI
{
    public partial class TypeSetting : Window
    {
        private static string T(string key) => LocalizationManager.GetString(key);
        private static string TF(string key, params object[] args) => string.Format(T(key), args);
        private sealed class GameTypeEntry
        {
            public string FirstLevel { get; set; } = string.Empty;
            public string SecondLevel { get; set; } = string.Empty;
        }

        private sealed class FirstLevelItem
        {
            public string Name { get; set; } = string.Empty;
            public override string ToString() => Name;
        }

        private sealed class SecondLevelItem
        {
            public string Name { get; set; } = string.Empty;
            public override string ToString() => Name;
        }

        private readonly string _typeJsonPath =
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dats", "type.json");

        private readonly List<string> _firstLevels = new List<string>();
        private readonly Dictionary<string, List<string>> _secondLevels =
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        private bool _isRefreshingControls;
        private bool _hasChanges;

        public TypeSetting()
        {
            InitializeComponent();
            LoadTypeData();
            RefreshAllControls();
        }

        private void LoadTypeData()
        {
            _firstLevels.Clear();
            _secondLevels.Clear();

            try
            {
                if (File.Exists(_typeJsonPath))
                {
                    string json = File.ReadAllText(_typeJsonPath, Encoding.UTF8);
                    List<GameTypeEntry>? entries =
                        JsonSerializer.Deserialize<List<GameTypeEntry>>(json);

                    if (entries != null)
                    {
                        foreach (GameTypeEntry entry in entries)
                        {
                            string first = (entry.FirstLevel ?? string.Empty).Trim();
                            string second = (entry.SecondLevel ?? string.Empty).Trim();

                            if (first.Length == 0)
                                continue;

                            if (!_secondLevels.ContainsKey(first))
                            {
                                _firstLevels.Add(first);
                                _secondLevels[first] = new List<string>();
                            }

                            if (second.Length > 0 &&
                                !_secondLevels[first].Contains(second, StringComparer.OrdinalIgnoreCase))
                            {
                                _secondLevels[first].Add(second);
                            }
                        }
                    }
                }

                // 避免 JSON 尚不存在時設定視窗無資料可管理。
                if (_firstLevels.Count == 0)
                {
                    foreach (string name in new[] { "Action", "Adventure", "Platform", "RPG", "Shooter" })
                    {
                        _firstLevels.Add(name);
                        _secondLevels[name] = new List<string>();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    TF("TypeSettingLoadFailed", ex.Message),
                    T("TypeSettingReadFailed"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void RefreshAllControls(string? selectedFirst = null)
        {
            _isRefreshingControls = true;
            try
            {
                LstFirstLevel.ItemsSource = null;
                LstFirstLevel.ItemsSource = _firstLevels
                    .Select(name => new FirstLevelItem { Name = name })
                    .ToList();

                CmbFirstLevel.ItemsSource = null;
                CmbFirstLevel.ItemsSource = _firstLevels.ToList();

                if (!string.IsNullOrWhiteSpace(selectedFirst) &&
                    _firstLevels.Contains(selectedFirst, StringComparer.OrdinalIgnoreCase))
                {
                    CmbFirstLevel.SelectedItem = _firstLevels.First(
                        x => string.Equals(x, selectedFirst, StringComparison.OrdinalIgnoreCase));
                }
                else if (CmbFirstLevel.Items.Count > 0)
                {
                    CmbFirstLevel.SelectedIndex = 0;
                }

                RefreshSecondLevelList();
            }
            finally
            {
                _isRefreshingControls = false;
            }
        }

        private string? SelectedFirstLevel =>
            CmbFirstLevel.SelectedItem as string;

        private void RefreshSecondLevelList(string? selectedSecond = null)
        {
            string? first = SelectedFirstLevel;
            List<string> values = first != null && _secondLevels.TryGetValue(first, out var list)
                ? list
                : new List<string>();

            LstSecondLevel.ItemsSource = null;
            LstSecondLevel.ItemsSource = values
                .Select(name => new SecondLevelItem { Name = name })
                .ToList();

            if (!string.IsNullOrWhiteSpace(selectedSecond))
            {
                int index = values.FindIndex(x =>
                    string.Equals(x, selectedSecond, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                    LstSecondLevel.SelectedIndex = index;
            }
        }

        private static string? PromptForName(string title, string prompt, string? currentValue = null)
        {
            var dialog = new Window
            {
                Title = title,
                Width = 390,
                Height = 165,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                WindowStyle = WindowStyle.ToolWindow,
                ShowInTaskbar = false,
                Background = System.Windows.Media.Brushes.White,
                FontFamily = new System.Windows.Media.FontFamily("Microsoft JhengHei UI"),
                Owner = Application.Current?.Windows
                    .OfType<Window>()
                    .FirstOrDefault(w => w.IsActive)
            };

            var root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var label = new TextBlock
            {
                Text = prompt,
                Margin = new Thickness(0, 0, 0, 8),
                Foreground = System.Windows.Media.Brushes.DimGray
            };
            Grid.SetRow(label, 0);
            root.Children.Add(label);

            var input = new TextBox
            {
                Text = currentValue ?? string.Empty,
                Height = 32,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 12)
            };
            Grid.SetRow(input, 1);
            root.Children.Add(input);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var ok = new Button { Content = T("TypeSettingPromptConfirm"), Width = 76, Height = 30, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = T("TypeSettingPromptCancel"), Width = 76, Height = 30, IsCancel = true };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            Grid.SetRow(buttons, 2);
            root.Children.Add(buttons);

            string? result = null;
            ok.Click += (_, _) =>
            {
                string value = input.Text.Trim();
                if (value.Length == 0)
                {
                    MessageBox.Show(dialog, T("TypeSettingNameRequired"), T("TypeSettingInputError"),
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    input.Focus();
                    return;
                }

                result = value;
                dialog.DialogResult = true;
            };

            dialog.Content = root;
            dialog.Loaded += (_, _) =>
            {
                input.Focus();
                input.SelectAll();
            };

            return dialog.ShowDialog() == true ? result : null;
        }

        private static int SelectedListIndex(ListBox listBox) => listBox.SelectedIndex;

        private void MarkChanged(string message)
        {
            _hasChanges = true;
            TxtStatus.Text = message + T("TypeSettingUnsavedSuffix");
        }

        private void BtnAddFirst_Click(object sender, RoutedEventArgs e)
        {
            string? name = PromptForName(T("TypeSettingPromptAddFirstTitle"), T("TypeSettingPromptAddFirst"));
            if (name == null)
                return;

            if (_firstLevels.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, T("TypeSettingFirstExists"), T("TypeSettingDuplicate"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _firstLevels.Add(name);
            _secondLevels[name] = new List<string>();
            RefreshAllControls(name);
            LstFirstLevel.SelectedIndex = _firstLevels.Count - 1;
            MarkChanged(T("TypeSettingAddedFirst"));
        }

        private void BtnEditFirst_Click(object sender, RoutedEventArgs e)
        {
            int index = SelectedListIndex(LstFirstLevel);
            if (index < 0 || index >= _firstLevels.Count)
                return;

            string oldName = _firstLevels[index];
            string? newName = PromptForName(T("TypeSettingPromptEditFirstTitle"), T("TypeSettingPromptEditFirst"), oldName);
            if (newName == null || string.Equals(oldName, newName, StringComparison.Ordinal))
                return;

            if (_firstLevels.Any(x =>
                !string.Equals(x, oldName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(x, newName, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, T("TypeSettingFirstExists"), T("TypeSettingDuplicate"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _firstLevels[index] = newName;
            List<string> children = _secondLevels[oldName];
            _secondLevels.Remove(oldName);
            _secondLevels[newName] = children;

            RefreshAllControls(newName);
            LstFirstLevel.SelectedIndex = index;
            MarkChanged(T("TypeSettingEditedFirst"));
        }

        private void BtnDeleteFirst_Click(object sender, RoutedEventArgs e)
        {
            int index = SelectedListIndex(LstFirstLevel);
            if (index < 0 || index >= _firstLevels.Count)
                return;

            string name = _firstLevels[index];
            int childCount = _secondLevels.TryGetValue(name, out var children) ? children.Count : 0;

            MessageBoxResult confirm = MessageBox.Show(
                this,
                childCount > 0
                    ? TF("TypeSettingDeleteFirstWithChildren", name, childCount)
                    : TF("TypeSettingDeleteFirst", name),
                T("TypeSettingConfirmDelete"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes)
                return;

            _firstLevels.RemoveAt(index);
            _secondLevels.Remove(name);
            RefreshAllControls();
            MarkChanged(T("TypeSettingDeletedFirst"));
        }

        private void MoveItem(List<string> items, ListBox listBox, int delta, string description)
        {
            int index = listBox.SelectedIndex;
            int target = index + delta;
            if (index < 0 || target < 0 || target >= items.Count)
                return;

            string value = items[index];
            items.RemoveAt(index);
            items.Insert(target, value);

            if (ReferenceEquals(listBox, LstFirstLevel))
                RefreshAllControls(SelectedFirstLevel);
            else
                RefreshSecondLevelList(value);

            listBox.SelectedIndex = target;
            MarkChanged(description);
        }

        private void BtnMoveFirstUp_Click(object sender, RoutedEventArgs e) =>
            MoveItem(_firstLevels, LstFirstLevel, -1, T("TypeSettingMovedFirstUp"));

        private void BtnMoveFirstDown_Click(object sender, RoutedEventArgs e) =>
            MoveItem(_firstLevels, LstFirstLevel, 1, T("TypeSettingMovedFirstDown"));

        private void BtnSortFirst_Click(object sender, RoutedEventArgs e)
        {
            string? selected = LstFirstLevel.SelectedItem is FirstLevelItem item ? item.Name : null;
            _firstLevels.Sort(StringComparer.CurrentCultureIgnoreCase);
            RefreshAllControls(selected);
            MarkChanged(T("TypeSettingSortedFirst"));
        }

        private void BtnAddSecond_Click(object sender, RoutedEventArgs e)
        {
            string? first = SelectedFirstLevel;
            if (string.IsNullOrWhiteSpace(first))
            {
                MessageBox.Show(this, T("TypeSettingSelectFirst"), T("TypeSettingHint"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string? name = PromptForName(T("TypeSettingPromptAddSecondTitle"), TF("TypeSettingPromptAddSecond", first));
            if (name == null)
                return;

            List<string> items = _secondLevels[first];
            if (items.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, T("TypeSettingSecondExists"), T("TypeSettingDuplicate"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            items.Add(name);
            RefreshSecondLevelList(name);
            MarkChanged(T("TypeSettingAddedSecond"));
        }

        private void BtnEditSecond_Click(object sender, RoutedEventArgs e)
        {
            string? first = SelectedFirstLevel;
            if (string.IsNullOrWhiteSpace(first))
                return;

            List<string> items = _secondLevels[first];
            int index = LstSecondLevel.SelectedIndex;
            if (index < 0 || index >= items.Count)
                return;

            string oldName = items[index];
            string? newName = PromptForName(T("TypeSettingPromptEditSecondTitle"), T("TypeSettingPromptEditSecond"), oldName);
            if (newName == null || string.Equals(oldName, newName, StringComparison.Ordinal))
                return;

            if (items.Any(x =>
                !string.Equals(x, oldName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(x, newName, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, T("TypeSettingSecondExists"), T("TypeSettingDuplicate"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            items[index] = newName;
            RefreshSecondLevelList(newName);
            MarkChanged(T("TypeSettingEditedSecond"));
        }

        private void BtnDeleteSecond_Click(object sender, RoutedEventArgs e)
        {
            string? first = SelectedFirstLevel;
            if (string.IsNullOrWhiteSpace(first))
                return;

            List<string> items = _secondLevels[first];
            int index = LstSecondLevel.SelectedIndex;
            if (index < 0 || index >= items.Count)
                return;

            string name = items[index];
            if (MessageBox.Show(this, TF("TypeSettingDeleteSecond", name), T("TypeSettingConfirmDelete"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            items.RemoveAt(index);
            RefreshSecondLevelList();
            MarkChanged(T("TypeSettingDeletedSecond"));
        }

        private void BtnMoveSecondUp_Click(object sender, RoutedEventArgs e)
        {
            string? first = SelectedFirstLevel;
            if (first != null && _secondLevels.TryGetValue(first, out var items))
                MoveItem(items, LstSecondLevel, -1, T("TypeSettingMovedSecondUp"));
        }

        private void BtnMoveSecondDown_Click(object sender, RoutedEventArgs e)
        {
            string? first = SelectedFirstLevel;
            if (first != null && _secondLevels.TryGetValue(first, out var items))
                MoveItem(items, LstSecondLevel, 1, T("TypeSettingMovedSecondDown"));
        }

        private void BtnSortSecond_Click(object sender, RoutedEventArgs e)
        {
            string? first = SelectedFirstLevel;
            if (first == null || !_secondLevels.TryGetValue(first, out var items))
                return;

            string? selected = LstSecondLevel.SelectedItem is SecondLevelItem item ? item.Name : null;
            items.Sort(StringComparer.CurrentCultureIgnoreCase);
            RefreshSecondLevelList(selected);
            MarkChanged(TF("TypeSettingSortedSecond", first));
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_typeJsonPath)!);

                var entries = new List<GameTypeEntry>();
                foreach (string first in _firstLevels)
                {
                    // 每個第一階都至少保留一筆 SecondLevel=""，
                    // 讓只有第一階的舊式類型仍能出現在主視窗下拉選單。
                    entries.Add(new GameTypeEntry
                    {
                        FirstLevel = first,
                        SecondLevel = string.Empty
                    });

                    foreach (string second in _secondLevels[first])
                    {
                        entries.Add(new GameTypeEntry
                        {
                            FirstLevel = first,
                            SecondLevel = second
                        });
                    }
                }

                string json = JsonSerializer.Serialize(
                    entries,
                    new JsonSerializerOptions { WriteIndented = true });

                string tempPath = _typeJsonPath + ".tmp";
                File.WriteAllText(tempPath, json, new UTF8Encoding(false));

                if (File.Exists(_typeJsonPath))
                    File.Replace(tempPath, _typeJsonPath, null);
                else
                    File.Move(tempPath, _typeJsonPath);

                _hasChanges = false;
                DialogResult = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    TF("TypeSettingSaveFailed", ex.Message),
                    T("TypeSettingSaveFailedTitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            if (_hasChanges &&
                MessageBox.Show(this, T("TypeSettingUnsavedConfirm"), T("TypeSettingConfirmCancel"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            DialogResult = false;
        }

        private void LstFirstLevel_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isRefreshingControls || LstFirstLevel.SelectedItem is not FirstLevelItem selected)
                return;

            if (_firstLevels.Contains(selected.Name, StringComparer.OrdinalIgnoreCase))
            {
                _isRefreshingControls = true;
                try
                {
                    CmbFirstLevel.SelectedItem = _firstLevels.First(
                        x => string.Equals(x, selected.Name, StringComparison.OrdinalIgnoreCase));
                }
                finally
                {
                    _isRefreshingControls = false;
                }
                RefreshSecondLevelList();
            }
        }

        private void CmbFirstLevel_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isRefreshingControls)
                RefreshSecondLevelList();
        }

        private void TabTypeSettings_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // 切換頁籤時保持兩個清單的目前選取狀態，不執行額外資料操作。
        }

        private void LstFirstLevel_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (LstFirstLevel.SelectedItem != null)
                BtnEditFirst_Click(sender, e);
        }

        private void LstSecondLevel_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (LstSecondLevel.SelectedItem != null)
                BtnEditSecond_Click(sender, e);
        }
    }
}
