using Microsoft.Extensions.Options;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;

namespace FastGithub.Configuration
{
    /// <summary>
    /// FastGithub配置
    /// </summary>
    public class FastGithubConfig
    {
        private SortedDictionary<DomainPattern, DomainConfig> domainConfigs;
        private ConcurrentDictionary<string, DomainConfig?> domainConfigCache;

        /// <summary>
        /// http代理端口
        /// </summary>
        public int HttpProxyPort { get; set; }

        /// <summary>
        /// 回退的dns
        /// </summary>
        public IPEndPoint[] FallbackDns { get; set; }

        /// <summary>
        /// 站点分组开关（github/steam），未配置时全部启用
        /// </summary>
        private Dictionary<string, bool> siteGroups = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// FastGithub配置
        /// </summary>
        /// <param name="options"></param>
        /// <param name="logger"></param>
        public FastGithubConfig(IOptionsMonitor<FastGithubOptions> options)
        {
            var opt = options.CurrentValue;

            this.HttpProxyPort = opt.HttpProxyPort;
            this.FallbackDns = opt.FallbackDns;
            this.domainConfigs = ConvertDomainConfigs(opt.DomainConfigs);
            this.domainConfigCache = new ConcurrentDictionary<string, DomainConfig?>();
            this.siteGroups = new Dictionary<string, bool>(opt.SiteGroups, StringComparer.OrdinalIgnoreCase);

            options.OnChange(opt => this.Update(opt));
        }

        /// <summary>
        /// 更新配置
        /// </summary>
        /// <param name="options"></param>
        private void Update(FastGithubOptions options)
        {
            this.HttpProxyPort = options.HttpProxyPort;
            this.FallbackDns = options.FallbackDns;
            this.domainConfigs = ConvertDomainConfigs(options.DomainConfigs);
            this.domainConfigCache = new ConcurrentDictionary<string, DomainConfig?>();
            this.siteGroups = new Dictionary<string, bool>(options.SiteGroups, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 配置转换
        /// </summary>
        /// <param name="domainConfigs"></param>
        /// <returns></returns>
        private static SortedDictionary<DomainPattern, DomainConfig> ConvertDomainConfigs(Dictionary<string, DomainConfig> domainConfigs)
        {
            var result = new SortedDictionary<DomainPattern, DomainConfig>();
            foreach (var kv in domainConfigs)
            {
                result.Add(new DomainPattern(kv.Key), kv.Value);
            }
            return result;
        }

        /// <summary>
        /// 是否匹配指定的域名
        /// </summary>
        /// <param name="domain"></param>
        /// <returns></returns>
        public bool IsMatch(string domain)
        {
            if (this.TryGetDomainConfig(domain, out _) == false)
            {
                return false;
            }

            // 站点分组关闭时不拦截该域名
            return this.IsSiteEnabled(GetSiteGroup(domain));
        }

        /// <summary>
        /// GitHub 系域名后缀清单：站点分组判定用"是否匹配这些后缀"，
        /// 替代脆弱的 Contains("github") 字符串匹配（后者会把不含 github 的第三方域名误判）。
        /// </summary>
        private static readonly string[] githubDomainSuffixes =
        {
            "github.com",
            "github.io",
            "githubusercontent.com",
            "githubassets.com",
            "githubapp.com",
            "githubstatus.com",
            "github.blog",
            "github.community",
            "github.dev",
            "vscode.dev",
        };

        /// <summary>
        /// 获取域名所属的站点分组：匹配 GitHub 系后缀的归 github，其余归 steam。
        /// 这是站点分组的单一事实源，DomainResolve 层的分组判定也与此保持一致。
        /// </summary>
        /// <param name="domain">域名</param>
        /// <returns>分组名</returns>
        public static string GetSiteGroup(string domain)
        {
            foreach (var suffix in githubDomainSuffixes)
            {
                if (string.Equals(domain, suffix, StringComparison.OrdinalIgnoreCase) ||
                    domain.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return "github";
                }
            }

            return "steam";
        }

        /// <summary>
        /// 站点分组是否启用（未配置的分组默认启用）
        /// </summary>
        /// <param name="group">分组名</param>
        /// <returns></returns>
        public bool IsSiteEnabled(string group)
        {
            return this.siteGroups.TryGetValue(group, out var enabled) ? enabled : true;
        }

        /// <summary>
        /// 获取全部站点分组及其启用状态
        /// </summary>
        /// <returns></returns>
        public Dictionary<string, bool> GetSiteGroups()
        {
            var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
            {
                ["github"] = this.IsSiteEnabled("github"),
                ["steam"] = this.IsSiteEnabled("steam"),
            };
            return result;
        }

        /// <summary>
        /// 尝试获取域名配置
        /// </summary>
        /// <param name="domain"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public bool TryGetDomainConfig(string domain, [MaybeNullWhen(false)] out DomainConfig value)
        {
            value = this.domainConfigCache.GetOrAdd(domain, GetDomainConfig);
            return value != null;

            DomainConfig? GetDomainConfig(string domain)
            {
                var key = this.domainConfigs.Keys.FirstOrDefault(item => item.IsMatch(domain));
                return key == null ? null : this.domainConfigs[key];
            }
        }

        /// <summary>
        /// 获取所有域名表达式
        /// </summary>
        /// <returns></returns>
        public DomainPattern[] GetDomainPatterns()
        {
            return this.domainConfigs.Keys.ToArray();
        }

        /// <summary>
        /// 展开指定站点分组的所有域名为具体主机名（443端口）
        /// 用于冷启动时预填充解析器端点池：dnsEndPointAddress 是懒加载的，
        /// 分组刷新若只遍历已有条目，刚启动时会测不到任何域名。
        ///
        /// 展开规则（明确设计，非缺陷）：
        /// - 精确模式（api.github.com）：全部预填充；
        /// - 通配符模式（*.steamcommunity.com）：只展开基础域名（steamcommunity.com），
        ///   其子域（community.steamcommunity.com 等）无法穷举，由实际请求触发懒加载补进候选池。
        /// 因此冷启动后首次"分组刷新"测到的是基础域名+精确子域，运行一段时间后候选池自然完整。
        /// </summary>
        /// <param name="siteGroup">站点分组名</param>
        /// <returns>该分组的域名端点集合</returns>
        public IEnumerable<DnsEndPoint> GetSiteGroupEndPoints(string siteGroup)
        {
            var result = new List<DnsEndPoint>();
            foreach (var pattern in this.domainConfigs.Keys)
            {
                var patternText = pattern.ToString();
                // 用统一的站点分组判定（匹配 GitHub 系后缀），与 GetSiteGroup 保持一致
                var group = GetSiteGroup(patternText);
                if (string.Equals(group, siteGroup, StringComparison.OrdinalIgnoreCase) == false)
                {
                    continue;
                }

                // 通配符模式取基础域名（*.github.com -> github.com），精确模式直接用
                var host = patternText.StartsWith("*.", StringComparison.OrdinalIgnoreCase)
                    ? patternText.Substring(2)
                    : patternText;
                if (string.IsNullOrEmpty(host) || host.Contains('*'))
                {
                    continue;
                }

                result.Add(new DnsEndPoint(host, 443));
            }

            return result;
        }
    }
}
