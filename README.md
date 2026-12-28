# ShortDramaCN（短剧下载器中文版）

<p align="center">
  <strong>简体中文</strong> | <a href="README_EN.md">English</a>
</p>

![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6?logo=windows)
![Framework](https://img.shields.io/badge/.NET-8.0%20WPF-512BD4?logo=dotnet)
![Version](https://img.shields.io/badge/Version-1.0.3-brightgreen)
![License](https://img.shields.io/badge/License-GPL--3.0-blue)

一款基于 **.NET 8 + WPF** 开发的 Windows 桌面端 TikTok 短剧浏览、解析、下载与本地媒体库管理工具。提供原生中文界面，内置 WebView2 会话登录、多线程并发下载队列、元数据/封面/简介保存，以及基于 FFmpeg 的本地视频合并与 H.264 转码能力。

---

## ✨ 核心功能

### 1. 发现与搜索
- **多维度浏览**：支持全部、热门、新上架、最近更新四个书架，覆盖 15 个地区切换、服务端动态筛选与滚动分页加载。
- **关键词搜索**：支持 Enter 快速搜索与独立结果视图，返回后自动恢复原书架快照与滚动位置。
- **高效交互**：海报支持单击查看详情、悬浮一键整剧下载、圆点 / `Ctrl` 多选批量下载及右键菜单操作；支持按发现列表顺序批量下载指定部数（1–500）。

### 2. 解析与批量下载
- **多种输入方式**：支持短剧标题搜索，以及短剧链接、单集视频链接、短链、创作者主页与混合 ID 批量展开（`Enter` 解析，`Shift+Enter` 换行）。
- **精细化下载选项**：支持剧集网格全选/清空/范围选集，可选 `1080p` / `720p` / `540p` 画质、`HEVC` / `H.264` 编码、多语言字幕嵌入以及首集临时预览。

### 3. 下载队列与元数据归档
- **分组并发调度**：按短剧分组展示封面、完成集数、实时进度与实际画质；支持配置单剧并发数与同时下载剧集数（总并发上限 16）。
- **断点与恢复**：软件关闭时等待子进程安全退出并保存未完成任务；重启后进入确认状态（由用户选择“全部继续”或“丢弃”），不自动静默开跑。
- **自动归档**：下载完成后自动在短剧目录内保存封面（`cover.jpg`/`png`/`webp` 等）、UTF-8 编码的 `简介.txt` 以及 `_tokdrama.json` 元数据。
- **诊断日志**：下载成功自动清理该集的 `.download.log`；失败、暂停或取消的任务保留日志，可在队列中一键打开排查。

### 4. 本地媒体库
- **自动扫描与排序**：支持按发布时间、播放量、总集数或名称排序，展示每部短剧的集数完整度与占用空间。
- **视频后期处理**：支持多集一键合并为单个 MP4、CPU 转码生成 H.264 兼容副本、合并 H.264 副本、缺集补齐修复（自动备份旧文件）、内置预览与移入回收站。

### 5. 账号会话与个性化设置
- **WebView2 登录**：内置网页登录窗口，自动提取账号昵称/头像并导出供 `yt-dlp` 使用的 Netscape 格式 Cookie 文件，支持多账号切换与外部 Cookie 导入。
- **环境诊断与个性化**：支持会话连通性测试、工具链（`yt-dlp` / `FFmpeg`）状态检查、深色/浅色主题与 **简体中文 / English 双语界面**即时切换、缓存清理与恢复默认设置。

---

## 📦 下载与安装

### 系统要求
- **操作系统**：Windows 10 / Windows 11（64 位 x64）
- **运行环境**：安装包已内嵌 `.NET 8 Desktop Runtime`、`yt-dlp` 与 `FFmpeg`。如系统未安装 Microsoft Edge WebView2 Runtime，安装程序会自动引导联网安装。

### 获取安装包
1. 前往本仓库的 **Releases** 页面（或 **Actions → Windows installer** 最新成功构建），下载 `ShortDramaCN-Setup-1.0.3-x64.exe`。
2. 运行安装程序，按向导完成安装即可（提供开始菜单快捷方式、可选桌面图标及标准卸载入口）。

> **提示**：安装包目前未进行商业代码签名，Windows SmartScreen 可能会提示“未知发布者”，确认来自官方发布渠道后选择“仍要运行”即可。

---

## 🛠️ 本地开发与打包

### 前置依赖（Windows 环境）
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（WebView2 SDK 由 NuGet 自动还原）
- [Inno Setup 6](https://jrsoftware.org/isinfo.php)（仅构建安装包时需要，需包含 `ChineseSimplified.isl` 中文语言包）

### 常用命令

```powershell
# 1. 开发模式直接运行
dotnet run --project .\ShortDramaCN.csproj

# 2. 下载并校验内置工具（yt-dlp / FFmpeg），生成自包含发布目录
.\publish-release.ps1

# 3. 使用 Inno Setup 打包安装程序
# 输出：artifacts/ShortDramaCN-Setup-1.0.3-x64.exe 与 artifacts/SHA256SUMS.txt
.\package-release.ps1
```

### 离线集成测试
项目包含不依赖真实网络平台的下载队列与日志清理离线检查（使用受控模拟下载器进程）：

```powershell
dotnet run --project .\checks\DownloadLogChecks.csproj --configuration Release
```

> 工具下载地址与 SHA-256 校验值固定在 [packaging/prepare-tools.ps1](packaging/prepare-tools.ps1) 中。二进制工具仅在构建时拉取，不提交到 Git 仓库。

---

## 📁 用户数据与目录结构

### 本地数据路径
设置、Cookie、WebView2 用户数据与下载队列均保存在：

```text
%LOCALAPPDATA%\ShortDramaCN
```

卸载程序**不会**删除该目录或您已下载的视频文件。

### 项目结构

```text
ShortDramaCN/
├── MainWindow.xaml(.cs)         # 主窗口与页面导航（发现 / 下载 / 队列 / 媒体库 / 设置）
├── MainViewModel.cs             # 全局状态协调
├── BrowseViewModel.cs           # 发现页浏览、分页、筛选、多选与批量下载
├── InputViewModel.cs            # 下载页链接解析与批量审阅
├── QueueViewModel.cs            # 下载队列分组、恢复与操作控制
├── LibraryViewModel.cs          # 本地媒体库视图模型
├── SettingsViewModel.cs         # 设置、账号与存储管理
├── DramaDetailWindow.xaml(.cs)  # 短剧详情与选集弹窗
├── LibrarySeriesWindow.xaml(.cs)# 媒体库单剧详情窗口
├── LoginWindow.xaml(.cs)        # TikTok WebView2 登录窗口
├── PreviewWindow.xaml(.cs)      # 视频内置预览窗口
├── Models.cs                    # 核心数据模型与设置定义
├── Services/
│   ├── TikTokDramaProvider.cs       # HTTP 短剧目录与搜索服务
│   ├── TikTokWebViewDramaProvider.cs# 基于 WebView2 上下文的短剧接口服务
│   ├── WebView2ApiService.cs        # WebView2 请求桥接
│   ├── TikTokLoginService.cs        # WebView2 登录与 Netscape Cookie 导出
│   ├── DramaLinkResolver.cs         # 链接/短链/视频反查/主页展开解析器
│   ├── EpisodeMetadataService.cs    # 剧集画质/字幕探测与临时预览
│   ├── DownloadQueueService.cs      # yt-dlp 子进程调度、进度解析与并发控制
│   ├── CoverDownloadService.cs      # 封面下载、格式识别与并发去重
│   ├── MediaLibraryService.cs       # 本地媒体库扫描、FFmpeg 合并与 H.264 转码
│   ├── SettingsStore.cs             # 设置与队列的原子 JSON 持久化
│   ├── AccountProfileStore.cs       # 多账号资料绑定与切换
│   ├── ThemeService.cs              # 深浅主题切换
│   ├── MaintenanceService.cs        # 缓存清理与维护
│   └── Contracts.cs                 # 内容提供者与链接解析接口定义
├── checks/                      # 离线集成检查工程
├── packaging/                   # Inno Setup 脚本与第三方工具校验下载脚本
├── licenses/                    # 第三方组件许可文本
└── .github/workflows/           # GitHub Actions Windows 自动构建与安装验证
```

---

## 📜 第三方组件与开源许可

本项目使用了以下第三方组件，各组件均遵循其原有许可证，完整说明见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) 及 [licenses/](licenses/) 目录：

- **FFmpeg**（独立子进程调用，GPL-3.0）
- **yt-dlp**（独立子进程调用，Unlicense）
- **Microsoft Edge WebView2 SDK**
- **.NET 8 / WPF**（MIT）

本项目基于 **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)** 协议开源。随 Windows 安装包分发的 FFmpeg（GPL 构建）及其他第三方组件均遵守其各自许可条款。

---

## 💬 交流群与赞赏支持

如果你在使用过程中遇到问题、有新功能建议，或想一起交流短剧/漫剧下载经验，欢迎加入 QQ 交流群或在 [Issues](../../issues) 中反馈。

如果这个免费开源工具对你有所帮助，欢迎自愿赞赏请作者喝杯咖啡 ☕，你的支持是项目持续维护的动力！

<table>
  <tr>
    <td align="center" width="33%">
      <strong>QQ 交流群：漫剧下载交流群</strong><br/>
      群号：<code>1084163432</code><br/><br/>
      <img src="docs/images/qq-group.jpg" alt="QQ 交流群二维码" width="210"/>
    </td>
    <td align="center" width="33%">
      <strong>微信赞赏（请作者喝杯咖啡 ☕）</strong><br/>
      自愿赞赏，感谢支持！<br/><br/>
      <img src="docs/images/wechat-pay.jpg" alt="微信赞赏二维码" width="210"/>
    </td>
    <td align="center" width="33%">
      <strong>USDT 赞赏（BSC / BEP-20）</strong><br/>
      请务必选择 <code>BEP-20</code> 网络<br/><br/>
      <img src="docs/images/usdt-bep20.jpg" alt="USDT BEP-20 收款二维码" width="210"/>
    </td>
  </tr>
</table>

- **USDT（BNB Smart Chain / BEP-20）收款地址**：`0x4464055e6e6317fec6c301dea7376a8cfc285bd9`（仅支持 BEP-20 网络，请勿转入 NFT）

---

## ⚠️ 免责声明

- 本项目仅供个人学习、技术研究与本地媒体管理使用。
- 请严格遵守目标平台的服务条款（ToS）以及所在国家/地区的著作权与相关法律法规，**切勿将本工具用于任何侵犯版权或商业侵权用途**。
- 因使用本软件所产生的一切法律风险及后果均由使用者自行承担，项目作者不承担任何责任。
