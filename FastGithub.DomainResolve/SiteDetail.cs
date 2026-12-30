using System.Collections.Generic;

namespace FastGithub.DomainResolve
{
    /// <summary>
    /// 站点分组的每域名明细（供设置页详细状态展示）
    /// </summary>
    public sealed class SiteGroupDetail
    {
        /// <summary>
        /// 分组名（github/steam）
        /// </summary>
        public string SiteGroup { get; set; } = string.Empty;

        /// <summary>
        /// 每域名明细列表
        /// </summary>
        public List<DomainDetail> Domains { get; set; } = new();

        /// <summary>
        /// 关联的在线源状态
        /// </summary>
        public List<HostsSourceStatus> Sources { get; set; } = new();
    }

    /// <summary>
    /// 单个域名的加速明细
    /// </summary>
    public sealed class DomainDetail
    {
        /// <summary>
        /// 域名
        /// </summary>
        public string Host { get; set; } = string.Empty;

        /// <summary>
        /// 当前可用 IP 数量
        /// </summary>
        public int AddressCount { get; set; }

        /// <summary>
        /// 当前最快的 IP（候选列表首位）
        /// </summary>
        public string? FastestAddress { get; set; }

        /// <summary>
        /// 该域名的探测延迟（毫秒），无数据为 null
        /// </summary>
        public double? LatencyMs { get; set; }
    }
}