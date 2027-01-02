# McKuro · 鸣潮与战双帕弥什桌面启动器

[简体中文](README.md) · [English](README.en.md)　|　[官网](https://zpc5560.github.io/McKuro/) · [下载稳定版](https://github.com/ZPC5560/McKuro/releases/latest) · [更新日志](CHANGELOG.md) · [反馈问题](https://github.com/ZPC5560/McKuro/issues)

McKuro 是为《鸣潮》和《战双帕弥什》玩家开发的非官方开源启动器。可以只启用一款游戏，也可以在主页切换两款游戏，分别管理安装目录、版本、账号和游玩记录。

> [下载桌面版 v1.4.0.1](https://github.com/ZPC5560/McKuro/releases/tag/v1.4.0.1) · [Android 随行端 0.1.0](https://github.com/ZPC5560/McKuro/releases/download/v1.4.0.1/McKuro-Companion-0.1.0.apk) · [Agent Skill](https://github.com/ZPC5560/McKuro/releases/download/v1.4.0.1/mckuro-advisor-skill.zip)
>
> Windows 用户可以退出旧版后直接覆盖安装，确认安装目录指向原有的 `McKuro.exe`。手机端不需要登录库街区。在桌面「设置 → 手机与 Agent」开启局域网同步，生成一次性配对码即可。MCP 独立控制，两项服务默认都关闭。

| 鸣潮 · Wuthering Waves | 战双帕弥什 · Punishing: Gray Raven |
| --- | --- |
| ![鸣潮](website/assets/anna.webp) | ![战双帕弥什](website/assets/chaos.webp) |
| 结晶波片、结晶单质、活跃度与恢复倒计时 | 血清、每日活跃、宿舍委托与周期进度 |
| 共鸣者养成、武器与声骸评分 | 指挥官资料、机体筛选与养成详情、机体及武器涂装 |
| 逆境深塔、终焉矩阵、全息战略和地图探索 | 幻痛囚笼、纷争战区和周期重置时间 |
| 资源等级、精简与全量安装、补丁重启提示 | 更新预检、按清单修复、另存新版（实验性） |

## 从主页开始

1. 在「设置 → 启用的游戏」选择一款或两款游戏。仅启用一款时，主页自动隐藏切换入口。
2. 进入启动页，关联已有游戏目录或安装游戏。Windows 可识别官方启动器的安装记录。两款游戏分别检查版本、预下载和修复文件。
3. 在主页选择游戏，再进入「账号」登录。壁纸、今日数据、资讯、活动和挑战记录会跟着游戏切换。抽卡分析和兑换码只在鸣潮下显示。
4. 检查版本和预下载期间可以切换游戏，回到原游戏查看进度或继续下载。安装、修复和资源删除期间仍会锁定普通切换。

战双启动后默认最小化到任务栏，退出游戏后恢复窗口。可在「设置 → 游戏 → 游戏启动」选择托盘或关闭最小化。若提示无法写入战双补丁目录，请从[发行页](https://github.com/ZPC5560/McKuro/releases/tag/v1.4.0.1)下载安装包，安装到正常的应用目录，并确认当前用户能写入游戏的 `PGR_Data\StreamingAssets` 目录。无需删除游戏资源。

开发者可参考[接入说明](examples/game-integration.md)、[示例模块](examples/NextGameModule.cs)和[多游戏界面测试](tests/McKuro.UiTests/ModuleIntegrationTests.cs)。

[![Release](https://img.shields.io/github/v/release/ZPC5560/McKuro?label=Release&color=blue)](https://github.com/ZPC5560/McKuro/releases/latest)
[![CI](https://img.shields.io/github/actions/workflow/status/ZPC5560/McKuro/build-and-test.yml?branch=main&label=CI)](https://github.com/ZPC5560/McKuro/actions/workflows/build-and-test.yml)
![.NET](https://img.shields.io/badge/.NET-11-5C2D91) ![Avalonia](https://img.shields.io/badge/Avalonia-12.1-8B44AC) ![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20macOS%20%7C%20Linux-lightgrey) [![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

## 环境要求

- 启动器提供 Windows x64、macOS（Apple 芯片 / Intel）和 Linux x64 安装包。游戏安装和修复面向 Windows PC 客户端。macOS 可启动 Mac App Store 版鸣潮并查询更新，macOS 和 Linux 均可查看账号、角色、活动与资讯。
- 源码构建需要 .NET 11 SDK（见 [global.json](global.json)）。安装发行包无需另装开发工具。

## 快速开始

从新目录获取双游戏分支；已经在该分支的开发者可跳过前两行。

```bash
git clone --branch feature/game-registry-ui https://github.com/ZPC5560/McKuro.git
cd McKuro
dotnet restore                                    # 还原依赖
dotnet build McKuro.slnx -c Release               # 构建(解决方案级请显式 -c Release)
dotnet run --project src/McKuro                    # 运行(项目级构建默认 Release,见 Directory.Build.props)
dotnet test McKuro.slnx -c Release                # 运行测试
dotnet publish src/McKuro -c Release -r win-x64 --self-contained    # AOT 发布 (Windows 上执行)
dotnet publish src/McKuro -c Release -r osx-arm64 --self-contained  # macOS 本地验证 AOT
dotnet publish src/McKuro -c Release -r linux-x64 --self-contained  # Linux 本地验证 AOT/UI
```

> **构建配置**:项目级构建(`dotnet run --project src/McKuro` 等)由 `Directory.Build.props` 默认 Release;解决方案级构建(`dotnet build`/`dotnet test` 不带项目路径)SDK 会默认注入 Debug,**请显式加 `-c Release`**(`McKuro.slnx` 已声明 `Release|AnyCPU` 映射)。
>
> **AOT 说明**:`PublishAot` 已启用。AOT 无法跨平台交叉编译,win-x64 必须在 Windows 上发布;osx-arm64 可在 macOS 本地验证。

Windows 发布会按 RID 条件带上 `Endpne.LibMPV.Windows`(libmpv-2.dll),不要求用户另装 VLC。Linux 使用系统 `libmpv`;macOS/Linux 找不到可用媒体运行库时,启动器会保留官方静态首帧,不影响其他页面。

## 项目结构

手机配对、数据时效和可选 MCP 详见[集成说明](mobile/companion.md)。[Android 构建说明](mobile/README.md)和 [Agent Skill](skills/mckuro-advisor/SKILL.md)也随源码提供。

```
McKuro/
├── McKuro.slnx                     # 解决方案
├── src/McKuro/                     # Avalonia 桌面应用 (Semi 主题)
│   ├── Views/                      # 主页 / 启动器 / 抽卡 / 角色 / 签到 / 活动 / 资讯 / 兑换码 / 游玩统计 / 挑战探索 / 账号 / 设置
│   ├── ViewModels/                 # MVVM (CommunityToolkit.Mvvm)
│   ├── Controls/                   # AsyncImage / VideoBackgroundControl(libmpv) / 图表控件 / WebView2·WkWebView(极验) / Live2DModelHost
│   ├── Services/                   # 手动 DI (AppServices) + 系统材质 / 游戏进程监控 / 每日调度 / 多语言 / Live2D 运行时定位
│   └── Assets/lang/                # zh-Hans / en-US 界面语言资源
├── src/McKuro.Core/                # 与 UI 无关的核心库 (AOT 兼容,源生成 JSON)
│   ├── Services/Gacha/             # 日志解密 / URL 提取 / 接口 / 分析 / 存储 / 云鸣潮双通道
│   ├── Services/Game/              # 清单加载 / 断点下载 / 差分安装(hpatchz) / 更新 / 游玩时长
│   ├── Services/Roles/             # 库街区 API / 官方攻略站 / 本地数据读取 / 缓存 / Echo 评分
│   ├── Services/Kuro/              # 库街区登录 / 签到 / 每日任务
│   ├── Services/CloudGame/         # 云鸣潮 SDK 登录 / 节点测速 / 启动排队
│   ├── Services/Tower/             # 逆境深塔 / 终焉矩阵 / 再生海域 / 全息战略 / 地图探索
│   ├── Services/Wiki/              # 库街区资讯首页 / 热点 / 公告
│   ├── Services/                   # Update(自更新) / Launcher / Notification / Redeem / Settings 等其余服务
│   └── Infrastructure/             # SQLite / AtomicFile 原子落盘 / SecretProtector 落盘加密
├── src/ThirdParty/Sparkle.Live2DView/  # vendored Live2D 渲染控件 (MIT)
├── tests/McKuro.Tests/             # xUnit 单元测试
└── tests/McKuro.UiTests/           # Avalonia 无头 UI 测试 (加载真实 App.axaml)
```

## 使用说明

### 账号登录

在主页选择游戏，打开「账号 → 库街区账号」。可使用手机号和验证码；已有账号时点「添加账号」再选登录方式。使用 Token 登录需要同一次登录的库街区用户 ID、设备 ID（devCode）与 Token，不能用游戏 UID 替代。详见[登录教程](https://zpc5560.github.io/McKuro/#token-login)。

同一库街区账号绑定两款游戏时可分别查询两个角色。云鸣潮与官方攻略站入口只面向鸣潮。登录凭据请勿贴到 Issues、截图或日志中。

### 抽卡分析（仅鸣潮）

1. 在「账号」页登录库街区或云鸣潮(未登录时走本地日志通道)
2. 点击「抽卡分析 → 同步」:优先走**云鸣潮接口**,失败自动回退解密 `Client/Saved/Logs/Client.log` 提取抽卡记录 URL,从官方接口拉取全部记录;两者都失败时回退本地 SQLite 缓存展示
3. 卡池列表展示各池统计,点击查看五星出货明细(垫抽数/是否 UP)

> UP 标注依赖第三方卡池数据源(可能不可用),不可用时仅展示保底统计;常驻武器池等不可判定池不显示 UP/歪 徽章。

### 角色与挑战

- 鸣潮：在「角色数据」查看养成详情，可使用库街区或官方攻略站数据。在挑战页按玩法查看记录与探索度。
- 战双：登录已绑定指挥官的库街区账号，在「我的机体」按类别筛选，点选机体后加载养成详情。机体与武器涂装分开展示。在「挑战探索」查看个人周期进度。

### 服务器渠道

- 鸣潮：可按安装目录识别渠道。分包清单支持官服、B 服和国际服，在启动页选择资源等级。
- 战双：支持官服、B 服、国际服和台服。关联包含 `PGR.exe` 的目录并核对渠道。手动指定版本仅用于本地启动，不代替正式清单校验。
- 以上为安装包渠道。个人数据取决于账号绑定和相应接口，不保证每个渠道都能同步所有内容。

### Live2D 模型(Windows / macOS / Linux)

Cubism Core 运行时已内置,角色模型不随包分发。请将模型文件放入 `live2d/` 目录或通过设置页导入外部 Cubism 模型。

设置页「Live2D 模型」区块:

1. **运行时已内置**:Windows(`Live2DCubismCore.dll`)、macOS(`libLive2DCubismCore.dylib`,universal)、Linux(`libLive2DCubismCore.so`)三份 Core 随包分发在程序目录的 `live2d/` 下,状态徽标显示"已就绪"
2. **导入模型**:请将 Cubism 3+ 模型文件夹放入 `live2d/` 目录(应用启动自动扫描),或在设置页点击「导入模型文件夹」选择包含 `.model3.json` 的文件夹,然后在下拉菜单中选择模型
3. **配置**:缩放(0.5~3x)/水平/垂直位置/不透明度滑条,设置页预览可拖动与滚轮缩放并实时写回,首页即时应用
4. 开启「首页显示 Live2D 模型」开关;模型叠加在首页壁纸上方、内容卡片下层(纯展示,不挡交互)

平台验证情况:**Windows x64 与 macOS arm64 已实机验证渲染**;macOS x64 与 Linux x64 的 Core 已随包内置且符号正确,但尚未实机验证。Cubism Core 与模型文件有各自的许可协议,请自行确认使用范围——随包分发的依据见 `src/McKuro/Assets/live2d/NOTICE.txt`。

### 界面语言

设置页「界面语言」支持 **简体中文 / English**,重启后生效。双语资源覆盖全部页面文案、消息提示与各服务层状态(`CoreStrings` 网关:Core 层经应用注册的解析器取词,未注册(单测)时回退中文原文)。

## 发布与安装包

发布 tag(`v*`)触发 GitHub Actions 全平台 NativeAOT 构建,产物附加到 Release:

| 资产 | 平台 | 说明 |
| --- | --- | --- |
| `McKuro-setup-<ver>.exe` / `McKuro-win-x64-<ver>.zip` | Windows | 安装包由 `installer/setup.iss`(Inno Setup)编译:中文/英文向导、桌面快捷方式、卸载 |
| `McKuro-osx-arm64-<ver>.dmg` / `McKuro-osx-x64-<ver>.dmg` | macOS | arm64 包内置 libmpv,视频开箱可用;未签名,首次右键 → 打开 |
| `mckuro_<ver>_amd64.deb` / `mckuro-<ver>-1.x86_64.rpm` | Linux | 视频需系统 libmpv,缺失回退静态封面 |

解压类资产 `chmod +x McKuro` 后运行。本地编译安装包(需安装 Inno Setup 6):

```bash
ISCC.exe /DMyAppVersion=1.4.0.1 installer\setup.iss
```

## 应用自更新

设置页检查 GitHub Release(默认仓库 `ZPC5560/McKuro`),更新链路参考 [Haiyu](https://github.com/HaiyuGame/Haiyu) 的实现:

- **检查回退**:GitHub API → GitHub HTML 双通道依次降级,匿名配额耗尽或 `api.github.com` 不可达时仍能更新;Releases 结果缓存 5 分钟(启动自动检查与手动点击不重复打满配额)。
- **下载**:断点续传(`.part` + Range,卡死自动重试);提供摘要(GitHub 自动为资产计算的 sha256,即发布页上可复制的摘要文本;兼容 Release 正文)时进行 **sha256 完整性校验**,不符自动丢弃重下;未提供摘要时不阻断更新,设置页如实标注当前是否带校验。
- **加速默认开启**:下载加速模板默认 `https://gh-proxy.com/{downloadUrl}`(设置页可改或清空直连),镜像下载失败自动回退官方直链再试一轮;旧版本"纯前缀缺占位符"的无效模板(如 `https://gh-proxy.com/`)升级时自动修正。GitHub IP 域前置(默认关,开关即生效,绕过 DNS 污染直连内置 IP 表,单个 IP 独立 5 秒超时后自动换下一个)。
- **安装**:优先下载 zip 绿色包(解压替换安装目录并重启);exe 安装包走静默更新(`/VERYSILENT` + `/DIR` 锁定当前目录,目录可写时 `/CURRENTUSER` 免 UAC,装完由监视脚本自动拉起新版),全程零向导。
- **自动检查**:启动后延迟 5 秒静默检查(默认开);发现新版可自动下载安装并重启(零点击,默认关)或弹窗询问(立即更新/稍后/跳过此版本);支持跳过指定版本。手动双击 setup.exe 时自动定位既有安装目录(应用启动自注册 `HKCU\Software\McKuro\InstallPath`,覆盖无卸载注册表项的 zip 便携版)。

## 测试与 CI

- `tests/McKuro.Tests`:xUnit 单元测试 (覆盖日志解密、抽卡分析、卡池统计、更新链路、通知、多语言等)。
- `tests/McKuro.UiTests`:Avalonia 无头 UI 测试,加载真实的 `App.axaml` 资源与样式,端到端冒烟验证启动装配。
- `build-and-test.yml`:push/PR 在 Linux + Windows 双平台矩阵构建并跑全量测试;发布 tag 或手动触发时进行全平台 AOT 构建并附加 Release 资产。
- `website.yml`:推送到 main 或 master 且命中官网相关路径时重新构建并部署。

## 日志

应用将运行日志写入日志目录(**Windows: exe 所在目录\logs;macOS/Linux: %AppData%\McKuro\logs**),按类型分目录(`SmsLogin`/`GeetVerifyService`/`GameUpdater` 等),目录内按日期分文件(`McKuro-yyyyMMdd.log`),跨天自动新建、旧文件保留。内容覆盖极验验证、短信验证码发送响应、更新与下载等关键流程,便于本地排查;设置页「打开日志目录」按钮可直达日志根目录。

## 官网

项目官网发布在 GitHub Pages:<https://zpc5560.github.io/McKuro/>

- `website/` 是构建产物(直接可浏览),`website-src/` 是可维护的源文件。
- 源文件按职责分片:`website-src/html/`、`css/`、`js/`,HTML 和 CSS 按文件名顺序拼接，JS 按需加载；官网与[30 秒介绍短片](website/assets/mckuro-intro.mp4)使用 AI 辅助二创角色插画，媒体文件保存在 `website/assets/`，仅项目图标来自客户端。图标放 `website-src/src/icons/`(Phosphor,MIT),字体源放 `website-src/font-src/`。
- 重新构建:

  ```bash
  pip install fonttools brotli
  python website-src/build.py
  python -m http.server 8000 --bind 127.0.0.1 --directory website
  ```

  构建会把中文字体裁剪到页面实际用到的字形(约 3.4 MB → 约 220 KB),并把所有图标内联成 SVG 雪碧图。页面不请求任何 CDN。

- `.github/workflows/website.yml` 会比对构建结果与已提交产物,不一致就直接失败,避免线上跑的是过期副本。

> 页面里的界面截图均为**网页重绘**,使用示例数据,不含任何真实账号信息。

## 隐私与数据

- 设置和本地记录保存在本机 `%AppData%/McKuro`(Windows)或 `~/.local/share/McKuro`(macOS/Linux)
- 登录、查询和签到会访问对应平台的接口；抽卡与角色记录在本地缓存和展示。

## 特别鸣谢

本项目的部分功能与实现参考了以下开源项目,在此特别感谢:

- [Haiyu](https://github.com/HaiyuGame/Haiyu) — 抽卡分析算法(保底/歪率/欧气评分)、卡池 UP 数据、启动器交互(进程监控/最小化位置/游戏结束窗口状态)、更新通道回退设计
- [WutheringWavesTool](https://github.com/leck995/WutheringWavesTool) — 日志解密、抽卡接口、本地数据解析、深塔/终焉矩阵/海墟解析
- [Sparkle.Live2DView](https://github.com/Mozi216/Sparkle.Live2DView) — 首页 Live2D 模型渲染控件(Avalonia OpenGL,MIT),基于 [Live2DCSharpSDK](https://github.com/Coloryr/Live2DCSharpSDK)(C# Cubism SDK,MIT)

## 许可证

- 本项目源代码以 **[MIT License](LICENSE)** 授权(Copyright © 2026 ZPC5560)。
- 第三方资产各自遵循其原始许可,不随 MIT 授权:
  - 旧版守岸人图标（`shorekeeper_icon.png`）为官方素材,依 **CC BY-NC-SA** 共享,仅限非商业用途。
  - [Sparkle.Live2DView](https://github.com/Mozi216/Sparkle.Live2DView) 与 [Live2DCSharpSDK](https://github.com/Coloryr/Live2DCSharpSDK) 为 **MIT**;`Live2DCubismCore.dll` / `libLive2DCubismCore.dylib` / `libLive2DCubismCore.so` 遵循 **Live2D Proprietary Software License Agreement**,官方 `RedistributableFiles.txt` 允许随应用再分发,本项目据此内置;完整声明见 `src/McKuro/Assets/live2d/NOTICE.txt`。
  - 官网图标 Phosphor 为 **MIT**;`hpatchz` 差分组件遵循其上游许可。
- `鸣潮`与`战双帕弥什`的名称、游戏数据接口及相关内容权利归库洛游戏 / 库街区等权利人所有,本项目与其无关联(详见[免责声明](#免责声明))。

## 免责声明

McKuro 为社区驱动的开源项目,与库洛游戏、库街区无隶属关系,游戏名称、图标及数据接口相关权利归其权利人所有。本项目仅用于本地数据展示与游戏体验辅助。
