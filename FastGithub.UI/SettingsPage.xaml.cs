using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace FastGithub.UI
{
    /// <summary>
    /// 设置页
    /// 所有改动立即写入当前用户的配置并即时生效，不提供"取消"语义，
    /// 这样主窗口的设置页与托盘右键打开的设置窗口共用同一份状态，不会出现两边取值不一致
    /// </summary>
    public partial class SettingsPage : UserControl
    {
        private const string FASTGITHUB_EXE = "fastgithub.exe";

        private bool loading = true;

        public SettingsPage()
        {
            InitializeComponent();
            this.LoadSettings();
            this.loading = false;
        }

        /// <summary>
        /// 把配置里的值读到控件上
        /// </summary>
        private void LoadSettings()
        {
            var settings = Properties.Settings.Default;
            this.autoStartCheckBox.IsChecked = settings.AutoStart;
            this.startMinimizedCheckBox.IsChecked = settings.StartMinimized;
            this.autoRefreshOnStartCheckBox.IsChecked = settings.AutoRefreshOnStart;
            this.autoUpdateCheckBox.IsChecked = settings.AutoUpdate;
            this.showBalloonCheckBox.IsChecked = settings.ShowBalloon;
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

        private void AutoStartCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (this.loading == true)
            {
                return;
            }

            var enabled = this.autoStartCheckBox.IsChecked ?? false;
            Properties.Settings.Default.AutoStart = enabled;
            Properties.Settings.Default.Save();
            Program.SetAutoStart(enabled);
        }

        private void StartMinimizedCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (this.loading == true)
            {
                return;
            }

            Properties.Settings.Default.StartMinimized = this.startMinimizedCheckBox.IsChecked ?? false;
            Properties.Settings.Default.Save();
        }

        private void AutoRefreshOnStartCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (this.loading == true)
            {
                return;
            }

            Properties.Settings.Default.AutoRefreshOnStart = this.autoRefreshOnStartCheckBox.IsChecked ?? false;
            Properties.Settings.Default.Save();
        }

        private void AutoUpdateCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (this.loading == true)
            {
                return;
            }

            Properties.Settings.Default.AutoUpdate = this.autoUpdateCheckBox.IsChecked ?? false;
            Properties.Settings.Default.Save();
        }

        private void ShowBalloonCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (this.loading == true)
            {
                return;
            }

            Properties.Settings.Default.ShowBalloon = this.showBalloonCheckBox.IsChecked ?? false;
            Properties.Settings.Default.Save();
        }

        /// <summary>
        /// <summary>
        /// 查看加速明细：拉取每域名明细与在线源状态，生成文本文件并用记事本打开（可复制）
        /// </summary>
        private async void OpenDetailButton_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            if (button != null) button.IsEnabled = false;
            try
            {
                var githubTask = IpRefreshService.GetSiteDetailAsync("github");
                var steamTask = IpRefreshService.GetSiteDetailAsync("steam");
                await Task.WhenAll(githubTask, steamTask);

                var content = this.BuildDetailText(await githubTask, await steamTask);
                var path = Path.Combine(Path.GetTempPath(), $"fgsteam-detail-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
                File.WriteAllText(path, content, System.Text.Encoding.UTF8);
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"生成加速明细失败：{ex.Message}", "查看加速明细", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                if (button != null) button.IsEnabled = true;
            }
        }

        /// <summary>
        /// 把两组的明细拼成可复制的文本
        /// </summary>
        private string BuildDetailText(SiteGroupDetail? github, SiteGroupDetail? steam)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"FG-Steam 加速明细  {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine(new string('=', 60));
            sb.AppendLine();

            this.AppendGroupDetail(sb, "GitHub", github);
            this.AppendGroupDetail(sb, "Steam", steam);

            return sb.ToString();
        }

        private void AppendGroupDetail(System.Text.StringBuilder sb, string label, SiteGroupDetail? detail)
        {
            sb.AppendLine($"【{label}】");
            if (detail?.Domains == null || detail.Domains.Count == 0)
            {
                sb.AppendLine("  暂无域名数据（后端未刷新或无可用域名）");
            }
            else
            {
                foreach (var domain in detail.Domains)
                {
                    var latency = domain.LatencyMs.HasValue ? $"  延迟 {domain.LatencyMs.Value:0} ms" : "";
                    var fastest = string.IsNullOrEmpty(domain.FastestAddress) ? "" : $"  最快 {domain.FastestAddress}";
                    sb.AppendLine($"  {domain.Host}  {domain.AddressCount} IP{latency}{fastest}");
                }
            }

            sb.AppendLine("  在线源：");
            if (detail?.Sources == null || detail.Sources.Count == 0)
            {
                sb.AppendLine("    暂无源数据");
            }
            else
            {
                foreach (var source in detail.Sources)
                {
                    var state = source.Success ? "✓" : "✗";
                    var info = source.Success ? $"{source.DomainCount} 域名" : source.Error;
                    sb.AppendLine($"    {state} {source.Url}  ({info})");
                }
            }

            sb.AppendLine();
        }

        private async void CheckUpdateButton_Click(object sender, RoutedEventArgs e)
        {
            this.checkUpdateButton.IsEnabled = false;
            try
            {
                await UpdateService.RunManualAsync(Window.GetWindow(this));
            }
            finally
            {
                this.checkUpdateButton.IsEnabled = true;
            }
        }

        private void OpenLogsButton_Click(object sender, RoutedEventArgs e)
        {
            this.OpenDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs"));
        }

        private void OpenConfigButton_Click(object sender, RoutedEventArgs e)
        {
            this.OpenDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "appsettings"));
        }

        private void OpenRootButton_Click(object sender, RoutedEventArgs e)
        {
            this.OpenDirectory(AppDomain.CurrentDomain.BaseDirectory);
        }

        private void OpenCacheButton_Click(object sender, RoutedEventArgs e)
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ipaddresses.json");
            if (File.Exists(path) == false)
            {
                MessageBox.Show("还没有生成 IP 缓存文件，执行一次「立即更新 IP」后再看。", "查看 IP 缓存", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"无法打开文件：{ex.Message}", "查看 IP 缓存", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>
        /// 打开问答页（切到问答视图）
        /// </summary>
        private void OpenQaButton_Click(object sender, RoutedEventArgs e)
        {
            if (Window.GetWindow(this) is MainWindow mainWindow)
            {
                mainWindow.ShowQa();
            }
        }

        /// <summary>
        /// 打开目录，不存在时给出提示而不是静默失败
        /// </summary>
        /// <param name="path"></param>
        private void OpenDirectory(string path)
        {
            if (Directory.Exists(path) == false)
            {
                MessageBox.Show($"目录不存在：{path}\n\n程序首次运行或使用自定义路径时可能出现，请确认程序是否已正常启动。", "打开目录", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                Process.Start("explorer.exe", $"\"{path}\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"无法打开目录：{ex.Message}", "打开目录", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
