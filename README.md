# FastGithub-Steam

基于 [yuan71058/FastGithub](https://github.com/yuan71058/FastGithub) 开发，增加 Steam 加速支持。

---

## 下载

[GitHub Releases](https://github.com/Woozy1009/FastGithub-Steam/releases) 下载 `fastgithub-win-x64.zip`，解压后直接运行。

## 功能

- GitHub 加速：自动测速选择最快 IP，支持 Steam 社区/商店/加速
- 系统级透明代理：Windows 管理员模式下通过 WinDivert 拦截 DNS/TCP，非管理员自动降级为本地 HTTP 代理 + PAC
- 自动升级：托盘右键「检查更新」，无需打开浏览器
- 托盘常驻：更新IP、检查更新、设置、关闭应用

## 快速开始

### Windows

1. 解压 `fastgithub-win-x64.zip`
2. 右键 `FastGithub.UI.exe` → **以管理员身份运行**（加载驱动启用透明加速；非管理员运行会自动降级为 PAC 模式）
3. 托盘右键 →「设置」，按需开启开机自启、自动更新 IP 等选项

Windows 管理员模式下无需手动设置系统代理，浏览器与 git 即可生效。

### Linux

```bash
sudo ./fastgithub
# 设置系统代理：http://127.0.0.1:38457
```

### macOS

1. 若提示无法打开：`sudo xattr -d com.apple.quarantine *.*`
2. 运行 `fastgithub`，双击 `cacert/fastgithub.cer` 安装并信任
3. 设置系统代理：`http://127.0.0.1:38457`

## 注意事项

- 需要管理员权限才能加载 WinDivert 驱动（Windows 透明加速模式）
- 首次运行会生成自签 CA 证书，Windows/Linux 自动安装，macOS 需手动信任
- 单实例运行，重复启动会自动退出

## 构建

```bash
# 后端
dotnet publish FastGithub/FastGithub.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true

# UI（仅 Windows）
dotnet publish FastGithub.UI/FastGithub.UI.csproj -c Release
```

更多细节见 [CODE_WIKI.md](CODE_WIKI.md)。

## 许可证

[MIT License](LICENSE)

---

基于 [yuan71058/FastGithub](https://github.com/yuan71058/FastGithub) 开发，感谢原作者。