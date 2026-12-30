# FastGithub-Steam

![Version](https://img.shields.io/badge/version-2.7.3-steam-blue)
![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20Linux%20%7C%20macOS-informational)
![Framework](https://img.shields.io/badge/.NET-7.0-512BD4)
![UI](https://img.shields.io/badge/UI-WPF%20(net45)-9E9E9E)
![License](https://img.shields.io/badge/license-MIT-green)

基于 [yuan71058/FastGithub](https://github.com/yuan71058/FastGithub) 开发，在此基础上增加了 **Steam 加速支持**。

感谢原作者 yuan71058 提供优秀的开源项目。

GitHub + Steam 加速工具：解决 GitHub 打不开、Steam 社区/商店无法访问、头像与 Releases 无法加载、`git clone` / `pull` / `push` 失败等问题。

无需在浏览器里手动设置代理，Windows 下通过内核级数据包拦截实现**透明加速**（无管理员权限时自动降级为本地 HTTP 正向代理 + PAC），Linux / macOS 下以本地正向代理方式工作。

---

## 仓库与下载

| 平台 | 仓库地址 | 发行版下载 |
|------|----------|-----------|
| **GitHub** | <https://github.com/Woozy1009/FastGithub-Steam> | <https://github.com/Woozy1009/FastGithub-Steam/releases> |

问题反馈与提交 Issue：<https://github.com/Woozy1009/FastGithub-Steam/issues>

---

## 目录

- [解决的问题](#解决的问题)
- [工作原理](#工作原理)
- [功能特性](#功能特性)
- [快速开始](#快速开始)
- [端口与路径速查](#端口与路径速查)
- [配置说明](#配置说明)
- [桌面界面](#桌面界面)
- [注意事项（重要）](#注意事项重要)
- [常见问题](#常见问题)
- [构建与开发](#构建与开发)
- [免责声明与许可证](#免责声明与许可证)
- [更新日志](#更新日志)

---

## 解决的问题

| 症状 | 原因 | 处理方式 |
|------|------|---------|
| github.com 打不开、超时 | DNS 污染 / 解析到不可达 IP | 加密 DNS + 多 IP 测速，自动选最快线路 |
| steamcommunity.com / store.steampowered.com 打不开 | Steam 域名被阻断 | Steam 站点分组 + 独立 IP 测速 + 种子 IP 兜底 |
| 头像、js/css 加载不出 | raw / assets 域名被干扰 | 域名级代理 + CDN 资源替换 |
| Releases 上传下载失败 | 大文件连接被重置 | 连接级隧道转发 + 持续 IP 测速切换 |
| `git clone` 慢或失败 | HTTPS / SSH / Git 协议受阻 | 同时代理 443 / 22 / 9418 |
| 证书不受信任 | 本地自签 CA | 首次运行生成 CA 并自动安装到系统信任库 |

---

## 工作原理

```
应用 / 浏览器
   │
   ├─[Windows] DNS 拦截：WinDivert 捕获 UDP:53，匹配域名 → 伪造 127.0.0.1 响应
   ├─[Windows] TCP 重写：WinDivert 改写 loopback 端口 80/443/22/9418 → 本地监听端口
   │
   ▼
Kestrel 反向代理（TLS 中间人 + YARP 转发 + SSH/Git 隧道）
   │
   ▼
自定义 HttpClient（加密 DNS 解析 → 最快 IP → TLS SNI 处理 → 连接上游）
   │
   ▼
上游服务器（github.com / steamcommunity.com 等，最优 IP）
```

**IP 选路**：后台服务每 60 秒对已知 IP 做两段探测——**TCP 连接 + TLS 握手**（共用 4 秒超时），之后按域名族继续做 **HTTP 响应层校验**：全部通过才进入延迟排序（时延只算 TCP+TLS），按延迟升序返回，结果持久化到 `ipaddresses.json`。

**IP 来源优先级**：在线 hosts 源覆盖的域名**优先使用 hosts 源 IP**，并追加内置候选池与官方 meta 候选；hosts 与内置候选都不可用时才回退 DNS；hosts 源未覆盖的域名走 DNS。

**平台差异**

| 能力 | Windows | Linux / macOS |
|------|---------|---------------|
| DNS 劫持 | WinDivert 内核级拦截 | 不使用（依赖系统代理） |
| TCP 端口重写 | WinDivert 内核级改写 | 不使用 |
| 监听方式 | 管理员模式：本地 2000 起（HTTP）、2001 起（HTTPS）、3000 起（SSH）、9418 透明反向代理；非管理员 PAC 降级模式：本地 HTTP 正向代理 38457 + 内部端口 45678 提供 `/proxy.pac` | `HttpProxyPort`（默认 38457）正向代理 |
| CA 证书安装 | 自动（本机证书存储；无权限时退回当前用户受信任根） | Linux 自动（需 root）；macOS 需手动信任 |
| 额外配置 | 管理员模式无需设置系统代理；PAC 降级模式自动写入当前用户 `AutoConfigURL`（退出时恢复） | 需手动设置系统代理 |

---

## 功能特性

- 域名纯净 IP 解析 + IP 测速，自动选择最快线路
- 可用性以 **TCP + TLS 握手 + 按域名族 HTTP 响应层校验**判定，避免把 TCP/TLS 能通但返回错误站点的假边缘 IP 选为最快；假边缘按「域名+IP」拉黑 15 分钟
- 请求阶段失败或慢连接按域名熔断 30 秒并作废该 IP 的历史测速记录，并通过首字节（10s）/读取空闲（15s）/吞吐窗口（20s 至少 2KB）/写入（20s）看门狗中断切换候选；请求阶段失败后立即对该域名做定向恢复探测（8 秒冷却、18 秒预算、独立并发槽），秒级换到可用入口；GET/HEAD/OPTIONS 最多重试 3 次
- 出站连接在 14 秒预算内多轮重枚举候选重试，单 IP 握手超时 4 秒，抖动线路下不直接 502
- GitHub 核心域名（github / api / gist / codeload）内置候选 IP 池兜底，并每 6 小时同步 `api.github.com/meta` 官方网段；Fastly 托管的 `*.githubusercontent.com`、`github.githubassets.com`、`*.github.io` 追加 anycast 候选；`uploads.github.com` 使用独立边缘种子
- **Steam 核心域名（steamcommunity.com、store.steampowered.com、api.steampowered.com 等）内置种子 IP 兜底**，独立站点分组与测速
- 候选池按域名族隔离，探测缓存按「域名+IP」隔离；候选超过 16 个时按 /24（IPv6 按 /48）网段分散取样
- IPv6 路由闸门：仅 raw/用户内容与 Pages 族在本机具备 IPv6 出网路由时启用 IPv6 种子，主站与上传入口保持 IPv4
- Windows 非管理员自动降级为本地 HTTP 代理 + PAC 模式（不加载 WinDivert 驱动，退出时恢复原代理设置），管理员可用 `FASTGITHUB_PAC_FALLBACK=1` 强制验证
- 自动升级：读取 `latest.json` 清单（GitHub 域名自动尝试国内镜像，清单总预算 35 秒），按版本比较后选择 `win-x64` 资产；下载支持 `Range` 断点续传，强制校验 `size` 与 SHA-256；校验通过后由独立 PowerShell 脚本等待进程退出、备份并替换程序文件（保留 `appsettings*` 配置）后自动重启。托盘右键「检查更新」直接执行该流程，设置页可开关「自动检查并安装更新」（默认开启：启动约 30 秒后首次检查，之后每 12 小时一次）
- 在线 hosts 源解析：覆盖的域名优先使用 hosts 源 IP 并追加内置候选，未覆盖的走 DNS 回退；`codeload.github.com` 不使用第三方 hosts 源（避免混入主站边缘 IP）
- DNS 回退并行查询：优先本地 dnscrypt-proxy，无结果再并行问公共 DNS；DNS 结果只取 IPv4，IPv6 仅按上述路由闸门对受控种子启用
- 刷新与后台测速互斥：手动刷新会抢占自动刷新/后台测速；请求失败触发的自动刷新会先取消后台周期测速并最多等 5 秒拿锁（拿不到则跳过且不消耗冷却），预算 95 秒、冷却 90 秒；后台周期测速预算 60 秒；hosts 拉取与测速并行，不阻塞刷新
- 连接池卫生：出站连接 60 秒寿命、30 秒空闲回收，允许按需开多条 HTTP/2 连接并在活动请求期间 25 秒保活心跳（10 秒超时），网络抖动后的半开连接会自动出池
- 全局探测并发上限 16（另有 12 个独立槽专供单域名定向恢复探测，避免被整轮测速饿死），避免刷新探测本身把拥塞线路打垮
- 域名级 TLS 配置：是否发送 SNI、SNI 模板、忽略证书名不匹配
- Google CDN 资源替换，解决国外站点 js/css 加载失败
- HTTPS / HTTP / SSH / Git 协议全支持
- 开机自启（可选）、启动后最小化（可选）
- 系统托盘常驻：更新 IP / 检查更新 / 设置 / 关闭应用
- 托盘「更新IP」仅从在线 hosts 源刷新；无法连接任何 IP 时自动触发完整刷新
- 实时流量统计与日志查看

---

## 快速开始

### Windows（推荐）

1. 下载发布包并解压 —— [GitHub Releases](https://github.com/Woozy1009/FastGithub-Steam/releases)，选 `fastgithub-win-x64.zip`
2. 解压后直接运行 `FastGithub.UI.exe`：推荐**以管理员身份**启动以加载驱动并启用透明加速；非管理员启动会自动降级为本地 HTTP 代理 + PAC 模式，无需安装驱动或手动设置系统代理
3. 界面切到「设置」页（或托盘右键 →「设置」），按需开启开机自启、自动更新 IP 等选项

Windows 下（管理员透明模式或自动 PAC 降级模式）无需手动配置系统代理，浏览器与 git 即可生效。

### Windows 服务

```bash
fastgithub.exe start   # 安装并启动服务
fastgithub.exe stop    # 停止并卸载服务
```

### Linux

```bash
sudo ./fastgithub
# 设置系统代理或自动代理（PAC）：http://127.0.0.1:38457
```

```bash
sudo ./fastgithub start   # 安装并启动 systemd 服务
sudo ./fastgithub stop    # 停止并删除 systemd 服务
```

### macOS

1. 若提示开发者未验证：`sudo xattr -d com.apple.quarantine *.*`
2. 运行 `fastgithub`，目录内会生成 `cacert/`
3. 双击 `cacert/fastgithub.cer`，在钥匙串中展开「信任」并选择「始终信任」
4. 设置系统代理：`http://127.0.0.1:38457`

---

## 端口与路径速查

| 端口 | 平台 | 说明 |
|------|------|------|
| 2000 起 | Windows（透明拦截模式） | HTTP 反向代理（被占用时向后顺延，并在日志中提示） |
| 2001 起 | Windows（透明拦截模式） | HTTPS 反向代理（在 HTTP 端口之后继续分配） |
| 3000 起 | Windows（透明拦截模式） | SSH 反向代理（客户端仍连 `github.com:22`，被占用时向后顺延并提示） |
| 9418 | Windows（透明拦截模式） | Git 协议反向代理 |
| 45678 | Windows | **UI 内部通信**（`/ping`、`/flowStatistics`、`/refresh-ip`）及 PAC 降级模式的 `/proxy.pac`；不是代理端口，被占用时向上顺延，UI 会自动探测 |
| 38457 | Linux / macOS、Windows PAC 降级模式 | HTTP 正向代理端口（`HttpProxyPort`），同时作为 UDP 日志默认端口 |
| 5533 起 | 全平台 | 本地 `dnscrypt-proxy` 加密 DNS（自动选取可用端口） |

| 路径 | 说明 |
|------|------|
| `cacert/fastgithub.cer`（Linux 为 `.crt`） | 自签 CA 证书，每机独立 |
| `cacert/fastgithub.key` | CA 私钥，**切勿泄露** |
| `appsettings.json` / `appsettings/*.json` | 主配置与按域名分组的子配置 |
| `logs/log.txt` | 运行日志（按天滚动） |
| `dnsendpoints.json` | 已测速端点的持久化缓存 |
| `ipaddresses.json` | 已验证 IP 快照（带版本标记，版本升级后自动失效重解析） |
| `githubmeta.txt` | `api.github.com/meta` 官方网段本地缓存 |
| `pac-fallback.state` | Windows PAC 降级模式保存的原代理设置，用于退出时恢复 |
| `%AppData%\WindivertDotnet\v222\x64\` | Windows 驱动释放目录（见下节） |

---

## 配置说明

主配置 `appsettings.json`：

```jsonc
{
  "FastGithub": {
    "HttpProxyPort": 38457,
    "FallbackDns": [
      "223.5.5.5:53",
      "210.2.4.8:53",
      "180.76.76.76:53",
      "119.29.29.29:53",
      "8.8.8.8:53"
    ],
    "DomainConfigs": {
      "*.github.com": {
        "TlsSni": false,
        "TlsIgnoreNameMismatch": true
      }
    }
  }
}
```

`appsettings/` 下的 `appsettings.*.json` 为按站点分组的子配置（github、steam 等），**新增或修改后需重启应用才生效**。

`appsettings.steam.json` 已预置 Steam 核心域名（steamcommunity.com、store.steampowered.com、api.steampowered.com 等），开启 Steam 分组后即可加速。

---

## 桌面界面

`FastGithub.UI.exe` 为系统托盘应用，左键单击恢复窗口，右键菜单：

| 菜单项 | 说明 |
|--------|------|
| 更新IP(&R) | 请求 `/refresh-ip`，清空 IP 与 DNS 解析缓存后重新测速 |
| 检查更新(&U) | 检测新版本，在程序内下载、校验 SHA-256 与大小，确认后自动重启并替换，不打开浏览器 |
| 设置(&S) | 打开设置窗口 |
| 关闭应用(&C) | 退出（会同时结束后端 `fastgithub.exe`） |

界面包含四个标签页：实时流量图表、运行日志、使用说明与常见问题、设置。最小化与关闭按钮均隐藏到托盘，不会真正退出。

### 设置页

设置项立即生效，保存在当前用户的配置里，不需要重启程序。托盘右键的「设置」打开的是同一个控件，两处状态始终一致。

---

## 注意事项（重要）

### Windows 驱动加载 (WinDivert)

Windows 上启动 FastGithub 后，会加载驱动：

```
C:\Users\<用户名>\AppData\Roaming\WindivertDotnet\v222\x64\WinDivert64.sys
```

**为什么？**

FastGithub 要在不改系统代理的前提下劫持流量，必须在内核层拦截并改写数据包，这依赖开源驱动 **WinDivert**。

**影响范围**：驱动只处理匹配过滤器的数据包——出站的 UDP 53（且域名命中配置）以及本机 loopback 上的 80/443/22/9418 TCP 连接，不会劫持其它流量。

**权限要求**：加载内核驱动需要管理员权限。需要完整透明加速时请以管理员身份运行 `FastGithub.UI.exe`；Windows 非管理员运行时自动降级为本地 HTTP 代理 + PAC（不加载 WinDivert 驱动，写入当前用户 `AutoConfigURL` 并在退出时恢复）；服务模式下由 SYSTEM 账户加载。

**杀软 / EDR 误报**：WinDivert 具备内核级抓包与改包能力，常被安全软件标记为风险驱动甚至拦截加载，导致 FastGithub 启动失败。如确认使用本软件，请将上述目录、`FastGithub.UI.exe`、`fastgithub.exe` 加入白名单。

**卸载与清理**：正常退出时驱动会自动卸载并删除；若进程被强杀导致残留，可手动清理：

```powershell
sc query type= driver | findstr /i windivert   # 查看残留驱动服务
sc delete WinDivert                            # 删除（服务名以查询结果为准）
rd /s /q "$env:AppData\WindivertDotnet"        # 删除释放目录，下次启动会自动重建
```

> [!WARNING]
> 卸载程序或删除发布目录前，请先退出 FastGithub（托盘右键「关闭应用」或 `fastgithub.exe stop`），否则驱动会残留。

### CA 证书与流量安全

- 首次运行会在 `cacert/` 生成**本机会话独立的自签 CA**（约 10 年有效期），服务器证书按域名动态签发（约 1 年）。
- Windows / Linux（root）会自动安装并信任该 CA；macOS 需手动设置「始终信任」。
- 这意味着本机 HTTPS 流量会被本地代理终结再转发，属于设计行为。**请勿将 `cacert/fastgithub.key` 私钥泄露给他人**，也不要把 `cacert` 目录复制到不受信任的机器使用。
- 不使用本软件时，可从系统证书存储中移除名为 `FastGithub` 的 CA。

### 系统代理与 hosts 冲突

- Windows 管理员模式启动时会把配置的域名追加到注册表 `HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings` 的 `ProxyOverride`（退出时移除）。若系统已设置了全局代理，这些域名可能仍走原代理，此时日志会输出「由于系统设置了代理 … 无法加速 …」的提示。
- Windows PAC 降级模式会临时将当前用户 `AutoConfigURL` 设为 `http://127.0.0.1:45678/proxy.pac` 并把 `ProxyEnable` 置 0；退出时按 `pac-fallback.state` 恢复原值。仅对使用 WinINet 系统代理的浏览器/组件生效。
- 启动时若 `hosts` 文件中存在命中配置的域名条目，会被**注释掉**（行首加 `# `）以避免冲突（PAC 降级模式不修改 hosts）。

---

## 常见问题

**浏览器提示 `ERR_CONNECTION_TIMED_OUT`、一直打不开 GitHub**

按以下顺序排查：

1. 确认托盘 FastGithub 正在运行；关闭 `FastGithub.UI.exe` 窗口会同时结束后端进程，重新运行 `FastGithub.UI.exe` 即可。
2. 查看 `logs/log.txt`：如果出现多个公共 DNS 连续查询失败，或 `avatars.githubusercontent.com`、`github.githubassets.com` 等 Fastly 段超时/502，属于当前线路短时抖动，通常 1~2 分钟恢复。
3. 线路恢复后旧的错误页不会自动重载，按 `Ctrl+R` 重新加载；如果之前访问过源码 zip 或旧的 codeload 301，请清除 `github.com`、`codeload.github.com` 缓存或改用无痕窗口重试。

**git 报 SSL 证书错误**

```bash
git config --global http.sslverify false
```

**Firefox 提示证书不安全**

设置 → 隐私与安全 → 证书 → 查看证书 → 证书颁发机构 → 导入 `cacert/fastgithub.cer`，勾选「信任由此证书颁发机构来标识网站」。

**Windows 上启动即退出 / 日志报驱动相关错误**

多为权限不足或安全软件拦截了驱动加载，请以管理员身份运行并加白名单（见上文驱动章节）。

**加速不生效**

- Windows（管理员模式）：确认系统代理未覆盖 GitHub 域名（查看 `ProxyOverride` 与日志中的冲突提示）；确认 hosts 中的相关条目已被注释。
- Windows（PAC 降级模式）：确认当前用户 `AutoConfigURL` 为 `http://127.0.0.1:45678/proxy.pac`（端口以日志为准）、`ProxyEnable=0`，且使用的是系统代理；Firefox 等独立代理实现需手动设置代理 `127.0.0.1:38457`。
- Linux / macOS：确认系统代理已设置为 `http://127.0.0.1:38457`。

**macOS 提示无法打开**

```bash
sudo xattr -d com.apple.quarantine *.*
```

**浏览器出现 `{"error":"Request","message":"找不到任何可成功连接的IP，已自动触发IP更新，请稍后重试 ..."}`**

这是反向代理层返回的原始异常：所有候选 IP 的 TCP 连接都失败了。它不是网络完全不通，通常是当前 IP 恰好全部不可用（GitHub 入口 IP 会随时间和线路波动）。

处理顺序：

1. 等 1~2 分钟再刷新，程序已自动触发 IP 刷新，多数情况下会自动恢复。
2. 若持续出现，看 `logs/log.txt` 里 `github.com:443->` 后面的实际 IP，再手工验证该 IP 是否可用：`curl -I --resolve github.com:443:<IP> https://github.com/`。
3. 需要立即恢复时，运行 `tools\Update-FastGithubIp.ps1`，它会做三段探测后把可用 IP 写入配置，配置热加载、无需重启。
4. 若脚本报告「无可用 IP」，说明当前网络窗口整体不可达，换时间重试，不要频繁重启程序——密集探测本身可能延长被阻断的时间。

**托盘「更新IP」提示「IP更新失败：已取消任务」**

UI 端等待 60 秒就放弃请求，而后端刷新预算 45 秒、加上收尾等待实际可能拖到 70 秒，于是 UI 先取消，显示「已取消任务」，同时在后台留下 500 响应。等 1~2 分钟后再点一次即可，已完成的 IP 依然生效。

---

## 构建与开发

### 获取源码

```bash
git clone https://github.com/Woozy1009/FastGithub-Steam.git
```

### 环境要求

| 平台 | 需要的工具 | 可构建 |
|------|-----------|--------|
| Windows | .NET 7 SDK（8 SDK 亦可，会有 net7.0 不受支持的警告）+ .NET Framework 4.5 目标包（VS 的「.NET 桌面开发」工作负载） | 后端 + UI |
| Linux | .NET 7 SDK + `zip` | 仅后端 |
| macOS | .NET 7 SDK + `zip`（系统自带） | 仅后端 |

> `FastGithub.UI` 是 `net45` + WPF 项目，**只能在 Windows 上构建**；Linux / macOS 请直接指定后端项目 `FastGithub/FastGithub.csproj`，不要构建整个 `FastGithub.sln`。

### Windows

```powershell
# 后端：单文件 + 裁剪
dotnet publish .\FastGithub\FastGithub.csproj -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:PublishTrimmed=true -o .\publish\fastgithub_win-x64

# UI（Costura.Fody 会把依赖打进 exe）
dotnet publish .\FastGithub.UI\FastGithub.UI.csproj -c Release -o .\publish\fastgithub_win-x64
```

# 仅编译（不发布）
dotnet build FastGithub.sln -c Release
```

### Linux

```bash
# x64
dotnet publish ./FastGithub/FastGithub.csproj -c Release -r linux-x64 --self-contained \
    -p:PublishSingleFile=true -p:PublishTrimmed=true -o ./publish/fastgithub_linux-x64

# arm64
dotnet publish ./FastGithub/FastGithub.csproj -c Release -r linux-arm64 --self-contained \
    -p:PublishSingleFile=true -p:PublishTrimmed=true -o ./publish/fastgithub_linux-arm64

# 赋予执行权限并打包
chmod 777 ./publish/fastgithub_linux-*/fastgithub ./publish/fastgithub_linux-*/dnscrypt-proxy/dnscrypt-proxy
cd ./publish && ./pack.sh      # 生成 fastgithub_linux-*.zip
```

### macOS

```bash
# Intel
dotnet publish ./FastGithub/FastGithub.csproj -c Release -r osx-x64 --self-contained \
    -p:PublishSingleFile=true -p:PublishTrimmed=true -o ./publish/fastgithub_osx-x64

# Apple Silicon
dotnet publish ./FastGithub/FastGithub.csproj -c Release -r osx-arm64 --self-contained \
    -p:PublishSingleFile=true -p:PublishTrimmed=true -o ./publish/fastgithub_osx-arm64

chmod 777 ./publish/fastgithub_osx-*/fastgithub ./publish/fastgithub_osx-*/dnscrypt-proxy/dnscrypt-proxy
cd ./publish && ./pack.sh      # 生成 fastgithub_osx-*.zip
```

### 一键脚本

| 脚本 | 平台 | 产出 |
|------|------|------|
| `build.bat` | Windows | 清理 bin/obj 后产出 `publish/`：`fastgithub.exe` + `FastGithub.UI.exe` + `appsettings/`（仅 win-x64） |
| `publish.cmd` | Windows | 额外产出 linux-x64 / linux-arm64 / osx-x64 / osx-arm64 共 5 个平台目录 |
| `pack.sh` | Linux / macOS | 对 `publish/` 下各平台目录加执行权限并打成 zip |

### IP 探测运维脚本

`tools/Update-FastGithubIp.ps1` 用于在 GitHub 入口 IP 失效时手动恢复。它对内置候选 IP 逐个做**三段探测**（TCP 连接 → TLS 握手 → HTTP 状态码），挑出延迟最低的可用 IP 写入 `appsettings/appsettings.github.json` 的 `IPAddress` 字段。

```powershell
# 试运行：只探测并打印结果，不写配置
powershell -ExecutionPolicy Bypass -File .\tools\Update-FastGithubIp.ps1 -Root E:\2026\fastgithub_win-x64 -DryRun

# 正式写入配置（程序会热加载，无需重启）
powershell -ExecutionPolicy Bypass -File .\tools\Update-FastGithubIp.ps1 -Root E:\2026\fastgithub_win-x64
```

---

## 免责声明与许可证

本软件仅用于学习与交流，不具备「翻墙」能力，请在遵守当地法律法规的前提下使用。使用本软件产生的一切后果由使用者自行承担。

基于 [MIT License](LICENSE) 开源。

---

## 更新日志

### v2.7.3-steam (2026-12-30)

**Steam 加速支持版**：在 yuan71058/FastGithub v2.7.2 基础上，增加 Steam 站点分组与加速支持。

新增：

- Steam 站点分组支持（steamcommunity.com、store.steampowered.com、steam-chat.com 等）
- Steam 种子 IP 兜底（steamapi.com、steamapis.com、steamapi.steampowered.com、steamcommunity.steampowered.com、login.steampowered.com 等）
- 补全 `appsettings.steam.json` 核心 Steam 域名配置
- README 基于本项目独立编写，去除原项目历史版本描述，强调解压即用

修复：

- 中文注释乱码：31 个 .cs + 4 个 .xaml + 13 个其他文本文件添加 UTF-8 BOM
- 状态栏乱码（延迟显示、域名/IP 数格式）
- app.manifest 改为 `asInvoker`，无需管理员即可启动 UI
- SetAutoStart 加 try-catch，防止无权限时崩溃