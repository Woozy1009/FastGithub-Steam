using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FastGithub.UI
{
    /// <summary>
    /// IP刷新的一次反馈
    /// </summary>
    sealed class IpRefreshEventArgs : EventArgs
    {
        public IpRefreshEventArgs(string message, ToolTipIcon icon, bool isFinal)
        {
            this.Message = message;
            this.Icon = icon;
            this.IsFinal = isFinal;
        }

        /// <summary>
        /// 提示文本
        /// </summary>
        public string Message { get; }

        /// <summary>
        /// 提示图标
        /// </summary>
        public ToolTipIcon Icon { get; }

        /// <summary>
        /// 是否为最终结果，false表示只是过程中的进度反馈
        /// </summary>
        public bool IsFinal { get; }
    }

    /// <summary>
    /// 站点分组加速状态（对应后端 /site-status）
    /// </summary>
    sealed class SiteGroupStatus
    {
        public string SiteGroup { get; set; } = string.Empty;
        public int DomainCount { get; set; }
        public int AddressCount { get; set; }
        public DateTime? LastRefreshed { get; set; }
        public double? LatencyMs { get; set; }
        public System.Collections.Generic.List<HostsSourceStatus>? SourceStatus { get; set; }
    }

    /// <summary>
    /// 单个在线hosts源的刷新状态（对应后端 HostsSourceStatus）
    /// </summary>
    sealed class HostsSourceStatus
    {
        public string Url { get; set; } = string.Empty;
        public bool Success { get; set; }
        public int DomainCount { get; set; }
        public string? Error { get; set; }
        public DateTime RefreshedAt { get; set; }
    }

    /// <summary>
    /// 站点分组的每域名明细（对应后端 /site-detail）
    /// </summary>
    sealed class SiteGroupDetail
    {
        public string SiteGroup { get; set; } = string.Empty;
        public System.Collections.Generic.List<DomainDetail> Domains { get; set; } = new System.Collections.Generic.List<DomainDetail>();
        public System.Collections.Generic.List<HostsSourceStatus> Sources { get; set; } = new System.Collections.Generic.List<HostsSourceStatus>();
    }

    /// <summary>
    /// 单个域名的加速明细
    /// </summary>
    sealed class DomainDetail
    {
        public string Host { get; set; } = string.Empty;
        public int AddressCount { get; set; }
        public string? FastestAddress { get; set; }
        public double? LatencyMs { get; set; }
    }

    /// <summary>
    /// IP刷新的统一入口
    /// 托盘菜单、设置页按钮、自动定时器都走这里，避免三处各写一套请求与提示逻辑
    /// </summary>
    static class IpRefreshService
    {
        /// <summary>
        /// 刷新过程与结果的反馈
        /// </summary>
        public static event EventHandler<IpRefreshEventArgs>? Reported;

        /// <summary>
        /// 是否有刷新正在进行
        /// </summary>
        public static bool IsRunning { get; private set; }

        /// <summary>
        /// 上一次刷新完成的时间，从未刷新为null
        /// </summary>
        public static DateTime? LastCompletedTime { get; private set; }

        /// <summary>
        /// 上一次刷新是否成功
        /// </summary>
        public static bool LastSucceeded { get; private set; }

        /// <summary>
        /// 触发一次IP刷新
        /// </summary>
        /// <returns></returns>
        public static async Task RunAsync()
        {
            await RunCoreAsync(null, "IP", "IP更新", "refresh-ip");
        }

        /// <summary>
        /// 触发指定站点分组的IP刷新
        /// </summary>
        /// <param name="siteGroup">github 或 steam</param>
        /// <returns></returns>
        public static Task RunSiteAsync(string siteGroup)
        {
            var label = string.Equals(siteGroup, "steam", StringComparison.OrdinalIgnoreCase) ? "Steam" : "GitHub";
            return RunCoreAsync(siteGroup, label, $"{label} IP更新", $"refresh-site/{siteGroup}");
        }

        /// <summary>
        /// 刷新核心：siteGroup 为 null 时刷新全部
        /// </summary>
        private static async Task RunCoreAsync(string? siteGroup, string shortLabel, string actionLabel, string endpoint)
        {
            if (IsRunning == true)
            {
                Report($"{actionLabel}正在进行中，请稍候…", ToolTipIcon.Info, false);
                return;
            }

            IsRunning = true;
            try
            {
                Report($"正在{actionLabel}，请稍候…", ToolTipIcon.Info, false);

                var baseUri = await UiApi.GetBaseUriAsync();
                // 后端刷新有95秒预算，这里的超时必须大于它，否则后端还没返回就被UI取消
                using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(120d) };
                var requestTask = httpClient.GetStringAsync($"{baseUri}/{endpoint}");

                // 后端刷新较慢时先给一次反馈，避免点击后长时间没有任何提示
                var completedTask = await Task.WhenAny(requestTask, Task.Delay(TimeSpan.FromSeconds(3d)));
                if (completedTask != requestTask)
                {
                    Report($"{actionLabel}进行中，后端正在清空缓存并重新解析测速…", ToolTipIcon.Info, false);
                }

                var json = await requestTask;

                RefreshIpResult? result = null;
                try
                {
                    result = Newtonsoft.Json.JsonConvert.DeserializeObject<RefreshIpResult>(json);
                }
                catch (Newtonsoft.Json.JsonException)
                {
                }

                var message = $"已触发{actionLabel}，但后端未返回刷新结果（后端可能为旧版本）";
                var succeeded = false;

                if (result != null)
                {
                    if (string.IsNullOrEmpty(result.Error) == false)
                    {
                        message = $"{actionLabel}失败：{result.Error}";
                    }
                    else
                    {
                        succeeded = true;
                        message = result.TimedOut
                            ? $"{actionLabel}部分完成（超时结束）：{result.DomainCount}个域名、{result.AddressCount}个可用IP"
                            : $"{actionLabel}完成：{result.DomainCount}个域名、{result.AddressCount}个可用IP";

                        message += result.HostsUpdated == true
                            ? $"（在线hosts源{result.HostsDomainCount}个域名）"
                            : $"（在线hosts源更新失败：{result.HostsError}）";

                        if (result.TimedOut == true)
                        {
                            message += "；未完成的域名保留原IP，可稍后再次更新";
                        }
                    }
                }

                if (UiApi.Detected == false)
                {
                    message += "；未探测到新版后端，请确认 fastgithub.exe 已更新并正在运行";
                }

                Finish(message, succeeded ? ToolTipIcon.Info : ToolTipIcon.Warning, succeeded);
            }
            catch (TaskCanceledException)
            {
                Finish($"{actionLabel}超时：后端120秒内未返回，刷新可能仍在后台继续，稍后可直接使用", ToolTipIcon.Warning, false);
            }
            catch (Exception ex)
            {
                Finish($"{actionLabel}失败：{ex.Message}", ToolTipIcon.Error, false);
            }
            finally
            {
                IsRunning = false;
            }
        }

        /// <summary>
        /// 上报一次最终结果
        /// </summary>
        /// <param name="message"></param>
        /// <param name="icon"></param>
        /// <param name="succeeded"></param>
        private static void Finish(string message, ToolTipIcon icon, bool succeeded)
        {
            LastCompletedTime = DateTime.Now;
            LastSucceeded = succeeded;
            Report(message, icon, true);
        }

        /// <summary>
        /// 上报一次反馈
        /// </summary>
        /// <param name="message"></param>
        /// <param name="icon"></param>
        /// <param name="isFinal"></param>
        private static void Report(string message, ToolTipIcon icon, bool isFinal)
        {
            Reported?.Invoke(null, new IpRefreshEventArgs(message, icon, isFinal));
        }

        /// <summary>
        /// 获取各站点分组的加速状态
        /// </summary>
        /// <returns></returns>
        public static async Task<Dictionary<string, SiteGroupStatus>> GetSiteStatusAsync()
        {
            var result = new Dictionary<string, SiteGroupStatus>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var baseUri = await UiApi.GetBaseUriAsync();
                using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5d) };
                var json = await httpClient.GetStringAsync($"{baseUri}/site-status");
                // 后端返回字典格式 {"github":{...},"steam":{...}}，按字典反序列化
                var statuses = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, SiteGroupStatus>>(json);
                if (statuses != null)
                {
                    foreach (var item in statuses)
                    {
                        if (item.Value != null)
                        {
                            // 后端字典的键就是分组名，确保 SiteGroup 字段与键一致
                            if (string.IsNullOrEmpty(item.Value.SiteGroup))
                            {
                                item.Value.SiteGroup = item.Key;
                            }

                            result[item.Key] = item.Value;
                        }
                    }
                }
            }
            catch (Exception)
            {
            }

            return result;
        }

        /// <summary>
        /// 获取站点分组开关状态
        /// </summary>
        /// <returns></returns>
        public static async Task<Dictionary<string, bool>> GetSiteGroupsAsync()
        {
            var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var baseUri = await UiApi.GetBaseUriAsync();
                using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5d) };
                var json = await httpClient.GetStringAsync($"{baseUri}/site-groups");
                var groups = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, bool>>(json);
                if (groups != null)
                {
                    foreach (var item in groups)
                    {
                        result[item.Key] = item.Value;
                    }
                }
            }
            catch (Exception)
            {
            }

            return result;
        }

        /// <summary>
        /// 设置站点分组开关
        /// </summary>
        /// <param name="siteGroup">github 或 steam</param>
        /// <param name="enabled">是否启用</param>
        /// <returns>是否成功</returns>
        public static async Task<bool> SetSiteGroupAsync(string siteGroup, bool enabled)
        {
            try
            {
                var baseUri = await UiApi.GetBaseUriAsync();
                using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5d) };
                var content = new StringContent($"{{\"enabled\":{enabled.ToString().ToLower()}}}", System.Text.Encoding.UTF8, "application/json");
                var response = await httpClient.PostAsync($"{baseUri}/site-groups/{siteGroup}", content);
                return response.IsSuccessStatusCode;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 获取指定站点分组的每域名明细
        /// </summary>
        /// <param name="siteGroup">github 或 steam</param>
        /// <returns></returns>
        public static async Task<SiteGroupDetail?> GetSiteDetailAsync(string siteGroup)
        {
            try
            {
                var baseUri = await UiApi.GetBaseUriAsync();
                using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5d) };
                var json = await httpClient.GetStringAsync($"{baseUri}/site-detail/{siteGroup}");
                return Newtonsoft.Json.JsonConvert.DeserializeObject<SiteGroupDetail>(json);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
