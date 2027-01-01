# McKuro 随行

Flutter / Material Design 3 Android 客户端。手机不需要库街区登录，从配对的 McKuro 桌面读取账号快照；离线可查看最近一次同步数据。桌面服务与 MCP 均默认关闭、分别控制。

## 使用

1. 运行带 Companion 功能的桌面版本，在原有页面获取角色、每日与挑战数据。
2. 桌面「设置 → 手机与 Agent」开启局域网同步，生成六位配对码。
3. 手机与电脑在同一可信局域网，在「连接」发现桌面并配对。发现失败可填写桌面显示的 IPv4 地址及端口 24680。配对码有效五分钟、使用一次即失效。防火墙需允许所用桌面程序的私有网络 TCP 24680 与 UDP 24681。访客 Wi-Fi/AP 隔离可能阻止发现和连接。
4. 同步后选游戏、账号，在概览看每日/挑战/抽卡/时长，在角色页看装备详情。同步读取已缓存内容，不会自动刷新库街区。区块采集时间和缺失说明以实际返回为准。
5. 「连接 → 模型服务」填写 OpenAI 兼容 API 根地址（例如 `https://你的服务/v1`）、模型和 API Key；也支持局域网 HTTP 模型地址。需要支持 chat completions 的 function tools。
6. 若要个性化分析，开启“允许发送当前账号数据”。默认关闭；开启后仅在模型请求相关工具时发送所选账号必要数据。API Key、配对 token 存在 Android 加密存储，快照保存在应用私有目录，聊天仅留在本次内存中。
7. 可配置 Brave Search 或 Tavily 密钥，助手会用公开关键词查攻略并附来源。未配置时会报告无法核实最新信息。游戏账号数据、搜索和模型分别有自己的来源与时间，不能混称实时状态。

模型地址若已含 `/chat/completions` 会直接使用，否则追加该路径。模型/搜索服务费用由所选服务决定。局域网同步通过 HTTP 运行，仅面向可信网络。退出配对清除本机快照；在桌面“撤销授权”可使已发出的 token 失效。

## 构建

本次使用 Flutter 3.50.4 / Dart 3.14.4，Android SDK 36 / JDK 17，最低 Android 7.0（API 24）。依赖版本锁在 `pubspec.lock`。

```powershell
flutter pub get
flutter analyze
flutter test
flutter build apk --release
```

Windows 仓库路径含中文时，原生 Dart AOT 工具不能可靠读取编译输入。使用英文临时目录构建脚本，源码保留原位置，完成后 APK 自动复制回 `mobile/build/app/outputs/flutter-apk/`：

```powershell
.\tool\build-apk.ps1
```

脚本仅在 `C:\Temp\McKuroCompanionBuild` 构建副本；可用 `-Stage` 指定其他独立英文目录。

Release 构建要求 `android/key.properties`，该文件、签名密钥和本机 SDK 路径均不提交到仓库：

```properties
storeFile=D:/your-private-keys/mckuro-companion.jks
storePassword=<自己的签名密码>
keyAlias=mckuro
keyPassword=<自己的签名密码>
```

使用 JDK `keytool -genkeypair` 创建并妥善备份自己的签名密钥。同一应用后续覆盖升级需要使用原密钥。仅调试时可用 `flutter build apk --debug`，无需配置发布签名。

## 参考与依赖

- [Flutter](https://github.com/flutter/flutter)、[Material 3 示例](https://github.com/flutter/samples/tree/main/material_3_demo)：应用与组件基础。
- [Legado with MD3](https://github.com/HapeLee/legado-with-MD3)：界面布局、卡片层次与交互风格参考，没有复制阅读器源码或资源。
- [flutter_secure_storage](https://github.com/juliansteenbakker/flutter_secure_storage)：平台加密凭据存储。
- [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk)：桌面 MCP 协议实现。
- [Tavily API](https://docs.tavily.com/documentation/api-reference/endpoint/search)、[Brave Search API](https://api-dashboard.search.brave.com/documentation/services/web-search)：公开攻略检索。

验证范围、桌面连接和 Skill 见[集成说明](companion.md)。
