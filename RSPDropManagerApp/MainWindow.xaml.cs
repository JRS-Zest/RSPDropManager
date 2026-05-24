using Microsoft.Win32;
using System.IO;
using System.Diagnostics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Collections.Concurrent;
using RSPDropManagerApp.Models;
using RSPDropManagerApp.Services;

namespace RSPDropManagerApp
{
    public partial class MainWindow : Window
    {
        // Profiles management
        private string _appBaseDir = AppContext.BaseDirectory;
        // directory where non-exe published files may be placed (e.g. publish 'files' folder)
        private string _resourcesDir;
        private string? _selectedProfileName;
        private string ProfilesIniPath => Path.Combine(_resourcesDir ?? _appBaseDir, "profiles.ini");
        private List<ItemEntry> _items = new();
        private System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<ItemEntry>> _groups = new();
        private System.Threading.CancellationTokenSource? _groupCts;
        private List<string> _rawLines = new();
        
        private string? _filePath;
        // Event log queue: keep multiple logs and control display time
        private readonly ConcurrentQueue<string> _logQueue = new ConcurrentQueue<string>();
        private bool _isProcessingLogs = false;
        // Cancellation for allowing interruption of long waits
        private System.Threading.CancellationTokenSource? _logDelayCts;
        private readonly object _logLock = new object();
        private DateTime? _currentMessageShownAt;
        private const int _logMinDisplayMs = 1000; // always show at least 1s

        // Real-time search: cancellation + debounce
        private System.Threading.CancellationTokenSource? _searchCts;
        private const int _searchMinLength = 1;
        private const int _searchDebounceMs = 250;

        public MainWindow()
        {
            InitializeComponent();
            // prefer the actual process executable location as app base when available
            try
            {
                var exePath = Process.GetCurrentProcess()?.MainModule?.FileName;
                if (!string.IsNullOrEmpty(exePath))
                {
                    var dir = Path.GetDirectoryName(exePath);
                    if (!string.IsNullOrEmpty(dir)) _appBaseDir = dir + Path.DirectorySeparatorChar;
                }
            }
            catch { }
            // determine resource directory (either exe folder, or exe/files if present)
            DetermineResourcesDir();
            // restore window position if saved; otherwise center on screen for first run
            TryRestoreWindowPosition();
            // ensure we save window position on exit
            this.Closing += MainWindow_Closing;
            // switch from single-timer approach to queue-based processing
            Loaded += MainWindow_Loaded;
            // adjust Name column when window or list size changes
            this.SizeChanged += (s, e) => AdjustNameColumnWidth();
            ItemsList.SizeChanged += (s, e) => AdjustNameColumnWidth();
            // run once after layout
            this.Dispatcher.BeginInvoke(new Action(() => AdjustNameColumnWidth()), DispatcherPriority.Loaded);
            // load profiles once UI is ready
            this.Dispatcher.BeginInvoke(new Action(() => LoadProfiles()), DispatcherPriority.Loaded);
        }

        private void DetermineResourcesDir()
        {
            // Do not probe an alternate 'files' folder or parent folders.
            // Always use the directory of the running executable as the resources directory.
            _resourcesDir = _appBaseDir;
        }

        private void AdjustNameColumnWidth()
        {
            if (!(ItemsList.View is GridView gv)) return;
            // total available width inside ListView (includes padding)
            double total = ItemsList.ActualWidth;
            if (total <= 0) return;

            // sum widths of other columns
            double other = 0;
            foreach (var col in gv.Columns)
            {
                if (col == NameColumn) continue;
                // if ActualWidth is zero (not measured yet), fallback to defined Width
                other += (col.ActualWidth > 0) ? col.ActualWidth : col.Width;
            }

            // account for vertical scrollbar and small margin
            double scrollbar = SystemParameters.VerticalScrollBarWidth;
            double margin = 8;
            double remaining = total - other - scrollbar - margin;
            if (remaining < 80) remaining = 80; // minimum width

            NameColumn.Width = remaining;
        }

        private void SetEventLog(string message)
        {
            // enqueue message and ensure processing is running
            _logQueue.Enqueue(message);
            // If a message is currently displayed, arrange to cancel its long wait
            lock (_logLock)
            {
                try
                {
                    if (_logDelayCts != null && _currentMessageShownAt != null)
                    {
                        var elapsed = (int)(DateTime.UtcNow - _currentMessageShownAt.Value).TotalMilliseconds;
                        if (elapsed >= _logMinDisplayMs)
                        {
                            // already shown long enough -> interrupt immediately
                            try { _logDelayCts.Cancel(); } catch { }
                        }
                        else
                        {
                            // schedule cancellation after remaining time to enforce minimum display
                            var ctsForThis = _logDelayCts;
                            var remaining = _logMinDisplayMs - elapsed;
                            _ = Task.Run(async () =>
                            {
                                try
                                {
                                    await Task.Delay(remaining).ConfigureAwait(false);
                                    lock (_logLock) { try { ctsForThis?.Cancel(); } catch { } }
                                }
                                catch { }
                            });
                        }
                    }
                }
                catch { }
            }
            StartProcessingLogs();
        }

        private async void StartProcessingLogs()
        {
            if (_isProcessingLogs) return;
            _isProcessingLogs = true;
            try
            {
                while (true)
                {
                    if (!_logQueue.TryDequeue(out var msg)) break;

                    // update UI
                    this.Dispatcher.Invoke(() => EventLogText.Text = msg);

                    // decide display duration: if more messages pending show briefly, otherwise longer
                    var delayMs = _logQueue.IsEmpty ? 5000 : 1000;

                    // create a CTS for this display so SetEventLog can cancel it
                    lock (_logLock)
                    {
                        try { _logDelayCts?.Dispose(); } catch { }
                        _logDelayCts = new System.Threading.CancellationTokenSource();
                        _currentMessageShownAt = DateTime.UtcNow;
                    }

                    var ctsForThis = _logDelayCts;
                    try
                    {
                        await Task.Delay(delayMs, ctsForThis.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // interrupted: but minimum display should already be enforced by SetEventLog's scheduling
                        // simply continue to next message so new queued messages appear
                    }
                    finally
                    {
                        // clear current cts if it's still the one we created
                        lock (_logLock)
                        {
                            if (ReferenceEquals(_logDelayCts, ctsForThis))
                            {
                                try { _logDelayCts.Dispose(); } catch { }
                                _logDelayCts = null;
                                _currentMessageShownAt = null;
                            }
                        }
                    }
                }

                // clear after all messages processed
                this.Dispatcher.Invoke(() => EventLogText.Text = string.Empty);
            }
            finally
            {
                _isProcessingLogs = false;
            }
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // Try registry
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey("Software\\L&K Logic Korea\\Red Stone Portable for Japan");
                if (key != null)
                {
                    var p = key.GetValue("path") as string;
                    if (!string.IsNullOrEmpty(p))
                    {
                        var f = System.IO.Path.Combine(p, "RSP_DropManager.txt");
                        if (System.IO.File.Exists(f))
                        {
                            _filePath = f;
                        }
                    }
                }
            }
            catch { }

            if (string.IsNullOrEmpty(_filePath))
            {
                var ofd = new Microsoft.Win32.OpenFileDialog();
                ofd.Title = "RSP_DropManager.txt を開く";
                ofd.Filter = "Text files|*.txt|All files|*.*";
                if (ofd.ShowDialog() == true)
                {
                    _filePath = ofd.FileName;
                }
            }

            if (!string.IsNullOrEmpty(_filePath) && System.IO.File.Exists(_filePath))
            {
                // Load file asynchronously so UI appears immediately
                LoadFileAsync(_filePath);
                // If profiles not loaded earlier, ensure we load them now
                LoadProfiles();
            }
            else
            {
                SetEventLog("ファイルを選択してください。");
            }
        }

        // Profiles: scan EXE directory for subfolders (limit 10) and populate ComboBox
        private void LoadProfiles()
        {
            try
            {
                // ensure resource dir exists
                if (!Directory.Exists(_resourcesDir)) return;
                string? initialSelection = null;
                var dirs = Directory.GetDirectories(_resourcesDir)
                                    .Select(d => Path.GetFileName(d))
                                    .Where(n => !string.IsNullOrWhiteSpace(n))
                                    .Take(10)
                                    .ToList();

                // ensure at least one profile 'オリジナル' exists
                if (!dirs.Any())
                {
                    var orig = Path.Combine(_resourcesDir, "オリジナル");
                    Directory.CreateDirectory(orig);
                    dirs.Add("オリジナル");
                    initialSelection = "オリジナル";
                    // copy current file if available
                    if (!string.IsNullOrEmpty(_filePath) && File.Exists(_filePath))
                    {
                        var dest = Path.Combine(orig, "RSP_DropManager.txt");
                        try { File.Copy(_filePath, dest, true); } catch { }
                    }
                }

                // add special '新規作成' item
                dirs.Add("-- 新規作成 --");

                ProfileCombo.ItemsSource = dirs;

                // read ini to restore selection; if none, apply initialSelection when available
                if (File.Exists(ProfilesIniPath))
                {
                    var lines = File.ReadAllLines(ProfilesIniPath);
                    foreach (var l in lines)
                    {
                        if (l.StartsWith("Selected=", StringComparison.OrdinalIgnoreCase))
                        {
                            var name = l.Substring("Selected=".Length).Trim();
                            if (!string.IsNullOrEmpty(name) && dirs.Contains(name))
                            {
                                // restore selection without triggering the confirmation dialog
                                _selectedProfileName = name;
                                ProfileCombo.SelectedItem = name;
                            }
                        }
                    }
                }
                else if (!string.IsNullOrEmpty(initialSelection) && dirs.Contains(initialSelection))
                {
                    // no ini present and we just created 'オリジナル' -> select it and save
                    // set _selectedProfileName first to avoid triggering SelectionChanged confirmation
                    _selectedProfileName = initialSelection;
                    ProfileCombo.SelectedItem = initialSelection;
                    SaveSelectedProfileIni(initialSelection);
                    // Show first-run informational dialog (OK-only)
                    try
                    {
                        var info = "現在のゲームフォルダのRSP_DropManager.txt を\"オリジナル\"フォルダへコピーしました。" +
                                   "\r\n\r\n" +
                                   "個別の設定(Uのみ 等)は\"現在選択中\"ドロップリストから新規作成できます。" +
                                   "\r\n\r\n" +
                                   "または設定済みのRSP_DropManager.txt を個別フォルダ内に分かりやすいフォルダ名で保存すれば自動認識します";
                        MessageBox.Show(info, "初回セットアップ", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                SetEventLog("プロファイル読み込み失敗: " + ex.Message);
            }
        }

        private void SaveSelectedProfileIni(string name)
        {
            try
            {
                // write/update ini next to resource files (either exe dir or 'files' folder)
                if (!Directory.Exists(_resourcesDir)) Directory.CreateDirectory(_resourcesDir);
                var lines = new List<string>();
                if (File.Exists(ProfilesIniPath)) lines = File.ReadAllLines(ProfilesIniPath).ToList();

                var key = "Selected";
                var entry = key + "=" + (name ?? string.Empty);
                var idx = lines.FindIndex(l => l.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase));
                if (idx >= 0) lines[idx] = entry; else lines.Add(entry);
                // write atomically
                var temp = ProfilesIniPath + ".tmp";
                File.WriteAllText(temp, string.Join(Environment.NewLine, lines));
                File.Copy(temp, ProfilesIniPath, true);
                try { File.Delete(temp); } catch { }
            }
            catch (Exception ex)
            {
                try { SetEventLog("SaveSelectedProfileIni failed: " + ex.Message); } catch { }
            }
        }

        private string? ShowNewProfileDialog()
        {
            var dlg = new ProfileNameDialog();
            var ok = dlg.ShowDialog();
            if (ok == true)
            {
                var n = dlg.ProfileName?.Trim();
                if (!string.IsNullOrEmpty(n)) return n;
            }
            return null;
        }

        private void CreateProfile(string name)
        {
            try
            {
                var path = Path.Combine(_resourcesDir, name);
                if (Directory.Exists(path))
                {
                    MessageBox.Show("フォルダは既に存在します", "エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                Directory.CreateDirectory(path);
                // copy current loaded file into new profile
                if (!string.IsNullOrEmpty(_filePath) && File.Exists(_filePath))
                {
                    var dest = Path.Combine(path, "RSP_DropManager.txt");
                    File.Copy(_filePath, dest, true);
                }
                LoadProfiles();
                ProfileCombo.SelectedItem = name;
                _selectedProfileName = name;
                SaveSelectedProfileIni(name);
                SetEventLog("プロファイルを作成しました: " + name);
            }
            catch (Exception ex)
            {
                SetEventLog("プロファイル作成失敗: " + ex.Message);
            }
        }

        // --- Window position persistence ---
        private void TryRestoreWindowPosition()
        {
            try
            {
                // Do not create the ini here — only read if present
                if (!File.Exists(ProfilesIniPath))
                {
                    // no ini -> initial run: center window
                    this.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                    return;
                }

                var lines = File.ReadAllLines(ProfilesIniPath);
                double left = double.NaN, top = double.NaN;
                foreach (var l in lines)
                {
                    if (l.StartsWith("WindowLeft=", StringComparison.OrdinalIgnoreCase))
                    {
                        var s = l.Substring("WindowLeft=".Length).Trim();
                        double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out left);
                    }
                    else if (l.StartsWith("WindowTop=", StringComparison.OrdinalIgnoreCase))
                    {
                        var s = l.Substring("WindowTop=".Length).Trim();
                        double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out top);
                    }
                }

                if (!double.IsNaN(left) && !double.IsNaN(top))
                {
                    this.WindowStartupLocation = WindowStartupLocation.Manual;
                    // assign but don't allow off-screen: clamp against virtual screen
                    var screenW = SystemParameters.VirtualScreenWidth;
                    var screenH = SystemParameters.VirtualScreenHeight;
                    var w = this.Width > 0 ? this.Width : 900;
                    var h = this.Height > 0 ? this.Height : 700;
                    var clampedLeft = Math.Max(0, Math.Min(left, screenW - w));
                    var clampedTop = Math.Max(0, Math.Min(top, screenH - h));
                    this.Left = clampedLeft;
                    this.Top = clampedTop;
                }
                else
                {
                    this.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                }
            }
            catch
            {
                // fallback to center on any error
                try { this.WindowStartupLocation = WindowStartupLocation.CenterScreen; } catch { }
            }
        }

        private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            try
            {
                SaveWindowPosition();
            }
            catch { }
        }

        private void SaveWindowPosition()
        {
            try
            {
                // ensure resource dir exists
                if (!Directory.Exists(_resourcesDir)) Directory.CreateDirectory(_resourcesDir);

                var left = this.Left;
                var top = this.Top;

                var lines = new List<string>();
                if (File.Exists(ProfilesIniPath))
                {
                    lines = File.ReadAllLines(ProfilesIniPath).ToList();
                }

                // helper to set or add key
                void Upsert(string key, string value)
                {
                    var idx = lines.FindIndex(l => l.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase));
                    var entry = key + "=" + value;
                    if (idx >= 0) lines[idx] = entry; else lines.Add(entry);
                }

                Upsert("WindowLeft", left.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Upsert("WindowTop", top.ToString(System.Globalization.CultureInfo.InvariantCulture));

                // write atomically
                var temp = ProfilesIniPath + ".tmp";
                File.WriteAllText(temp, string.Join(Environment.NewLine, lines));
                File.Copy(temp, ProfilesIniPath, true);
                try { File.Delete(temp); } catch { }
            }
            catch (Exception ex)
            {
                // surface error to event log so user can see why saving failed
                try { SetEventLog("Window position save failed: " + ex.Message); } catch { }
            }
        }

        private void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ProfileCombo.SelectedItem == null) return;
            var sel = ProfileCombo.SelectedItem.ToString();
            if (sel == "-- 新規作成 --")
            {
                try
                {
                    // prevent creating when there are already 10 or more profile folders
                    if (Directory.Exists(_resourcesDir))
                    {
                        var count = Directory.GetDirectories(_resourcesDir).Length;
                        if (count >= 10)
                        {
                            MessageBox.Show("フォルダは既に10件以上存在します。10件までしか表示されません。","エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
                            // revert selection
                            if (!string.IsNullOrEmpty(_selectedProfileName)) ProfileCombo.SelectedItem = _selectedProfileName;
                            return;
                        }
                    }
                }
                catch { }
                var name = ShowNewProfileDialog();
                if (!string.IsNullOrEmpty(name))
                {
                    CreateProfile(name);
                }
                else
                {
                    // revert selection
                    if (!string.IsNullOrEmpty(_selectedProfileName)) ProfileCombo.SelectedItem = _selectedProfileName;
                }
                return;
            }

            // normal profile selected -> perform switch
            if (string.IsNullOrEmpty(sel)) return;
            // Prevent reacting to programmatic changes
            if (sel == _selectedProfileName) return;

            var msg = $"『{sel}』へ切り替えます。\n利用中のRSP_DropManager.txtが上書きされます。\n切り替え後はクライアントの再起動が必要です。続行しますか?";
            var res = MessageBox.Show(msg, "確認", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
            if (res != MessageBoxResult.OK)
            {
                // revert selection
                if (!string.IsNullOrEmpty(_selectedProfileName)) ProfileCombo.SelectedItem = _selectedProfileName;
                return;
            }

            try
            {
                var profilePath = Path.Combine(_resourcesDir, sel, "RSP_DropManager.txt");
                if (!File.Exists(profilePath))
                {
                    MessageBox.Show("選択フォルダに RSP_DropManager.txt が見つかりません。", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
                    if (!string.IsNullOrEmpty(_selectedProfileName)) ProfileCombo.SelectedItem = _selectedProfileName;
                    return;
                }
                if (string.IsNullOrEmpty(_filePath))
                {
                    MessageBox.Show("ゲームの RSP_DropManager.txt のパスが未設定です。", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                File.Copy(profilePath, _filePath, true);
                _selectedProfileName = sel;
                SaveSelectedProfileIni(sel);
                SetEventLog("切替完了: " + sel);
                // reload file into UI
                LoadFileAsync(_filePath);
            }
            catch (Exception ex)
            {
                SetEventLog("切替失敗: " + ex.Message);
                if (!string.IsNullOrEmpty(_selectedProfileName)) ProfileCombo.SelectedItem = _selectedProfileName;
            }
        }

        private void LoadFile(string path)
        {
            var res = FileService.LoadLines(path);
            _items = res.Items;
            _rawLines = res.RawLines;
            PopulateCategories();
        }

        private async void LoadFileAsync(string path)
        {
            SetEventLog("読み込み中...");
            try
            {
                // Load file off UI thread
                var res = await Task.Run(() => FileService.LoadLines(path));
                _items = res.Items;
                _rawLines = res.RawLines;

                // Let UI paint first: show minimal placeholder and notify
                this.Dispatcher.BeginInvoke(new Action(() =>
                {
                    CategoryList.ItemsSource = new System.Collections.Generic.List<string> { "読み込み中..." };
                    SetEventLog("読み込み完了: " + System.IO.Path.GetFileName(path));
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

                // Cancel any previous background grouping
                try { _groupCts?.Cancel(); } catch { }
                _groupCts = new System.Threading.CancellationTokenSource();
                var ct = _groupCts.Token;

                // Start low-priority background grouping after a short delay to let UI settle
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(150, ct).ConfigureAwait(false);
                        await StartBackgroundGroupingAsync(ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) { }
                }, ct);
            }
            catch (Exception ex)
            {
                SetEventLog("読み込み失敗: " + ex.Message);
            }
        }

        private async Task StartBackgroundGroupingAsync(System.Threading.CancellationToken ct)
        {
            try
            {
                var dict = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<ItemEntry>>();
                int processed = 0;
                foreach (var it in _items)
                {
                    if (ct.IsCancellationRequested) return;
                    if (!dict.TryGetValue(it.Category, out var list))
                    {
                        list = new System.Collections.Generic.List<ItemEntry>();
                        dict[it.Category] = list;
                    }
                    list.Add(it);
                    processed++;
                    // periodically yield to keep UI responsive
                    if ((processed & 0x3FF) == 0)
                    {
                        await Task.Yield();
                    }
                }

                // Replace groups reference atomically
                _groups = dict;

                // Publish result to UI thread at background priority
                await this.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        CategoryList.ItemsSource = _groups.Keys.OrderBy(k => k).ToList();
                        SetEventLog("カテゴリ準備完了");
                    }
                    catch (Exception ex)
                    {
                        SetEventLog("カテゴリ反映失敗: " + ex.Message);
                    }
                }), DispatcherPriority.Background);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                await this.Dispatcher.BeginInvoke(new Action(() => SetEventLog("カテゴリ構築失敗: " + ex.Message)), DispatcherPriority.Background);
            }
        }

        private void PopulateCategories()
        {
            // If groups already computed, use keys from dictionary
            if (_groups != null && _groups.Count > 0)
            {
                CategoryList.ItemsSource = _groups.Keys.OrderBy(k => k).ToList();
                return;
            }
            var groups = _items.GroupBy(x => x.Category).OrderBy(g => g.Key).Select(g => g.Key).ToList();
            CategoryList.ItemsSource = groups;
        }

        private string? GetSelectedCategory()
        {
            if (CategoryList.SelectedItem is string s)
            {
                return s;
            }
            return null;
        }

        private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var cat = GetSelectedCategory();
            if (cat == null) { ItemsList.ItemsSource = null; return; }
            if (_groups != null && _groups.TryGetValue(cat, out var list))
            {
                ItemsList.ItemsSource = list;
            }
            else
            {
                ItemsList.ItemsSource = _items.Where(x => x.Category == cat).ToList();
            }
        }

        

        private void ApplyStateToList(IEnumerable<ItemEntry> target, char state)
        {
            foreach (var it in target)
            {
                it.State = state;
            }
            // refresh UI
            var cat = GetSelectedCategory();
            if (cat != null)
            {
                ItemsList.ItemsSource = _items.Where(x => x.Category == cat).ToList();
            }
            SetEventLog($"状態を '{state}' に変更しました");
        }

        // [-] shown
        private void BtnMinusShown_Click(object sender, RoutedEventArgs e)
        {
            var cat = GetSelectedCategory();
            if (cat == null) { SetEventLog("カテゴリを選択してください"); return; }
            var items = _items.Where(x => x.Category == cat);
            ApplyStateToList(items, '-');
        }
        // [-] all
        private void BtnMinusAll_Click(object sender, RoutedEventArgs e)
        {
            var res = MessageBox.Show("全アイテムが[-]に切り替わります。\n良ければOKボタンを押してください","確認",MessageBoxButton.OKCancel);
            if (res != MessageBoxResult.OK) return;
            ApplyStateToList(_items, '-');
        }
        // [+] shown
        private void BtnPlusShown_Click(object sender, RoutedEventArgs e)
        {
            var cat = GetSelectedCategory();
            if (cat == null) { SetEventLog("カテゴリを選択してください"); return; }
            var items = _items.Where(x => x.Category == cat);
            ApplyStateToList(items, '+');
        }
        // [+] all
        private void BtnPlusAll_Click(object sender, RoutedEventArgs e)
        {
            var res = MessageBox.Show("全アイテムが[+]に切り替わります。\n良ければOKボタンを押してください","確認",MessageBoxButton.OKCancel);
            if (res != MessageBoxResult.OK) return;
            ApplyStateToList(_items, '+');
        }
        // [T] shown
        private void BtnTShown_Click(object sender, RoutedEventArgs e)
        {
            var cat = GetSelectedCategory();
            if (cat == null) { SetEventLog("カテゴリを選択してください"); return; }
            var items = _items.Where(x => x.Category == cat);
            ApplyStateToList(items, 'T');
        }
        // [T] all
        private void BtnTAll_Click(object sender, RoutedEventArgs e)
        {
            var res = MessageBox.Show("全アイテムが[T]に切り替わります。\n良ければOKボタンを押してください","確認",MessageBoxButton.OKCancel);
            if (res != MessageBoxResult.OK) return;
            ApplyStateToList(_items, 'T');
        }

        private void StateMinus_Click(object sender, RoutedEventArgs e)
        {
            if (GetItemFromSender(sender) is ItemEntry it)
            {
                it.State = '-';
                RefreshItems();
            }
        }
        private void StatePlus_Click(object sender, RoutedEventArgs e)
        {
            if (GetItemFromSender(sender) is ItemEntry it)
            {
                it.State = '+';
                RefreshItems();
            }
        }
        private void StateT_Click(object sender, RoutedEventArgs e)
        {
            if (GetItemFromSender(sender) is ItemEntry it)
            {
                it.State = 'T';
                RefreshItems();
            }
        }

        private ItemEntry? GetItemFromSender(object sender)
        {
            if (sender is FrameworkElement fe && fe.DataContext is ItemEntry it)
            {
                return it;
            }
            return null;
        }

        private void RefreshItems()
        {
            var cat = GetSelectedCategory();
            if (cat != null)
            {
                ItemsList.ItemsSource = _items.Where(x => x.Category == cat).ToList();
            }
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            // Ensure a profile is selected
            if (string.IsNullOrEmpty(_selectedProfileName) || _selectedProfileName == "-- 新規作成 --")
            {
                SetEventLog("プロファイルを選択してください");
                return;
            }

            if (string.IsNullOrEmpty(_filePath)) { SetEventLog("ゲーム側の保存先が未設定です"); return; }

            try
            {
                // profile file path
                var profileDir = Path.Combine(_appBaseDir, _selectedProfileName);
                var profileFile = Path.Combine(profileDir, "RSP_DropManager.txt");

                // ensure profile directory exists
                try { Directory.CreateDirectory(profileDir); } catch { }

                // save to profile file first
                FileService.SaveLines(profileFile, _rawLines, _items);

                // then save to game file (overwrite)
                FileService.SaveLines(_filePath, _rawLines, _items);

                SetEventLog($"保存しました (プロファイル: {_selectedProfileName})");
            }
            catch (Exception ex)
            {
                SetEventLog("保存に失敗: " + ex.Message);
            }
        }

        private void SearchButton_Click(object sender, RoutedEventArgs e)
        {
            var q = SearchBox.Text?.Trim();
            if (string.IsNullOrEmpty(q))
            {
                SuggestPopup.IsOpen = false;
                return;
            }
            var lower = q;
            var results = _items.Where(x => x.Id.Contains(lower) || x.Category.Contains(lower) || x.Name.Contains(lower))
                                .Take(10)
                                .ToList();
            if (results.Any())
            {
                SuggestList.ItemsSource = results.Select(x => $"{x.State} {x.Id} {x.Category} {x.Name}");
                SuggestList.Tag = results; // store corresponding items
                SuggestList.SelectedIndex = -1;
                SuggestPopup.IsOpen = true;
            }
            else
            {
                SuggestPopup.IsOpen = false;
            }
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            var q = SearchBox.Text?.Trim() ?? string.Empty;

            // hide if too short
            if (q.Length < _searchMinLength)
            {
                SuggestPopup.IsOpen = false;
                return;
            }

            // cancel previous pending search
            try { _searchCts?.Cancel(); } catch { }
            _searchCts = new System.Threading.CancellationTokenSource();
            var ct = _searchCts.Token;

            // debounce + perform search on background thread
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(_searchDebounceMs, ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested) return;

                    var query = q; // capture
                    var results = _items.Where(x => x.Id.Contains(query) || x.Category.Contains(query) || x.Name.Contains(query))
                                        .Take(10)
                                        .ToList();

                    if (ct.IsCancellationRequested) return;

                    this.Dispatcher.Invoke(() =>
                    {
                        if (results.Any())
                        {
                            SuggestList.ItemsSource = results.Select(x => $"{x.State} {x.Id} {x.Category} {x.Name}");
                            SuggestList.Tag = results;
                            SuggestList.SelectedIndex = -1;
                            SuggestPopup.IsOpen = true;
                        }
                        else
                        {
                            SuggestPopup.IsOpen = false;
                        }
                    });
                }
                catch (OperationCanceledException) { }
                catch { }
            }, ct);
        }

        private void SuggestList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (SuggestList.Tag is List<ItemEntry> list && SuggestList.SelectedIndex >= 0)
            {
                var it = list[SuggestList.SelectedIndex];
                // focus category and highlight
                // find the container generated for the category item and select it
                // select category directly (safer than relying on generated container)
                CategoryList.SelectedItem = it.Category;
                CategoryList_SelectionChanged(null, null);
                var sel = _items.FirstOrDefault(x => x.LineIndex == it.LineIndex);
                ItemsList.SelectedItem = sel;
                ItemsList.ScrollIntoView(sel);
                SuggestPopup.IsOpen = false;
            }
        }

        private void SuggestList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // single-click selection should navigate immediately
            if (SuggestList.Tag is List<ItemEntry> list && SuggestList.SelectedIndex >= 0)
            {
                var it = list[SuggestList.SelectedIndex];
                // select category directly (safer than relying on generated container)
                CategoryList.SelectedItem = it.Category;
                CategoryList_SelectionChanged(null, null);
                var sel2 = _items.FirstOrDefault(x => x.LineIndex == it.LineIndex);
                ItemsList.SelectedItem = sel2;
                ItemsList.ScrollIntoView(sel2);
                SuggestPopup.IsOpen = false;
            }
        }

        // old header click handler removed; ListBox handles row clicks natively
    }
}
