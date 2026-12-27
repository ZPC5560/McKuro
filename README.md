# McKuro · 鸣潮启动器

[![Release](https://img.shields.io/github/v/release/ZPC5560/McKuro?label=Release&color=blue)](https://github.com/ZPC5560/McKuro/releases/latest)
[![CI](https://img.shields.io/github/actions/workflow/status/ZPC5560/McKuro/build-and-test.yml?branch=main&label=CI)](https://github.com/ZPC5560/McKuro/actions/workflows/build-and-test.yml)
![.NET](https://img.shields.io/badge/.NET-11-5C2D91) ![Avalonia](https://img.shields.io/badge/Avalonia-12.1-8B44AC) ![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20macOS%20%7C%20Linux-lightgrey) [![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

[简体中文](README.md) · **[English](README.en.md)**

基于 **.NET 11 + Avalonia 12 + Semi Design** 的《鸣潮》(Wuthering Waves) 桌面启动器,Native AOT 编译,**所有数据只保存在本机**。

**[官网](https://zpc5560.github.io/McKuro/)** · **[下载](https://github.com/ZPC5560/McKuro/releases/latest)** · **[更新日志](CHANGELOG.md)**

## 功能总览

| 页面 | 一句话说明 |
| --- | --- |
| 主页 | 账号资料卡(含开服玩家徽章)+ 每日数据网格(体力/结晶单质带恢复倒计时),双数据源,Live2D 展示(Windows / macOS / Linux) |
| 启动器 | 检查更新、预下载、流式安装、修复、限速、启动参数、DLSS/XeSS 检测;libmpv GPU 背景视频与自定义动态壁纸;三态启动按钮 + 进程监控 |
| 系统材质 | 导航栏/背景跟随原生桌面材质:Win11 Mica / Win10 Acrylic / macOS 毛玻璃·液态玻璃 / Linux 透明染色;液态玻璃导航 + 滑动胶囊 |
| 抽卡分析 | 云鸣潮接口优先、本地日志回退的双通道同步;保底/歪率/欧气评分等逐池统计;环形图 + 每日抽数图;多账号聚合,SQLite 本地去重 |
| 角色数据 | 库街区 / 官方攻略站双数据源的养成面板;图标磁盘持久缓存;Echo 评分 |
| 签到 | 一键签到全部角色、每日 8:00 自动签到、多账号遍历 |
| 活动 | 官方活动甘特图:过期剔除、均匀日期刻度、今日线像素级对齐、默认滚动到今天居中 |
| 消息通知 | 五类悬浮提醒(活动临期/登录失效/周本收尾/每日活跃度/深塔赛季临期),独立开关、按天去重持久化,可设启动时重新提醒 |
| 资讯 | 库街区 wiki 首页 + 公告卡 + 网页快捷入口;多语言 PV 自动选英文分P;英文界面切全球官方源 |
| 兑换码 | 远程清单(国服/国际服,有效在前),卡片一键复制 + 悬浮成功提示 |
| 游玩统计 | 最近 7 天逐日游玩时长 + 7×24 时段热力格 |
| 深塔海墟 | 逆境深塔 / 终焉矩阵 / 再生海域 / 全息战略 / 地图探索度;往期历史本地持久化(带起止区间),终焉矩阵按轮次展示每队分数,全息战略逐档难度与通关队伍,地图探索度按国家/区域展示探索度与探索物进度 |
| 账号 | 库街区多账号 / 云鸣潮 / 官方攻略站登录的统一入口;应用内极验窗口;同一账号自动判定 |
| 设置 | 游戏目录自动识别、下载并发/限速、启动参数与最小化行为、背景视频来源、应用自更新、zh-Hans / en-US 全量切换 |

应用图标：[声痕翼（TacetWing）](src/McKuro/Assets/TacetWing-Auto.svg)。应用内标志随明暗主题切换，桌面与系统托盘使用深蓝底图标。

## 功能亮点

### 启动与游戏进程

- **流式安装**:安装更新(全量/修复)采用「边下载边更新」,文件级校验并行化,替换前自动备份,省一份暂存盘占用;**修复游戏**可跳过校验文件。
- **预下载**不影响已安装文件(支持暂停/继续),可选**全量 / 精简**两档(对齐官方 3.8 的「资源分类下载」),**下载速度限制**(MB/s)与并发可调。
- **资源等级分级下载**:HD/SD/UHD 切换只按已安装资源计算差异包、仅下载缺失部分。
- **启动参数**:DX11/DLSS 开关、自定义参数、可选启动文件;**DLSS/XeSS 版本检测**;一键打开游戏目录;选目录后自动识别加载。
- **进程监控**:启动按钮三态(启动游戏/启动中/游戏中);启动后最小化位置可选任务栏/系统托盘;游戏结束后窗口状态可配。

### 视觉与壁纸

- **背景视频封面**:libmpv GPU 渲染(OpenGL + 硬件解码,CPU 占用约为软件渲染的 1/6);GL 不可用自动回退软件渲染,无 native 库回退官方首帧静态图。
- **自定义动态壁纸**:本地视频,或自动扫描 Wallpaper Engine 视频壁纸(含封面预览、设置页实时预览);自定义生效时自动隐藏官方封面诗句叠加;窗口最小化/游戏进行中自动挂起让出资源。
- 官方封面轮播 + 游戏公告(带封面);主窗口纵横比跟随启动页视频,拖动全程锁比例。

### 系统集成

- 导航栏/内容背景跟随操作系统原生材质:**Windows 11 Mica / Windows 10 Acrylic / macOS 毛玻璃·液态玻璃 / Linux 透明背景 + 应用染色**;主题切换(跟随系统/浅色/深色)即时生效。
- 导航栏为液态玻璃质感,选中项使用 Apple 液态玻璃式**滑动胶囊**,顶部显示库街区真实账号头像。

### 数据分析

- **抽卡分析**:解析 `Client.log` 解密 URL → 官方接口拉取记录,**双通道同步**(云鸣潮接口优先、本地日志回退,两者都失败回退 SQLite 缓存展示)。按卡池统计保底/当前垫抽/小保底歪率/欧气评分/称号/双金/歪数/平均出货/出货率/天数;**逐条五星记录 UP/歪标注**(常驻武器池等不可判定池不误标);**环形统计图**(下拉切换卡池)+ **每日抽数平滑面积图**(悬停查看日期/卡池/抽数);多账号切换与「全部账号」聚合;五星角色/武器真实头像图标。
- **角色数据**:库街区 API 或官方攻略站双数据源(等级/武器/技能/共鸣链/声骸/属性面板),网格卡片原生展示;图标磁盘持久化缓存(6 类,切换数据源不丢图);**库街区被极验风控时优先展示完整缓存**;支持解析游戏本地缓存;**Echo 评分(主副词条统一口径)**:单件 0-100 分 + 总评毕业等级,主词条"理想值"按官方推荐配装判定,生命/防御/治疗向角色不再被系统性低分;无主词条数据的旧缓存自动回退历史口径。
- **深塔海墟**:五个页签逆境深塔 / 终焉矩阵 / 再生海域 / **全息战略** / **地图探索度**,解析对齐 Java 版 [WutheringWavesTool](https://github.com/leck995/WutheringWavesTool)(全息战略对齐官方 H5 的 challengeIndex / challengeDetails,地图探索度对齐官方数据终端的 exploreIndex);逆境深塔区域卡片稳定两列;终焉矩阵往期历史本地持久化(每条带「起始 → 结束」区间与时间节点,起始日按赛季周期倒推),进入页面自动刷新;按轮次展示每队分数(每队独立积分/进度/角色/增益与每轮合计,分数与头像垂直对齐);全息战略展示四个地区的全部 boss,6 格难度刻度呈现逐档进度,右栏显示通关时间与 3 人队伍;评级按库街区 6 级(SSS/SS/S/A/B/C)正确显示;地图探索度左栏是**两级地区菜单**(地区 → 今州/梦州、拉古那/七丘、拉海洛/冰原地表/黯原等二级地区,点一级行即可展开/折叠),右栏是所选地区或二级地区的区域卡片(区域预览图 + 探索度进度条 + 奇藏/信标/声匣等探索物进度),一次请求即返回全部地区。
- **游玩统计**:最近 7 天逐日游玩时长 + 7×24 时段热力格。

### 账号与通知

- **账号页**是全部接口账号登录的统一入口:库街区多账号(短信 + 极验登录/切换/移除)、云鸣潮登录、官方攻略站评级登录,三张登录卡堆叠展示;短信验证使用**应用内极验窗口**(macOS = WKWebView / Windows = WebView2);多接口**同一账号自动判定**(手机号比对,仅提醒不强制登出),有接口会话失效时优先提示需要重新登录;各接口标签头带登录状态点(绿/橙/灰),失效结论按账号记录,页面重绘与网络抖动都不会误刷。
- **五类悬浮提醒**(除设置页外全局弹出,8 秒自动消失,可「前往」对应页或手动关闭):活动临期(≤3 天)、账号登录失效(库街区/云鸣潮/攻略站)、周本收尾、每日活跃度、**深塔赛季临期**(逆境深塔/冥歌海墟/终焉矩阵剩余 ≤3 天且未打满,带「已完成 X/Y」);每类可独立开关;**按天去重并持久化**(同一天重启不重复打扰);主窗口显示后即开始首轮检查(只等出口 IP 探测完成,不再固定等待 15 秒)。另有「启动时重新提醒」开关(默认关):开启后每次启动清空**当天**台账,防"第一次没看清、8 秒就没了、当天再也不会弹"。

### 签到 · 活动 · 资讯 · 兑换码

- 一键游戏签到(鸣潮全部角色)、签到奖励与统计、每日 8:00 自动签到;**多账号签到**遍历全部库街区账号拉取全部角色(角色头像走本地缓存)。
- 官方活动甘特图:当前版本活动、过期剔除、活动图自动取主色;时间轴**均匀日期刻度**(任意滚动位置都有日期参照),今日线/进度分界像素级对齐,默认滚动到今天居中,可整段回看历史。
- 资讯页:库街区 wiki 首页数据(Banner 轮播/官方资讯/热点)+ 游戏公告卡(带封面)+ 网页快捷入口(官方 wiki/地图、Gamekee/彩墨地图);轮播 B站官方多语言 PV 自动**播英文分P**(英文界面查分P接口选【英】,无英文分P回退第 1P);英文界面快捷链接切全球官方源(官网新闻/X/YouTube)。
- 兑换码:远程拉取鸣潮兑换码清单(国服/国际服,有效在前),**卡片一键复制**自动写入剪贴板并显示 3 秒悬浮成功提示;英文界面按官方译名术语表展示(星声→Astrite 等,未知条目保留原文)。

### 多语言与自更新

- 界面语言 **zh-Hans / en-US 全量切换**(1108 key 双语资源覆盖全部页面与动态消息,重启生效)。
- 应用内置 GitHub Release 自更新,通道回退 + 断点续传 + 完整性校验,详见[应用自更新](#应用自更新)。

## 环境要求

- .NET SDK 11.0 (`dotnet --version` 应显示 11.x)
- Windows 10/11 运行游戏与完整更新功能;macOS/Linux 提供 UI、主题材质、数据和视频首帧回退(游戏本体仅 Windows;Linux 视频优先使用系统 libmpv)

## 快速开始

```bash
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

```
McKuro/
├── McKuro.slnx                     # 解决方案
├── src/McKuro/                     # Avalonia 桌面应用 (Semi 主题)
│   ├── Views/                      # 主页 / 启动器 / 抽卡 / 角色 / 签到 / 活动 / 资讯 / 兑换码 / 游玩统计 / 深塔海墟 / 账号 / 设置
│   ├── ViewModels/                 # MVVM (CommunityToolkit.Mvvm)
│   ├── Controls/                   # AsyncImage / VideoBackgroundControl(libmpv) / 图表控件 / WebView2·WkWebView(极验) / Live2DModelHost
│   ├── Services/                   # 手动 DI (AppServices) + 系统材质 / 游戏进程监控 / 每日调度 / 多语言 / Live2D 运行时定位
│   └── Assets/lang/                # zh-Hans / en-US 界面语言资源 (1108 key)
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
├── tests/McKuro.Tests/             # xUnit 单元测试 (2217 个用例)
└── tests/McKuro.UiTests/           # Avalonia 无头 UI 测试 (加载真实 App.axaml)
```

## 使用说明

### 账号登录

所有接口账号(库街区/云鸣潮/官方攻略站)统一在**「账号」页**登录与管理:三张登录卡堆叠展示,支持 Token、手机号+验证码(库街区短信验证在**应用内极验窗口**完成)等方式;已登录多个接口时自动按手机号判定是否同一账号(仅提醒,不强制登出)。

### 抽卡分析

1. 在「账号」页登录库街区或云鸣潮(未登录时走本地日志通道)
2. 点击「抽卡分析 → 同步」:优先走**云鸣潮接口**,失败自动回退解密 `Client/Saved/Logs/Client.log` 提取抽卡记录 URL,从官方接口拉取全部记录;两者都失败时回退本地 SQLite 缓存展示
3. 卡池列表展示各池统计,点击查看五星出货明细(垫抽数/是否 UP)

> UP 标注依赖第三方卡池数据源(可能不可用),不可用时仅展示保底统计;常驻武器池等不可判定池不显示 UP/歪 徽章。

### 角色养成

1. 在「账号」页登录库街区(或填入 Token 与角色 ID)
2. 点击「从库街区同步」即可在界面直接查看当前账号的角色养成数据(自动缓存,数据源可切换官方攻略站)

### 服务器渠道

- **自动检测**:根据游戏目录内 KRSDK 目录识别(Bilibili/WeGame/Global/Mainland)
- 自动检测失败时可手动指定

### Live2D 模型(Windows / macOS / Linux)

Cubism Core 运行时已内置,角色模型不随包分发。请将模型文件放入 `live2d/` 目录或通过设置页导入外部 Cubism 模型。

设置页「Live2D 模型」区块:

1. **运行时已内置**:Windows(`Live2DCubismCore.dll`)、macOS(`libLive2DCubismCore.dylib`,universal)、Linux(`libLive2DCubismCore.so`)三份 Core 随包分发在程序目录的 `live2d/` 下,状态徽标显示"已就绪"
2. **导入模型**:请将 Cubism 3+ 模型文件夹放入 `live2d/` 目录(应用启动自动扫描),或在设置页点击「导入模型文件夹」选择包含 `.model3.json` 的文件夹,然后在下拉菜单中选择模型
3. **配置**:缩放(0.5~3x)/水平/垂直位置/不透明度滑条,设置页预览可拖动与滚轮缩放并实时写回,首页即时应用
4. 开启「首页显示 Live2D 模型」开关;模型叠加在首页壁纸上方、内容卡片下层(纯展示,不挡交互)

平台验证情况:**Windows x64 与 macOS arm64 已实机验证渲染**;macOS x64 与 Linux x64 的 Core 已随包内置且符号正确,但尚未实机验证。Cubism Core 与模型文件有各自的许可协议,请自行确认使用范围——随包分发的依据见 `src/McKuro/Assets/live2d/NOTICE.txt`。

### 界面语言

设置页「界面语言」支持 **简体中文 / English**,重启后生效。双语资源(1108 key)覆盖全部页面文案、消息提示与各服务层状态(`CoreStrings` 网关:Core 层经应用注册的解析器取词,未注册(单测)时回退中文原文)。

## 发布与安装包

发布 tag(`v*`)触发 GitHub Actions 全平台 NativeAOT 构建,产物附加到 Release:

| 资产 | 平台 | 说明 |
| --- | --- | --- |
| `McKuro-setup-<ver>.exe` / `McKuro-win-x64-<ver>.zip` | Windows | 安装包由 `installer/setup.iss`(Inno Setup)编译:中文/英文向导、桌面快捷方式、卸载 |
| `McKuro-osx-arm64-<ver>.dmg` / `McKuro-osx-x64-<ver>.dmg` | macOS | arm64 包内置 libmpv,视频开箱可用;未签名,首次右键 → 打开 |
| `mckuro_<ver>_amd64.deb` / `mckuro-<ver>-1.x86_64.rpm` | Linux | 视频需系统 libmpv,缺失回退静态封面 |

解压类资产 `chmod +x McKuro` 后运行。本地编译安装包(需安装 Inno Setup 6):

```bash
ISCC.exe installer\setup.iss /DMyAppVersion=1.3.5
```

## 应用自更新

设置页检查 GitHub Release(默认仓库 `ZPC5560/McKuro`),更新链路参考 [Haiyu](https://github.com/HaiyuGame/Haiyu) 的实现:

- **检查回退**:GitHub API → GitHub HTML 双通道依次降级,匿名配额耗尽或 `api.github.com` 不可达时仍能更新;Releases 结果缓存 5 分钟(启动自动检查与手动点击不重复打满配额)。
- **下载**:断点续传(`.part` + Range,卡死自动重试);提供摘要(GitHub 自动为资产计算的 sha256,即发布页上可复制的摘要文本;兼容 Release 正文)时进行 **sha256 完整性校验**,不符自动丢弃重下;未提供摘要时不阻断更新,设置页如实标注当前是否带校验。
- **可选加速**:下载加速模板(含 `{downloadUrl}` 占位符,如 `https://gh-proxy.example/{downloadUrl}`);GitHub IP 域前置(默认关,开关即生效,绕过 DNS 污染直连内置 IP 表,单个 IP 独立 5 秒超时后自动换下一个)。
- **安装**:优先下载 zip 绿色包(解压替换安装目录并重启);exe 安装包走静默更新(`/VERYSILENT` + `/DIR` 锁定当前目录,目录可写时 `/CURRENTUSER` 免 UAC,装完由监视脚本自动拉起新版),全程零向导。
- **自动检查**:启动后延迟 5 秒静默检查(默认开);发现新版可自动下载安装并重启(零点击,默认关)或弹窗询问(立即更新/稍后/跳过此版本);支持跳过指定版本。手动双击 setup.exe 时自动定位既有安装目录(应用启动自注册 `HKCU\Software\McKuro\InstallPath`,覆盖无卸载注册表项的 zip 便携版)。

## 测试与 CI

- `tests/McKuro.Tests`:xUnit 单元测试 **2217 个用例**(覆盖日志解密、抽卡分析、卡池统计、更新链路、通知、多语言等)。
- `tests/McKuro.UiTests`:Avalonia 无头 UI 测试,加载真实的 `App.axaml` 资源与样式,端到端冒烟验证启动装配。
- `build-and-test.yml`:push/PR 在 Linux + Windows 双平台矩阵构建并跑全量测试;发布 tag 或手动触发时进行全平台 AOT 构建并附加 Release 资产。
- `website.yml`:`website/` 或 `website-src/` 变更时重新构建并部署官网。

## 日志

应用将运行日志写入日志目录(**Windows: exe 所在目录\logs;macOS/Linux: %AppData%\McKuro\logs**),按类型分目录(`SmsLogin`/`GeetVerifyService`/`GameUpdater` 等),目录内按日期分文件(`McKuro-yyyyMMdd.log`),跨天自动新建、旧文件保留。内容覆盖极验验证、短信验证码发送响应、更新与下载等关键流程,便于本地排查;设置页「打开日志目录」按钮可直达日志根目录。

## 官网

项目官网发布在 GitHub Pages:<https://zpc5560.github.io/McKuro/>

- `website/` 是构建产物(直接可浏览),`website-src/` 是可维护的源文件。
- 源文件按职责分片:`website-src/html/`、`css/`、`js/`,按文件名顺序拼接;图标放 `website-src/src/icons/`(Phosphor,MIT),字体源放 `website-src/font-src/`。
- 重新构建:

  ```bash
  pip install fonttools brotli
  python website-src/build.py
  ```

  构建会把中文字体裁剪到页面实际用到的字形(约 3.4 MB → 约 220 KB),并把所有图标内联成 SVG 雪碧图。页面不请求任何 CDN。

- `.github/workflows/website.yml` 会比对构建结果与已提交产物,不一致就直接失败,避免线上跑的是过期副本。

> 页面里的界面截图均为**网页重绘**,使用示例数据,不含任何真实账号信息。

## 隐私与数据

- 所有数据保存在本机 `%AppData%/McKuro`(Windows)或 `~/.local/share/McKuro`(macOS/Linux)
- 抽卡记录与角色数据仅用于本地展示,不上传任何服务器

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
- `鸣潮` / `Wuthering Waves` 名称、游戏数据接口及相关内容权利归库洛游戏 / 库街区等权利人所有,本项目与其无关联(详见[免责声明](#免责声明))。

## 免责声明

McKuro 为社区驱动的开源项目,与库街区、鸣潮官方无任何关联,游戏名称、图标及数据接口相关权利归其权利人所有。本项目仅用于本地数据展示与游戏体验辅助。
