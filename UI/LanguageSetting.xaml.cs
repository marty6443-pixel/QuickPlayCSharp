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
    public partial class LanguageSetting : Window
    {
        private readonly string _languageJsonPath = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "dats", "language.json");
        private readonly List<string> _languages = new List<string>();
        private bool _hasChanges;

        public LanguageSetting()
        {
            InitializeComponent();
            LoadLanguageData();
            RefreshLanguageList();
        }

        private void LoadLanguageData()
        {
            try
            {
                if (File.Exists(_languageJsonPath))
                {
                    var loaded = JsonSerializer.Deserialize<List<string>>(
                        File.ReadAllText(_languageJsonPath, Encoding.UTF8));
                    if (loaded != null)
                    {
                        foreach (string? item in loaded)
                        {
                            string language = item?.Trim() ?? string.Empty;
                            if (!string.IsNullOrWhiteSpace(language) &&
                                !_languages.Any(x => string.Equals(x, language, StringComparison.OrdinalIgnoreCase)))
                                _languages.Add(language);
                        }
                    }
                }
                else
                {
                    _languages.AddRange(new[] { "Chinese", "English", "Japanese", "Korean" });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, string.Format(LocalizationManager.GetString("LS_ReadFailed"), ex.Message),
                    LocalizationManager.GetString("LS_WindowTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
            }
        }

        private void RefreshLanguageList(string? selectedLanguage = null)
        {
            LstLanguages.ItemsSource = null;
            LstLanguages.ItemsSource = _languages.ToList();
            if (!string.IsNullOrWhiteSpace(selectedLanguage))
                LstLanguages.SelectedItem = _languages.FirstOrDefault(x =>
                    string.Equals(x, selectedLanguage, StringComparison.OrdinalIgnoreCase));
        }

        private string? PromptForName(string title, string prompt, string initialValue = "")
        {
            var dialog = new Window
            {
                Title = title,
                Width = 420,
                Height = 190,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = System.Windows.Media.Brushes.White,
                FontFamily = new System.Windows.Media.FontFamily("Microsoft JhengHei UI"),
                FontSize = 14
            };

            var root = new Grid { Margin = new Thickness(18) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = prompt, Margin = new Thickness(0, 0, 0, 10) };
            Grid.SetRow(label, 0);
            root.Children.Add(label);
            var input = new TextBox { Text = initialValue, Height = 32, VerticalContentAlignment = VerticalAlignment.Center };
            Grid.SetRow(input, 1);
            root.Children.Add(input);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var ok = new Button { Content = LocalizationManager.GetString("LS_Ok"), Width = 82, Height = 32, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = LocalizationManager.GetString("LS_Cancel"), Width = 82, Height = 32, IsCancel = true };
            ok.Click += (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(input.Text))
                {
                    MessageBox.Show(dialog, LocalizationManager.GetString("LS_EmptyName"), title, MessageBoxButton.OK, MessageBoxImage.Information);
                    input.Focus();
                    return;
                }
                dialog.DialogResult = true;
            };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            Grid.SetRow(buttons, 3);
            root.Children.Add(buttons);
            dialog.Content = root;
            dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
            return dialog.ShowDialog() == true ? input.Text.Trim() : null;
        }

        private void BtnAdd_Click(object sender, RoutedEventArgs e)
        {
            string? name = PromptForName(LocalizationManager.GetString("LS_AddPromptTitle"), LocalizationManager.GetString("LS_AddPrompt"));
            if (string.IsNullOrWhiteSpace(name)) return;
            if (_languages.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, LocalizationManager.GetString("LS_Duplicate"), LocalizationManager.GetString("LS_WindowTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _languages.Add(name);
            _hasChanges = true;
            RefreshLanguageList(name);
            TxtStatus.Text = LocalizationManager.GetString("LS_Added");
        }

        private void BtnEdit_Click(object sender, RoutedEventArgs e)
        {
            if (LstLanguages.SelectedItem is not string current) return;
            string? name = PromptForName(LocalizationManager.GetString("LS_EditPromptTitle"), LocalizationManager.GetString("LS_EditPrompt"), current);
            if (string.IsNullOrWhiteSpace(name) || string.Equals(name, current, StringComparison.Ordinal)) return;
            if (_languages.Any(x => !string.Equals(x, current, StringComparison.OrdinalIgnoreCase) &&
                                    string.Equals(x, name, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, LocalizationManager.GetString("LS_Duplicate"), LocalizationManager.GetString("LS_WindowTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            int index = _languages.IndexOf(current);
            _languages[index] = name;
            _hasChanges = true;
            RefreshLanguageList(name);
            TxtStatus.Text = LocalizationManager.GetString("LS_Edited");
        }

        private void BtnDelete_Click(object sender, RoutedEventArgs e)
        {
            if (LstLanguages.SelectedItem is not string selected) return;
            if (MessageBox.Show(this, string.Format(LocalizationManager.GetString("LS_DeleteConfirm"), selected), LocalizationManager.GetString("LS_Delete"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _languages.Remove(selected);
            _hasChanges = true;
            RefreshLanguageList();
            TxtStatus.Text = LocalizationManager.GetString("LS_Deleted");
        }

        private void MoveSelected(int offset)
        {
            int index = LstLanguages.SelectedIndex;
            int target = index + offset;
            if (index < 0 || target < 0 || target >= _languages.Count) return;
            string selected = _languages[index];
            (_languages[index], _languages[target]) = (_languages[target], _languages[index]);
            _hasChanges = true;
            RefreshLanguageList(selected);
            LstLanguages.ScrollIntoView(selected);
            TxtStatus.Text = LocalizationManager.GetString("LS_Reordered");
        }

        private void BtnMoveUp_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);
        private void BtnMoveDown_Click(object sender, RoutedEventArgs e) => MoveSelected(1);

        private void BtnSort_Click(object sender, RoutedEventArgs e)
        {
            string? selected = LstLanguages.SelectedItem as string;
            _languages.Sort(StringComparer.CurrentCultureIgnoreCase);
            _hasChanges = true;
            RefreshLanguageList(selected);
            TxtStatus.Text = LocalizationManager.GetString("LS_Sorted");
        }

        private void LstLanguages_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (LstLanguages.SelectedItem != null) BtnEdit_Click(sender, e);
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string? directory = Path.GetDirectoryName(_languageJsonPath);
                if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
                string tempPath = _languageJsonPath + ".tmp";
                string json = JsonSerializer.Serialize(_languages,
                    new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(tempPath, json, new UTF8Encoding(false));
                if (File.Exists(_languageJsonPath))
                    File.Replace(tempPath, _languageJsonPath, null);
                else
                    File.Move(tempPath, _languageJsonPath);
                _hasChanges = false;
                TxtStatus.Text = LocalizationManager.GetString("LS_Saved");
                DialogResult = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, string.Format(LocalizationManager.GetString("LS_SaveFailed"), ex.Message),
                    LocalizationManager.GetString("LS_WindowTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            if (_hasChanges && MessageBox.Show(this, LocalizationManager.GetString("LS_UnsavedConfirm"),
                LocalizationManager.GetString("LS_WindowTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            DialogResult = false;
        }
    }
}
