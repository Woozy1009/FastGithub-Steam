using System;
using System.Collections.Generic;
using System.Net;

namespace FastGithub.Configuration
{
    /// <summary>
    /// FastGithub的配置
    /// </summary>
    public class FastGithubOptions
    {
        /// <summary>
        /// http代理端口
        /// </summary>
        public int HttpProxyPort { get; set; } = 38457;

        /// <summary>
        /// 回退的dns
        /// </summary>
        public IPEndPoint[] FallbackDns { get; set; } = Array.Empty<IPEndPoint>();

        /// <summary>
        /// 代理的域名配置
        /// </summary>
        public Dictionary<string, DomainConfig> DomainConfigs { get; set; } = new();

        /// <summary>
        /// 启用的站点分组：键为分组名（github/steam），值为是否启用。
        /// 未列出的分组默认启用。分组与域名的归属由 DomainConfigs 的键推断
        /// （含 github 的归 GitHub 组，其余 Steam 相关域名归 Steam 组）。
        /// </summary>
        public Dictionary<string, bool> SiteGroups { get; set; } = new();
    }
}
