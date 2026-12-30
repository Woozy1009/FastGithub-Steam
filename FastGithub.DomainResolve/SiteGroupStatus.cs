using System;

namespace FastGithub.DomainResolve
{
    /// <summary>
    /// 站点分组加速状态
    /// </summary>
    public sealed class SiteGroupStatus
    {
        /// <summary>
        /// 分组名（github/steam）
        /// </summary>
        public string SiteGroup { get; set; } = string.Empty;

        /// <summary>
        /// 该分组的域名数量
        /// </summary>
        public int DomainCount { get; set; }

        /// <summary>
        /// 该分组当前可用IP总数
        /// </summary>
        public int AddressCount { get; set; }

        /// <summary>
        /// 最近一次该分组刷新完成的时间，未刷新过为 null
        /// </summary>
        public DateTime? LastRefreshed { get; set; }

        /// <summary>
        /// 该分组的聚合探测延迟（毫秒，各域名延迟的中位数），无数据为 null
        /// </summary>
        public double? LatencyMs { get; set; }

        /// <summary>
        /// 该分组关联的在线源状态（最近一次成功刷新的结果）
        /// </summary>
        public System.Collections.Generic.List<HostsSourceStatus>? SourceStatus { get; set; }
    }
}
