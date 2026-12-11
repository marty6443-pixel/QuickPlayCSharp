using QuickPlayCSharp.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using static QuickPlayCSharp.UI.MainWindow;

namespace QuickPlayCSharp.UI
{
    public partial class SoftlistAnalyzeWindow : Window
    {
        private readonly CustomPlatformConfig _rootConfig;
        private readonly List<SoftlistAnalyzeCandidateSettings> _candidates = new();
        private readonly List<SoftlistAnalyzePlatformSettings> _platforms = new();
        private readonly List<SoftlistAnalyzeSelectionSettings> _lastAutoScanSelection = new();
        private bool _isRenderingTree;
        private bool _isLoadingSettings;
        private string _version = string.Empty;
        private string _status = string.Empty;
        private int _excludedCloneCount;
        private string _lastStructureSignature = string.Empty;
        private bool _structureNeedsRebuild = true;
        private bool _isBatchScanRunning;

        public SoftlistAnalyzeWindow(CustomPlatformConfig rootConfig)
        {
            InitializeComponent();
            _rootConfig = rootConfig;
            Loaded += SoftlistAnalyzeWindow_Loaded;
            Closing += (_, e) =>
            {
                if (_isBatchScanRunning)
                    e.Cancel = true;
            };
            var settings = ToolWindowSettingsStore.Load<SoftlistAnalyzeWindowSettings>(
                rootConfig.PlatformName ?? "Softlist", "softlist");
            _isLoadingSettings = true;
            if (settings != null)
            {
                TxtMameExecutable.Text = settings.ExecutablePath;
                _version = settings.Version;
                _status = settings.Status;
                _excludedCloneCount = settings.ExcludedCloneCount;
                _candidates.AddRange(settings.Candidates ?? new List<SoftlistAnalyzeCandidateSettings>());
                _platforms.AddRange(settings.Platforms ?? new List<SoftlistAnalyzePlatformSettings>());
                _lastAutoScanSelection.AddRange(settings.LastAutoScanSelection ?? new List<SoftlistAnalyzeSelectionSettings>());
                _lastStructureSignature = settings.LastStructureSignature ?? string.Empty;
                _structureNeedsRebuild = settings.StructureNeedsRebuild;
                if (_platforms.Count == 0 && _candidates.Count > 0)
                {
                    try { _platforms.AddRange(MatchMapping(_candidates)); }
                    catch (Exception ex) { _status = ex.Message; }
                }
                if (_platforms.Count > 0 || _candidates.Count > 0) RenderTree();
                else
                {
                    TxtVersion.Text = string.IsNullOrWhiteSpace(_version) ? LocalizationManager.GetString("SoftlistAnalyzeVersionPending") : _version;
                    TxtStatus.Text = _status;
                }
            }
            else if (rootConfig.Emulators?.Count > 0)
            {
                var emulator = rootConfig.Emulators.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e.ExecutablePath));
                if (emulator != null) TxtMameExecutable.Text = emulator.ExecutablePath;
            }
            _isLoadingSettings = false;
        }

        private void SaveSettings()
        {
            ToolWindowSettingsStore.Save(_rootConfig.PlatformName ?? "Softlist", "softlist", new SoftlistAnalyzeWindowSettings
            {
                ExecutablePath = TxtMameExecutable.Text.Trim(),
                Version = _version,
                Status = _status,
                ExcludedCloneCount = _excludedCloneCount,
                Candidates = _candidates,
                Platforms = _platforms,
                LastAutoScanSelection = _lastAutoScanSelection,
                LastStructureSignature = _lastStructureSignature,
                StructureNeedsRebuild = _structureNeedsRebuild
            });
        }

        private void Executable_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (IsInitialized && !_isLoadingSettings)
            {
                MarkStructureDirty();
                SaveSettings();
            }
        }

        private void SoftlistAnalyzeWindow_Loaded(object sender, RoutedEventArgs e)
        {
            RefreshAutoScanAvailability(showWarning: false);
        }

        private string BuildCurrentStructureSignature()
        {
            static string NormalizePath(string? value)
            {
                string path = (value ?? string.Empty).Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(path)) return string.Empty;
                try { return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
                catch { return path; }
            }

            var builder = new StringBuilder();
            builder.AppendLine(_rootConfig.PlatformName ?? string.Empty);
            builder.AppendLine(NormalizePath(_rootConfig.SoftlistXmlDirectory));
            builder.AppendLine(NormalizePath(_rootConfig.ScanDirectories?.FirstOrDefault()));
            builder.AppendLine(NormalizePath(_rootConfig.ChdDirectories?.FirstOrDefault()));
            builder.AppendLine(NormalizePath(TxtMameExecutable.Text));
            foreach (var platform in _platforms.OrderBy(x => x.PlatformName, StringComparer.OrdinalIgnoreCase))
            {
                builder.Append(platform.PlatformName).Append('|').Append(platform.IsChecked ? '1' : '0').AppendLine();
                foreach (var list in (platform.Lists ?? new List<SoftlistAnalyzeListSettings>()).OrderBy(x => x.XmlName, StringComparer.OrdinalIgnoreCase))
                    builder.Append("  ").Append(list.XmlName).Append('|').Append(list.IsChecked ? '1' : '0').AppendLine();
            }
            return builder.ToString();
        }

        private void SetAnalysisControlsEnabled(bool enabled)
        {
            TxtMameExecutable.IsEnabled = enabled;
            TreeSoftlist.IsEnabled = enabled;
            BtnAnalyze.IsEnabled = enabled;
            BtnCopyResults.IsEnabled = enabled;
            BtnBuildStructure.IsEnabled = enabled;
            BtnSelectAll.IsEnabled = enabled;
            BtnSelectNone.IsEnabled = enabled;
            BtnClose.IsEnabled = enabled;
            if (!enabled) BtnAutoScan.IsEnabled = false;
            else RefreshAutoScanAvailability(showWarning: false);
        }

        private void MarkStructureDirty()
        {
            _structureNeedsRebuild = true;
            if (BtnAutoScan != null) BtnAutoScan.IsEnabled = false;
        }

        private void RefreshAutoScanAvailability(bool showWarning)
        {
            bool consistent = false;
            string reason = LocalizationManager.GetString("SoftlistNoStructureYet");
            string currentSignature = BuildCurrentStructureSignature();

            if (!_structureNeedsRebuild &&
                !string.IsNullOrWhiteSpace(_lastStructureSignature) &&
                string.Equals(currentSignature, _lastStructureSignature, StringComparison.OrdinalIgnoreCase) &&
                Owner is MainWindow mainWindow)
            {
                consistent = mainWindow.IsSoftlistPlatformStructureConsistent(_rootConfig, _platforms, out reason);
            }
            else if (!_structureNeedsRebuild &&
                     !string.IsNullOrWhiteSpace(_lastStructureSignature) &&
                     !string.Equals(currentSignature, _lastStructureSignature, StringComparison.OrdinalIgnoreCase))
            {
                reason = LocalizationManager.GetString("SoftlistFolderSelectionChanged");
                _structureNeedsRebuild = true;
            }

            if (!consistent)
                _structureNeedsRebuild = true;

            bool hasSelectedSoftlist = _platforms.Any(p => p.IsChecked &&
                (p.Lists ?? new List<SoftlistAnalyzeListSettings>()).Any(x => x.IsChecked));
            if (!hasSelectedSoftlist && consistent)
                reason = LocalizationManager.GetString("SoftlistNoDeviceSelected");

            BtnAutoScan.IsEnabled = consistent && !_structureNeedsRebuild && hasSelectedSoftlist;
            if (showWarning && !BtnAutoScan.IsEnabled)
            {
                _structureNeedsRebuild = true;
                SaveSettings();
                MessageBox.Show(string.Format(LocalizationManager.GetString("SoftlistStructureMismatch"), reason),
                    LocalizationManager.GetString("SoftlistAnalyzeTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BrowseExecutable_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = LocalizationManager.GetString("SoftlistBrowseMameExeTitle"),
                Filter = LocalizationManager.GetString("SoftlistExecutableFilter"),
                CheckFileExists = true,
                FileName = TxtMameExecutable.Text
            };
            if (dialog.ShowDialog(this) == true) TxtMameExecutable.Text = dialog.FileName;
        }

        private async void Analyze_Click(object sender, RoutedEventArgs e)
        {
            string exe = TxtMameExecutable.Text.Trim().Trim('"');
            if (!File.Exists(exe))
            {
                MessageBox.Show(LocalizationManager.GetString("SoftlistAnalyzeInvalidExe"), LocalizationManager.GetString("SoftlistAnalyzeTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            TreeSoftlist.Items.Clear();
            _candidates.Clear();
            _platforms.Clear();
            MarkStructureDirty();
            _version = string.Empty;
            _excludedCloneCount = 0;
            _status = LocalizationManager.GetString("SoftlistAnalyzingStatus");
            TxtVersion.Text = LocalizationManager.GetString("SoftlistVersionAnalyzing");
            TxtStatus.Text = _status;
            SaveSettings();
            IsEnabled = false;
            try
            {
                string xml = await RunMameListXmlAsync(exe);
                await Task.Run(() => PopulateTree(xml));
                _status = string.Format(LocalizationManager.GetString("SoftlistMappingCompareStatus"), _platforms.Count, _platforms.Sum(p => p.Lists.Count), _excludedCloneCount);
                TxtStatus.Text = _status;
                SaveSettings();
            }
            catch (Exception ex)
            {
                _version = LocalizationManager.GetString("SoftlistVersionFailed");
                _status = ex.Message;
                TxtVersion.Text = _version;
                TxtStatus.Text = _status;
                SaveSettings();
                MessageBox.Show(ex.Message, LocalizationManager.GetString("SoftlistAnalysisFailed"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { IsEnabled = true; }
        }

        private static async Task<string> RunMameListXmlAsync(string exe)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = "-listxml",
                WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                CreateNoWindow = true
            };
            using var process = new Process { StartInfo = psi };
            if (!process.Start()) throw new InvalidOperationException(LocalizationManager.GetString("SoftlistMameStartFailed"));
            Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
            Task<string> errorTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            string output = await outputTask;
            string error = await errorTask;
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? LocalizationManager.GetString("SoftlistMameNoXml") : error.Trim());
            return output.TrimStart('\uFEFF');
        }

        private void PopulateTree(string xml)
        {
            var doc = new XmlDocument { XmlResolver = null };
            using (var sr = new StringReader(xml))
            using (var reader = XmlReader.Create(sr, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null }))
                doc.Load(reader);

            string version = doc.DocumentElement?.GetAttribute("build") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(version)) version = LocalizationManager.GetString("SoftlistVersionUnknown");
            var candidates = new List<SoftlistAnalyzeCandidateSettings>();
            int excludedCloneCount = 0;
            XmlNodeList? machineNodes = doc.SelectNodes("/mame/machine");
            if (machineNodes != null) foreach (XmlNode machine in machineNodes)
            {
                string name = machine.Attributes?["name"]?.Value ?? string.Empty;
                var lists = machine.SelectNodes("softwarelist")?.Cast<XmlNode>()
                    .Select(n => n.Attributes?["name"]?.Value ?? string.Empty)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList()
                    ?? new List<string>();
                if (lists.Count == 0) continue;

                string cloneOf = machine.Attributes?["cloneof"]?.Value ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(cloneOf))
                {
                    excludedCloneCount++;
                    continue;
                }

                string description = machine.SelectSingleNode("description")?.InnerText?.Trim() ?? name;
                candidates.Add(new SoftlistAnalyzeCandidateSettings { Name = name, Description = description, IsChecked = true, Lists = lists });
            }

            var matchedPlatforms = MatchMapping(candidates);
            Dispatcher.Invoke(() =>
            {
                _version = string.Format(LocalizationManager.GetString("SoftlistVersionPrefix"), version);
                _excludedCloneCount = excludedCloneCount;
                _candidates.Clear();
                _candidates.AddRange(candidates.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase));
                _platforms.Clear();
                _platforms.AddRange(matchedPlatforms);
                RenderTree();
                int listCount = _platforms.Sum(p => p.Lists.Count);
                _status = string.Format(LocalizationManager.GetString("SoftlistMappingCompareStatus"), _platforms.Count, listCount, _excludedCloneCount);
                TxtStatus.Text = _status;
                SaveSettings();
            });
        }

        private List<SoftlistAnalyzePlatformSettings> MatchMapping(List<SoftlistAnalyzeCandidateSettings> candidates)
        {
            SoftlistMappingDatabase database = SoftlistMappingStore.Load();
            bool isHbmame = (_rootConfig.PlatformName ?? string.Empty).Contains("HBMAME", StringComparison.OrdinalIgnoreCase);
            string xmlDirectory = _rootConfig.SoftlistXmlDirectory ?? string.Empty;
            var candidateLookup = candidates.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var result = new Dictionary<string, SoftlistAnalyzePlatformSettings>(StringComparer.OrdinalIgnoreCase);

            void AddMatch(string platformName, string platformMachineName, string platformIconName,
                string xmlName, string xmlMachineName, string xmlIconName, string matchedMachine)
            {
                if (string.IsNullOrWhiteSpace(platformName) || string.IsNullOrWhiteSpace(xmlName)) return;
                // XML 不存在時完全不顯示該第四層，也不因此建立空的第三層候選。
                if (string.IsNullOrWhiteSpace(xmlDirectory) || !File.Exists(Path.Combine(xmlDirectory, xmlName + ".xml"))) return;
                if (!result.TryGetValue(platformName, out var platform))
                {
                    platform = new SoftlistAnalyzePlatformSettings
                    {
                        PlatformName = platformName,
                        MachineName = platformMachineName,
                        IconName = platformIconName,
                        IsChecked = true
                    };
                    result.Add(platformName, platform);
                }
                var list = platform.Lists.FirstOrDefault(x => x.XmlName.Equals(xmlName, StringComparison.OrdinalIgnoreCase));
                if (list == null)
                {
                    list = new SoftlistAnalyzeListSettings
                    {
                        XmlName = xmlName,
                        IconName = xmlIconName,
                        MachineName = xmlMachineName,
                        IsChecked = true
                    };
                    platform.Lists.Add(list);
                }
                if (!list.MatchedMachines.Contains(matchedMachine, StringComparer.OrdinalIgnoreCase))
                    list.MatchedMachines.Add(matchedMachine);
            }

            if (isHbmame)
            {
                foreach (var mapping in database.Hbmame)
                {
                    if (!candidateLookup.TryGetValue(mapping.MachineName, out var candidate) ||
                        !candidate.Lists.Contains(mapping.XmlName, StringComparer.OrdinalIgnoreCase)) continue;
                    AddMatch(mapping.PlatformName, mapping.MachineName, mapping.PlatformIconName,
                        mapping.XmlName, mapping.MachineName, mapping.SoftlistIconName, mapping.MachineName);
                }
            }
            else
            {
                foreach (var association in database.MachineXml)
                {
                    if (!candidateLookup.TryGetValue(association.MachineName, out var candidate) ||
                        !candidate.Lists.Contains(association.XmlName, StringComparer.OrdinalIgnoreCase)) continue;

                    var xmlMapping = database.Softlists.FirstOrDefault(x =>
                        x.PlatformName.Equals(association.PlatformName, StringComparison.OrdinalIgnoreCase) &&
                        x.XmlName.Equals(association.XmlName, StringComparison.OrdinalIgnoreCase));
                    if (xmlMapping == null) continue;
                    var platformMapping = database.Platforms.FirstOrDefault(x =>
                        x.PlatformName.Equals(association.PlatformName, StringComparison.OrdinalIgnoreCase));
                    if (platformMapping == null) continue;

                    AddMatch(platformMapping.PlatformName, platformMapping.MachineName, platformMapping.IconName,
                        xmlMapping.XmlName, xmlMapping.MachineName, xmlMapping.IconName, association.MachineName);
                }
            }

            foreach (var platform in result.Values)
                platform.Lists = platform.Lists.OrderBy(x => x.XmlName, StringComparer.OrdinalIgnoreCase).ToList();
            return result.Values.OrderBy(x => x.PlatformName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private void RenderTree()
        {
            _isRenderingTree = true;
            try
            {
                TreeSoftlist.Items.Clear();
                TxtVersion.Text = _version;
                foreach (var platform in _platforms)
                {
                    var parent = new TreeViewItem { IsExpanded = true };
                    var check = new CheckBox
                    {
                        Content = $"{platform.PlatformName} ({platform.MachineName})",
                        IsChecked = platform.IsChecked,
                        FontWeight = System.Windows.FontWeights.SemiBold,
                        Tag = platform
                    };
                    check.Checked += PlatformCheck_Changed;
                    check.Unchecked += PlatformCheck_Changed;
                    parent.Header = check;
                    foreach (var list in platform.Lists)
                    {
                        var childCheck = new CheckBox
                        {
                            Content = $"{list.XmlName} ({list.MachineName})",
                            IsChecked = list.IsChecked,
                            ToolTip = $"XML：{list.XmlName}.xml\nMachine：{string.Join(", ", list.MatchedMachines)}",
                            Tag = new Tuple<SoftlistAnalyzePlatformSettings, SoftlistAnalyzeListSettings>(platform, list),
                            Margin = new Thickness(2, 1, 2, 1)
                        };
                        childCheck.Checked += SoftlistCheck_Changed;
                        childCheck.Unchecked += SoftlistCheck_Changed;
                        parent.Items.Add(new TreeViewItem { Header = childCheck, IsEnabled = platform.IsChecked });
                    }
                    TreeSoftlist.Items.Add(parent);
                }
                TxtStatus.Text = _status;
            }
            finally { _isRenderingTree = false; }
        }

        private void PlatformCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_isRenderingTree || sender is not CheckBox check || check.Tag is not SoftlistAnalyzePlatformSettings platform) return;
            platform.IsChecked = check.IsChecked == true;
            foreach (var list in platform.Lists) list.IsChecked = platform.IsChecked;
            MarkStructureDirty();
            SaveSettings();
            RenderTree();
        }

        private void SoftlistCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_isRenderingTree || sender is not CheckBox check ||
                check.Tag is not Tuple<SoftlistAnalyzePlatformSettings, SoftlistAnalyzeListSettings> pair) return;
            pair.Item2.IsChecked = check.IsChecked == true;
            pair.Item1.IsChecked = pair.Item1.Lists.Any(x => x.IsChecked);
            MarkStructureDirty();
            SaveSettings();
            // 重新繪製勾選狀態，不重新執行 MAME 分析。
            RenderTree();
        }

        private void SetAllChecks(bool isChecked)
        {
            foreach (var platform in _platforms)
            {
                platform.IsChecked = isChecked;
                foreach (var list in platform.Lists)
                    list.IsChecked = isChecked;
            }
            MarkStructureDirty();
            SaveSettings();
            RenderTree();
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e) => SetAllChecks(true);

        private void SelectNone_Click(object sender, RoutedEventArgs e) => SetAllChecks(false);

        private void CopyResults_Click(object sender, RoutedEventArgs e)
        {
            if (_platforms.Count == 0)
            {
                MessageBox.Show(LocalizationManager.GetString("SoftlistCopyNoResults"), LocalizationManager.GetString("SoftlistAnalyzeTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var output = new StringBuilder();
            output.AppendLine(_version);
            output.AppendLine(string.Format(LocalizationManager.GetString("SoftlistCopyMatchedPlatforms"), _platforms.Count));
            output.AppendLine(string.Format(LocalizationManager.GetString("SoftlistCopyExcludedClones"), _excludedCloneCount));
            output.AppendLine();
            foreach (var platform in _platforms)
            {
                output.AppendLine($"{(platform.IsChecked ? "[✓]" : "[ ]")} {platform.PlatformName} ({platform.MachineName})");
                foreach (var list in platform.Lists)
                    output.AppendLine($"    {(list.IsChecked ? "[✓]" : "[ ]")} {list.XmlName} ({list.MachineName}) — Machines: {string.Join(", ", list.MatchedMachines)}");
            }
            try
            {
                Clipboard.SetText(output.ToString());
                TxtStatus.Text = LocalizationManager.GetString("SoftlistCopyCompletedStatus");
                _status = TxtStatus.Text;
                SaveSettings();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, LocalizationManager.GetString("SoftlistAnalyzeTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void BuildStructure_Click(object sender, RoutedEventArgs e)
        {
            if (TreeSoftlist.Items.Count == 0)
            {
                MessageBox.Show(LocalizationManager.GetString("SoftlistAnalyzeBeforeScan"), LocalizationManager.GetString("SoftlistAnalyzeTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (Owner is not MainWindow mainWindow)
            {
                MessageBox.Show(LocalizationManager.GetString("SoftlistMainWindowUnavailableBuild"), LocalizationManager.GetString("SoftlistAnalyzeTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _lastAutoScanSelection.Clear();
            foreach (var platform in _platforms)
            {
                _lastAutoScanSelection.Add(new SoftlistAnalyzeSelectionSettings
                {
                    PlatformName = platform.PlatformName,
                    IsChecked = platform.IsChecked,
                    XmlNames = platform.Lists.Where(x => x.IsChecked).Select(x => x.XmlName).ToList()
                });
            }

            MarkStructureDirty();
            SaveSettings();

            SetAnalysisControlsEnabled(false);
            var progressWindow = new RomScanProgressWindow { Owner = this };
            progressWindow.SetPhase(LocalizationManager.GetString("SoftlistBuildPhase"), LocalizationManager.GetString("SoftlistBuildPleaseWait"));
            progressWindow.SetBusy();
            progressWindow.Show();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);

            try
            {
                await mainWindow.ApplySoftlistPlatformSelection(_rootConfig, _platforms, progressWindow);
                _lastStructureSignature = BuildCurrentStructureSignature();
                _structureNeedsRebuild = false;

                string reason;
                if (!mainWindow.IsSoftlistPlatformStructureConsistent(_rootConfig, _platforms, out reason))
                {
                    _structureNeedsRebuild = true;
                    BtnAutoScan.IsEnabled = false;
                    throw new InvalidOperationException(string.Format(LocalizationManager.GetString("SoftlistStructureValidationFailed"), reason));
                }

                TxtStatus.Text = LocalizationManager.GetString("SoftlistStructureBuiltStatus");
                _status = TxtStatus.Text;
                SaveSettings();
                RefreshAutoScanAvailability(showWarning: false);

                progressWindow.MarkCompleted(
                    LocalizationManager.GetString("SoftlistStructureBuiltTitle"),
                    LocalizationManager.GetString("SoftlistStructureBuiltReturn"));
                await progressWindow.WaitForClosedAsync();
            }
            catch (Exception ex)
            {
                _structureNeedsRebuild = true;
                BtnAutoScan.IsEnabled = false;
                SaveSettings();
                progressWindow.CloseWithoutCancellation();
                MessageBox.Show(ex.Message, LocalizationManager.GetString("SoftlistAnalyzeTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetAnalysisControlsEnabled(true);
            }
        }

        private async void AutoScan_Click(object sender, RoutedEventArgs e)
        {
            // 開始第二階段前再比對一次勾選快照、Root 資料夾及實際平台設定。
            RefreshAutoScanAvailability(showWarning: true);
            if (!BtnAutoScan.IsEnabled) return;

            if (Owner is not MainWindow mainWindow)
            {
                MessageBox.Show(LocalizationManager.GetString("SoftlistMainWindowUnavailableScan"), LocalizationManager.GetString("SoftlistAnalyzeTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _isBatchScanRunning = true;
            SetAnalysisControlsEnabled(false);
            try
            {
                // 第二層設定只顯示一次；確認後由既有 Softlist 掃描引擎依序處理所有勾選的第四層。
                await mainWindow.ExecuteSoftlistAutoScanAsync(_rootConfig, _platforms, this);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, LocalizationManager.GetString("SoftlistAnalyzeTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _isBatchScanRunning = false;
                SetAnalysisControlsEnabled(true);
            }
        }

    }
}
