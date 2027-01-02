# Changelog

<!--bilingual-from: 1.3.8.1-->

本文件是 McKuro 发布说明的**唯一数据源**，三个消费端由它保持同步：

- **GitHub Release 正文** — tag 发布时 CI 自动提取对应小节写入（`python tools/changelog.py extract <版本>`；若该版有英文正文，Release 里中文在前、`## English` 在后）
- **官网「更新日志」区块** — `website-src/build.py` 构建时从本文件渲染注入，右上角可切换中文 / English
- **仓库直接阅读** — 就是本文件

发新版本时**只改本文件**：在顶部插入 `## [X.Y.Z] - YYYY-MM-DD` 小节（组标题 `### Added / Changed / Removed / Fixed`，也可用中文组名），打 tag 后 Release 与官网自动跟随。结构自检：`python tools/changelog.py check`。

## 双语写法

自 1.3.8.1 起每个版本都要带中英文两段正文。写法固定为：中文正文照旧写在前面，英文正文整块放进 `<!--en-->` 与 `<!--/en-->` 之间，并自带一套英文分组标题（`### Added` / `### Changed` / `### Fixed`，不要写中文组名、也不要用 `en:` 前缀）。

英文块示例（占位符用尖括号写法，避免被当成真实版本小节）：

```
<!--en-->

### Added

- **<English item>**: <English description>

### Fixed

- **<English fix>**: <English description>

<!--/en-->
```

要点：

- 两个标记各自独占一行，每节**只能有一个**英文块，且必须放在该节末尾；标记本身不会渲染到官网或 Release 里。
- 英文块必须有分组标题和条目，不能是空块（`check` 会报错）。
- 中文段落与英文段落**同源同序**，条目不必逐句对译，但覆盖面要一致。
- 语言标记只放正文末尾；文件顶部只放 `<!--bilingual-from: <版本>-->` 这一行声明。

那行声明表示「从哪一版开始必须双语」：`check` 对所有 **≥ 该版本**的版本强制要求非空英文块，更旧的版本允许只有中文（历史记录不回填）；但任何人给旧版本补了英文块，它的完整性一样受校验。声明缺省时按「最新版本必须双语」处理。

单语命令仍可单独取：`extract <版本>` 出中文（历史行为不变），`extract <版本> --lang en` 出英文（缺失时回退中文并向 stderr 告警），`has-lang <版本> en` 用退出码回答该版有没有英文（CI 用它决定是否拼双语）。

## [1.4.0.2] - 2027-01-02

### Changed

- **应用更新默认走加速下载**:下载加速模板默认 `https://gh-proxy.com/{downloadUrl}`,检查更新拿到的安装包地址自动套用(形如 `https://gh-proxy.com/https://github.com/.../releases/download/...`);镜像下载失败自动回退官方直链再试一轮,不因加速站不稳卡死更新。设置页可改模板或清空直连。
- **旧加速写法自动修正**:此前手填的纯前缀模板(如 `https://gh-proxy.com/`,缺 `{downloadUrl}` 占位符)是无效配置且一直被静默忽略,升级后自动修正为默认模板;其它镜像前缀与已带占位符的模板原样保留。

<!--en-->

### Changed

- **App updates download via accelerator by default**: the download accelerator template now defaults to `https://gh-proxy.com/{downloadUrl}`, applied to the installer URL found by update checks (e.g. `https://gh-proxy.com/https://github.com/.../releases/download/...`). If the mirror download fails, the updater automatically retries from the official direct link so a flaky accelerator never blocks updating. The template can be changed or cleared (direct download) in Settings.
- **Legacy accelerator entries fixed automatically**: prefix-only templates written before this release (e.g. `https://gh-proxy.com/`, missing the `{downloadUrl}` placeholder) were invalid and silently ignored; they are migrated to the default template on upgrade. Other mirror prefixes and templates that already contain the placeholder are kept as-is.

<!--/en-->

## [1.4.0.1] - 2027-01-01

### Added

- **鸣潮与战双帕弥什** 可在主页切换，也可只启用其中一款。每款游戏独立管理安装、账号、角色、每日数据和游玩记录。macOS 支持识别并启动 Mac App Store 版鸣潮。
- **Android 随行端 0.1.0** 可在同一可信局域网发现桌面端，输入六位配对码后同步角色、装备、资源和挑战快照，离线也可查看。手机无需登录库街区。
- **养成助手** 支持带工具调用的 OpenAI 兼容服务，可选 Brave Search 或 Tavily 检索攻略。允许模型读取当前账号数据的开关默认关闭。
- **桌面端 MCP 和 Agent Skill** 可按游戏与账号只读查询快照。手机同步和 MCP 分别控制，默认都关闭。仅开启 MCP 时只监听本机。

### Changed

- **Windows 覆盖安装** 请先退出旧版，再运行安装包并确认原安装目录。无需先卸载，安装时保留自行添加的 Live2D 模型、日志和其他文件。1.4.1 用户需手动安装，自动更新不会降级到 1.4.0.1。
- **战双机体详情** 桌面和手机按武器、共鸣、意识套装和辅助机分组显示，长名称可换行。桌面端随窗口调整列数，手机端使用与桌面端相同的应用图标。
- **多账号选择** 手机同步到同一游戏的多个账号时需先选择，切换后清空对话。升级旧测试版后请重新同步一次，离线缓存会与配对电脑绑定。MCP 匹配多个账号时先列出候选身份，指定账号后才返回养成明细。
- **战双游戏内补丁** 启动前检查补丁目录能否写入，受限时给出处理提示，并防止重复启动。若从受限目录运行，请下载正式安装包并安装到默认目录。
- **手机和 Agent 数据时效** 每个区块分别记录来源、采集时间和缺失原因，便于区分未采集的数据与真实零值。

### Fixed

- **战双今日数据** 优先使用官方启动器中区服和角色都匹配的数据。修复血清回满时间、每日活跃、幻痛囚笼和纷争战区奖励进度显示，超出活跃奖励上限时单独列出实际获得值。
- **战双窗口设置** 启动成功后默认最小化到任务栏，退出游戏后恢复主窗口。可在「设置 → 游戏 → 游戏启动」单独关闭或改到托盘，不影响鸣潮。
- **账号隔离** 修复鸣潮按同一角色编号误读其他账号缓存、战双在缺少归属信息时误选本地角色的问题。无法确认归属的记录保持独立。
- **跨平台显示与性能** 改进图片加载和后台动画处理，修复 macOS 启动按钮、窗口显示及路径检查问题。

<!--en-->

### Added

- **Wuthering Waves and Punishing: Gray Raven** can be enabled together or separately. Each game has its own installation, accounts, characters, daily data and play history. On macOS the launcher can detect and start the Mac App Store edition of Wuthering Waves.
- **Android companion 0.1.0** discovers the desktop on a trusted LAN. Pair with a six-digit code to sync characters, equipment, resources and challenge snapshots for offline viewing. No KuroBBS sign-in is needed on the phone.
- **Build advice** supports OpenAI-compatible services with tool calling and optional Brave Search or Tavily web search. Sharing data from the selected account with the model is off by default.
- **Desktop MCP and Agent Skill** provide read-only access to snapshots filtered by game and account. LAN sync and MCP are independent and off by default. With only MCP enabled, the server listens on loopback.

### Changed

- **Windows installation** preserves custom Live2D models, logs and other personal files. Close the old launcher and install into its existing folder without uninstalling first. Users of 1.4.1 need the manual installer because automatic updates do not downgrade to 1.4.0.1.
- **PGR frame details** group weapons, resonances, memory sets and CUBs on desktop and Android. Long names wrap and desktop columns adapt to the window. The Android icon now matches the desktop icon.
- **Account selection** is required when multiple accounts are available for a game. Switching clears chat history. Sync once after updating an earlier test APK to bind the offline cache to the paired desktop. MCP lists candidates before returning individual account details.
- **PGR in-game patches** now have a write access check before launch. McKuro explains access failures and prevents duplicate game starts. If running from a restricted folder, use the release installer and its default location.
- **Snapshot freshness** is reported per section with its source, capture time and any reason for missing data. Missing values remain distinct from zero.

### Fixed

- **PGR daily data** now prefers an exact server and character match from the official launcher. Serum recovery time, activity and Pain Cage and War Zone rewards display correctly. Activity earned above the reward cap is shown separately.
- **PGR launch behavior** now defaults to minimizing to the taskbar on launch and restoring the window on exit. Choose the tray or turn this off under Game Launch without changing Wuthering Waves settings.
- **Account isolation** prevents Wuthering Waves from reading another owner's cached roster with the same player ID and PGR from guessing a local player when ownership is unclear. Ambiguous history stays separate.
- **Desktop rendering and performance** improve with changes to image loading and background animation. This release also fixes macOS window rendering, launch button contrast and path checks.

<!--/en-->

## [1.4.0] - 2026-12-24

### Added

- **复用官方启动器的预下载缓存**：识别对应渠道、版本和画质的已完成预载；符合条件的旧 McKuro 预载也可迁入共享缓存，不必重新下载。
- **预下载完成提示与安装体积预估**：选择全量或精简时，可查看更新后的预计游戏大小；预下载完成后可按实际规格查看同一口径的估算。

### Changed

- **预下载不再挡住当前版本**：开始下载后才显示完整进度卡；游戏运行时自动暂停，退出后只恢复由游戏触发的暂停。预载完成不会自动安装。
- **降低差分更新的临时磁盘占用**：安装前检查可用空间，按差分依赖分批合成和替换，复用已校验文件；空间不足时给出所需、可用和缺少的容量。

### Fixed

- **正式更新不再重复询问下载规格**：目标版本已有可用预载时直接复用；全量更新后不显示「补全资源」，精简安装也只有当确实还有被跳过的文件时才显示。
- **战歌同奏和逆境深塔完成后不再提醒**：周本按绑定角色的本周剩余次数判断，深塔按当期深境区成绩判断；缺少有效进度时不误发提醒。
- **活动页区分暂无活动与加载失败**：活动和卡池从同一次请求读取；全部过期时显示空状态，而不是留下一张空白时间表。
- **恢复旧版 Linux 的 SQLite 兼容性**：固定兼容的原生 SQLite 依赖，避免更新后在较旧的 Linux 发行版上无法启动。

<!--en-->

### Added

- **Reuse the official launcher's pre-download cache**: completed pre-downloads are recognized for the matching channel, version, and quality tier. Compatible legacy McKuro pre-downloads can move into the shared cache without downloading again.
- **Pre-download completion and installed-size estimates**: compare the estimated installed sizes for Full and Minimal, then view the estimate for the actual selection after the pre-download finishes.

### Changed

- **Keep the installed game playable during pre-downloads**: the full progress card appears only after downloading starts. Playing the game pauses the pre-download, and exiting resumes it only if the game caused the pause. The update is not installed automatically.
- **Reduce temporary disk space for differential updates**: check free space before installation, apply patch groups in dependency order, and reuse verified files. If space is insufficient, show the required, available, and missing space.

### Fixed

- **Don't ask for a download size twice when installing an update**: reuse a usable pre-download for the target version. A Full update no longer offers to download optional resources; a Minimal installation shows that option only while skipped files are still missing.
- **Stop reminders after weekly boss or Tower of Adversity completion**: use the bound character's remaining weekly attempts and the current Deep Tower results. Missing or unconfirmed progress no longer triggers a reminder.
- **Distinguish an empty Events page from a loading failure**: fetch events and banners together, and show an empty state when nothing is active rather than a blank timeline.
- **Restore SQLite compatibility on older Linux distributions**: pin compatible native SQLite dependencies to avoid startup failures on older distros.

<!--/en-->

## [1.3.8.9] - 2026-12-13

### Added

- **检查更新时自动带出新版本的更新日志**：发现新版本后,设置页「关于 · 应用更新」与启动更新弹窗会直接列出这一版改了什么(分组标题 + 逐条说明),不必先装完或手动跑一趟 Release 页才知道。更新日志来自 Release 正文,与 `CHANGELOG.md` 同源(`.github/actions/sync-release-notes` 写入),因此仓库、官网与客户端三处永远一致
- **更新日志按软件语言自动切换**：双语发布版本在正文里同时带中英文,客户端按当前界面语言取对应那份;英文界面遇到只有中文的历史版本时显示中文原文并明确标注「该版本未提供英文更新说明」,不假装翻译过。右上角还可手动在中英之间互切
- **新增不计 API 配额的更新日志通道**：匿名 API 被限流或不可达时,检查更新会走 HTML 回退通道 —— 该通道本身没有 Release 正文,现改从公开的 `releases.atom` 摘要流按 tag 取回正文,渲染结果与 API 通道逐条一致;取不到正文时更新本身照常可用
- **新增 42 项自动化守卫**:覆盖 Markdown 子集解析(加粗/行内代码/链接/缩进子条目/中英两种分隔形态)、语言选择与缺失回退、API 与 HTML 两条通道的接入,以及无头 UI 里更新说明控件的真实渲染(单元测试总数增至 **2193**)
- **新增性能与交互回归守卫**:覆盖关闭 Live2D 时跳过模型扫描、相同周报复用图表数据、设置页滚动位置恢复、统计日期归属与游戏资源窗口关闭入口;单元测试总数增至 **2217**

### Fixed

- **限制更新日志里的链接协议**:更新说明来自远程正文,渲染出的链接一律先过滤协议,只允许 http/https 交给系统浏览器,避免 `file:` / `ms-msdt:` 之类的协议处理器被间接执行
- **首页关闭 Live2D 后不再扫描模型**:实例化首页与同步设置变化时,关闭状态现在直接跳过目录递归与原生库探测,避免无意义的磁盘访问
- **游玩统计相同数据不再重复重建**:读库和日志分析返回同一周数据时复用日期条与热力格,仅在时段、数值或峰值变化时更新对应条目,并修复当天日期格式不匹配导致的空柱显示
- **设置页切分组保留滚动位置**:分类与子标签各自记录滚动偏移,切走再返回或重新挂载设置页都能回到原位置
- **游戏资源窗口关闭入口归一**:移除标题区重复的 X,只保留底部明确的「关闭」按钮与系统标题栏关闭控件
- **优化启动与页面切换开销**:首页模型查找延后到真正启用时,清单读取按导航请求合并,无残留清理跳过体积统计,下载缓冲改用池化内存,视频/封面按代次恢复并避免旧请求覆盖新图,全透明 Live2D 停止连续渲染循环,后台 GC 与官网演示切换也做了收敛

<!--en-->

### Added

- **New-version release notes now come with the update check**: once a newer version is found, Settings → About → App updates and the startup update prompt list what actually changed in that release (grouped headings + itemised notes), so you no longer have to install first — or open the Release page by hand — to find out. The notes come from the GitHub Release body, which is generated from `CHANGELOG.md` (`.github/actions/sync-release-notes`), keeping the repo, the website and the client on one single source
- **Release notes follow the app language automatically**: bilingual releases carry both Chinese and English bodies, and the client picks the one matching the current UI language. On an English UI with a Chinese-only historical release, the Chinese text is shown with an explicit "no English notes for this release" notice instead of pretending it was translated. A manual zh/en switch is also available in the corner
- **New release-notes channel that uses no API quota**: when the anonymous API is rate-limited or unreachable, the update check falls back to the HTML channel — which has no release body — so the notes are now fetched from the public `releases.atom` feed by tag and render item-for-item identically to the API path. If the body cannot be fetched, the update itself still works
- **42 new automated guards**: covering the Markdown-subset parser (bold / inline code / links / indented sub-items / both zh-en separators), language selection and the missing-language fallback, both update channels, and the notes control rendering for real in the headless UI suite (bringing the unit suite to **2,193 passing tests**)
- **New performance and interaction guards**: covering model-scan suppression while Live2D is off, chart reuse for identical play-time weeks, settings scroll restoration, calendar-day attribution, and the Game Resources close affordance; the unit suite now has **2,217 passing tests**

### Fixed

- **Restricted the link schemes shown in release notes**: notes come from remote content, so every rendered link is protocol-filtered first and only http/https is handed to the system browser, preventing `file:` / `ms-msdt:` style protocol handlers from being reached indirectly
- **No more model scans while Live2D is disabled**: home-page construction and settings updates now short-circuit before directory recursion or native-library probing
- **Identical play-time weeks no longer rebuild their charts**: database and log analysis reuse daily and hourly items when the data is unchanged, updating only entries that actually changed; day attribution now matches the service date format
- **Settings preserve scroll position across tabs**: each category and sub-tab keeps its own offset, restored when navigating back or remounting the settings view
- **One in-app close action in Game Resources**: the redundant header X was removed, leaving the explicit bottom Close button and the native title-bar control
- **Reduced startup and navigation overhead**: model lookup is deferred until Live2D is enabled, manifest reads are shared across navigation requests, empty residue scans skip size walks, download buffers are pooled, video/cover restoration is generation-aware, fully transparent Live2D models stop their render loop, and background GC plus the website demo switching were tightened

<!--/en-->

## [1.3.8.8] - 2026-12-02

### Added

- **新增独立的崩溃报告链路**：托管异常不再只混在主日志里 —— `WriteCrash` 为每次未处理异常单独落一份报告（含来源、版本、OS、进程 ID、面包屑），按异常实例引用去重，自动只保留最近 20 份；`TaskScheduler.UnobservedTaskException` 单独写入 `unobserved.log` 并在超过 2 MB 时轮转。`Program.Main` 的启动段也加了面包屑与兜底 `try/catch`，启动期崩溃不再静默退出
- **新增 Windows 原生崩溃捕获**：`WindowsNativeCrashLog` 以 `SetUnhandledExceptionFilter` 接管原生未处理异常，把异常码（`EXCEPTION_ACCESS_VIOLATION` / `STATUS_HEAP_CORRUPTION` 等）、异常地址与最近面包屑写进独立文件，用于定位 libmpv / Live2DCubismCore / WebView2 等原生库触发的崩溃（此前这类崩溃完全无痕）。纯 P/Invoke 实现，不依赖反射，兼容 Native AOT
- **新增崩溃安全原子落盘**：`AtomicFile` 统一「写同目录一次性临时文件 → `Flush(flushToDisk: true)` 刷盘 → 原子替换」，并补上损坏文件隔离（`Quarantine`）与 `privateMode` 下 0600/0700 权限收紧；设置、通知台账、图标目录、资源包标记、payload 落盘、设备 ID 全部改走该实现，写入中途断电/被杀不再留下半截文件
- **新增 macOS / Linux 密钥加密**：这两个平台此前是**明文**保存 token / 手机号 / 设备号。现改用 AES-256-GCM（`aesgcm:v1:` 前缀），主密钥优先存入系统钥匙串（macOS `security` / Linux `secret-tool`），无钥匙串的无头环境回退到 0600 私有密钥文件；旧明文数据在下次保存时自动转密文，解密失败返回空串绝不抛异常
- **新增更新包离线签名校验**：发布流程在 CI 里生成并用 ECDSA P-256 私钥签名 `update.json`（资产名 / 大小 / sha256 清单），客户端优先采用验签通过的清单条目作为下载地址与摘要，并标记 `IsSignatureVerified`；一旦**发现了签名清单但验签失败**，直接拒绝本次更新而不再回退到无签名的 HTML 通道
- **新增 Avalonia 无头 UI 测试工程**：`tests/McKuro.UiTests` 以 `Avalonia.Headless.XUnit` 加载真实的 `App.axaml` 资源与样式，端到端冒烟验证启动装配（`App.HeadlessTestMode` 跳过后台调度与网络初始化），并已并入解决方案与 CI
- **新增构建质量门禁与集中包管理**：引入 `Directory.Packages.props`（CPM）统一全部包版本；对本仓库自有工程开启 `TreatWarningsAsErrors` + `AnalysisLevel=latest-recommended`（vendored `Sparkle.Live2DView` 豁免，依赖漏洞公告保留为警告）
- **新增自动化守卫与回归测试**（单元测试总数增至 **2153**）：覆盖崩溃报告与 Windows 原生崩溃捕获、原子落盘与跨平台密钥加密、更新清单验签与 macOS dmg 资产选择、双平台 CI 矩阵与打包口径

### Changed

- **升级到 .NET 11 / SDK 11.0.100**：`TargetFramework` 全面改为 `net11.0`，`global.json` 锁 11.0.100（`rollForward: latestFeature`），CI 从硬编码 `10.0.x` 改为读取 `global.json`；`Microsoft.Extensions.*` 系列升到 11.0.0，并按 `NU1510` 移除了已内置于 net11.0 共享框架的 `*.Abstractions` 直接引用，避免与框架自带程序集冲突
- **新增 AOT 体积与运行期特性裁剪**：指定 RID 的 Release 发布启用 `OptimizationPreference=Size`、`IlcFoldIdenticalMethodBodies`，并关闭 `EventSourceSupport` / `DebuggerSupport` / `HttpActivityPropagationSupport` / `MetricsSupport` / `MetadataUpdaterSupport` / `BinaryFormatter` 等桌面端用不到的特性
- **从源头收敛图形与 GC 内存**：Skia 增加 `MaxGpuResourceSizeBytes = 48 MB` 上限，抑制多角色立绘、抽卡图与封面反复切换导致的显存/工作集膨胀；宿主配置 `System.GC.ConserveMemory = 5`，与既有空闲工作集交还逻辑互补
- **打包产物只保留真正的安装格式**：macOS 仅产出 `.dmg`、Linux 仅产出 `.deb` / `.rpm`，不再附带裸 `.zip` / `.app.zip` / `.tar.gz`；Windows zip 绿色包优先用 `7z -mx=9` 压缩。README 的资产表随之更新
- **CI 从单平台扩展为双平台矩阵**：`build-test` 同时在 `ubuntu-latest` 与 `windows-latest` 上构建并跑全量测试（含新增的 UI 测试工程），并加了 `concurrency.cancel-in-progress`，同一分支的旧运行会被新提交取消
- **换取活动（卡池）不再参与临期提醒**：卡池到期属于玩家预期内的轮换，与版本活动「错过就没」性质不同；`pool:` 前缀 Key、卡池卡片的忽略按钮与对应调度分支一并下线，老设置里残留的 `pool:` 记录在清理时顺手移除。设置页文案同步改为「版本活动结束前 3 天内每日提醒（换取活动卡池不提醒）」

### Removed

- **移除 `AppUpdateService` 中卡池相关的提醒入口与设置项**：`ActivityReminderPolicy.PoolKey` 与 `ActivityPoolItem.IsIgnored` / `IgnoreButtonText` / `TogglePoolIgnoreCommand` 删除，避免与主提醒链路重复打扰

### Fixed

- **修复创建桌面快捷方式偶发失败（间歇性死锁）**：`DesktopShortcutService` 重定向了 PowerShell 的 `stderr` 却从不读取，管道缓冲区（约 4 KB）写满后子进程阻塞在写 stderr 上永不退出，`WaitForExit(30s)` 只能干等到超时 —— 表现为「偶尔创建快捷方式失败」。改为异步 `ReadToEndAsync` 持续消费，超时后按进程树杀掉避免残留 `powershell` 占住 `.lnk`
- **修复图表预缓存画刷的跨线程访问崩溃**：`TimeLineChart` 的浅色/深色 palette 是**静态**实例，可变画刷（`SolidColorBrush` / `LinearGradientBrush`）是 `AvaloniaObject`，谁先读就绑定谁的线程，另一线程再读会抛「The calling thread cannot access this object」。改用 `Immutable*` 变体并统一为 `IPen`，任何线程只读都安全
- **修复视频转码超时计时器泄漏**：`VideoTranscoder` 的 `Task.Delay(Timeout)` 在转码正常结束后仍在后台空转最长 5 分钟，现改为可取消的 `CancellationTokenSource`，成功路径立即取消
- **修复设置页/通知台账/图标缓存的非原子写入**：改用 `AtomicFile` 后，写一半被中断不再产生「半截 JSON / 半截 PNG」被永久命中的坏缓存
- **修复 `HomeViewModel` 账号切换的全量枚举**：`Options.FirstOrDefault()` 改为下标访问，避免在热路径上走 LINQ 枚举器
- **修复 `IconDiskCacheService` 分类名安全检查的逐次分配**：`IndexOfAny(new[]{...})` 改为 `SearchValues<char>` + `Span` 重载，热路径零分配
- **修复 macOS 自更新通道随打包改版失效**：CI 改为只发布 `.dmg` 后，`PickAsset` 仍只认 `.zip`，两个检查通道都会挑不到资产并静默当作「已是最新」——macOS 更新等于断掉。现补 `.dmg` 回退（zip 与 dmg 并存时仍优先走已验证的 zip 替换流程），并在下载完成后挂载安装盘、明确提示把 McKuro 拖入「应用程序」，不再假装零点击安装

<!--en-->

### Added

- **New dedicated crash-report pipeline**: managed exceptions no longer only land in the main log — `WriteCrash` writes one report per unhandled exception (source, version, OS, PID, breadcrumbs), deduplicates by exception instance identity, and keeps only the 20 most recent files; `TaskScheduler.UnobservedTaskException` goes to its own `unobserved.log` which rotates at 2 MB. `Program.Main` now records breadcrumbs and wraps the startup path in a fallback `try/catch`, so early crashes are no longer silent
- **Windows native crash capture**: `WindowsNativeCrashLog` installs a `SetUnhandledExceptionFilter` hook that records the exception code (`EXCEPTION_ACCESS_VIOLATION`, `STATUS_HEAP_CORRUPTION`, …), the faulting address and recent breadcrumbs to a standalone file — making libmpv / Live2DCubismCore / WebView2 native faults diagnosable for the first time. Pure P/Invoke, no reflection, Native AOT safe
- **Crash-safe atomic writes**: `AtomicFile` centralizes "write a per-call temp file in the same directory → `Flush(flushToDisk: true)` → atomic replace", plus corrupt-file quarantine (`Quarantine`) and 0600/0700 permission tightening under `privateMode`; settings, the notification ledger, the icon catalog, resource-pack markers, payload dumps and the device ID all route through it, so an interrupted write can no longer leave a half-written file behind
- **macOS / Linux secret encryption**: these platforms previously stored tokens, phone numbers and device IDs **in plaintext**. They now use AES-256-GCM (`aesgcm:v1:` prefix) with a master key kept in the OS keychain (macOS `security` / Linux `secret-tool`), falling back to a 0600 private key file on headless systems; legacy plaintext values are re-encrypted transparently on the next save, and a failed decrypt returns an empty string instead of throwing
- **Offline update-manifest signature verification**: the release pipeline now generates and signs `update.json` (asset name / size / sha256 manifest) with an ECDSA P-256 key, and the client prefers verified manifest entries for both download URL and digest, exposing `IsSignatureVerified`. If a manifest **is present but fails verification**, the update is rejected outright rather than silently falling back to the unsigned HTML channel
- **New Avalonia headless UI test project**: `tests/McKuro.UiTests` loads the real `App.axaml` resources and styles via `Avalonia.Headless.XUnit` and smoke-tests the startup wiring end to end (`App.HeadlessTestMode` skips background schedulers and network init); it is wired into the solution and CI
- **Build quality gate and central package management**: added `Directory.Packages.props` (CPM) to pin every package version, plus `TreatWarningsAsErrors` with `AnalysisLevel=latest-recommended` for first-party projects (vendored `Sparkle.Live2DView` is exempt and dependency advisories stay warnings)
- **New automated guard and regression tests** (bringing the suite to **2,153 passing tests**): covering crash reporting and Windows native crash capture, atomic writes and cross-platform secret encryption, update-manifest verification and macOS dmg asset selection, and the two-OS CI matrix and packaging rules

### Changed

- **Upgraded to .NET 11 / SDK 11.0.100**: `TargetFramework` is now `net11.0`, `global.json` pins 11.0.100 (`rollForward: latestFeature`) and CI reads `global.json` instead of hard-coding `10.0.x`; the `Microsoft.Extensions.*` packages moved to 11.0.0, and direct `*.Abstractions` references were dropped per `NU1510` because they now ship in the net11.0 shared framework
- **New AOT size and feature trimming**: RID-specific Release publishes enable `OptimizationPreference=Size` and `IlcFoldIdenticalMethodBodies` and disable `EventSourceSupport`, `DebuggerSupport`, `HttpActivityPropagationSupport`, `MetricsSupport`, `MetadataUpdaterSupport`, `BinaryFormatter` and other features a desktop app never uses
- **Graphics and GC memory reined in at the source**: Skia now caps `MaxGpuResourceSizeBytes` at 48 MB to curb VRAM/working-set growth from repeatedly switching character art, gacha art and covers, and the host sets `System.GC.ConserveMemory = 5` to complement the existing idle working-set trimmer
- **Packaging ships only real install formats**: macOS publishes `.dmg` only and Linux `.deb` / `.rpm` only, dropping the bare `.zip` / `.app.zip` / `.tar.gz` assets; the Windows portable zip now prefers `7z -mx=9`. The README asset tables were updated to match
- **CI moved from one platform to a two-OS matrix**: `build-test` now builds and runs the full suite (including the new UI test project) on both `ubuntu-latest` and `windows-latest`, with `concurrency.cancel-in-progress` so a new push cancels the stale run on the same branch
- **Banner pools no longer trigger expiring reminders**: a banner ending is an expected rotation rather than a "gone for good" event like a version activity ending, so the `pool:` key prefix, the pool card's ignore button and the corresponding scheduler branch were removed, and leftover `pool:` entries are pruned from existing settings. The settings copy now reads "daily alert within 3 days before a version event ends (banner pools excluded)"

### Removed

- **Removed the pool reminder entry points and settings from `AppUpdateService`'s sibling reminder path**: `ActivityReminderPolicy.PoolKey` plus `ActivityPoolItem.IsIgnored` / `IgnoreButtonText` / `TogglePoolIgnoreCommand` are gone, eliminating duplicate noise alongside the main reminder pipeline

### Fixed

- **Fixed intermittent desktop-shortcut creation failures (a deadlock)**: `DesktopShortcutService` redirected PowerShell's `stderr` but never read it, so once the ~4 KB pipe buffer filled the child blocked writing to stderr and never exited, leaving `WaitForExit(30s)` to time out — observed as "shortcut creation sometimes fails". It now drains the stream via `ReadToEndAsync`, and kills the process tree on timeout so a stray `powershell` cannot keep holding the `.lnk`
- **Fixed a cross-thread crash from the chart's cached brushes**: `TimeLineChart`'s light/dark palettes are **static** instances, and mutable brushes (`SolidColorBrush` / `LinearGradientBrush`) are `AvaloniaObject`s that bind to whichever thread touches them first — reading from another thread throws "The calling thread cannot access this object". They now use `Immutable*` variants typed as `IPen`, making read-only access safe from any thread
- **Fixed a leaked video-transcode timeout timer**: `VideoTranscoder`'s `Task.Delay(Timeout)` kept spinning for up to 5 minutes after a successful transcode; it is now a cancellable `CancellationTokenSource` that is cancelled immediately on the success path
- **Fixed non-atomic writes in settings, the notification ledger and the icon cache**: with `AtomicFile` in place, an interrupted write can no longer leave a "half JSON / half PNG" that gets permanently served as a bad cache entry
- **Fixed `HomeViewModel`'s full enumeration on account switch**: `Options.FirstOrDefault()` became direct index access, avoiding a LINQ enumerator on a hot path
- **Fixed per-call allocations in `IconDiskCacheService`'s category-name guard**: `IndexOfAny(new[]{...})` was replaced with a `SearchValues<char>` + `Span` overload, making the hot path allocation-free
- **Fixed the macOS self-update channel breaking with the new packaging**: once CI published `.dmg` only, `PickAsset` still recognized `.zip` alone, so both check channels found no asset and silently reported "already up to date" — the macOS update path was effectively dead. Added a `.dmg` fallback (a zip still wins when both exist so the proven replacement flow stays in use) and, after download, the installer image is mounted with an explicit "drag McKuro into Applications" prompt instead of pretending to install in place

<!--/en-->

## [1.3.8.7] - 2026-11-29

### Added

- **官网首屏新增四幕交互式宣传动画**：在首页标题与下载入口下方加入复刻桌面端 Mica 液态玻璃质感的 4 幕动态预览剧场（启动更新与速率波形 / 今日数据与实时倒计时 / 抽卡曲线与五星出货 / 深塔海墟与轻量化内核），支持章节点击切换、暂停/继续、悬停暂停、离屏自动停表及 `prefers-reduced-motion` 无障碍适配
- **新增 82 项自动化守卫与回归测试**（单元测试总数增至 **2125**）：覆盖 CI 打包瘦身与跨平台载荷、Core 层编码等价性与 AOT 正则、控件事件退订与主题切换、页面激活与窗口最小化停表、懒加载及优雅退出链路

### Changed

- **大幅缩减安装包与绿色包体积**：剥离原内置 Live2D「心」双形态模型资源（仅保留三平台 Cubism Core 运行时与许可声明，用户可自行导入外部模型）；CI 打包阶段统一排除 `*.pdb` / `*.lib` / `*.dbg` / `*.dSYM` 等 ~280 MB 调试符号，并按目标平台/RID 仅分发对应平台的原生库与工具（`WebView2.Core.dll` 仅限 Windows JIT、`hpatchz.exe` 仅限 Windows、三平台 `Live2DCubismCore` 各自按平台打包）
- **非首屏页面改为按需首次加载，消除冷启动风暴**：将 `ViewModelBase` 统一收口出 `OnNavigatedTo()`、`SetPageActive(bool)` 与 `SetShellVisible(bool)`，12 个常驻页面中非首屏页面的联网与磁盘重任务全部延后至首次进入时触发，降低冷启动内存、带宽峰值与接口并发风控风险
- **资源闸门与后台停表全面收口**：解耦 Live2D / mpv / WebView 的加载与释放闸门；主页 1 秒倒计时随切页、窗口最小化与托盘隐藏自动停表；手动关闭或被挤出的悬浮提醒卡片立即停止 8 秒计时器；应用退出时经 `desktop.Exit` 与 `AppServices.Shutdown()` 按序释放后台调度器、DI 容器与文件日志句柄
- **抽卡每日趋势图适配深浅色双主题**：`TimeLineChart` 预缓存明暗两套语义色板并响应 `ActualThemeVariantChanged` 清理文本缓存重绘，浅色零回归、深色清晰柔和
- **Core 层 AOT 与网络微优化**：`LauncherInfoService` 补齐系统代理检测与 5 分钟连接池轮换；`GameUpdater` 版本号正则迁移为 Native AOT 源生成 `[GeneratedRegex]`；`ExploreRegions` 与 `GitHubIpFronting` 静态查找表改为 `FrozenDictionary` / `FrozenSet`；`KuroHttpClient.BuildPost` 移除 `.ReadAsStringAsync().GetAwaiter().GetResult()` 同步阻塞，改用纯同步 URL 表单编码
- **桌面端交互细节与官网同步**：统一按钮反馈、面板材质与弹窗标题字号，补齐行内 `code` 样式；官网同步更新模块说明与 `2125` 项单元测试统计

### Removed

- **移除随包内置的 Live2D「心」双形态模型文件**：仅随包分发 Cubism Core 运行时与 `NOTICE.txt`，原有配置指向已移除模型时静默降级不崩溃，放入 `%APPDATA%\McKuro\live2d\` 或通过设置页导入后即可正常显示

### Fixed

- **修复抽卡每日趋势图在布局压扁时导致进程崩溃退出**：`TimeLineChart.Render` 在布局瞬态下拿到极小高度时 `Math.Clamp` 上界可小于下界并抛出 `ArgumentException`，Avalonia 渲染阶段未捕获异常会直接终止进程；现统一走 `SafeClamp` 防护并补齐回归测试
- **修复 `App.axaml` 动效令牌前向引用导致的启动崩溃**：调整资源定义顺序并新增 XAML 静态资源前向引用守卫测试
- **修复 `SpeedTrendChart` 切页事件订阅泄漏与重复曲线计算**：补齐 `OnAttachedToVisualTree` / `OnDetachedFromVisualTree` 成对订阅与退订，防止常驻 `LauncherViewModel` 集合钉住旧控件实例；单次计算 `Slopes` 复用于面积与折线绘制
- **修复 `LauncherView` 确认委托解绑遗漏**：引入 `_hookedVm` 成对解绑并补清 `_injectedPredownloadSpec`
- **修复 `SettingsView.axaml` 缺失编译绑定声明**：为「跳过校验路径」列表的 `<DataTemplate>` 补齐 `x:DataType="x:String"` 与强类型命令绑定，避免 Native AOT 裁剪退化
- **修复角色页演示视频释放后画面空白**：视频会话释放后自动以技能图标作为静态封面兜底
- **修复官网 720px 断点两处同款数据卡字号不一致**（WT-05）

<!--en-->

### Added

- **Four-act interactive promotional reel on the website hero**: embedded a Mica liquid-glass mini app showcase directly below the hero CTA (Launcher & speed waveform / Daily overview & live countdown / Gacha trend & 5★ pull bars / Tower tracking & lightweight core) with scene jump controls, pause/resume, hover-to-pause, off-screen auto-pause, and `prefers-reduced-motion` support
- **82 new automated guard and regression tests** (bringing the suite to **2,125 passing tests**): covering CI packaging & cross-platform asset filtering, Core form encoding equivalence & source-generated regex, control subscription cleanup & theme switching, page/window visibility timer gating, lazy loading, and graceful shutdown

### Changed

- **Major installer and portable archive size reduction**: stripped the bundled Live2D dual-form model assets (keeping only the cross-platform Cubism Core runtimes and `NOTICE.txt` so users can import their own models); CI archives now strip ~280 MB of `*.pdb` / `*.lib` / `*.dbg` / `*.dSYM` debug symbols and package platform-specific native binaries (`WebView2.Core.dll`, `hpatchz.exe`, and `Live2DCubismCore`) strictly per target platform/RID
- **On-demand first-visit loading for non-initial pages**: unified `ViewModelBase` with `OnNavigatedTo()`, `SetPageActive(bool)`, and `SetShellVisible(bool)`, deferring heavy network and disk initialization of non-initial pages until their first navigation to eliminate cold-start request bursts and lower memory footprint
- **Tighter resource gates and background timer suspension**: decoupled Live2D / mpv / WebView load and release gates; Home's 1-second countdown timer now suspends on tab switch, window minimize, and tray hide; dismissed or evicted reminder cards stop their 8-second timers immediately; app exit now disposes schedulers, the DI container, and file loggers cleanly via `desktop.Exit` and `AppServices.Shutdown()`
- **Dark-theme support for the Gacha daily trend chart**: `TimeLineChart` now uses pre-cached light and dark palettes and reacts to `ActualThemeVariantChanged` to refresh text caches with zero per-frame allocations
- **Core AOT & networking polish**: added system proxy detection and 5-minute connection pooling to `LauncherInfoService`; migrated `GameUpdater`'s version regex to AOT source-generated `[GeneratedRegex]`; converted `ExploreRegions` and `GitHubIpFronting` static lookup tables to `FrozenDictionary` / `FrozenSet`; replaced `.ReadAsStringAsync().GetAwaiter().GetResult()` in `KuroHttpClient.BuildPost` with pure synchronous form encoding
- **Desktop UI & website alignment**: unified button feedback, panel materials, dialog heading scale, and inline `code` styling; updated website module descriptions and the 2,125 unit-test metric

### Removed

- **Removed bundled Live2D dual-form character model assets**: only the Cubism Core runtime and `NOTICE.txt` remain bundled; existing settings referencing removed models degrade silently without crashing, and external models dropped in `%APPDATA%\McKuro\live2d\` or imported via Settings work as before

### Fixed

- **Fixed process crash when the Gacha daily chart is compressed during layout**: transient tiny heights caused `Math.Clamp` max < min inside `TimeLineChart.Render`, terminating the process; all clamps now go through `SafeClamp` with regression tests
- **Fixed startup crash caused by a `StaticResource` forward reference in `App.axaml`**: reordered resource definitions and added a regression guard test
- **Fixed `SpeedTrendChart` view-switch memory leak and duplicate curve math**: paired `OnAttachedToVisualTree` / `OnDetachedFromVisualTree` collection-event cleanup and reused a single `Slopes` calculation for both area fill and stroke
- **Fixed incomplete delegate detachment in `LauncherView`**: tracked `_hookedVm` for paired unbinding and cleared `_injectedPredownloadSpec`
- **Fixed missing compiled-binding metadata in `SettingsView.axaml`**: added `x:DataType="x:String"` and typed command binding on the skip-verify path list `DataTemplate` for Native AOT safety
- **Fixed blank frame on the Roles page after skill demo video release**: falls back to the skill icon as a static cover when the video session is released
- **Fixed mismatched data-card font size at the website's 720 px breakpoint** (WT-05)

<!--/en-->

## [1.3.8.6] - 2026-11-26

### Changed

- **全站字号归一到一套阶梯**：此前同一个页面里并存 9.5 / 10 / 10.5 / 11 / 11.5 / 12 / 12.5 / 13 / 13.5 / 14 十档字号，同一层级的辅助文字在不同页面大小不一样（深塔的进度是 12.5、抽卡的状态行是 11、角色页的套装名是 10.5）。现在收敛成 10 / 11 / 12 / 13 / 14 五档：小徽标与角标 10、次要说明 11、正文与名单 12、小节标题 13、卡片标题与大数值 14。视觉上几乎看不出跳动，但跨页面扫读时同一类信息的重量一致了
- **首页内容区不再挤**：左栏外边距从 96 收到 36、右栏从 40 收到 24，两列由「左 Auto / 右自适应」改成 `0.85* : 1.15*` 并去掉外层 ScrollViewer。结果是右侧「今日数据」卡片里的 `200/480`、`650/1000` 不再被截成 `200/4…`、`650/10…`；窗口拉窄时也是右栏先让位，而不是文字先被吃掉
- **抽卡分析的统计条从 8 列挤一行改成 4 列 × 2 行**：八个指标（总抽数 / 称号 / 双金次数 / 歪的次数 / 综合评分 / 平均出货 / 出货率 / 记录天数）在 1440 宽下每个只有约 60 像素，中文指标名被压成竖条。改成 `UniformGrid` 四列两行后每个指标有约 120 像素，指标名一行放得下；卡池列表列宽同步从 380 收到 340，把空间还给右侧
- **账号页内容宽度 820 → 960 并取消左对齐**：两张账号卡不再只占屏幕左半边、右边留一大片空白
- **桌面端硬编码颜色换成语义令牌**：`#f8c94c`（全息金）、`#22C55E`（推荐绿）、`#E57373`（警示红）、`#FF8000`（UP 橙）、`#64B5F6`（信息蓝）、`#9BA0AE`（图标底板灰）等散落在各 XAML 里的字面色值，全部改指 `McKuroHoloGold` / `McKuroSuccess` / `McKuroDanger` / `McKuroWarning` / `McKuroInfo` / `McKuroIconPlate`。浅色与深色两套主题各自的取值本来就定义在 `App.axaml`，这次让页面真正用上它们——**深色主题下这些强调色不再是一套不跟随主题的字面色**
- **弹窗按钮的语义色理顺**：「取消 / 校验」不再用主色（主色应当只出现在主操作上），确认按钮统一走 `McKuroSuccess`，删除类操作统一走 `McKuroDanger`（原先日志清理用的是 Warning 橙，和真正的危险操作不是同一档）
- **浅色主题的玻璃卡片描边从 `#64627D` 换成 `#2E3B4E6B`**：原来那条描边在浅色壁纸上接近中灰，卡片边缘像一圈脏线；现在是一道带透明度的淡蓝灰，卡片仍是「浮在壁纸上」而不是「被框住」
- **新增 `Button.mcLink` 共享样式**：链接型文字按钮（启动页「画质怎么选」那一类）此前每处都手写一遍透明底 + 无边框 + 手型光标，现在收敛成一条样式，悬停时保持透明底、仅前景提亮
- **官网模块区的排布改成 6 轨道网格**：1440 宽下「启动与更新」与「主页总览」两张宽卡并排各占一半，其余九张按三列铺开——此前两张宽卡各占整行，第一屏只能看到它们，往下要滚很久才是真正的功能列表
- **官网首屏的「数据归位」动画此前一直是死的**：JS 把 `data-filled` 写在 `.intake__sticky` 上，而 CSS 选择器找的是外层的 `.intake`，两者永远对不上，于是标题栏和三行格子停在 `opacity: 0`（实测）。现在选择器对齐到 `__sticky`，滚动到位后标题栏与格子会正常淡入
- **官网同步按钮的状态脉冲此前缺样式**：`site.js` 一直在切换 `.app__pulse` 的 `hidden` 并给容器加 `.is-syncing`，但样式表里没有对应规则，那个圆点永远不可见。现在补上 8px 圆点 + `pulseDot` 呼吸动画，并尊重 `prefers-reduced-motion`
- **官网新增一批设计变量**：4px 间距阶梯 `--space-1..6`、圆角桶 `--r-xs/--r-md`、语义软色 `--ok-soft/--ok-ink/--warn-soft/--warn-ink`、悬停主色 `--accent-ink-hover`；`site.css` 里一批散落的 11.5 / 12.5 / 13.5 也归一到 12 / 14。同时把 `:focus-visible` 的焦点环补到了更新日志折叠头与版本目录上
- **官网下载卡右侧的扩展名不再是固定 38px 圆形**：Linux 那张卡的 `.tar.gz` 比圆还宽，一直被裁掉后半截；改成按内容自适应的胶囊后完整显示

### Fixed

- **官网模块区在窄屏塌成一条**（本次样式归一引入、发版前修掉）：`.mod:not(.mod--wide) { grid-column: span 2 }` 写在基础规则里，而 `≤720px` 的 `grid-template-columns: 1fr` 只复原了宽卡、没复原普通卡，单列网格被 `span 2` 撑出一个隐式第二列——实测 390 宽下网格变成 `82px 266px`，第一张卡被压成一条窄柱、文字逐字换行。现在 `≤720px` 所有卡统一 `grid-column: auto`；`≤1100px` 的普通卡也一并复原（否则九张卡在 2 轨道网格里各占整行），并去掉会留下半宽落单卡的 `.mod--wide:nth-child(2) { span 1 }`
- **覆盖安装与应用内自更新前会先清掉安装目录里的旧载荷**：Inno 只覆盖同名文件、从不删旧文件，于是旧版替换掉的原生库（早期用过的 `libvlc.dll` / `libvlc\`，以及混合安装残留的 `hostfxr.dll`）会一直留在安装目录，被 `NativeLibrary.TryLoad` 按程序目录优先命中，表现为升级后启动崩溃或行为异常。安装器现在在 `PrepareToInstall` 阶段清掉 `{app}` 下除 `logs\`、`unins000.*`、`*.log` 之外的全部条目——只在目录里已有 `McKuro.exe`（即覆盖安装/自更新）时执行，全新安装不会动用户预置的文件；被占用的文件静默跳过、不阻断安装
- **卸载后不再残留空的 `{app}\logs` 目录**：运行期日志写在安装目录，Inno 只删自己装过的文件，`1.3.8.4` 实测卸载后会留下这个空壳目录。现在 `[UninstallDelete]` 显式声明清理它，并在卸载收尾兜底——目录已空则整个删掉（目录里还有用户自己的文件时不动）

<!--en-->

### Changed

- **One shared type scale across the whole app**: a single screen used to mix ten different sizes (9.5 / 10 / 10.5 / 11 / 11.5 / 12 / 12.5 / 13 / 13.5 / 14), so the same class of supporting text was a different size on every page (Tower progress 12.5, Gacha status 11, relic set names 10.5). It is now five steps — 10 for badges and superscripts, 11 for secondary notes, 12 for body and list rows, 13 for section headings, 14 for card titles and large figures. Barely visible one screen at a time, but the same kind of information now carries the same weight everywhere
- **The home content area is no longer squeezed**: the left margin went from 96 to 36 and the right from 40 to 24, the two columns changed from "Auto / flexible" to `0.85* : 1.15*`, and the outer ScrollViewer is gone. The daily cards no longer truncate `200/480` and `650/1000` into `200/4…` and `650/10…`, and narrowing the window now yields space from the right column instead of eating the text first
- **Gacha stats moved from eight columns on one row to four columns by two rows**: at 1440 px each of the eight metrics had roughly 60 px, which crushed the Chinese labels into vertical strips. A `UniformGrid` with four columns gives each ~120 px, enough for the label on one line; the banner list column also narrowed from 380 to 340 to give the space back
- **Account page content width 820 → 960, no longer left-aligned**: the two account cards stop hugging the left half of the window with a large empty area to their right
- **Hard-coded desktop colours replaced by semantic tokens**: literal values scattered through the XAML — `#f8c94c` (hologram gold), `#22C55E` (recommended green), `#E57373` (danger red), `#FF8000` (UP orange), `#64B5F6` (info blue), `#9BA0AE` (icon plate grey) — now point at `McKuroHoloGold` / `McKuroSuccess` / `McKuroDanger` / `McKuroWarning` / `McKuroInfo` / `McKuroIconPlate`. Both the light and dark values were already defined in `App.axaml`; this makes the pages actually use them, so **these accents now follow the dark theme instead of staying fixed literals**
- **Dialog buttons now use the right semantic colour**: Cancel and Verify no longer use the primary colour (which belongs to the main action only), confirmations use `McKuroSuccess`, and destructive actions use `McKuroDanger` (log cleanup previously used the warning orange, a different tier from the real destructive actions)
- **The light theme's glass-card stroke moved from `#64627D` to `#2E3B4E6B`**: the old stroke was close to mid-grey against a light wallpaper, so card edges read as a dirty outline. It is now a translucent blue-grey hairline, keeping the card floating over the wallpaper instead of being boxed in
- **New shared `Button.mcLink` style**: link-style text buttons (the "which quality to pick" entry on the launcher and similar) each spelled out transparent background + no border + hand cursor inline; that is now one style whose hover keeps the background transparent and only brightens the foreground
- **The site's module section now uses a six-track grid**: at 1440 px the two wide cards ("Startup & updates", "Home overview") sit side by side at half width each, with the other nine laid out three-up. Previously both wide cards took a full row, so the first screen showed only them and the real feature list was far below
- **The site hero's "data settles" animation had never run**: `site.js` writes `data-filled` on `.intake__sticky` while the stylesheet selected the outer `.intake`, so the two never matched and the title bar plus the three slot rows stayed at `opacity: 0` (measured). The selector now targets `__sticky`, and the bar and slots fade in as intended once you scroll
- **The site's sync-button pulse had no styles at all**: `site.js` has always toggled `hidden` on `.app__pulse` and added `.is-syncing` to the container, but the stylesheet never had a rule, so the dot was permanently invisible. It now has an 8 px dot and a `pulseDot` breathing animation that respects `prefers-reduced-motion`
- **The site gained a set of design variables**: a 4 px spacing scale `--space-1..6`, radius buckets `--r-xs/--r-md`, semantic soft colours `--ok-soft/--ok-ink/--warn-soft/--warn-ink`, and `--accent-ink-hover`; scattered 11.5 / 12.5 / 13.5 values in `site.css` were normalised to 12 / 14. The `:focus-visible` ring now also covers the changelog disclosures and the version index
- **The extension label on the site's download cards is no longer a fixed 38 px circle**: the `.tar.gz` on the Linux card is wider than the circle was, so its tail was always clipped. It is now a pill that sizes to its content

### Fixed

- **The site's module grid collapsed into a sliver on narrow screens** (introduced by this round's style normalisation and fixed before release): `.mod:not(.mod--wide) { grid-column: span 2 }` sits in the base rules, and the `≤720px` `grid-template-columns: 1fr` only reset the wide cards, so a single-track grid was stretched by `span 2` into an implicit second column — measured at 390 px the grid became `82px 266px`, squeezing the first card into a narrow strip with one character per line. All cards now set `grid-column: auto` at `≤720px`; normal cards are also reset at `≤1100px` (otherwise all nine take a full row each in the two-track grid), and the `.mod--wide:nth-child(2) { span 1 }` rule that left one half-width card stranded is gone
- **Over-installs and in-app self-updates now clear the previous payload first**: Inno overwrites same-named files and never deletes old ones, so native libraries replaced by an earlier version (the `libvlc.dll` / `libvlc\` used years ago, or `hostfxr.dll` left by a mixed install) stay in the install directory and get picked first by `NativeLibrary.TryLoad` — which shows up as a crash or odd behaviour right after upgrading. The installer now wipes everything under `{app}` except `logs\`, `unins000.*` and `*.log` during `PrepareToInstall`, and only when `McKuro.exe` is already there (i.e. an over-install or self-update), so a clean install never touches files the user put there; locked files are skipped silently instead of blocking the install
- **Uninstalling no longer leaves an empty `{app}\logs` directory**: runtime logs live in the install directory and Inno only removes files it installed, which left that empty shell behind (measured on 1.3.8.4). `[UninstallDelete]` now declares it, with a post-uninstall fallback that removes the directory only when it is empty (anything the user added is left alone)

<!--/en-->

## [1.3.8.5] - 2026-11-21

### Changed

- **常驻内存明显下降：启动页从约 700 MB 降到约 400 MB**：实测确认这不是 Avalonia 框架泄漏——用同一套渲染后端（ANGLE-EGL）、同尺寸窗口写了一个裸 Avalonia 程序做对照，5 分钟里专用工作集始终在 83–106 MB 之间平躺，而 McKuro 在空转 10 分钟、以及深塔页每 20 秒重建整个列表的压力下也都稳定在 ±5 MB 的带状波动里，没有单调上涨。真正偏高的是「常驻构成」：`582 MB 里有 380 MB 是可回收页`（裁一次立刻掉到 203 MB，25 秒后回到 272 MB），这些页对画面没有任何作用，只是 Skia / ANGLE / mpv 分配后没还给系统的驻留。现在进程超过 450 MB 并持续一分钟后会主动交还一次（与「窗口失焦」那条路径共用冷却，不会反复裁），实测 700 MB → 400 MB，之后稳定在 407–446 MB 不再弹回高位
- **图片缓存预算从 128 MB 收到 64 MB**：这份缓存存的都是**解码后的位图**，常驻私有内存、切页不回落，而 12 个页面全部常驻，来回切几轮就能把 128 MB 填满。真正省下的重解码成本很小（图片本来就走磁盘/HTTP 缓存，重解码一张 1080p 立绘约 10–20 ms），用一半预算换一半常驻内存是划算的。稳态实测下降约 40 MB
- **Avalonia 升级到 12.1.6**：该版本含四条与本应用结构直接相关的原生内存修复——通用原生内存/资源管理修复、`TextBlock` 从视觉树分离时释放文本布局、渲染器停止时释放游离的 visual、以及样式设置 `Command` 导致的按钮/菜单项泄漏。本应用 12 个页面的 ViewModel 全部常驻，这几条都对口

### Added

- 新增两个排查用的环境变量：`McKuro_TRIM_WATERMARK_MB`（交还工作集的水位，默认 450，设 0 关闭）与 `McKuro_IDLE_TRIM_SECONDS`（失焦后多久交还，默认 180 秒）；`McKuro_DISABLE_IDLE_TRIM=1` 可整体关闭。交还发生时 stderr 会留一条 `MCKURO-TRIM ... done` 便于确认

### Fixed

- **视频播放的显存/内存波动没有得到改善，也不再假装改善了**：本轮试过 `vd-lavc-threads` 4→2、`hwdec-extra-frames` 2→0、`video-sync=desync`、`video-sync-max-video-change`、关后处理等一组 mpv 调参，配对复测证明**全部无效**（旧 543 MB vs 新 544 MB），其中 `desync` 反而因为脱离时钟自由预解码多占 7 MB。这些改动没有进入本版本。视频会话本身约 125 MB（含 libmpv 的 126 MB 映射与 65 个额外线程），属于「要播放就必须付」的成本；想再省只能降低清晰度档位——实测 2160 档比 1080 档多约 134 MB，而启动页实际只显示到约 1770 物理像素宽

<!--en-->

### Changed

- **Much lower resident memory: the launcher page went from ~700 MB to ~400 MB**: measurements confirmed this is not an Avalonia framework leak — a bare Avalonia app using the same rendering backend (ANGLE-EGL) and the same window size stayed flat between 83–106 MB for five minutes, and McKuro itself held a ±5 MB band both while idling for ten minutes and while the Tower page rebuilt its whole list every 20 seconds, with no monotonic growth. What was actually high is the *composition*: `380 MB of the 582 MB were reclaimable pages` (one trim dropped it to 203 MB, and it settled back to 272 MB 25 seconds later). Those pages contribute nothing to the picture — they are simply what Skia / ANGLE / mpv allocated and never handed back. The process now returns them once it has stayed above 450 MB for a minute (sharing the cooldown with the window-unfocused path, so it never thrashes); measured 700 MB → 400 MB, then stable at 407–446 MB without climbing back
- **Image cache budget cut from 128 MB to 64 MB**: the cache holds **decoded bitmaps** — resident private memory that never falls back when you switch pages — and all twelve pages stay alive, so a few round trips fill the 128 MB. The re-decoding it saves is cheap (images already come from the disk/HTTP cache, and re-decoding a 1080p portrait costs ~10–20 ms), so trading half the budget for half the resident memory is a clear win. Measured ~40 MB lower at steady state
- **Avalonia upgraded to 12.1.6**: this release carries four native-memory fixes that match this app's structure — general native memory/resource management, `TextBlock` releasing its text layout when detached from the visual tree, a stopped renderer releasing detached visuals, and a control leak when a style sets `Command`. All twelve page ViewModels here stay alive, so all four apply

### Added

- Two environment variables for diagnostics: `McKuro_TRIM_WATERMARK_MB` (the level at which the working set is handed back, default 450, set 0 to disable) and `McKuro_IDLE_TRIM_SECONDS` (how long after losing focus to hand it back, default 180 s); `McKuro_DISABLE_IDLE_TRIM=1` turns the whole thing off. Each trim leaves a `MCKURO-TRIM ... done` line on stderr so you can confirm it happened

### Fixed

- **Video playback memory swings were not improved, and this release no longer pretends otherwise**: we tried a batch of mpv tunables — `vd-lavc-threads` 4→2, `hwdec-extra-frames` 2→0, `video-sync=desync`, `video-sync-max-video-change`, disabling post-processing — and paired re-tests showed **none of them help** (543 MB before vs 544 MB after); `desync` actually cost 7 MB extra by letting the decoder run ahead of the clock. None of these changes shipped. The video session itself costs about 125 MB (including libmpv's 126 MB mapping and 65 extra threads), which is the unavoidable price of playing a video; the only way to go lower is a lower quality tier — measured, the 2160 tier costs ~134 MB more than 1080, while the launcher page only ever displays about 1770 physical pixels wide

<!--/en-->

## [1.3.8.4] - 2026-11-16

### Fixed

- **深塔战绩永远停在旧快照：配队换了、层数打了，页面还是原来那些角色**：库街区的数据中心接口（`towerDataDetail` / `newTowerDetail` / `slashDetail`）返回的是**服务端自己的缓存快照**，必须先请求一次 `refreshData` 让它重新抓取游戏数据，否则拿到的就是上一份快照。角色页的「同步」一直是这么做的，塔页从来没调过这个接口——于是游戏内把第 4 层换成与第三层同队后，无论重进页面、重启程序还是等十几分钟，接口仍然返回旧配队（实测：刷新前第 4 层是 `1311/1312/1505`，调一次 `refreshData` 后同一接口立刻变成 `1311/1312/1512`，与游戏内一致）。现在**每次取数都会先刷新服务端快照**，包括页面可见时的后台轮询——轮询若只读缓存，「实时刷新」就是假的（上一版正是这个错）。刷新失败（含极验拦截）只告警、不阻断，仍按现有快照展示
- **停在深塔页不动时页面不会自己刷新最新战绩**：此前只有"切进本页"和"游戏会话结束"两个刷新时机，而会话监控只认**从 McKuro 启动**的游戏。于是最常见的两个场景都拿不到新数据——把 McKuro 放在副屏、游戏在主屏打完一局再瞄一眼（页面根本没被切过），或者从 Steam / 官方启动器直接开游戏（会话结束事件根本不会触发）。现在深塔页在**它是当前页面**时每 20 秒自动拉一次 `refreshData` 并重取战绩，切回窗口 / 从最小化或托盘恢复时立刻刷一次，最小化期间完全停表（不再"最小化过夜还在打接口"）。轮询只打三个赛季接口（逆境深塔 / 终焉矩阵 / 再生海域），全息战略与地图探索仍只在进页时拉取，避免同一账号短时间连打 6 个数据中心接口
- **自动刷新不再打断阅读**：静默重拉会用一份数据指纹（深塔/矩阵/海墟的星数、分数、评级、配队）比对上一轮结果，数值没变就完全不动界面——不重建列表、不把滚动位置弹回顶部、不把「难度」下拉重置回第一项；只有真的变了才重建。后台刷新失败（限流、断网、令牌抖动）也不会把已经显示的战绩清空或弹出错误副标题

### Added

- **深塔页页眉显示「更新于 HH:mm:ss」**：分数没变时用户无法凭肉眼判断页面到底有没有在刷新，现在时间戳常驻显示上一次成功同步的时刻。刷新完全自动，不提供手动刷新按钮

<!--en-->

### Fixed

- **Tower records stuck on an old snapshot: teams changed, floors cleared, the page still showed the previous roles**: the Kurobbs data-center endpoints (`towerDataDetail` / `newTowerDetail` / `slashDetail`) return **the server's own cached snapshot**. You must call `refreshData` first to make the server re-scrape the game data, otherwise you get the previous snapshot. The Roles page's "Sync" has always done this; the Tower page never called it — so after swapping floor 4 to the same team as floor 3 in-game, re-entering the page, restarting the app, or waiting a dozen minutes all kept returning the old team (measured: floor 4 was `1311/1312/1505` before the refresh and became `1311/1312/1512` — matching the game — right after a single `refreshData` call). **Every fetch now refreshes the server snapshot first**, including the background poll that runs while the page is visible — a poll that only reads the cache makes "live refresh" a lie, which is exactly what the previous build did. A failed refresh (including a GeeTest block) only logs a warning and never blocks, falling back to the current snapshot
- **The Tower page did not refresh on its own while you stayed on it**: there were only two refresh moments — entering the page, and a finished game session — and session monitoring only recognises games **launched from McKuro**. The two most common situations therefore got nothing: keeping McKuro on a second monitor while the game runs on the main one (the page is never re-entered), or launching the game straight from Steam / the official launcher (the session-end event never fires). While it is the current page, the Tower page now calls `refreshData` and re-fetches the scoreboard every 20 seconds, refreshes immediately when the window is re-activated or restored from minimized/tray, and stops entirely while minimized (no more "minimized overnight and still hitting the API"). Polling only touches the three season endpoints (Tower / Matrix / Wastes); Hologram Strategy and Map Exploration are still fetched only on page entry, so one account never fires six data-center requests in quick succession
- **Background refresh no longer interrupts reading**: the silent re-fetch compares a data fingerprint (stars, scores, ranks, teams of Tower / Matrix / Wastes) with the previous result and, when nothing changed, leaves the UI completely untouched — no list rebuild, no scroll jumping back to the top, no difficulty dropdown reset to the first entry; it only rebuilds when the numbers really changed. A failed background refresh (rate limit, network drop, token hiccup) also no longer clears the scoreboard already on screen or writes an error subtitle

### Added

- **The Tower page header shows "Updated HH:mm:ss"**: when the score does not change there is no way to tell whether the page is refreshing at all, so the header now always shows when the last successful sync happened. Refreshing is fully automatic — there is no manual refresh button

<!--/en-->

## [1.3.8.3] - 2026-11-15

### Fixed

- **未设置「启动游戏后最小化主窗口」时，游戏期间主窗口一片空白、游戏退出后视频也恢复不了**：游戏会话一开始，主窗口就把整块内容区隐藏了（`ContentHost.IsVisible = false`）——设置了启动后最小化的用户整窗本来就不可见，无感；没设置的用户却要对着空白窗口玩几个小时。内容区整块隐藏还把所有页面的「让位后恢复」压到同一条还原路径上，任何一个页面没跟上，表现就是视频回不来、切到其他页面也是空白。现在内容区隐藏只在**窗口确实最小化/隐藏（托盘）**时才做；窗口保持可见时由各媒体控件自行让位——启动页视频自动降级为静态封面（释放解码器、帧池与渲染线程）、Live2D 卸载、B站/内嵌播放器回收，用户看到的是静态内容而不是空白窗口。游戏进程关闭被检测到后（监控回到空闲），视频会话按原 URL 重建、Live2D 与内嵌播放器按原设置恢复；游戏期间手动最小化/还原窗口也会即时重算界面状态
- **游玩统计页副标题不再常驻「尚未分析」、深塔页不再常驻「未加载」**：状态副标题的初始值此前就是这两个占位文案，页面加载/解析完成后不再覆盖，于是副标题永远停在占位词上——看起来像从没分析过、从没加载过。现在初始值为空，副标题只在出错或需要用户处理时显示
- **每次进入深塔/海墟页都会重新拉取最新数据**：此前进入页面有 60 秒节流（防快速切页刷接口），打完深塔切走再回来会因节流跳过重拉，战绩停留在旧状态——实测要退出账号再登录才刷新。节流降为 3 秒防抖动，每次进入都重新拉取；游戏正常结束后也会立即重拉最新战绩（即使页面正停留、没有切换）

### Removed

- **签到页移除「库街区每日任务」**：库街区每日任务（库洛币签到 + 浏览 3 帖 + 点赞 5 帖 + 分享 1 帖）不再提供，签到页现在只做游戏签到与对应的资源显示——一键游戏签到、自动签到设置、各角色当日签到状态、签到奖励格子与签到统计。相关按钮与命令已移除，服务端调用保留在代码层（未来如需恢复可另行接回）

### Changed

- **各页面不再显示「加载完成 / 解析完成 / 正在加载」类副标题汇报**：活动、抽卡分析、游玩统计、兑换码、深塔·海墟、资讯·图鉴、角色数据、签到、启动器与设置页的状态副标题统一改为只在出错或需要用户处理时显示（加载失败、解析失败、登录失效、极验拦截、缓存不可用、同步失败、云同步降级等）；正常加载/解析/同步/切换完成后副标题保持空白，页面不再常驻「加载完成(版本活动 N · 换取活动 M)」「共 N 个角色」「正在解析游戏日志…」「同步完成:新增 N 条」这类只汇报结果、不传达新信息的文案

<!--en-->

### Fixed

- **With "minimize main window after launch" off, the main window went fully blank during the session and the video would not come back after the game exited**: the moment a game session started, the whole content area was hidden (`ContentHost.IsVisible = false`). Users who enabled minimize never noticed (the whole window was already hidden), but users who did not stared at a blank window for the whole play session, and because every page's "release-then-restore" hinged on that single restore path, one lagging page left the video dead and other pages blank. Content-area hiding is now done only when the window is actually minimized/hidden to tray; when the window stays visible, each media control releases on its own — the launcher video degrades to its static cover (decoder, frame pool and render threads are released), the Live2D model unloads, and embedded/Bilibili players are torn down, so the user sees static content instead of a blank window. Once the game process close is detected (monitor back to idle), the video session is rebuilt from the same URL and the Live2D model and embedded players restore per their settings; manually minimizing/restoring the window mid-session also re-evaluates the UI state immediately
- **The playtime page no longer sits on "Not analyzed yet" and the tower page no longer sits on "Not loaded"**: the subtitle's initial value used to be exactly these placeholder strings and was never overwritten once the page finished loading/parsing, so the page looked like it had never run. The initial value is now empty; the subtitle only appears when something failed or needs attention
- **Entering the Tower/Slash page always re-fetches the latest data**: entering the page used to be throttled to one fetch per 60 seconds (to avoid hammering the API while switching pages), so coming back after finishing the tower skipped the reload and the scoreboard stayed stale — in practice it only refreshed after signing out and back in. The throttle is now a 3-second debounce: every entry re-fetches, and a finished game session immediately triggers a fresh pull even while the page stays open without switching

### Removed

- **"Kurobbs daily tasks" removed from the sign-in page**: the Kurobbs daily-task flow (Kuro coin check-in + browse 3 posts + like 5 posts + share 1 post) is no longer offered. The sign-in page now does exactly two things — game check-in and its resource display: one-click check-in for all roles, the auto check-in setting, each role's today's status, the reward grid and the check-in history. The button and command were removed; the server-side calls stay in the code layer in case the feature is ever brought back

### Changed

- **Pages no longer show "loaded / parsed / loading…" subtitle reports**: the status subtitle on the Activity, Gacha, Playtime, Redeem, Tower, Wiki, Roles, Sign-in, Launcher and Settings pages now appears only when something went wrong or needs attention (load/parse failure, expired session, GeeTest block, unavailable cache, sync failure, cloud fallback…). After a successful load/parse/sync/switch the subtitle stays blank, so pages no longer sit on one-line reports such as "Loaded (version events N · exchange events M)", "N roles total", "Parsing game logs…", "Synced: N new records" — statements that report the outcome without adding information

<!--/en-->

## [1.3.8.2] - 2026-11-12

### Fixed

- **用官方启动器更新后，McKuro 仍提示「有更新」，手动指定版本里又选不到新版**：两个问题同时存在。一是**检查更新**读到了 3.8.0、界面照常提示升级，但**「指定本地游戏版本」下拉**只从旧协议端点取候选，而旧端点自 3.8 起就停在 3.7.1 —— 于是列表里根本没有 3.8，用户被提示升级却没法把版本记录改成实际值。现在下拉改为新旧协议并集（旧端点版本仍保留，过渡期与只有旧协议的渠道不受影响），两个端点各自独立降级，任何一个 404 或超时都不会把列表清空。二是**已装版本记录**只在 McKuro 自己的安装/修复收尾处写，官方启动器更新根本不会碰它，记录会一直滞后 —— 现在会用官方启动器自己写的分包标记（`launcherDownloadConfig/{pack}.json`）做一次权威校正。校正的门槛刻意收紧：各包标记必须齐全、版本必须一致、必须能解析、且必须比本地记录新，另外还不能比线上版本新（预载/灰度场景），任一条件不满足就保持原判断，绝不凭空把版本改新 —— 否则会把「其实没装好」误判成「已是最新」而把更新入口藏起来
- **历史版本候选在新协议下发不出来**：3.8 起官方把补丁表从旧协议顶层 `patchConfig` 挪到了各资源包自己的 `patchConfig[]`，旧路径已经全空。下拉的历史版本现在同时从各包的补丁项里取源版本，停在旧版本上的用户仍然选得中自己实际装的版本

<!--en-->

### Fixed

- **After updating through the official launcher, McKuro still reported an update while the manual version picker had no way to select the new one**: two problems at once. First, **update checking** did read 3.8.0 and told the user to upgrade, but the **"specify local game version"** dropdown built its candidates only from the old protocol endpoint, which has been stuck at 3.7.1 since 3.8 — so 3.8 was not in the list at all, and a user told to upgrade could not record the version actually on disk. The dropdown now takes the union of both endpoints (old-endpoint versions are kept, so transitional periods and old-protocol-only channels are unaffected), and the two endpoints degrade independently: a 404 or timeout on either one no longer empties the list. Second, the **installed-version record** was only written at McKuro's own install/repair completion points, so an official-launcher update never touched it and the record stayed stale forever. It is now reconciled against the pack markers the official launcher writes itself (`launcherDownloadConfig/{pack}.json`). The bar for reconciling is deliberately high: every pack must have a marker, all marker versions must agree, they must parse, and they must be newer than the local record; on top of that they may not be newer than the server version (pre-download/grey-release cases). If any condition fails, the previous judgement stands and the version is never invented upward — otherwise an unfinished install could be mistaken for "up to date" and the update entry would disappear
- **Historical versions were unavailable under the new protocol**: since 3.8 the vendor moved the patch table from the old protocol's top-level `patchConfig` onto each resource pack's own `patchConfig[]`, leaving the old path empty. The dropdown now also collects source versions from each pack's patch entries, so users who stayed on an older build can still select the version they actually have

<!--/en-->

## [1.3.8.1] - 2026-11-12

### Added

- **补全可选资源**：当初选的是精简版（省下十几 GB），之后想把资源一次性备齐？启动页现在会出现「补全资源」入口（按钮上直接标注体积），点一下就只下载被精简丢掉的那部分可选资源（官方命名的 `Option_Pack_*` 分组），不动已装好的常规文件、也不改变已装的版本号。实测国服 3.8.0 HD：26 个可选包，common 2.91 GiB + hd 1.88 GiB。是否显示这个入口**不看你当初选了哪个规格，而是看服务端差分清单里那些可选分组的目标文件在不在盘上** —— 规格记录会因换目录/重装/旧版本覆盖而失真，文件在不在才是真的。补全过程中会明确标注「不影响当前游戏文件」
- **正式更新也能选「全量 / 精简」**：上一版只给「预下载」加了两档选择；这次正式更新同样支持。没有可复用预载包、需要现下内容时，会先让你选档 —— 两档差十几 GB，默认替你选一个并不合适
- **关于页新增「清理软件日志」**：日志按类型分目录、按天分文件，只增不减，跑几个月就是几百 MB。现在设置 → 关于 → 版本与平台里有占用统计，点「清理日志」会弹窗让你选范围，默认只清历史日期 —— 今天的日志是排查现场，清完再要反馈就没料可查了。清理后为空的历史目录会一并回收

### Fixed

- **每次升级都在 C 盘堆更新包**：自更新把下载的 zip（约 130 MB）和解压目录（约 500 MB）都留在 `%AppData%\McKuro\updates\`，装完从不删除，每升级一次累加一份 —— 实测累计已到 2.6 GB。现在替换成功后脚本会就地删掉解压目录与安装包；替换失败则原样保留，方便重试。另外启动时还会按龄兜底清理（整包 3 天、`.part` 半成品 1 天），覆盖「脚本没删掉」和「下完没装就关了」两种情况
- **官方提示有新版，McKuro 却说「已是最新」**：官方自 3.8 起把正式版本发布到新版协议端点的 `resourcePacks` 上，而旧协议端点的版本号仍停在 3.7.1。McKuro 一直只读旧端点，于是版本比较永远是「已是最新」，3.8.0 正式发布当天也检测不到更新。现在优先读新版协议（四个资源包都是 3.8.0），只有新端点缺 `resourcePacks`、网络失败或清单为空时才回退旧协议，避免「新端点偶发失败就静默退回旧端点、又报已是最新」这类更难排查的表现
- **解压结果为空时仍然执行替换**：`xcopy` 的源目录「存在但为空」时退出码是 0 而不是错误码，导致失败保护判断不到 —— 于是脚本照常删掉解压目录和安装包，用户既没升级成功、也没了重试原料。现在替换前先确认解压结果至少有一个文件，不满足就直接停下并保留全部文件
- **正式更新只能按完整清单重下**：新版协议没有旧协议那种顶层 `patchConfig`，差分配置挪进了每个资源包自己身上。McKuro 之前没接这条，正式更新只能逐文件对齐完整清单 —— 实测 3.7.1→3.8.0 差分包只有 12.08 GiB，按完整清单补齐却要重下几十 GB。现在读各包的差分项；任一包匹配不到本地版本时整体回退完整清单（不做部分差分，避免装完缺文件再白下一遍）

### Changed

- **关于页按钮精简为三个**：原先「打开日志目录 / 清理历史日志 / 清空全部日志」三个按钮把这一页挤满了。现在只留「软件目录 / 打开目录 / 清理日志」，清历史还是全清收进点击后的弹窗 —— 那是一次性决策，不需要常驻两个按钮。弹窗里会列出「当前占用 / 可清理的历史日志 / 今天的日志（保留）」三个具体数字
- 更新包缓存与日志占用都在进入设置页时重新统计，枚举放在后台线程，不会卡住页面

<!--en-->

### Added

- **Top up optional resources**: Chose the minimal build earlier (saving a dozen-odd GB) and now want everything in one go? The launcher page now offers a **Top up resources** entry (volume shown on the button) that downloads only the optional resource groups dropped by the minimal build (the official `Option_Pack_*` groups). Regular installed files are left alone and the installed version does not change. Measured on CN 3.8.0 HD: 26 optional packs, 2.91 GiB common + 1.88 GiB hd. Whether the entry appears is decided by **whether the target files of those optional groups in the server's diff manifest exist on disk**, not by which tier was chosen back then — a recorded tier goes stale after moving the folder, reinstalling, or being overwritten by an older build, whereas presence of the files is the truth. The UI states explicitly that it does not affect current game files while it runs
- **Full / minimal choice for regular updates too**: The previous release only added the two-tier choice to **pre-download**; regular updates now support it as well. When there is no reusable pre-download package and content must be fetched on the spot, you are asked to pick a tier first — the two differ by more than ten GB, so silently defaulting to one would be wrong
- **Clean up app logs**: Logs are split per category and per day, and only ever grow — a few hundred MB after a few months. Settings → About → Version & platform now shows current usage, and **Clean logs** opens a dialog to choose the scope. By default only past dates are removed, because today's logs are the evidence for troubleshooting; once cleared there is nothing left to investigate. Empty historical category folders are removed along with the files

### Fixed

- **Every update piled more installers onto the system drive**: Self-update kept both the downloaded zip (~130 MB) and the extracted folder (~500 MB) in `%AppData%\McKuro\updates\` and never deleted them, adding another copy with every upgrade — 2.6 GB had accumulated in practice. After a successful replacement the script now removes the extracted folder and the package in place; if the replacement fails they are kept as-is so it can be retried. A stale-by-age sweep at startup (whole packages after 3 days, `.part` fragments after 1 day) also covers the cases where the script could not delete them, or the download finished but the user never installed
- **Official launcher shows an update, McKuro says "up to date"**: Since 3.8 the vendor publishes the release version on the new protocol endpoint's `resourcePacks`, while the version string on the old endpoint is still 3.7.1. McKuro only read the old endpoint, so the comparison always concluded "already up to date" — it could not detect 3.8.0 on release day. The new protocol is now read first (all four resource packs report 3.8.0), falling back to the old one only when the new endpoint lacks `resourcePacks`, fails to respond, or returns an empty manifest, so that a transient failure cannot silently downgrade to the stale endpoint and report "up to date" again
- **Replacement ran even when extraction produced nothing**: When `xcopy`'s source directory exists but is empty, it exits with code 0 rather than an error, so the failure guard never fired — the script went on to delete the extracted folder and the package, leaving the user neither upgraded nor able to retry. Replacement now requires at least one extracted file; otherwise it stops and keeps everything
- **Regular updates could only re-download the full manifest**: The new protocol has no top-level `patchConfig` the way the old one did; diff config moved onto each resource pack. McKuro did not read it, so regular updates aligned against the complete manifest file by file — the 3.7.1→3.8.0 diff package is only 12.08 GiB, while the complete manifest would re-download dozens of GB. Each pack's diff entries are now read; if any pack has no entry for the local version, the whole update falls back to the complete manifest instead of performing a partial diff and failing validation afterwards

### Changed

- **About page trimmed to three buttons**: The old "Open log folder / Remove old logs / Clear all logs" trio crowded the page. It is now "App folder / Open folder / Clean logs", with the old-versus-all decision moved into a dialog shown after clicking — a one-off decision that does not deserve two permanent buttons. The dialog spells out three concrete numbers: current usage, removable old logs, and today's logs (kept)
- Update-cache and log usage are re-measured when the settings page opens; enumeration runs on a background thread so the page never stalls

<!--/en-->

## [1.3.8.0] - 2026-11-11

### Added

- **启动页功能菜单新增「游戏资源」**：一眼看清游戏到底占了多少、占在哪。左上角菜单 →「游戏资源」打开后是一张**五级同心圆**（参考 Apple 运动健康的三环），从外到内依次是「正式资源 / 预下载 / 日志 / 截图 / 启动器临时文件」，每一环独立按 360° 读比例；右侧图例列出体积与占比，鼠标悬停能看到路径、双击能直接打开对应目录。中心大数字是游戏总占用，下面还有「占整块硬盘 xx%」与磁盘可用空间。实测国服 3.8 HD 安装：114.42 GB 总占用 = 正式资源 102.18 GB（89.3%）+ 预下载 12.08 GB（10.6%）+ 日志 168.67 MB（0.1%），占 D 盘 662.74 GB 的 17.3%
- **同一个弹窗里新增「设备信息」页**：对齐官方启动器新版「游戏设置 → 设备信息」，展示 CPU 型号与线程数、内存、显卡、显存、显卡驱动版本（能识别时附上 `AMD Software: Adrenalin Edition 26.10.2` 这类套装名）、安装磁盘类型（SSD / HDD）、Windows 版本，并支持**一键复制**用于求助。信息只在本机读取展示，不上传
- **预下载可选「全量 / 精简」**：鸣潮 3.8 起官方把预下载拆成两档——全量一次性下大部分资源、进游戏后只需少量补充；精简只下启动所需、其余按账号进度进游戏后补。现在点「预下载」会先弹选择窗（与官方一致的两张卡片 + 下载大小 / 所需空间 / 可用空间 + 确定下载），选中哪档就只下哪档。体积与官方逐字节一致：国服 HD 全量 12.08 GB、精简 7.30 GB

### Fixed

- **完全检测不到预下载**：McKuro 一直读旧的启动器协议端点，而官方自 3.8 起已把预下载搬到新版协议端点——旧端点虽然开关仍为开，但预下载节点本身恒为空，于是「预下载」按钮永远不出现。现在预下载与体积预估都改读新版协议（无该协议的渠道自动退回旧逻辑）
- **预下载「所需空间」偏大**：原按官方补丁配置里的解压占用估算，那个值是游戏盘上差分合成的峰值、对预下载明显偏大。现在改为「本次下载 + 最大单个文件」，与官方启动器显示口径一致（国服 HD 13.48 GB）
- **进度卡文字压在「暂停下载」按钮上**：卡片中间列是横向排列的三个文本块，不限制宽度也不裁剪，文案一长（如「需 13.48 GB 磁盘空间,可用 123.22 GB」）就直接画到右侧按钮上。现在合并成单行并裁剪，多长都只在中间列内省略；同时删掉与上一行重复的字节数（进度行只留「4/79 文件」）
- **左下角「预下载中」提示重复**：下载期间进度卡已完整表达状态，左下角那行纯属叠字。现在下载/安装进行中不显示状态栏，操作结论（失败原因、完成提示）仍然保留

### Changed

- 精简预下载的暂存目录单独隔离（`DiffData/<版本>_min`），同一版本切换规格不会串用已下内容；已按旧格式预载的数据仍可正常安装
- 「游戏资源」里的预下载暂存按版本分列：同一条目下并列显示 `3.8.0 · 12.08 GB`，多版本共存时不会混成一个数

## [1.3.7.8] - 2026-11-09

### Fixed

- **提醒卡片「前往」不会定位到对应玩法**：深塔 / 终焉矩阵 / 冥歌海墟是三条独立提醒，却共用「塔」这一个页面（三者靠页签区分）。卡片只带页面 key，点「前往」永远落在默认的「逆境深塔」页签——收到「终焉矩阵即将刷新」，点过去看到的却是深塔。现在导航 key 带页内定位（`Tower#1`），切页后自动选中对应玩法页签；页签序号由 `TowerReminderPolicy.TabIndexOf` 统一给出，测试钉住它必须与 `TowerView.axaml` 的页签顺序一致
- **终焉矩阵赛季临期不提醒**：完成度判据原为「有战绩且得分 > 0」，那是**参与过**而不是**打满**。实测报文里奇点扩张是 `score=58454 passBoss=4 bossCount=5`（5 个 boss 只打了 4 个），却被算成已完成，于是该玩法被当作「无事可做」静默跳过——赛季剩 2 天时一条提醒都不弹。现在按 `passBoss >= bossCount`（boss 全部通关）判定，`bossCount` 缺失时按未完成计入
- **提醒调度器补充完成度诊断日志**：赛季剩余、深塔星数、海墟难度 1 积分、矩阵逐模式明细（`hasRecord`/`score`/`passBoss/bossCount`/`rank`）一并落盘，便于判断某条提醒是被「不在 3 天窗口」还是被「判成已满额」压掉的 —— 本次问题正是靠它定位
- **忽略了活动，重开软件照样弹「活动即将结束」**：活动页的「忽略」只作用于版本活动（甘特图那批），而「活动即将结束」提醒还有一条**换取活动（卡池）**分支——它既没查忽略名单，卡池卡片上也根本没有忽略按钮。于是把活动逐个忽略之后，卡池那 6 条提醒仍会在每次启动时重新弹出（台账里清一色 `act:pool:...`）。现在卡池与版本活动共用同一份忽略名单、同一套 Key 生成与临期判定（新增 `ActivityReminderPolicy` 统一），卡池卡片上也补了「忽略／取消忽略」按钮
- **已忽略的记录会被无声抹掉**：活动页每次刷新完成时，会把忽略名单按「当前页看得见的 Key」裁剪一遍，接口某次少返回一条、或某次只加载到其中一类数据，用户的忽略记录就被永久删除，下次必然重弹。现在刷新只读不写，清理改为按 Key 里自带的结束时间判断（活动结束后再保留 7 天），且解析不出时间的 Key 一律保留
- **卡池忽略与版本活动互相覆盖**：两类共用一份名单，早先的实现任一侧切换都整体重写，另一类数据这次没拉到就会被清空。现在只覆盖本次涉及的那一类

## [1.3.7.7] - 2026-11-07

### Fixed

- **启动游戏后内存没有真正释放**：此前只在视频「正在自动播放」时才会销毁播放会话，一旦视频已被手动暂停或播完就会被跳过；而释放之后，首帧兜底重试、视频地址/清晰度档位变化、页面重新挂载等路径又会把解码会话重新建起来，表现为「降一下又涨回原样」。现在游戏会话期间不再新建任何播放会话，只保留静态封面
- **先最小化再启动游戏时释放失效**：最小化的 10 秒延迟计时器会让「立即释放」等满 10 秒，现在游戏启动会直接缩短该计时器
- **释放瞬间与视频初始化撞车**：GL 渲染器改为入树前就登记所有权，并按会话编号校验，避免初始化中途释放时漏拆、以及迟到的旧初始化拿新会话重建解码资源
- **主页 Live2D 模型不随游戏释放**：游戏进行中卸载模型（保留用户的开关与外观设置），游戏结束后自动恢复
- **释放后仍占着大量内存**：只销毁解码器不够——已释放的页面仍以「工作集」形式驻留（视频配置下比无视频配置多约 170 MB），在 16 GB 机器上仍会和游戏本体抢内存。现在释放后主动交还工作集，并且游戏进行期间停掉启动器内容区的渲染（页面对象与数据保留，退出即恢复，不会重新拉数据）
- **切换页面内存持续增长**：启动页与资讯页此前会把自身实例钉在单例 ViewModel 上，导致每次切页都残留一份页面对象与视觉树，反复切换后内存不断累加。启动页的确认弹窗委托现在在离开页面时解除，资讯页的内嵌播放器在离开页面时显式关闭（含浏览器子进程资源），并在页面未挂载时不再创建播放器
- **页面生命周期不对称**：启动页的封面轮播计时器原先只在构造时启动，离开页面后不再启动；现在进入/离开视觉树时成对启停

内存实测（Release 版 + 真实游戏，最小化 30 秒）：游戏启动后工作集 862 MB → **37 MB**、专用内存 915 MB → **591 MB**、线程 96 → 68；游戏退出后界面自动恢复正常（工作集回到 ~712 MB）。

### Changed

- **游戏运行中立即释放视频会话**：启动游戏后不再等待 10 秒，背景视频的解码器、帧池与渲染线程会立即释放（此前与游戏本体同时常驻约 250 MB）
- **图片解码峰值降低**：背景封面按正方形上限解码时不再先整图解码一次再降档，消除了该场景下短暂的内存翻倍

## [1.3.7.6] - 2026-11-06

### Changed

- **视频内存优化**：启动器背景视频现在会对超过画质档位上限的高分辨率视频（如 4K 源）进行自动转码，使用 libx264 veryfast crf20 编码。首次播放时使用原始视频并在后台转码，后续会话直接播放转码后的副本。实测官方 4K PV：RAM 460→369 MB，VRAM 556→267 MB（约降低 20% RAM、52% VRAM）
- **缩放滤镜优化**：视频缩放现在只进行下采样（不再上采样），限制线程数为 4，并在 ≤1080p 档位应用 fast profile，额外节省约 85MB VRAM
- **静态封面解码优化**：启用视频背景时，静态封面图片现在按档位上限解码而非原始尺寸，4K 源可节省约 150MB 内存
- **自定义/壁纸引擎视频不转码**：只对官方 HTTP 视频源执行转码，自定义本地视频与 Wallpaper Engine 视频保持原样
- **损坏副本自动修复**：转码产物损坏时会自动删除并在下次加载时重新转码

## [1.3.7.5] - 2026-10-31

本版是一次覆盖面很广的正确性与安全修复。**一是数据丢失**：抽卡记录读回时卡池被本地化文本"翻译"丢了（英文界面下所有卡池并成一条保底序列）、同步时按查询池删却按推导池插导致每轮都抹掉角色常驻池里的武器记录、签到页遇到任何非 200 响应就永久删除已保存账号、"退出登录"删的不是你选中的那个账号、切号/退出后设置里残留上一个账号的 token 与角色 ID。**二是安全加固**：settings.json 里的 token/手机号/设备号在 Windows 上改为 DPAPI 加密落盘，游戏目录的路径校验补上了"服务端版本号 `..` 可让递归删除落到游戏根目录"的缺口，壁纸封面拒绝 UNC 路径（否则会向攻击者发起 SMB 连接并泄露 NTLM 哈希），WebView2 加了导航白名单并拦截弹窗，外部链接只允许 http/https 交给系统浏览器。**三是体验修复**：终焉矩阵奇点扩张高分被错标成 C（最高档实为皇冠徽记）、矩阵「分数/角色」逐行错位、首页卡片贴顶、提醒循环一次 HTTP 超时就永久停止、Wiki 页在后台线程改绑定集合。

### Added

- **全局异常记录**：注册 `AppDomain.UnhandledException`、`TaskScheduler.UnobservedTaskException`、`Dispatcher.UIThread.UnhandledException` 三个处理器（此前完全没有）。代码后置里有大量 `async` lambda 事件处理器，任何逃逸的异常都会让进程直接退出且不留日志，现在会写进日志文件便于用户反馈时定位
- **settings.json 敏感字段加密**（Windows）：库街区 Token / DeviceId / 手机号、`KujiequToken`、`GuideToken` / `GuidePhone`、云鸣潮 `LoginDataJson`（含可无限续期的 phoneToken）此前都是明文 JSON，同用户下任何进程或同步 AppData 的备份工具都能拿走完整会话。现用 DPAPI（CurrentUser 作用域）加密，落盘形如 `dpapi:v1:<base64>`
- **更新包缺少校验值时不再静默自动安装**：期望的 SHA-256 与安装包来自同一个 GitHub 渠道，原先找不到摘要就跳过校验继续装（包含无需点击的自动安装路径）；开启加速镜像时安装包还来自第三方镜像，镜像可为任何没有摘要的版本提供任意包。现在无摘要时禁止自动安装，手动安装需再确认一次
- **CDN 与索引完整性校验**：CDN 地址不再接受 `http`（中间人可以替换游戏主程序）；索引 MD5 不匹配时不再静默回退到同一 CDN 上没有哈希锁定的 `resource.json`，而是按篡改处理并报错
- **服务端版本号校验**：`predownload.version` 来自网络索引，现在只接受纯数字版本号（1~4 段、每段 1~9 位），其余一律不拼路径；递归删除前断言目标是 `DiffData` 的直接子目录

### Changed

- **赠送/奖励类提示更明确**：抽卡链接过期不再显示"同步成功 0 条"，而是带上服务端错误信息
- **签到页不再静默删账号**：服务端明确拒绝时只提示「登录已失效」，由用户到账号页自行处理；网络不可达与 token 失效也分开提示

### Fixed

- **抽卡记录卡池丢失**：存储层存的是卡池整数，读取时却把整数转成本地化显示名、再靠中文关键词解析回枚举——英文界面下 `Character Event`、`Standard Weapon` 等不含中文关键词，全部兜底成同一个池，所有卡池被当成同一条保底序列分析。现在读出时直接用库里的整数
- **同步时删插不同池导致记录被抹**：同步对每个池先删、再按资源类型重新推导池号插入，角色常驻池（3）返回的 3 星武器被写进武器常驻池（4），循环到池 4 时又先把它清空——每次同步都抹掉角色常驻池里的武器记录。现在按查询池写入，且删除与插入在同一事务内，中途失败整体回滚
- **签到页删号**：`GetGamerAsync` 不检查 HTTP 状态就反序列化，限流或服务器错误都返回非空但 `Code != 200` 的对象，原逻辑一律当成 token 失效并调用删除。现在改用项目里已有的三态判定（有效 / 被拒绝 / 不可达）
- **"退出登录"删错账号**：门禁检查的是用户点选的行，实际删除的却是"当前账号"。短信登录新账号后当前账号会变成新号而列表高亮仍停在旧选择上，此时点退出删掉的是刚登录的账号
- **切号/退出后残留旧账号凭据**：退出不清 `KujiequToken`，角色页收到消息后继续用已移除账号的 token 调接口，token 也一直留在磁盘上；切换账号只更新 token 不更新 `RoleId`，角色页拿到"新 token + 旧角色 ID"
- **Wiki 页后台线程改绑定集合**：`await Task.WhenAll(...).ConfigureAwait(false)` 之后方法已在线程池上，后续对已完成任务的 `await x.ConfigureAwait(true)` 会同步继续、不会切回 UI 线程，于是 `ObservableCollection` 在后台线程被修改。Wiki 页打开状态下刷新或切换服务器时可能抛异常并留下填了一半的列表
- **一次 HTTP 超时让提醒循环永久停止**：`HttpClient.Timeout` 抛出的是 `TaskCanceledException`（`OperationCanceledException` 的子类），原逻辑把它当"正常取消"直接结束循环且不记日志，本次会话内再也不提醒。现在只有真正的外部取消才退出
- **兑换码接口**：禁止自动重定向，并对响应体积设上限（1 MB），避免第三方主机返回超大内容把客户端拖住。该主机的证书与域名不匹配，证书校验按现状保留绕过（见 Known Issues）
- **壁纸封面 UNC 路径**：`file` 字段有目录包含检查，`preview` 没有——创意工坊内容可写成 `\\attacker\share\x.jpg`，`File.Exists` 会发起 SMB 连接并泄露 NTLM 哈希
- **启动器每次刷新都在 UI 线程全盘扫描**：对 DLSS / DLSS 帧生成 / XeSS 三个 DLL 各执行一次 `Directory.GetFiles(..., AllDirectories)`，游戏目录 80-100 GB、数万文件，冷缓存下每次卡住界面数秒。改为探测已知相对路径 + 后台线程 + 缓存（缓存键含已装版本）
- **断点续传形同虚设**：`FileDownloader` 在取消或重试耗尽时保留 `.part` 以便续传，但安装/修复流程在 `finally` 里把 `.part` 全删了——18.6 GB 的 pak 下到 15 GB 时取消，这 15 GB 就没了。现在取消/失败都保留 `.part`（有分块哈希与 MD5 保护），补丁临时目录也按补丁索引固定命名以便续传
- **补丁失败会删掉已完成的预载包**：任何补丁失败都会删除暂存目录，包括 `hpatchz.exe` 缺失、空间预检失败这类根本没动游戏目录的情况，然后回退到需要更多空间的完整下载
- **流式替换前整文件复制备份但从不使用**：每次替换前同步 `File.Copy` 旧文件到 `.McKuro_backup`，76 个分块 pak（78.5 GB）每次更新多写约 78 GB，空间预检也因此要求双倍空间；全仓库找不到任何恢复逻辑。改为同卷移动
- **"移除记录"误删官方启动器的资源包标记**：会删掉 `launcherDownloadConfig/` 下全部 `*.json`，包括官方启动器写的 `common.json`、`hd.json`。这些文件是"已安装资源包"的判定依据，删除后 McKuro 认为一个包都没装，画质检测回退到 `hd`，只装了 UHD/SD 的安装会以错误的 `-krqlv` 启动
- **服务端资源包名未校验即用于写删**：包名直接拼进路径，含 `..\..\` 的名字可写或删游戏目录外的 `.json`
- **当天已签到时每日任务整体中止**：文档注释说 1511（今日已签）属正常，但发送任务请求对非 200 一律返回 null，重试三次后整个每日任务返回失败，浏览/点赞/分享都不执行
- **游戏运行中同步抽卡误报"日志加密方式已变更"**：以 `FileShare.Read` 打开 `Client.log`，游戏正在写时共享冲突失败，而所有失败都被映射成"请升级 McKuro"
- **一个本地启动器凭据出错导致整个账号列表加载失败**：注释说失败的凭据会被跳过，但循环内没有 try/catch，一次超时或 WAF 返回的 HTML 就让所有账号都丢失
- **全角「＝」被当成分级符号**：`＝` 在并列拆分之前就被替换成 `>`，`暴击＝暴击伤害＞攻击` 被解析成暴击 2.0、暴击伤害 1.0
- **声骸评级按已装备件数取平均**：空槽位被过滤后再求平均，装 1 件 75 分、空 4 个槽就显示"完美毕业"、达成率 75%，总分却是 75/500
- **后台预取覆盖用户选择的攻略**：缓存过期后预取会写 `selected_id`，用户下次打开该角色时恢复成点赞最多的那篇
- **一行损坏的角色缓存让在线同步一直失败**：反序列化没有 try/catch，且在网络成功后的合并流程中被调用，坏行永远不会被覆盖
- **深塔页总是使用账号绑定的第一个角色**：`RoleDataService` 按配置的 `roleId` 匹配，`TowerService` 却直接取 `Data[0]`
- **终焉矩阵高分被标成 C**：服务端 `rank` 实际值域超出代码假设（本期奇点扩张 58454 分返回 `rank=7`），旧实现把 rank 钳在 0~5，7 被钳成 0 → 显示 C，即"分数越高档位越低"。同时 game 内最高档并不使用字母，而是**皇冠徽记**；现按实测补全为 C/B/A/S/SS/SSS/皇冠
- **矩阵「分数」与角色头像逐行错位**：每行是独立 Grid，且分数 `TextBlock` 在 `*` 列里按内容宽度布局，4 位（8803）与 5 位（18345）的右边缘落在不同横坐标，后面的"分数"小字与头像被带着走。列宽改为固定值并让文本块撑满整列
- **右侧"进度 + 增强"逐行不齐**：增益名长短不同（"通用强化"/"异常效应强化"）撑开 Auto 列，前面的 `2/5` 被推到不同位置
- **首页卡片贴顶**：右侧资料卡与每日数据的上边缘贴着窗口边框，改为容器级留白
- **Toast 可能在后台线程执行并清掉新消息**：`ConfigureAwait(false)` 后在线程池上清空绑定属性；3 秒延迟刚结束时新消息到达，取消已来不及，新 toast 立即被清掉
- **深塔历史详情加载乱序**：先点 A 再点 B，A 后返回会覆盖 B 的详情；切换账号后深塔页一分钟内仍显示旧账号数据
- **WebView2 未限制导航与弹窗**：没有 `NavigationStarting` 过滤、没有 `NewWindowRequested` 处理，`window.open` 会弹出真正的浏览器窗口，DevTools 与右键菜单开启。现加导航白名单、拦截新窗口、Release 关闭 DevTools
- **远程数据中的链接不检查协议就交给 shell 打开**：`Process.Start(UseShellExecute = true)` 直接执行服务端给的字符串，响应被篡改时可以是 `file:`、UNC 路径或 `ms-msdt:` 之类的协议处理器
- **后台事件处理器泄漏**：`TimeLineChart` 每次设置数据源都追加一个永不移除的事件处理器，集合属于常驻的 `GachaViewModel`，每次进入抽卡页都会新建视图和图表，旧图表全部无法回收
- **宽高比防抖计时器从不停止**：第一次调整窗口大小后每 120 ms 执行一次，直到退出（包括隐藏在托盘时）
- **极验调试代码把验证 token 写进硬编码路径**：每 30 ms 计时器日志写 `E:\donet\geet_timing.log`，内容含 `lot_number`、`pass_token`、`captcha_output`
- **极验本地回调不校验来源**：接受任意来源的 `/cb?data=`，120 秒窗口内其他本地进程或浏览器网页可提交伪造结果。现改为每次验证随机生成 nonce 的回调路径，并拒绝 Host 不是 `127.0.0.1:{port}` 的请求
- **每日自动签到只在启动 15 秒后运行一次**：注释写的是"每天 8:00 + 启动后一次"，实际没有循环，托盘常驻跨天后不会再签到
- **视频缓存写一半的文件永久命中**：非空即视为命中，离开页面取消令牌或写入中崩溃都会留下截断的 `.mp4`，此后每次都失败并显示兜底图。现改为流式写 `.tmp` 再原子改名
- **Live2D 滑块每次拖动都同步写盘**：每次值变化都执行同步保存并发送消息，拖动时每秒几十次写盘。现改为 300 ms 防抖
- **图片解码在 UI 线程且不释放**：角色头部取色与活动页取色在 UI 线程 `new Bitmap(ms)` 解码全尺寸立绘，从不 Dispose，每次切换角色都泄露一个原生 Skia 位图
- **更新包 `.part` 完整但未改名时永久失败**：下次请求 `Range: bytes=<全长>-` 得到 416，四次重试都失败且 `.part` 不清理
- **`Accept-Encoding` 手动声明 zstd**：.NET 10 的 handler 无法解码 zstd（.NET 11 才支持），CDN 一旦返回 zstd 所有攻略站调用都会报"响应解析失败"
- **PowerShell 快捷方式转义不完整**：只处理 ASCII `'`，而 PowerShell 还把 U+2018–U+201B 视为单引号，`Bob's Games` 这类目录名会提前结束字符串
- **`DownloadRateLimiter` 暂停可永久挂起**：`Pause()` 先置标志再换新门，读者在两步之间读到那个永远不会完成的初始门就会永久等待
- **离线/取消异常被吞**：多处 `catch (Exception)` 吞掉取消异常，导致被取消的加载还会清空有效 `_accessToken` 并重新认证

### Security

- `settings.json` 敏感字段在 Windows 上改为 DPAPI 加密（见 Added）
- 壁纸封面与游戏资源包名拒绝路径越界；服务端版本号禁止 `..` 与绝对路径，防止递归删除落到游戏根目录
- WebView2 导航白名单 + 拦截新窗口 + Release 关闭 DevTools；外部链接仅允许 http/https 交给系统浏览器
- 兑换码接口禁止自动重定向并限制响应体积；极验本地回调改为随机 nonce 路径 + Host 校验，并移除写验证 token 的调试日志
- CDN 拒绝非 HTTPS；索引 MD5 不匹配按篡改处理；更新包缺少校验值时禁止自动安装

### Known Issues

- macOS / Linux 上 `settings.json` 的敏感字段仍为明文（待接入 Keychain / libsecret）
- 发布包未做代码签名（Authenticode / minisign）
- 嵌入页（B 站 / YouTube）尚未使用独立的 WebView2 用户数据目录
- 「强制退出游戏」仍按进程名匹配，无法只结束本工具启动的那棵进程树（需 `LaunchGame` 回传 PID）
- **兑换码接口（`api.999758.xyz`）的 TLS 证书与域名不匹配，当前仍保留局部绕过校验以维持功能**。该接口不携带登录凭据，影响限于展示内容可被中间人篡改
- 检查残留时仍可能把保留下来续传用的 `.part` 当成孤立文件清理掉（只损失续传进度，不影响游戏文件）

## [1.3.7.4] - 2026-10-27

本版集中在三件事。**一是下载与磁盘**：解决多次断连下载后游戏目录出现重复文件、体积明显超出应有大小的问题——安装/修复完成后自动比对体积并扫描启动器残留，明显过大时弹窗询问是否删除；下载进度卡按"网速优先"重排，速度曲线随真实波动自适应放大。**二是渠道与画质**：画质切换从只支持国服官方扩到国际服 / B 站；画质面板区分「游戏大小」与「实际需下载」（原先会把已经装在盘上的共享包重复计入，多报近 38 GB）；新增官方「画质怎么选」说明入口。**三是可靠性修复**：日志解密新增有效性校验（密钥变更不再被误报成"没打开过抽卡页面"）、抽卡歪率不再漏判常驻角色、WebView/背景视频控件的事件订阅泄漏已修、启动页补上统一状态反馈栏且"已是最新"会自行消失。

### Added

- **安装后重复文件自检**（设置 → 游戏 →「安装后检查重复文件」，默认开）：安装或修复成功后，在后台比对游戏目录实际占用与服务端清单总量，并扫描启动器自己留下的三类残留——替换前备份（`.McKuro_backup`）、未完成的下载半成品（`xxx.part`）、补丁与差分临时目录（`DiffData/install_tmp`、`.McKuro_patch`）。满足任一条件才弹窗，常态安装不会被打扰：可回收 ≥128 MB，或目录比清单大出 25% 以上
- **清理确认窗口**：列出实际占用 / 清单大小 / 可回收空间，按类别汇总明细（备份 N 项 · 350 MB …），并明确写出「只删启动器自己产生的临时与备份文件，游戏本体、其它画质资源包、存档与日志都不会被改动」
- **手动入口**（启动页左上角功能菜单 →「检查重复文件」）：随时可查，只要有可回收残留就如实呈现，不受自动检查的体积门槛限制
- **画质切换支持国际服 / B 站**：资源等级（极致 / 高清 / 流畅）此前只对国服官方开放，注释里写的是「B站/WeGame/国际服的 `official` 段均返回 404」——2026-10-27 逐主机实测后确认该结论只对 WeGame 成立：B 站（`.../10004_.../G152/bilibili/index.json`）与国际服（`prod-alicdn-gamestarter.kurogame.com/.../50004_.../G153/official/index.json`）都返回 200，`bundles` = HD/SD/UHD、`resourcePacks` = uhd/sd/hd/common，与国服完全同构。国际服用的是 `prod-alicdn-` 主机（**没有** `-cn-`），两种地址互换一律 404，已在代码注释里写明避免后人「统一主机名」
- **官方启动器安装记录回写**（设置 → 游戏 → 游戏目录 →「写入安装记录」）：把游戏目录登记成官方启动器认得的 `launcherDownloadConfig.json` + 各分包版本 + `LocalGameResources.json`。McKuro 原先只写分包标记，缺顶层记录时官方启动器「定位游戏目录」会判未安装并触发整包重下（80 GB 量级）——文件其实全在。写入用两阶段提交（先全部生成 `.tmp`，全部成功才替换，替换失败整体回滚），并把目录里已存在的其它画质节点合并保留；版本取**本地实际值**而非服务器最新值，避免给陈旧画质伪造「已最新」。「移除安装记录」只删 `.json`，分包目录与非记录内容保留
- **自定义启动程序（mod 加载器）**（设置 → 游戏 → 游戏启动 →「使用自定义启动程序」）：可选任意路径的外部 `.exe`，游戏启动参数会一并传入，启动器自己的参数追加在游戏参数之后；工作目录取该程序所在目录。与「启动文件」的区别是后者只能填游戏目录内的文件名。**目标程序被删掉/挪走时会明确报错，绝不静默退回启动原版游戏**（否则用户以为 mod 生效、实际开的是原版），进程监控也跟随该程序的进程。关闭开关时保留已选路径，下次开启不用重选
- **日志解密有效性校验**：解密是逐字节异或，**密钥不匹配时不会报错，只会安静地产生乱码**。早先乱码被拿去搜抽卡链接，自然搜不到，于是统一报「请先在游戏中打开一次抽卡记录页面」——而真实原因是游戏换了加密常量，用户按提示做多少次都没用。现在用「BOM + 严格 UTF-8」双重校验把两种情形分开：密钥变了会明确提示升级软件（并建议改用云鸣潮通道），而不是继续误导；游玩统计遇到同样情况会留一条可诊断的警告而不是静默返回 0
- **画质面板给出「实际需下载」而不是整档总量**：卡片现在同时显示「游戏大小」（这一档总共多大）与「需下载」（你还差多少）。原先只显示前者，对已经装了高清的用户来说，切到极致会被报「99.45 GB」——而 common 包共 40.17 GB 早就在盘上了，实际只需下 61.50 GB，多报 37.95 GB 足够让人放弃切换。切换确认弹窗也改用「需下载」口径（这两个数语义不同，不能混用）
- **画质面板新增官方「画质怎么选」说明入口**：链接取自 index.json 根节点的 `config.resourceLevelHint`（按界面语言挑选，缺失退英文），该渠道没给这一节点时整个入口隐藏，不自己编链接

### Changed

- **下载卡片重排**：按"第一眼=网速、第二眼=波动、第三眼=进度"的信息层级重排。网速改为「26px 大字数值 + 小号单位」（对齐 FlClash 仪表盘），进度环放大到 58px、环宽 6、百分比回到环内；剩余时间 / 需下载 / 磁盘空间归到环右侧的次要信息行
- **速度曲线自适应放大**：纵轴改为按窗口内真实波动幅度伸缩（波动占满画面约 74%），并对放大倍数设硬上限（最多 4 倍，稳定 30MB/s 时 ±0.3 的抖动只占 ~8% 高度），不会再出现"曲线看着像一条直线"或"满屏锯齿"两种极端；窗口以数据中点为中心，且底线不越过 0（不制造负速度区间）
- **曲线观感对齐 FlClash**：高斯平滑（σ=1.5、半径 4）替代等权移动平均，Catmull-Rom 切线转三次贝塞尔（斜率夹到 ±3×高度，控制点不会把曲线拽到基线以下）；增加渐变面积填充、虚线基线、末端光点
- **采样窗口 5 秒 → 30 秒**（250ms 一点，保留 120 点）：旧窗口太短，看不出一次掉速/回升的完整形态
- 新增「峰值 XX MB/s」显示与网速单位口径（`SpeedTextFormat`），速度大字与曲线峰值同源
- **窄窗排版不再重叠**：下半区列宽由「340 固定 / 弹性 / 220」改为「轮播图弹性(封顶 340) / 进度卡 430 / 启动按钮 220」，轮播图作为装饰优先让位。窗口缩到最小 900×509 时，「下载安装」按钮不再被进度卡压住
- **启动页有了统一的状态反馈栏**：底部新增一行状态文案（压在视频上时带反向投影阴影），所有菜单操作——检查更新 / 修复游戏 / 检查重复文件 / 创建快捷方式 / 强制退出——的结果都会显示在这里；忙碌时文案左侧有一个不确定态细环，让"正在做事"与"什么都没发生"一眼可分
- **检查重复文件带实时进度**：扫描期间状态栏显示「正在检查重复文件…（已扫描 N 个文件）」，数字随枚举推进；扫描完成转为「检查完成，等待确认…」，删除时显示「正在删除重复文件…」。扫描进度回调按 80ms 节流，不会把 UI 线程刷满
- **区服切换真正生效**：设置页里换区服后，启动页的官方轮播/公告/背景、画质面板可见性，以及资讯页的内容都会跟着换。「当前生效渠道」的判定（设置优先、自动检测兜底）原先在五个地方各写一份，收敛到一个 `GameServerResolver`；顺带删掉启动页那份从未被任何控件绑定的区服下拉死代码（启动页保持简洁，切服只在设置里）
- **下载与元数据分成两个 HTTP 客户端**：下载走 HTTP Range 续传，一旦 CDN 对 `206` 响应做透明压缩，`Content-Range` 指的就是压缩体偏移、与清单错位（表现为"个别节点偶发下载失败"）。下载侧现在强制 `Accept-Encoding: identity` + 不解压，并把总超时设为无限（挂死保护交给"单次读取 90 秒无数据"），元数据侧仍是 60 秒快速失败
- **下载阶段的剩余时间不再滞留**：差分合成/解压/安装阶段会清掉上一阶段算出的「剩余约 X 分钟」与已下载量；暂停时也清空 —— 否则暂停期间速度窗口里的字节增量趋零，剩余时间会越算越大

### Fixed

- **启动页手动点击毫无反馈**（用户反馈 2026-10）：`LauncherView.axaml` 此前**完全没有绑定 `StatusText`**（其它 6 个页面都有），ViewModel 里 20 多处状态赋值全写进了没人显示的地方。补上底部状态栏后，检查更新 / 修复 / 检查重复文件 / 创建快捷方式 / 强制退出等操作的结果终于可见；并新增静态守卫测试，防止将来再把绑定重构掉
- **菜单项点击后瞬间关闭、看不到任何回应**：检查重复文件需要枚举整个游戏目录（数秒到数十秒），原先"点了立刻关面板"让人以为没生效；改为等状态栏先画出「正在检查…」再收起菜单
- 启动页几个纯图标按钮（功能菜单、关闭封面横幅、画质包管理、资源等级选择）缺少 `AutomationProperties.Name`，读屏软件只会读出控件类型名；已补齐中英可访问名
- 曲线斜率夹取在收到负数输入时会抛 `ArgumentException`（`Math.Clamp` 要求 min ≤ max），导致下载卡一出现就崩掉整个进程；改为按 |值| 夹取并补回归测试
- 曲线末端光点被画布右沿裁掉一半（看起来像断线），末点改为在右侧留出光晕半径
- 非下载阶段（差分合成 / 校验 / 解压）不再残留上一次的网速大字，而是显示 `--`
- **抽卡「歪」统计不再漏判常驻角色**：UP 名单的兜底路径（接口既没给 `five_maps` 也没给 `pool_list` 时）拿的是全量五星目录，常驻五星（卡卡罗/安可/维里奈/凌阳/鉴心）被当成 UP，于是他们永远不会被判为"歪"——恰好把最该统计的那一半洗掉了。现在按官方常驻名单剔除（主路径不受影响，那边本来就用 `pool_type == 0` 排除过）
- **WebView / 背景视频控件的事件订阅泄漏**：`AddClassHandler` 是**类型级**静态事件，写在实例构造函数里会「每 new 一个控件就永久多一个处理器」（闭包捕获 this，旧控件收不掉）。极验窗口反复开关、页面反复重建时会持续累积。已移到静态构造函数，并加源码级守卫测试防止回退；资讯页对长生命周期 ViewModel 的匿名 `PropertyChanged` 订阅同样改为具名方法 + 成对解绑

## [1.3.7.3] - 2026-10-26

本版给**消息通知**补上「深塔赛季临期」提醒：逆境深塔、冥歌海墟、终焉矩阵三类赛季制挑战，在剩余不足 3 天且还没打满时弹一条悬浮提醒，并带上当前进度。另新增「启动时重新提醒」开关，避免第一次没看清、卡片 8 秒自动消失后当天再也等不到。

### Added

- **深塔赛季临期提醒**（设置 → 消息通知 →「深塔赛季临期提醒」，默认开）：逆境深塔 / 冥歌海墟 / 终焉矩阵剩余不足 3 天**且未满额完成**时各弹一条，卡片带「还剩 X 天 Y 小时后结束,已完成 A/B 星(积分/模式)」，点「前往」直达深塔海墟页。三类共用一次接口拉取与一个开关（只打 3 个赛季接口，不碰全息战略/地图探索，也不往历史表写数据）；赛季已结束（接口返回上一期残留）不会误报，已满额完成的赛季不再打扰
- **启动时重新提醒**（设置 → 消息通知 →「提醒行为」，默认关）：开启后每次启动清空**当天**提醒台账，把当天该弹的提醒重新弹一遍。适用于"首次弹出时正在忙、没看清就被 8 秒自动关掉，而按天去重又导致当天再也不提醒"的情况；历史日期的台账不受影响

### Changed

- 提醒类别从四类扩为五类，设置页同步新增「深塔赛季临期提醒」开关与独立的「提醒行为」分组

### Fixed

- 提醒台账的去重与清理收敛到一处（`ReminderLedgerService`），调度器轮询与通知出口共用同一份判据，避免"总开关关了某一类还在弹"这类两处各写一份 `&&` 的漏网
- 深塔提醒文案的时长片段统一自带空格与「后」，「不到 1 小时」不再显示成「还剩 不到 1 小时后」，整点天数也不出现「3 天 0 小时后」

## [1.3.7.2] - 2026-10-25

本版新增**无边框沉浸模式**：左侧导航栏与顶部窗口操作栏都可以自动隐藏、鼠标贴边唤出，操作栏由软件自绘（拖动/最小化/最大化/关闭），启动页可以真正全屏沉浸；两者都能"临时固定"常驻。同时修掉了操作栏偶发不收起、启动时先闪一下再收起、以及遮挡页面首行按键等问题。

### Added

- **无边框沉浸模式**（设置 → 外观与界面 →「窗口操作栏自动隐藏」）：开启后移除系统标题栏与边框，改为软件内自绘操作栏——左侧 McKuro logo + 标题、右侧最小化 / 最大化·还原 / 关闭，拖空白处移动窗口、双击最大化/还原；鼠标移到窗口顶边滑出，移开自动收起，按 **Alt** 也可唤出。关闭即恢复系统原生窗口
- **导航栏自动隐藏**（设置 → 外观与界面 →「导航栏自动隐藏」）：鼠标贴窗口左边缘滑出，移开后约 70ms 立即收起；内容区随之平滑展开
- **临时固定**（仅本次运行有效）：点击**导航栏顶部头像**固定导航栏、点击**操作栏左侧 logo**固定操作栏，再点一次取消；固定时控件显示主题色高亮
- 设置页「外观与界面」新增上述两个开关与操作提示

### Changed

- 导航栏自动隐藏与窗口操作栏的显隐动画改用 Avalonia Transition 驱动（200ms `CubicEaseOut`），不再自建逐帧定时器，收起/展开更跟手
- 操作栏显示时把导航栏与页面**整体下推**一段，而不是覆盖内容；页面首行按键（抽卡页「同步」、主页账号卡等）保持可见可点

### Fixed

- 修复**操作栏偶发不收起**：从窗口顶部的原生 resize 边框带移出窗口不会触发 PointerExited，残留的「贴边」指针坐标会把操作栏一直挂住；现在轮询判定指针已在窗口外时直接忽略该残留
- 修复**启动时两栏先展开再收起**：启用自动隐藏后，启动（或刚打开开关）即以收起状态出现，不再闪一下
- 修复鼠标静止停在边缘时误唤出：现在需要指针确实移动到边缘才展开
- 自绘操作栏在最大化/还原与 150% DPI 下的拖动、最小化/最大化·还原/关闭均实测通过；切换无边框 ⇄ 原生窗口后会重新测量非客户区并重贴启动页比例（避免拖拽缩放时比例越拖越偏）

## [1.3.7.1] - 2026-10-25

本版是一轮**全量代码审阅后的修复版**：修正「战歌同奏」的计数口径（此前打完反而显示 `0/3`、周日还会误报），并把账号页三个登录账号改成同时可见的列表样式；另修掉数据库并发、更新包解压路径校验、攻略缓存清理竞态等数处隐患。

### Changed

- **首页「今日数据」的「周本」改名「战歌同奏」**，与游戏内名称一致；通知文案同步改为「本周战歌同奏还剩 N 次」
- **账号页三个登录账号改为列表样式**：库街区 / 云鸣潮 / 官方养成评级三张卡片纵向排列、同时可见（不再需要点标签切换），「添加账号」与「退出登录」常驻显示
- 多账号列表改为点行即切换当前账号（带强调色高亮与「当前」徽标），不再使用下拉框

### Fixed

- **修复「战歌同奏」计数口径错误**：接口给的是**本周剩余次数**（打完=0、没打=3），此前当成「已完成」消费 —— 结果是打完了首页显示 `0/3` 空进度、周日提醒还会误报「还剩 3 次未完成」，而一次没打的账号反而不提醒。现两个数据源（本地启动器 SDK / 库街区）在服务层统一换算为已完成次数，提醒改为**剩余次数 > 0 才提醒**
- **修复「退出登录」可能退错账号**：多账号时必须先点选要退出的那一行「退出登录」才可用，单账号可直接退出；一个账号都没有时按钮隐藏。退出后提示「已退出：账号名」
- 修复**共享 SQLite 连接的多线程并发隐患**：UI 线程与后台线程（攻略缓存清理、塔历史读取）会同时访问同一条连接，并发时可能抛异常并被静默吞掉，表现为偶发读不到数据；现所有数据库访问统一串行化
- 修复**更新包解压的路径越界校验可被兄弟目录绕过**：旧实现比较路径前缀时漏了末尾分隔符（`C:\x\app` 会放过 `C:\x\app2\...`），现改为带分隔符的前缀比较并按平台区分大小写
- 修复**后台清理攻略缓存可能误删新账号数据**：清理任务此前在真正执行时读取「当前账号」，期间切号会用新账号键配旧角色列表删除；现改为在 UI 线程先取账号快照
- 修复提醒调度器释放时的竞态（后台循环可能触到已释放的取消令牌）
- 修复 macOS / Linux 上切换 Live2D 模型后**偶发图层顺序错乱**：模型销毁后分配器可能复用同一地址，使新模型命中上一个模型的绘制顺序缓存。现模型释放时显式丢弃该缓存（C# 侧已接好；随包桥接库需在 macOS / Linux 重建后完全生效，未重建时由加载期的顺序修复兜底）

## [1.3.7] - 2026-10-24

本版新增**深塔 / 海墟页的「地图探索度」页签**，并修好提醒卡片「前往」点了没反应的问题。

### Added

- **深塔 / 海墟新增「地图探索度」页签**（库街区 `exploreIndex`）：左栏是按「地区 → 二级地区」分级的菜单——瑝珑的今州 / 梦州、黎那汐塔的拉古那 / 七丘、罗伊冰原的拉海洛 / 冰原地表 / 黯原，点一下一级地区展开二级地区、再点收起；右栏是所选地区（或二级地区）的区域卡片，含区域主图、探索度进度条与奇藏 / 信标 / 声匣等探索物进度。接口一次返回全部地区，进入页面自动刷新
- 区域卡片按可用宽度自动分列（2~6 列）：全屏时不再把区域主图裁成一条，正常窗口仍是 2 列

### Fixed

- 修复**提醒卡片「前往」按钮无效**：此前只把卡片移除、丢掉了卡片携带的页面标识，点了不会跳转
- 修复**首轮提醒可能盖在未加载完的首屏上**：窗口打开后再等 2 秒才做首次检查
- 修复**快速拖动窗口时区域卡片反复重建导致的卡顿**：列数切换加入滞回，边界附近不再来回重建整列卡片

## [1.3.6.3] - 2026-10-23

本版是修复版：调整消息通知的类别与首轮时机，并修好官方启动器 3.0 改版后的启动页数据。

### Changed

- **消息通知取消「游戏签到提醒」**：五类收敛为四类（活动临期 / 登录失效 / 周本收尾 / 每日活跃度），设置页同步移除该开关与相关文案。签到页与每日自动签到不受影响
- **首轮提醒不再固定等待 15 秒**：改为主窗口显示后立即检查，只等出口 IP 探测完成（上限 5 秒）。实测首条提醒从启动后约 15 秒缩短到窗口显示后约 50 毫秒

### Fixed

- 修复**官方启动器 3.0 改版后启动页内容偏少**：改版后内容已迁到 `/launcher/app/...` 新接口，旧地址仍在但已停更（实测旧地址轮播 2 张、新地址 4 张；公告/活动/新闻旧 3 条、新 7 条）。现新接口优先、旧接口兜底，接口再改版时也不会直接空白
- 修复**启动器 3.0 后启动页背景视频不播放**：新版 `index.json` 把 `functionCode` 收进了 `config` 层，只认顶层会取不到背景编码。现两层都认，且新配置层优先

## [1.3.6.2] - 2026-10-18

本版包含 **Live2D 支持 macOS / Linux**、一处自更新修复，以及官网的动效与移动端排版重做。前两项在上一版发布后才合入主干，此前一直没有写进发布说明，这里补上。

### Added

- **Live2D 支持 macOS 与 Linux**：此前 `IsSupported` 硬编码为仅 Windows x64，macOS / Linux 用户看不到首页模型。现扩展到 macOS（arm64 / x64）与 Linux x64，Cubism Core 的三个平台产物随包分发在程序目录的 `live2d/` 下，运行时按平台挑文件名。渲染控件本就是 Avalonia 的 `OpenGlControlBase`，并不绑定 Windows
- **用符号桥接解决 Cubism 4/5 版本矛盾**：C# 绑定按 C4 的 API 名调用 `csmGetDrawableRenderOrders`，而随包的「心」是 moc3 version 5，只有 C5 的 Core 能读；C5 又把该 API 改名成 `csmGetRenderOrders`，官方产物无法同时满足。托管层无法改名（`SetDllImportResolver` 只能换库句柄，仍会抛 `EntryPointNotFoundException`），故新增原生桥接层把 C5 静态库链进自建 dylib/so，额外导出一个转发函数，Cubism 本体未改一行
- macOS 的 dyld 不搜索应用子目录，直接放 `live2d/` 会 `DllNotFoundException`；现用 `NativeLibrary.SetDllImportResolver` 从程序目录与 `live2d/` 加载，且必须注册在 `Live2DCSharpSDK.Framework` 程序集上（注册到本程序集静默无效）

### Fixed

- 修复**设置页自更新仓库地址被清空后永久失效**：仓库字段留空时不会回填默认值，自更新从此再也拿不到发布信息。现空串会回填默认仓库
- 修复**手机上首屏下方的「数据归位」动画整段失效**：五张数据卡固定 214px 宽、径向飞向舞台中心，而手机舞台只有 342px，卡片在飞行途中会互相叠压成一片，落地后还会盖住窗口里的标题栏。现窄屏改为按目标列预对齐、从上下两侧纵向收进，卡片之间不再交叉；窗口的标题栏与骨架网格也改为落地后才淡入，不再出现「卡片还在飞、窗口先空着」的画面
- 修复**实机演示窗口在手机上内容重叠**：抽卡页右侧的统计/圆环/折线图会压到左侧抽卡记录上，角色页的详情大字会压住角色信息，深塔每关的上下半行超出卡片边界。根因是网格子项缺少 `min-width: 0` —— 右侧一栏的最小内容宽有 227px，把 282px 的面板撑破。现补齐收缩规则后按 1100/900/720/520 重新分栏
- 修复**平台支持表在手机上只能横向滚动**：表格设了 520px 最小宽度，手机上必须左右拖动才能看全。现窄屏改为卡片式呈现，每行一张卡、字段各占一行，表格语义与读屏播报保持不变
- 修复**「窗口跟着系统走」的 3D 环在手机只剩半张卡**：五张卡片按 20° 间距排开，最外侧两张的中心已落在 342px 容器之外。现窄屏按断点隐藏外侧卡片并收小半径，最窄处只留一张完整卡片，不再裁切
- 修复**桌面窗口卡片的最后一行被切掉一半**：卡片高度此前写死，比内部骨架内容矮，换行后底部占位块被裁。现改为随内容撑开
- 修复**手机导航栏长期占掉约九分之一屏高**：页面在手机上接近 15000px 长，固定导航一直压在顶部。现改为向下滚动时收起、向上滚动时回来，打开菜单时强制显示
- 修复**开启「减少动态效果」后「数据归位」区块变成一片空白**：该偏好下动画不运行，原逻辑把卡片隐藏、只点亮空槽位，结果留下一个空窗口。现降级为普通的静态卡片网格，窗口不再占位
- 修复**首屏元信息在窄屏断开成三行**：版本号、日期、平台三项被拆散后，单独一行的日期读起来像笔误。现版本号与日期保持同行，平台单独一行
- 修复**两个主按钮在窄屏并排时会截断文字**：现改为整行铺满并纵向堆叠，主操作落在拇指更容易按到的位置

### Changed

- **文档与官网同步 Live2D 跨平台现状**：README 中英文、官网平台表与常见问题此前仍写着「仅 Windows x64」「Cubism Core 不随包分发」，与代码和发布包不符，现全部更正。官网平台表按真实验证程度区分：Windows x64 与 macOS arm64 已实机验证渲染，macOS x64 与 Linux x64 已随包内置 Core 但尚未实机验证
- **动效统一到一套时长与曲线**：此前各处过渡时长与缓动是散的，现在收敛为统一的几档（按压 120ms、悬停 180ms、界面 240ms、入场 620ms），滚动入场统一用 `--ease-enter`
- **大幅收敛滚动入场动画**：此前十几个区块各自淡入，等于每一节都要等它出现，反而让阅读变成等待。现只保留少数几个承载意义的时刻（区块标题、模块网格、步骤列表、下载卡片），其余内容直接呈现
- **常见问题与更新日志展开不再瞬跳**：`<details>` 原生展开是一帧到位，读起来像页面跳了一下。现改为高度动画（不支持该特性的浏览器仍按原生瞬开，行为不退化）
- 手机端区块间距由 120px 收到 56–88px；卡片内边距、字号、触摸目标一并复核（标签页与折叠项高度均不小于 44px）
- 悬停效果统一收进「支持悬停的设备」条件内，触摸设备不再残留悬停态
- 断点统一为 1100 / 900 / 720 / 520 四档，原先散落的 1180 / 940 / 600 已移除
- 官网构建脚本新增 `--out` 参数，可把站点构建到独立目录做预览，不必覆盖仓库里已提交的产物；官网的版本号兜底值改为构建时从本文件自动注入，不再手写

## [1.3.6.1] - 2026-10-17

本版是**修复版**：集中修掉材质包（画质包）版本判定的缺陷，并大幅减少更新时的无效读盘。

### Fixed

- 修复**材质包只更新版本时永远不会被更新**：检查更新只比对游戏主版本号，而官方可以只提升材质包版本、主版本号不变（实测线上 3.7.1 的 common/hd/sd/uhd 四个包版本全变，主版本比较完全看不出差异）；即使手动切画质，也会因为「安装标记文件存在」被直接判为已安装。现安装标记会记录并比对版本，版本落后即正常更新
- 修复**材质包安装失败一半也被标记为「已安装」**：部分文件下载失败时仍会写入安装标记，导致该材质包被永久判为装好，之后再也无法自愈，只能删客户端重装。现只有全部文件成功才写标记，失败会明确报错并保留已下载文件供重试复用
- 修复**老用户被重复提醒下载材质包**：此前的版本只在「切换画质」时记录材质包版本，用主流程一路更新上来的用户，标记会永远停在旧版本。现安装/更新成功后会同步刷新标记；对**主版本已经追平**的用户不再提示重新下载材质包（实测可避免 45 GB 无谓下载），而真正未安装的画质包照常下载
- 修复**检查更新/安装的准备阶段界面看起来像卡死**：弱网下「获取资源列表」可能耗时十几秒到几分钟，期间进度环恒定停在 0%。现该阶段显示为转圈的不确定态，拿到真实进度后自动切回百分比

### Changed

- **更新校验读盘速度提升约 2 倍**：校验大文件时此前使用系统默认的 4 KB 读取缓冲，现提升到 256 KB 并提示顺序读（实测同一 2.19 GB 文件由 270 MiB/s 提升到 577 MiB/s，校验结果完全一致）
- **带分片的文件不再被多读一遍**：这类文件原先每个分片校验后还会整文件再算一次 MD5。实测线上清单中有 76 个此类文件、共 78.5 GB，每次安装都白读一遍；现分片已完整覆盖整个文件时直接采用分片校验结果（分片不完整时仍然整文件校验，不放宽判定）
- 快速校验的分片读取改为复用缓冲区，减少并行校验时的重复内存分配

## [1.3.6] - 2026-10-13

本版本包含 **Live2D「心」双形态模型**（原先作为 1.4.0 预发布提供，现随正式版一并发布）与**启动页背景视频来源切换修复**。

### Fixed

- 修复**启动页从自定义视频切回官方宣传视频不立即生效**：把视频来源从「自定义动态壁纸」改回「官方宣传视频」后，官方视频不会立刻出现，必须先关掉背景视频开关再打开才恢复；而官方宣传视频的版本标语（自定义文本）却立即生效。根因有两处：① 进入启动页时只用「背景视频开关」判断是否需要重新加载官方背景，只改来源不改开关会被判定为「无变化」，官方地址永远不会被重新取回；② 自定义壁纸的覆盖逻辑只处理「自定义生效」这一个方向，自定义失效时不做任何恢复，播放地址仍停在上次写入的自定义文件上。现改为双向收敛：撤回官方时就地恢复官方视频地址、首帧图与开关，无需任何开关操作
- 修复**角色数据页点「同步」后攻略站数据不跟着刷新**：同步只重新拉取角色列表，攻略数据依赖「切换选中角色」这条附带链路，且整条链路命中本地缓存时不发任何网络请求，因此点同步对攻略区等于没有动作，必须切走再切回才更新。现同步会强制绕过缓存真正拉取一次
- 修复**同步后正在查看的角色被切走**：同步会把选中角色重置为列表首位（按星级与名称排序），导致攻略数据落在另一个角色上；现保留刷新前选中的角色
- 修复**背景视频播完一遍就停在末帧**：循环标志原先以构造参数方式设置，在基类构造期间被默认值覆盖，导致循环配置恒为「不循环」
- 修复**内置 Live2D 模型在安装到 Program Files 后不可见**：程序目录不可写时会回退到用户数据目录，而内置模型在程序目录下 —— 现「可写目录」与「模型发现目录」分离，两个位置都会扫描
- 修复**多形态时默认选中错形态**：内置两形态按字典序「白金」在「红黑」之前，导致默认显示白金；现显式指定主形态优先
- 修复**切换形态后首页不跟随**：首页原先用「根目录下的 `model3.json`」判定模型有效性，而多个形态各自建子目录时该判定恒为失败，会退回默认模型；现首页与设置页共用同一套按名递归定位
- 修复**指针跟随被量程钳死**：待机与指针跟随原先分两次写入同一批参数，相加超过量程后被静默钳在边界，表现为「往某个方向跟不过去」；现合成后只写一次
- 修复**导出模型图层缺失**：部分导出器会把绘制顺序数组整体写成 0，导致只画出首尾两个图层；现检测到非法顺序时归一化

### Added

- **首页 Live2D 内置「心」双形态模型，开箱即用**：红黑(主形态)与白金两套模型随包分发，无需导入、无需自备 Cubism 运行时 —— 安装后首次启动即自动发现并显示；设置页可随时在两形态间切换
- **第三方导出模型的完整动力学**：这类「分层素材 → Cubism」导出的模型此前在首页完全静止（SDK 把参数名写死为 `ParamAngleX` 等官方命名，导出模型用的是另一套名字，写入被静默丢弃）。现按模型真实参数表建立语义映射，补上呼吸摆动、指针跟随视线、四肢自动播放动作
- **尾巴摆动**：导出器在转换时丢失了原工程的程序化变形器（尾巴的上下甩动原本靠它驱动），改由顶点级位移场重建，观感对齐原展示页

### Changed

- Cubism 运行时随包内置（官方 `RedistributableFiles.txt` 允许再分发），设置页原先「需自行下载 SDK」的说明已更新

## [1.3.5] - 2026-10-13

本版是**修复版**:集中修掉几处会影响游戏下载与安装的缺陷,并补上「删除多余画质包」以回收磁盘。**不含 Live2D 相关改动。**

### Fixed

- 修复**网络中断后下载卡死**:此前服务端把响应头发完、却不再发送后续数据时(中间设备丢包、连接被静默失效),客户端会一直等下去 —— 直到操作系统级连接超时,大型文件甚至可能永远卡住。现每次读取都有 90 秒空闲检测,超时后按 1/2/4/8 秒退避自动重试,并**从已断处继续**,不再回到起点重下
- 修复**点「取消」后要等好几秒才停下**:退避等待期间取消不会立即生效(最长要等完当前退避,实测可达 8.5 秒),现在立即响应
- 修复**游戏文件下载地址错误导致 404**:官方清单里的下载前缀不带结尾斜杠,拼接时少了一个「/」,会让部分文件下载失败;已修正为容错拼接
- 修复**校验进度显示超过 100%**:CDN 忽略续传范围、被迫从头重下时,已下载字节会被重复累加(实测 200000 字节的文件显示到 250000)
- 修复**校验可能漏判损坏文件**:当清单缺少文件大小时,长度校验会失效,导致内容与清单完全不符的文件也被判为「完好」而跳过下载;现大小未知时一律回退全量校验
- 修复**「设置说无需下载、下载器却拒绝跳过」的不一致**:校验与下载两侧此前各有一套判断标准,对同一条清单记录可能给出相反结论;现统一为同一处判据
- 修复构建警告

### Added

- **游戏设置新增「快速校验」开关(默认关闭)**:开启后更新时只抽验文件大小与部分分片,明显加快大文件校验。抽验数按文件分片数成比例放大 —— 分片数 ≤ 8 的小文件仍**全部分片都查**,大文件覆盖约一半(实测 18GB 的 pak 覆盖率由固定 3 片的 1.5% 提升到 34.3%)。**注意:未抽到的分片不会被校验**,因此「修复游戏」始终全量校验
- **可删除多余的画质包以回收磁盘**:启动页「管理画质包」可删除不再需要的画质包(如从极致降到流畅后,可删掉极致包,实测可回收 61.5 GB)。带安全保护:
  - 共享包(所有画质等级都用到)不可删除
  - 当前唯一可用的画质等级不可删除(删了游戏可能无法正常启动)
  - 删除当前正在使用的等级时会自动回退到其它已安装的等级
  - **游戏运行中不可删除**,需先退出游戏
  - 删除前有二次确认

### Changed

- 更新时的文件清单改用官方**完整校验索引**,它与原先使用的清单内容一致但额外带有分片校验信息 —— 这是「快速校验」与分片续传能真正生效的前提(原先使用的清单在所有渠道都不带分片信息)

## [1.3.4] - 2026-10-06

### Added

- **深塔海墟新增「全息战略」页签**：展示四个地区(演武/同步/幻痛/强袭)的全部 boss 与逐档挑战记录 —— 地区 logo 徽章带"N/N"进度条，boss 卡片以 6 格难度刻度呈现「已打到第几档」，选中后右栏显示该档通关时间(MM:SS)与 3 人通关队伍(带属性图标)。接入库街区数据中心 challengeIndex / challengeDetails 两个接口，索引与详情交叉校验;总览接口失败时仍按索引展示档位并标注「记录暂不可用」，未解锁/无数据有专门提示面板
- **声骸评分口径升级(主词条纳入)**：单件评分由纯副词条改为「主词条 + 副词条按 5:2 槽位预算」合成的 0-100 统一口径，100 = 主词条选对且满值 + 副词条全满 Roll;主词条"理想值"按角色的官方推荐配装判定，莫宁/卡提希娅等生命/防御/治疗向角色的正确主词条不再被拿去和暴击比而系统性低分；旧缓存等无主词条数据的场景自动回退历史口径，分数与等级不受影响
- **暴击/攻击权重上限**：暴击与暴击伤害权重不超过 1.5、攻击% 不超过 1.25,双暴保持相对领先
- **技能伤害角色级系数接口**：评分支持把普攻/重击/共鸣技能/共鸣解放四类词条按角色再细分权重(本项目暂不内置数据表，供数据源扩展)

### Fixed

- 修复**登录失效提示被页面重绘冲掉**：账号页加载时的重绘曾把刚判定的「会话失效」橙点无条件刷回绿点，失效只能到角色页点同步才能发现；现失效结论按账号记录，重绘不再冲掉
- 修复**网络抖动误清失效标记**：角色列表接口返回空响应(网络失败/超时)时，原逻辑会把失效标记清掉并显示绿点，与"网络异常不改状态"的设计矛盾；现区分「确认有效 / 明确拒绝 / 无法判定」三分支，只有确认有效才恢复绿点
- 修复**右上角「同一账号」判定掩盖登录失效**：有接口会话失效时优先显示「需要重新登录」，不再继续显示"均为同一账号"
- 修复**mcguide 声骸词条权重大量丢失**：攻略正文用「/」或「、」分隔同级词条(如「暴击/暴击伤害」)时整串只解析出一条，五条丢四条；句中括号说明(如「共鸣效率（230%）」)会把其后全部词条截断丢弃；现同级分隔符与句中括号、数值前导说明均正确处理
- 修复**生命/防御/治疗型角色声骸被系统性低分**：主词条理想值原先取词条池全局最大权重(4C 恒为暴击)，正确主词条只能拿 0-33 的主分项；现按官方推荐配装判定，各流派选对主词条同为满分
- 修复**有效词条双色混乱**：核心词条(琥珀金)与官方判定有效的其他词条(青)曾使用两套颜色，现统一为同一青色，无效词条仍为灰
- 修复**部分角色看不到库街区有效词条**(相里要/折枝/漂泊者/安可等)：2026-10-05 之前写盘的缓存声骸区块整行无 valid 判定，旧合并策略让它粘滞永不自愈；现缺判定的陈旧区块会被带判定的实时数据覆盖，并触发一次在线重取
- 修复**评分分子/分母口径错位**：副词条达标度分母原先按"无有效性判定"假设计算，与按官方判定计分的分子不一致，词条有效性与优先级表共存时分数虚高或压低；现两者同源
- 修复**单件与总评档位口径可能脱钩**：总评档位改为由各单件实际使用的评分口径聚合判定
- 修复代码评审发现的一批健壮性问题：全息战略解析对 JSON null(字典值/数组元素)的防护、账号页会话校验的网络抖动语义、声骸列表 null 元素判空、测试断言全文件扫描误伤与硬编码文案等

### Changed

- **官网首屏换成「心」的双形态二维角色**：首屏右侧原先的 3D 跳舞模型实测在线上并未显示出来（画布已就绪、GLB 返回 200、无报错，但画面空白），现改为「心」的二维角色，红黑 / 白金两个形态由随页面发布的运行时绘制。切换是随机的「呼吸式」节奏：当前形态停 11–26s 后交叉淡入另一个，鼠标移到角色身上会停住当前形态，点角色下方的按钮可直接指定；窄屏（< 1100px）不显示角色，也不下载她的资源（实测 0 字节）
- **首屏 3D 管线撤下但保留**：`website-src/tools/` 的 VMD 重定向与烘焙管线、`website-src/models/xin-yuehu.glb` 源模型都保留，首屏不再引用；`website/models/` 的发布产物已移除，站点因此小了约 2 MB
- 首屏角色资源离线优化后入库（`website-src/live2d/`，14.0 MB → 4.7 MB）：两形态合并共用一份运行时、项目 JSON 去掉缩进空白并把浮点保留 5 位、纹理转无损 WebP（可见像素无差异），Pages 侧再自动 gzip
- 深塔海墟数据服务返回值由 7 项元组改为具名记录，日志新增各接口关键量便于诊断"页签数据不刷新"
- 界面语言键由 873 增至 901，新增文案全部双语覆盖；本地化守卫新增「界面引用的 key 必须存在」静态扫描(覆盖三元表达式与跨行调用)，扫描失效会显式报假绿
- 测试用例由 1032 增至 1049,新增全息战略解析/映射、声骸统一评分、账号登录态判定、权重解析回归等覆盖

## [1.3.3.1] - 2026-10-05

### Fixed

- 修复角色详情**武器档位徽章误报「有差距」**：攻略数据读本地缓存（毫秒级返回）、库街区角色详情走网络，两者并发发起时攻略常常先到，此时武器信息还没到，判定便以「匹配不到推荐武器」收场并写成「有差距」；详情随后到达时又只刷新了技能与属性，徽章一直停在错误结论上（表现为佩戴的是官方首选武器却提示有差距，重新点一次角色即恢复正常）。现改为在攻略与角色详情**任一到达时都重算**该徽章，并区分「数据还没到」（保持中性、不下结论）与「确认不在推荐列表」（才报有差距）
- 修复武器名称比对**只去空格、不处理间隔符**导致同名武器静默判为不匹配的问题：如攻略写「源能臂铠·测肆」而库街区返回「源能臂铠测肆」时会被判成有差距，现与声骸判定统一使用同一套归一化口径
- 修复**补丁版（四段版本号）会导致更新提示永远消不掉**：应用读取自身版本时截断为三段，安装 1.3.3.1 后仍把自己当成 1.3.3，于是每次检查都提示"有新版本"并反复提示更新；现改为完整保留版本段（仅裁掉第四段起的尾随 0，`1.3.3.0` 仍显示为 `1.3.3`）

### Changed

- **不再上传 sha256 摘要小文件**：GitHub 已为每个 Release 资产自动计算 sha256，发布页上可直接复制摘要文本，因此客户端改为读取该摘要（API 的资产摘要字段，以及 HTML 回退通道中同源的页面摘要文本）校验下载包，下载校验能力不变而发布资产少一半
- 附件列表以此为准：Windows（zip 绿色包 / setup 安装包）、macOS（arm64 与 x64 各自的 zip / app.zip / dmg）、Linux（tar.gz / deb / rpm），不再附带同名的 `.sha256` 摘要文件

## [1.3.3] - 2026-10-05

### Added

- **手动指定本地游戏版本**：用官方启动器等外部渠道更新后，本地版本记录会滞后并误报「有更新」。游戏功能菜单新增「指定本地版本」，可从服务端版本 / 历史版本 / 本地记录中下拉选择，支持「选定版本（跳过校验）」只改版本记录，或「进入校验」按清单核对补齐
- **首页账号切换弹窗**：昵称旁的切换钮可列出本地启动器登录凭证对应的全部游戏角色（按「游戏角色昵称 · 游戏角色 UID」显示），游戏内换号后点「重新检测」即可刷新，无需重启；刷新会给明确反馈（有变化 / 无变化 / 未检测到）
- **账号身份统一显示为游戏角色**：账号页三张卡片、签到页、首页账号卡片统一显示「游戏角色昵称 · 游戏角色 UID」（与抽卡页 `player_id` 同口径），不再显示接口账号的账号名/手机号
- **声骸评分接入 Wiki 词条权重**：按角色读取攻略站「声骸词条」优先级（如「暴击＝暴击伤害＞攻击＞共鸣技能」），评级口径与参考工具一致；无攻略的联名角色回退官方有效性判定
- **声骸总评与单件评分**：角色详情声骸区显示总评分与毕业等级（完美毕业 / 毕业 / 小毕业 / 未毕业），单件声骸显示独立评分
- **图标与弹窗视觉统一**：全站共享「透明底图标按键」与「浮层面板」材质（启动页功能菜单、资源等级面板、账号/版本弹窗同一份面色描边），压在视频上的图标与文字加反向投影阴影，亮色主题下不再看不见

### Changed

- 界面语言键由 841 增至 873，新增文案全部双语覆盖；新增测试守卫保证两种语言的键集合、`{n}` 占位符与非空值始终一致
- 本地启动器角色枚举改为进程内短缓存（5 分钟），避免首页 / 账号页 / 签到页各查一轮触发接口限流；枚举失败的 30 秒内不再重试，避免限流期间放大请求
- 角色详情「技能加点」达标判定改用库街区实时技能等级，不再用攻略接口的服务端快照（快照最长滞后 24 小时）
- 更新器的失败重试退避抽成可注入缝，单元测试不再真等 12 秒

### Fixed

- 修复角色详情声骸列表**缺失声骸总评**：总评原先只在「在线详情合并 / 攻略填充 / 权重回填」三条路径上被赋值，从本地缓存进入页面时不会经过它们，导致整行不显示；现改为按需计算，任何入口都有值
- 修复技能加点**已经达标仍提示需要提升**：同页的技能徽章读实时等级、加点建议读 24 小时缓存的攻略快照，两者不一致时后者会误报；现统一以实时等级为准
- 修复导航栏头像**启动占位永久失效**：头像落盘键已改为游戏角色 UID，而导航栏仍按库街区账号 UID 读取；现将键的构造收敛为单一来源，读写两侧共用
- 修复**已保存的账号绑定可能被限流误清**：单凭证查询失败会被静默跳过而其余账号照常返回，原先只看「列表里没有它」就清空并落盘；现改用不依赖网络的凭证存在性检查确认，无法判定时保守保留
- 修复刷新反馈**把「未检测到」误报为「无变化」**：枚举到空结果时，原先只要没有旧数据就当作成功，首次使用遇限流会显示「账号列表无变化」；现一律如实上报未检测到
- 修复签到页刷新异常后**角色列表永久不再刷新**且按钮永久禁用（重入标志与忙碌态在 `try` 之外置位，异常时不会被复位）
- 修复亮色主题下压在视频上的资源分级切换键、轮播图关闭键**看不见**（前景色随主题翻转为深色）
- 修复浮层面板材质四处不一致、展开后观感彼此不同的问题
- 修复分享预览「复制到剪贴板 / 另存为 PNG」**成功与失败都没有提示**，用户以为已保存
- 修复账号切换弹窗内重复的关闭键（改为统一使用窗口标题栏）
- 修复代码评审发现的一批健壮性问题：`PhantomData` 缓存失效不对称、单件评分与总评的硬编码中文单位、XAML 资源引用守卫漏扫 `MainWindow.axaml` 与 App 外壳、注释内容被误判为资源引用、死代码与重复变更通知

## [1.3.2] - 2026-10-04

### Added

- 角色数据接入官方攻略站：在「账号」页登录后，角色详情页展示官方养成达成度评级与配装推荐（武器 / 主声骸 / 技能加点顺序 / 声骸词条 / 共鸣链推荐），并给出队友配装参考；支持多篇攻略切换，攻略数据 24 小时本地缓存秒开，缓存按攻略账号隔离，换号后不会再看到上一个账号的达成度
- 角色技能演示视频：详情页 5 个技能演示可播放、可暂停重播；播放时控件层自动隐藏、悬停浮现，播完自动复现便于重播
- 角色长图一键分享：详情页把「概览 → 声骸」各段按屏幕缩放倍率拼成一张长图，复制到剪贴板或另存为 PNG；防连点重复截屏，分享窗关闭后大图确定性释放
- 云鸣潮多账号：可保存多个云鸣潮账号并下拉切换（与库街区多账号同款体验），抽卡同步跟随当前账号；历史遗留的空手机号账号也能正常切换与退出
- 线稿图标主题着色：共鸣链等白色线稿图标自动着色——浅色主题近黑、暗色主题纯白，并统一收进四角星装饰框内，不再与同色背景互相「隐身」
- 图标磁盘持久缓存：攻略站与抽卡图鉴图标首次下载即落盘复用，带并发去重、体积上限与原子写入，弱网启动不再每次重拉
- 官网新增「更新日志」区块：与本文件同源生成，GitHub Release 与官网从此一条日志两处同步

### Changed

- 账号区登录按钮统一更名「添加账号」；跨接口同账号判定徽标由红色提醒改为绿色「一致」提示
- 攻略/角色数据缓存回写收敛到服务层：列表、详情、角色资料各自独立计时与写入，详情拉取失败不再把已缓存的好数据清成空
- 无攻略角色启用负缓存：24 小时内确认「没有攻略」的角色不再每次进页重发请求
- 终焉矩阵数值档（SS/SSS）与海墟字符串评级共用同一档位色表，同级别不再两种颜色

### Fixed

- 修复技能演示视频播放中控件层仍然常显（尤其首次自动播放）的问题——GPU 与软件两条渲染路径的播放状态现已同步
- 修复视频播完/重播后暂停态残留、播放失败重试可能在已销毁控件上排期等状态机时序问题
- 修复已取消的攻略请求会把旧数据渲染进当前页面（取消语义保留，切走即丢）
- 修复快速连点「分享」会并发两次截屏、产出两份大图的问题
- 修复「先复制图片、再另存为 PNG」时可能操作到已释放位图的剪贴板所有权问题
- 修复攻略站会话过期、`serverId` 缺失时发出注定失败的请求并污染日志的问题
- 修复代码评审发现的一批健壮性问题：图标缓存目录越权路径、下载无体积上限、旧账号迁移误清空已登录状态、账号下拉切换失败不回写等

## [1.3.1] - 2026-10-01

### Added

- 新增项目官网(GitHub Pages):首屏 3D 角色模型 + 功能演示页,可直接在线浏览 ([`6dd36ee`](https://github.com/ZPC5560/McKuro/commit/6dd36ee))
- 终焉矩阵往期历史条目补上时间区间:显示「起始 → 结束」日期与时间节点圆点,不再是孤立的一个截止日。起始日按赛季周期倒推(2025-02-03 前为 14 天制、之后为 28 天制) ([`340e131`](https://github.com/ZPC5560/McKuro/commit/340e131))

### Changed

- 「mcguide 攻略站」按官方更名统一为「官方攻略站」(中英文案同步更新) ([`340e131`](https://github.com/ZPC5560/McKuro/commit/340e131))
- 逆境深塔区域卡片改为稳定两列显示:此前用固定宽度换行,窗口稍窄就会塌成单列 ([`340e131`](https://github.com/ZPC5560/McKuro/commit/340e131))
- 签到页角色列表移到签到奖励之上,并收紧两者间距(此前列表在弹性行被拉伸,把奖励顶到页面底部) ([`340e131`](https://github.com/ZPC5560/McKuro/commit/340e131))
- 终焉矩阵队伍分数改为单行排列,使数值与角色头像垂直居中对齐(此前偏差约 12.5px) ([`340e131`](https://github.com/ZPC5560/McKuro/commit/340e131))

### Fixed

- 修复角色页点击「同步」后仍停留在旧缓存:token 失效时账号会被移除导致缓存键变空,回读报「无缓存」并保留内存旧列表;现按角色 ID 兜底读取 ([`340e131`](https://github.com/ZPC5560/McKuro/commit/340e131))
- 修复角色列表残留已下线的旧条目:同步结果现对角色集合有最终权威,不再永久保留接口已移除的角色(实机出现重复的「漂泊者」) ([`340e131`](https://github.com/ZPC5560/McKuro/commit/340e131))
- 修复声骸副词条装饰条无效词条与有效词条同色:防御/生命 等低价值词条此前与攻击/伤害加成 同色,现统一为灰色 ([`340e131`](https://github.com/ZPC5560/McKuro/commit/340e131))
- 修复终焉矩阵往期历史不显示:历史查询所用的角色 ID 从未被赋值,导致右栏始终停在「当前版本等待开放中」;现补齐并在本期无成绩时默认展开最近一期 ([`340e131`](https://github.com/ZPC5560/McKuro/commit/340e131))
- 修复官网首屏模型发灰与贴图错乱(贴图翻转、透明像素被清零、PBR 光照三重问题),并把模型转向左侧面向正文 ([`f080367`](https://github.com/ZPC5560/McKuro/commit/f080367)) ([`f92aff7`](https://github.com/ZPC5560/McKuro/commit/f92aff7))

## [1.3.0] - 2026-10-01

### Changed

- 将 Live2D 显示参数移到预览区右侧,并修复亮色主题下数值框与白色卡片同色而几乎不可见 ([`a70b2d6`](https://github.com/ZPC5560/McKuro/commit/a70b2d6))
- 把通知判定收敛为「总开关 × 五类分类开关」的唯一入口,避免某条链路绕过总开关 ([`a70b2d6`](https://github.com/ZPC5560/McKuro/commit/a70b2d6))
- 让抽卡图鉴图标按目录缓存,减少重复拉取 ([`b55790c`](https://github.com/ZPC5560/McKuro/commit/b55790c))

### Added

- 新增资源等级分级下载与切换:按已安装资源计算差异包,切换画质只下载目标等级缺失的部分(实测 HD/SD/UHD 等级包互不相交,common 已装则跳过) ([`faf8d43`](https://github.com/ZPC5560/McKuro/commit/faf8d43))
- 新增设置页二级导航,按分类拆分子标签 ([`a70b2d6`](https://github.com/ZPC5560/McKuro/commit/a70b2d6))
- 新增桌面快捷方式创建 (`WScript.Shell` 生成 `.lnk`) ([`770700d`](https://github.com/ZPC5560/McKuro/commit/770700d))
- 新增游戏菜单中的「检查游戏更新」入口 ([`770700d`](https://github.com/ZPC5560/McKuro/commit/770700d))

### Removed

- 移除主页副标题、快捷操作按钮与「已更新」状态小字 ([`770700d`](https://github.com/ZPC5560/McKuro/commit/770700d))

### Fixed

- 修复游戏在缺少资源等级启动参数时无法启动:现按已安装资源推导并默认注入 `-krqlv`,不再需要手动配置启动参数 ([`faf8d43`](https://github.com/ZPC5560/McKuro/commit/faf8d43))
- 修复安装/修复阶段误显示「暂停下载」按钮:该阶段暂停无效,且残留暂停态会让后续真实下载静默阻塞;改为仅下载阶段可暂停 ([`5767ff5`](https://github.com/ZPC5560/McKuro/commit/5767ff5))
- 修复海墟赛季翻新后仍展示上期成绩:接口在新赛季仍返回上一期数据且 9/10/11 关不清零,页面会把上赛季满档成绩当作本期;现只保留跨赛季延续的第 7、8 关并按实际关卡重算总分 ([`d4efc2e`](https://github.com/ZPC5560/McKuro/commit/d4efc2e))
- 修复终焉矩阵已结束的一期仍挂在「挑战模式」下,同时出现在本期与往期历史两处 ([`d4efc2e`](https://github.com/ZPC5560/McKuro/commit/d4efc2e))
- 修复深塔卡片换行后上下贴死 (`WrapPanel.LineSpacing` 默认 0) ([`d4efc2e`](https://github.com/ZPC5560/McKuro/commit/d4efc2e))
- 修复角色列表同步后未落盘,重开页面退回旧角色数量:现同步收尾整体合并写回,且角色集合以最新列表为准、旧缓存仅用于补详情 ([`16e733c`](https://github.com/ZPC5560/McKuro/commit/16e733c))
- 修复武器活动池显示无意义的「不歪率」:该池必中 UP、歪率恒为 0,现仅 50/50 池展示 ([`b55790c`](https://github.com/ZPC5560/McKuro/commit/b55790c))

## [1.2.7] - 2026-09-26

### 消息通知（悬浮提醒）

- **五类提醒**：游戏签到未完成、活动临期（≤3 天）、账号登录失效（库街区 / 云鸣潮 / 攻略站）、周本收尾、每日活跃度
- 除设置页外**全局弹出**，8 秒自动消失，支持「前往」对应页与手动关闭；同时最多堆叠 3 张
- 设置页可为**每类提醒独立开关**
- **按天去重并持久化**到 `notifications.json`：同一提醒当天只弹一次，重启不重复打扰
- 启动后 **15 秒首轮检查**；签到类提醒会先等自动签到跑完再判定，避免把「正在签到」误报成「未签到」

### 深塔 / 海墟

- 终焉矩阵**按轮次展示每队分数**：每队独立积分、进度、角色与增益，并给出**每轮合计**
- **修复评级错误**：矩阵 rank 实为 6 级（C/B/A/S/SS/SSS），此前 rank≥4 落到映射表外被显示成 `C`，现正确显示（如 44065 分显示 `SSS`）
- **修复数据不刷新**：页面此前只在启动时拉取一次，进入/重进都不再请求；现补 `OnNavigatedTo` 重拉，并带 60 秒最小间隔去重
- **区分「本期已结束」**：账号未打新一期时接口会返回上一期数据（`seasonEndTime` 为负），此前倒计时静默消失、只剩旧分，现明确提示「本期已结束」
- 修复每队强化图标缺失：部分 buff 图标是**纯白剪影**（RGB 255 + alpha），浅色底上不可见，现加深色底衬
- 挑战模式分数与评级**上下对齐**（固定列宽），标题 logo 换为靶心箭

### 活动甘特图

- **新增时间轴均匀日期刻度**：此前起止日期标签在居中视图下都落在视口外，刻度区一片空白；现按约 8 个均匀分布的 `MM-dd` 刻度渲染，任意滚动位置都有日期参照
- **时间轴整体缩短 66%**（4200px → 1428px）：原实现为让「今天」居中而按左侧历史镜像补白，近一半是空白未来；改为活动范围 + 14 天前瞻，密度 56 → 28 px/天
- 修复「今天」芯片与红色今日线未对齐（原半宽写死 17px，实际渲染宽 56px，偏移 11px）
- 修复打开页面偶发停在最左侧（`Extent` 快照钳位 + 同步居中导致），改用 VM 权威时间轴宽并在布局提交后居中

### Fixed

- **修复通知弹出时程序崩溃/卡死**：通知卡与 Toast 的 `ExperimentalAcrylicBorder` + `DynamicResource Material` 在加入可视树时会触发 Avalonia 12.1.2 内部 `NullReferenceException`（未处理 → 进程终止）。改用等效不透明面色（原 `TintOpacity` 0.88/0.9，观感几乎不变）
- 抽卡分析五星 UP/歪与保底规则判定改为 **tint 淡底胶囊**，判定色不再喧宾夺主

### 其它

- Avalonia 12.1.1 → **12.1.2**
- 全量 **483** 项单元测试通过（新增甘特图布局、时间轴窗口、矩阵队伍分组与评级、提醒台账与时间窗等测试）
- Windows AOT 实测：通知连续弹出进程稳定，UI 事件循环最大间隔 338ms、通知真正上屏 62ms

## [1.2.6] - 2026-09-25

### 应用自更新全面改造

- **双通道检查**：GitHub API 优先，匿名配额耗尽或部分网络不可达时自动回退 HTML 通道；结果缓存 5 分钟，手动检查强制刷新
- **下载可靠性**：断点续传（`.part` + HTTP Range）、60 秒无数据自动断开重试（最多 4 次）、系统代理自动注入
- **sha256 完整性校验**：CI 为 zip / exe / tar.gz 生成 `*.sha256` 摘要资产，客户端下载后比对，不符自动重下；发布方未提供摘要时不阻断更新（UI 如实标注校验状态）
- **GitHub IP 域前置**（默认关）：开启后**检查与下载**均绕过系统 DNS 直连 GitHub IP，应对 DNS 污染；修复了此前仅下载通道生效、检查通道不生效的问题
- **下载加速模板**：支持 `{downloadUrl}` 占位的第三方加速地址（仅改写下载 URL，无效配置自动忽略）
- 移除镜像源通道，仅保留 GitHub 官方
- 全量 441 项单元测试通过；macOS / Windows 平台资产选取规则不变（平铺 zip 优先）

## [1.2.5] - 2026-09-19

### 新增 / 优化

- **游戏更新「边下载边更新」流式安装**：全量更新 / 修复不再先把文件下进临时暂存目录，而是下载完成即直接落位游戏目录，替换前自动备份旧文件到 `.McKuro_backup`；省一份磁盘占用、文件更早就位，更新/修复更省空间
- **更新校验并行化**：文件级 MD5 对账与安装由单线程改为最多 8 路并行（SDD / 机械盘大文件校验显著提速）；下载后的全量复检降级为抽样核对（关键文件 + 随机补足），去掉冗余的全盘重读
- **兑换码卡片一键复制**：点击卡片「复制」按钮直接复制该卡片对应的兑换码（原需先选中卡片）；复制成功/失败均显示悬浮提示
- **复制成功悬浮通知**：复制成功后主界面中间靠上显示「复制成功」悬浮提示，3 秒后自动关闭（失败显示「复制失败，请重试」），修复复制可能静默失败的问题

### 说明

- 官方差分补丁（krdiff/krpdiff）仍按「先齐后打」安装，以保证补丁输入一致性
- 以上更新与复制优化为 UI/本地行为，不影响任何接口协议

## [1.2.4] - 2026-09-13

### 新增

- **首页 Live2D 模型**：模型叠加在首页右下角（壁纸上方、内容卡片下层），纯展示不挡任何交互；支持 Cubism 3+ 的 `.model3.json` 格式（当前仅 Windows x64）
- **设置页 Live2D 配置中心**：导入模型文件夹（递归扫描，下拉切换即时生效）、实时预览（可拖动/滚轮缩放，参数写回滑条）、显示参数滑条 + 精确输入全部即时保存并同步到首页、「模型视线跟随鼠标」开关
- **零配置使用**：把模型文件夹（和 `Live2DCubismCore.dll`）放进**程序目录下的 `live2d\`** 即自动生效（便携优先）；程序目录无写权限（如装进 Program Files）时自动回退到用户数据目录；未手动选择模型时自动发现默认模型（Hiyori 优先）
- Cubism Core 探测顺序：程序目录根 → 程序目录 `live2d\` → 用户数据 `live2d\`；设置页提供「打开模型目录」「获取 Cubism SDK」指引

### Fixed

- 修复模型加载后缩放/位置等参数被重置吞掉的问题（渲染库加载时序缺陷，已随内置源码修复）
- 修复设置页预览模型加载失败（模型放在 live2d 目录子文件夹时找不到配置文件）
- Live2D 渲染库 Sparkle.Live2DView 0.1.1 的 NuGet 包与 Avalonia 12 二进制不兼容（启用即崩溃），已改为内置源码按 Avalonia 12 重新编译

### 说明

- Live2D Cubism Core（`Live2DCubismCore.dll`）有独立许可，不随安装包分发：请从 [Live2D 官网](https://www.live2d.com/sdk/download/native/) 下载 Cubism SDK for Native 取得，放入「打开模型目录」引导的目录即可
- 设置页 Live2D 区块在 macOS/Linux 显示平台指引（渲染库当前仅支持 Windows x64）

## [1.2.3] - 2026-09-12

### Added

- 全量中英文本地化：全部界面支持中英切换（设置 → 界面语言，重启后生效）
- 资讯页 / 兑换码适配英文源内容

### Fixed

- 修复启动页视频出现红黑色块 / 加载失败的问题（播放会话跨会话竞态）

## [1.2.2] - 2026-09-06

维护性修复版本。

## [1.2.1] - 2026-09-06

维护性修复版本。

## [1.2.0] - 2026-09-03

### 应用自更新（零点击）

- 启动 5 秒后静默检查更新：发现新版可自动下载 + 静默安装 + 自动重启（设置页开启「自动安装」；默认弹窗询问：立即更新 / 稍后 / 跳过此版本）
- 优先 zip 绿色包解压替换；exe 安装包静默安装锁定当前目录；手动双击 setup.exe 自动定位既有安装目录

### 启动页视频

- **GPU 渲染**（OpenGL + 硬件解码）：CPU 占用约 96% 单核 → 约 15%，无 CPU 帧拷贝；修复画面垂直翻转
- **自定义动态壁纸**：设置页「视频来源」可切换官方宣传视频 / 本地视频文件 / **Wallpaper Engine 文件夹自动扫描**（工坊 431960 目录或单个壁纸包均可），封面网格预览点选，设置页实时预览；自定义生效时自动隐藏官方版本诗句叠加
- 窗口最小化 / 游戏进行中自动挂起视频，让出 CPU/GPU 资源，回前台自动恢复
- 修复：自定义本地视频路径误走 CDN 预下载管线导致不播放

### 跨平台（首次全平台发布）

- **macOS**：带应用图标的 **McKuro.app**（arm64 包内置 libmpv，视频开箱可用）+ 平铺 zip 两种形态；修复单实例守卫崩溃（命名 EventWaitHandle 不支持 Unix）
- **Linux**：**.deb / .rpm**（桌面项 + 图标，/opt/McKuro）+ tar.gz；视频需系统 libmpv（Recommends），缺失回退静态封面
- 全平台 NativeAOT 单文件构建

### 其他

- 全仓 0 编译警告（构建 / 测试 / AOT 发布）

## [1.1.0] - 2026-09-01

### Added

- **单实例进程**：重复启动不再多开——第二实例自动唤起并聚焦已有窗口（含最小化到托盘的状态）后自行退出
- **账号页登录统一**：扫码/短信/密码三种登录入口整合，登录状态点，多账号签到
- **应用内极验窗口**：极验滑块验证内嵌应用完成（Windows WebView2 / macOS WKWebView），不再跳外部浏览器；环境预热常驻，弹窗更快
- **液态玻璃导航**：侧栏选中项滑动胶囊动画，逐帧追踪无回弹
- **启动页设置**：启动页背景与版本标语展示

### 性能

- 两轮性能扫描修复：日志栈重写（Release 仅文件日志、按类目常驻写入，不再每行开关文件）、抽卡分析时间解析去重（万级记录解析量减半）、图表渲染缓存（悬停重绘零文本重排、Pen/字形对象复用）、卡池日志解密内存占用降低、正则全面源码化（NativeAOT 生效）
- 设备标识初始化时序修复：不再向当前工作目录误写 device-id.txt，避免设备 ID 分裂引发的风控风险

### Fixed

- 修复代码侧最后一处 SemiBold 字重触发点（抽卡时间轴悬浮提示）——与 1.0.0 启动崩溃同源的 AOT 合成字形隐患，全局已扫净

## [1.0.0] - 2026-08-23

### 特性

- 深塔/海墟/游玩统计/抽卡分析/图鉴资讯/签到/启动器一体
- 免安装绿色版（win-x64，Native AOT）：解压 `McKuro-win-x64-1.0.0.zip` 运行 `McKuro.exe`，首次使用请先在设置里配置游戏目录
- 应用自更新：设置 → 签到与更新 → 应用自更新，Release 资产优先 zip 绿色包（下载后自动解压替换重启），也兼容 exe 安装包（管理员启动）

### Fixed

- 修复 NativeAOT 发布版约 60% 概率启动崩溃（0xC0000005，use-after-free）：字体面无 600 字重时走合成字形路径读字体流崩溃，全部 TextBlock 字重 SemiBold → Bold

## [0.1.0] - 2026-08-21

首个发布版本。基于 .NET 10 + Avalonia 12 + Semi Design 的《鸣潮》桌面启动器（Native AOT）。

- 启动器：版本检查/预下载/差分安装/修复/限速/启动参数/网速曲线
- 动态主题与背景视频封面（libmpv）
- 抽卡分析：双通道同步/保底歪率评分/多账号聚合/五星头像
- 角色数据/签到/云游戏/图鉴/设置自更新

[0.1.0]: https://github.com/ZPC5560/McKuro/releases/tag/v0.1.0
[1.0.0]: https://github.com/ZPC5560/McKuro/releases/tag/v1.0.0
[1.1.0]: https://github.com/ZPC5560/McKuro/releases/tag/v1.1.0
[1.2.0]: https://github.com/ZPC5560/McKuro/releases/tag/v1.2.0
[1.2.1]: https://github.com/ZPC5560/McKuro/releases/tag/v1.2.1
[1.2.2]: https://github.com/ZPC5560/McKuro/releases/tag/v1.2.2
[1.2.3]: https://github.com/ZPC5560/McKuro/releases/tag/v1.2.3
[1.2.4]: https://github.com/ZPC5560/McKuro/releases/tag/v1.2.4
[1.2.5]: https://github.com/ZPC5560/McKuro/releases/tag/v1.2.5
[1.2.6]: https://github.com/ZPC5560/McKuro/releases/tag/v1.2.6
[1.2.7]: https://github.com/ZPC5560/McKuro/releases/tag/v1.2.7
[1.3.0]: https://github.com/ZPC5560/McKuro/releases/tag/v1.3.0
[1.3.1]: https://github.com/ZPC5560/McKuro/releases/tag/v1.3.1
[1.3.2]: https://github.com/ZPC5560/McKuro/releases/tag/v1.3.2
[1.3.3]: https://github.com/ZPC5560/McKuro/releases/tag/v1.3.3
