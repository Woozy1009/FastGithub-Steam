using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace FastGithub.UI
{
    /// <summary>
    /// MainWindow.xaml 的交互逻辑
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly System.Windows.Forms.NotifyIcon notifyIcon;
        private readonly DispatcherTimer githubAutoRefreshTimer;
        private readonly DispatcherTimer steamAutoRefreshTimer;
        private readonly DispatcherTimer autoUpdateTimer;
        /// <summary>
        /// 程序显示名（窗口标题、托盘提示、气泡通知共用）
        /// </summary>
        private const string FASTGITHUB_UI = "FastGithub.UI";

        /// <summary>
        /// 当前视图：0=主界面（流量+日志），1=设置，2=问答
        /// </summary>
        private int currentView;

        /// <summary>
        /// 启动后自动更新IP前的等待时间，留出后端加载驱动与首轮初始化的时间
        /// </summary>
        private static readonly TimeSpan startupRefreshDelay = TimeSpan.FromSeconds(15d);

        /// <summary>
        /// 启动后自动检查更新的等待时间
        /// </summary>
        private static readonly TimeSpan startupUpdateDelay = TimeSpan.FromSeconds(30d);

        /// <summary>
        /// 后台自动检查更新的间隔
        /// </summary>
        private static readonly TimeSpan autoUpdateInterval = TimeSpan.FromHours(12d);

        public MainWindow()
        {
            InitializeComponent();
            Program.MainWindowInstance = this;

            var upgrade = new System.Windows.Forms.MenuItem("检查更新(&U)");
            upgrade.Click += async (s, e) => await UpdateService.RunManualAsync(this);

            var refreshIp = new System.Windows.Forms.MenuItem("更新IP(&R)");
            refreshIp.Click += async (s, e) => await IpRefreshService.RunAsync();

            var settings = new System.Windows.Forms.MenuItem("设置(&S)");
            settings.Click += (s, e) =>
            {
                this.ShowView(1);
                this.Show();
                this.Activate();
                this.WindowState = WindowState.Normal;
            };

            var showMain = new System.Windows.Forms.MenuItem("主界面(&M)");
            showMain.Click += (s, e) =>
            {
                this.ShowView(0);
                this.Show();
                this.Activate();
                this.WindowState = WindowState.Normal;
            };

            var exit = new System.Windows.Forms.MenuItem("关闭应用(&C)");
            exit.Click += (s, e) => this.Close();

            var version = this.GetType().Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0];
            this.Title = $"{FASTGITHUB_UI} v{version}";
            this.notifyIcon = new System.Windows.Forms.NotifyIcon
            {
                Visible = true,
                Text = FASTGITHUB_UI,
                ContextMenu = new System.Windows.Forms.ContextMenu(new[] { showMain, refreshIp, upgrade, settings, exit }),
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Windows.Forms.Application.ExecutablePath)
            };

            this.notifyIcon.MouseClick += (s, e) =>
            {
                if (e.Button == System.Windows.Forms.MouseButtons.Left)
                {
                    this.Show();
                    this.Activate();
                    this.WindowState = WindowState.Normal;
                }
            };

            // 托盘气泡会先判断设置里的开关，所以先把订阅挂上再触发任何刷新
            IpRefreshService.Reported += this.OnRefreshReported;
            UpdateService.Reported += this.OnUpdateReported;
            // ApplicationSettingsBase 的PropertyChanged 是显式实现，必须转成接口再订阅
            ((INotifyPropertyChanged)Properties.Settings.Default).PropertyChanged += this.OnSettingChanged;

            this.githubAutoRefreshTimer = new DispatcherTimer();
            this.githubAutoRefreshTimer.Tick += async (s, e) => await this.OnSiteAutoRefreshTickAsync("github");
            this.ResetSiteAutoRefreshTimer("github");

            this.steamAutoRefreshTimer = new DispatcherTimer();
            this.steamAutoRefreshTimer.Tick += async (s, e) => await this.OnSiteAutoRefreshTickAsync("steam");
            this.ResetSiteAutoRefreshTimer("steam");

            this.autoUpdateTimer = new DispatcherTimer();
            this.autoUpdateTimer.Tick += async (s, e) => await this.OnAutoUpdateTickAsync();
            this.ResetAutoUpdateTimer();

            // 初始化快速设置面板：间隔从本地设置读，开关从后端读
            this.InitQuickSettings();

            if (Properties.Settings.Default.StartMinimized)
            {
                this.Hide();
            }

            if (Properties.Settings.Default.AutoRefreshOnStart)
            {
                this.RunStartupRefreshAsync();
            }
        }

        /// <summary>
        /// 启动后延迟自动更新一次IP
        /// </summary>
        /// <returns></returns>
        private async void RunStartupRefreshAsync()
        {
            await Task.Delay(startupRefreshDelay);
            await IpRefreshService.RunSiteAsync("github");
            await IpRefreshService.RunSiteAsync("steam");
        }

        /// <summary>
        /// 分站点自动更新间隔到期
        /// </summary>
        /// <param name="siteGroup"></param>
        /// <returns></returns>
        private async Task OnSiteAutoRefreshTickAsync(string siteGroup)
        {
            // 手动刷新期间不叠加另一次刷新
            if (IpRefreshService.IsRunning == true)
            {
                return;
            }

            await IpRefreshService.RunSiteAsync(siteGroup);
        }

        /// <summary>
        /// 按当前设置重建分站点自动更新定时器
        /// </summary>
        /// <param name="siteGroup"></param>
        public void ResetSiteAutoRefreshTimer(string siteGroup)
        {
            var timer = string.Equals(siteGroup, "steam", StringComparison.OrdinalIgnoreCase)
                ? this.steamAutoRefreshTimer
                : this.githubAutoRefreshTimer;
            timer.Stop();

            var hours = string.Equals(siteGroup, "steam", StringComparison.OrdinalIgnoreCase)
                ? Properties.Settings.Default.SteamRefreshHours
                : Properties.Settings.Default.GithubRefreshHours;
            if (hours <= 0)
            {
                return;
            }

            timer.Interval = TimeSpan.FromHours(hours);
            timer.Start();
        }

        /// <summary>
        /// 自动检查更新间隔到期
        /// </summary>
        private async Task OnAutoUpdateTickAsync()
        {
            if (Properties.Settings.Default.AutoUpdate == false)
            {
                this.autoUpdateTimer.Stop();
                return;
            }

            // 首次启动等待结束后切到固定间隔
            this.autoUpdateTimer.Interval = autoUpdateInterval;
            if (UpdateService.IsRunning == true)
            {
                return;
            }

            await this.RunAutoUpdateAsync();
        }

        /// <summary>
        /// 后台静默检查更新，发现新版本后自动下载、校验、替换并重启
        /// </summary>
        private async Task RunAutoUpdateAsync()
        {
            var result = await UpdateService.CheckAndPrepareAsync();
            if (result.Failed == true)
            {
                UpdateService.Log(result.Message);
                return;
            }
            if (result.HasUpdate == false || result.Plan == null)
            {
                return;
            }

            if (Properties.Settings.Default.ShowBalloon == true)
            {
                this.notifyIcon.ShowBalloonTip(3000, FASTGITHUB_UI, $"发现新版本 v{result.Version}，正在自动升级并重启…", System.Windows.Forms.ToolTipIcon.Info);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(1200d));
            try
            {
                UpdateService.LaunchApplyScript(result.Plan);
                System.Windows.Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                UpdateService.Log($"自动升级失败：{ex.Message}");
                UpdateService.Cleanup(result.Plan);
                this.ShowStatus($"自动升级失败：{ex.Message}");
            }
        }

        /// <summary>
        /// 重建自动检查更新定时器
        /// </summary>
        private void ResetAutoUpdateTimer()
        {
            this.autoUpdateTimer.Stop();
            if (Properties.Settings.Default.AutoUpdate == false)
            {
                return;
            }

            this.autoUpdateTimer.Interval = startupUpdateDelay;
            this.autoUpdateTimer.Start();
        }

        /// <summary>
        /// 设置项变化时同步定时器
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void OnSettingChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Properties.Settings.Default.GithubRefreshHours))
            {
                this.Dispatcher.Invoke(new Action(() => this.ResetSiteAutoRefreshTimer("github")));
            }
            else if (e.PropertyName == nameof(Properties.Settings.Default.SteamRefreshHours))
            {
                this.Dispatcher.Invoke(new Action(() => this.ResetSiteAutoRefreshTimer("steam")));
            }
            else if (e.PropertyName == nameof(Properties.Settings.Default.AutoUpdate))
            {
                this.Dispatcher.Invoke(new Action(this.ResetAutoUpdateTimer));
            }
        }

        /// <summary>
        /// 更新过程反馈
        /// </summary>
        private void OnUpdateReported(object sender, UpdateEventArgs e)
        {
            this.ShowStatus(e.Message);
        }

        /// <summary>
        /// IP刷新的反馈统一显示在状态栏，必要时弹托盘气泡
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void OnRefreshReported(object sender, IpRefreshEventArgs e)
        {
            this.ShowStatus(e.Message);

            if (e.IsFinal == true && Properties.Settings.Default.ShowBalloon == true)
            {
                this.notifyIcon.ShowBalloonTip(5000, FASTGITHUB_UI, e.Message, e.Icon);
            }
        }

        /// <summary>
        /// 临时提示：在状态栏位置短暂显示消息，几秒后恢复加速状态显示
        /// </summary>
        /// <param name="message"></param>
        private void ShowStatus(string message)
        {
            this.Dispatcher.Invoke(new Action(() =>
            {
                this.statusGithub.Text = message;
                this.statusSteam.Text = "";
                this.statusLatency.Text = "";
                this.statusUpdated.Text = "";

                // 几秒后恢复加速状态显示
                this.statusRestoreTimer?.Stop();
                this.statusRestoreTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5d) };
                this.statusRestoreTimer.Tick += (s, e) =>
                {
                    this.statusRestoreTimer?.Stop();
                    this.statusRestoreTimer = null;
                    _ = this.RefreshMainSiteStatusAsync();
                };
                this.statusRestoreTimer.Start();
            }));
        }

        /// <summary>
        /// 临时提示的恢复定时器
        /// </summary>
        private DispatcherTimer? statusRestoreTimer;

        /// <summary>
        /// 齿轮按钮：在主界面与设置间切换，再点一次返回主界面
        /// </summary>
        private void GearButton_Click(object sender, RoutedEventArgs e)
        {
            this.ShowView(this.currentView == 1 ? 0 : 1);
        }

        /// <summary>
        /// 切换视图：0=主界面，1=设置，2=问答
        /// </summary>
        /// <param name="view">目标视图</param>
        public void ShowView(int view)
        {
            this.currentView = view;
            this.mainView.Visibility = view == 0 ? Visibility.Visible : Visibility.Collapsed;
            this.settingsView.Visibility = view == 1 ? Visibility.Visible : Visibility.Collapsed;
            this.qaView.Visibility = view == 2 ? Visibility.Visible : Visibility.Collapsed;

            // 切回主界面时刷新加速服务状态
            if (view == 0)
            {
                _ = this.RefreshMainSiteStatusAsync();
            }
        }

        /// <summary>
        /// 初始化快速设置面板：间隔从本地设置读，开关从后端读
        /// </summary>
        private void InitQuickSettings()
        {
            // 间隔：本地设置
            this.SelectInterval(this.mainGithubIntervalComboBox, Properties.Settings.Default.GithubRefreshHours);
            this.SelectInterval(this.mainSteamIntervalComboBox, Properties.Settings.Default.SteamRefreshHours);

            // 开关：后端读取（异步，不阻塞构造）
            _ = this.LoadQuickSettingsSwitchesAsync();
        }

        /// <summary>
        /// 从后端读取站点开关状态并同步到快速设置面板
        /// </summary>
        private async Task LoadQuickSettingsSwitchesAsync()
        {
            try
            {
                var groups = await IpRefreshService.GetSiteGroupsAsync();
                if (groups.Count == 0)
                {
                    return;
                }

                this.Dispatcher.Invoke(new Action(() =>
                {
                    if (groups.TryGetValue("github", out var githubEnabled))
                    {
                        this.mainGithubEnabledCheckBox.IsChecked = githubEnabled;
                    }

                    if (groups.TryGetValue("steam", out var steamEnabled))
                    {
                        this.mainSteamEnabledCheckBox.IsChecked = steamEnabled;
                    }
                }));
            }
            catch (Exception)
            {
            }
        }

        /// <summary>
        /// 在间隔下拉框里选中指定小时数对应的项
        /// </summary>
        private void SelectInterval(ComboBox comboBox, int hours)
        {
            foreach (var item in comboBox.Items)
            {
                if (item is ComboBoxItem comboBoxItem && int.TryParse(comboBoxItem.Tag?.ToString(), out var value))
                {
                    if (value == hours)
                    {
                        comboBox.SelectedItem = comboBoxItem;
                        return;
                    }
                }
            }

            comboBox.SelectedIndex = 0;
        }

        /// <summary>
        /// 刷新状态栏：加速状态 + 域名/IP 数 + 延迟 + 更新时间，一行显示
        /// </summary>
        private async Task RefreshMainSiteStatusAsync()
        {
            try
            {
                var statuses = await IpRefreshService.GetSiteStatusAsync();
                statuses.TryGetValue("github", out var githubStatus);
                statuses.TryGetValue("steam", out var steamStatus);

                this.FillStatusBarItem(this.statusGithub, "GitHub", githubStatus);
                this.FillStatusBarItem(this.statusSteam, "Steam", steamStatus);

            // 延迟取两组的较大值（更保守）
                var latencyValues = new[] { githubStatus?.LatencyMs, steamStatus?.LatencyMs }
                    .Where(ms => ms.HasValue)
                    .Select(ms => ms!.Value)
                    .ToArray();
                this.statusLatency.Text = latencyValues.Length > 0
                    ? $"延迟 {latencyValues.Max():0} ms"
                    : "延迟 -";

                // 更新时间取两组的较新值
                var updatedValues = new[] { githubStatus?.LastRefreshed, steamStatus?.LastRefreshed }
                    .Where(t => t.HasValue)
                    .Select(t => t!.Value)
                    .ToArray();
                this.statusUpdated.Text = updatedValues.Length > 0
                    ? $"{updatedValues.Max():HH:mm} 更新"
                    : "未更新";
            }
            catch (Exception)
            {
                this.statusGithub.Text = "GitHub 后端未响应";
                this.statusSteam.Text = "";
                this.statusLatency.Text = "";
                this.statusUpdated.Text = "";
            }
        }

        /// <summary>
        /// 填充状态栏的单站点项：状态符号 + 域名/IP 数
        /// </summary>
        private void FillStatusBarItem(TextBlock target, string label, SiteGroupStatus? status)
        {
            if (status == null)
            {
                target.Text = $"{label} -";
                return;
            }

            // 有域名且有可用 IP 视为正常
            var symbol = (status.DomainCount > 0 && status.AddressCount > 0) ? "✓" : "⚠";
            target.Text = $"{label} {symbol} {status.DomainCount}域名/{status.AddressCount}IP";
        }

        /// <summary>
        /// 主界面快速设置：站点开关切换
        /// </summary>
        private async void MainSiteGroup_Changed(object sender, RoutedEventArgs e)
        {
            var checkBox = sender as CheckBox;
            var siteGroup = checkBox?.Tag as string;
            if (siteGroup == null)
            {
                return;
            }

            var enabled = checkBox.IsChecked ?? true;
            await IpRefreshService.SetSiteGroupAsync(siteGroup, enabled);
        }

        /// <summary>
        /// 主界面快速设置：GitHub 自动更新间隔
        /// </summary>
        private void MainGithubInterval_Changed(object sender, SelectionChangedEventArgs e)
        {
            var hours = this.GetSelectedHours(this.mainGithubIntervalComboBox);
            Properties.Settings.Default.GithubRefreshHours = hours;
            Properties.Settings.Default.Save();
            Program.ApplySiteAutoRefresh("github");
        }

        /// <summary>
        /// 主界面快速设置：Steam 自动更新间隔
        /// </summary>
        private void MainSteamInterval_Changed(object sender, SelectionChangedEventArgs e)
        {
            var hours = this.GetSelectedHours(this.mainSteamIntervalComboBox);
            Properties.Settings.Default.SteamRefreshHours = hours;
            Properties.Settings.Default.Save();
            Program.ApplySiteAutoRefresh("steam");
        }

        private int GetSelectedHours(ComboBox comboBox)
        {
            if (comboBox.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out var hours))
            {
                return hours;
            }

            return 0;
        }

        /// <summary>
        /// 主界面快速设置：立即更新 GitHub IP
        /// </summary>
        private async void MainRefreshGithub_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            if (button != null) button.IsEnabled = false;
            try
            {
                await IpRefreshService.RunSiteAsync("github");
            }
            finally
            {
                if (button != null) button.IsEnabled = true;
            }
        }

        /// <summary>
        /// 主界面快速设置：立即更新 Steam IP
        /// </summary>
        private async void MainRefreshSteam_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            if (button != null) button.IsEnabled = false;
            try
            {
                await IpRefreshService.RunSiteAsync("steam");
            }
            finally
            {
                if (button != null) button.IsEnabled = true;
            }
        }

        /// <summary>
        /// 从设置页进入问答页
        /// </summary>
        public void ShowQa()
        {
            this.ShowView(2);
        }

        /// <summary>
        /// 从问答页返回设置页
        /// </summary>
        public void BackToSettings()
        {
            this.ShowView(1);
        }

        /// <summary>
        /// 拦截最小化事件
        /// </summary>
        /// <param name="e"></param>
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var hwndSource = (HwndSource)PresentationSource.FromVisual(this);
            hwndSource.AddHook(WndProc);

            IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
            {
                const int WM_SYSCOMMAND = 0x112;
                const int SC_MINIMIZE = 0xf020;
                const int SC_CLOSE = 0xf060;

                if (msg == WM_SYSCOMMAND)
                {
                    if (wParam.ToInt32() == SC_MINIMIZE || wParam.ToInt32() == SC_CLOSE)
                    {
                        this.Hide();
                        handled = true;
                    }
                }
                return IntPtr.Zero;
            }
        }

        /// <summary>
        /// 关闭应用
        /// </summary>
        /// <param name="e"></param>
        protected override void OnClosed(EventArgs e)
        {
            this.githubAutoRefreshTimer.Stop();
            this.steamAutoRefreshTimer.Stop();
            this.autoUpdateTimer.Stop();
            IpRefreshService.Reported -= this.OnRefreshReported;
            UpdateService.Reported -= this.OnUpdateReported;
            ((INotifyPropertyChanged)Properties.Settings.Default).PropertyChanged -= this.OnSettingChanged;
            this.notifyIcon.Icon = null;
            this.notifyIcon.Dispose();
            base.OnClosed(e);
        }
    }
}


