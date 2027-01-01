# 手机同步与可选 MCP

安装 [McKuro 1.4.0.1 和 Android 随行端](https://github.com/ZPC5560/McKuro/releases/tag/v1.4.0.1) 后，在桌面端打开需要同步的角色、每日或挑战页面。手机与电脑接入同一可信局域网，在手机「连接」页发现电脑并输入桌面显示的六位配对码。仅同步快照无需在手机端登录库街区。随行端另有可选的[授权电脑登录](README.md#授权电脑登录库街区)功能，使用独立的临时 HTTPS 端口，与下列配对及 MCP 接口分开。

## 两个独立开关

在桌面「设置 → 手机与 Agent」分别控制两项服务。

| 局域网同步 | MCP | 行为 |
|---|---|---|
| 关 | 关 | 不监听网络端口，默认状态 |
| 开 | 关 | 手机发现、配对、只读快照；`/mcp` 不可用 |
| 关 | 开 | MCP 仅监听 `127.0.0.1:24680` |
| 开 | 开 | 两者可通过可信局域网访问，各自校验授权 |

手机使用六位、五分钟有效的单次配对码，Agent 使用独立令牌。两种令牌不能互用，即使两项服务同时开启也各自验证。“撤销授权”使此前发放的令牌立即失效。桌面设置保存开关，下次启动按已保存选择运行。

## 协议

- UDP 24681：发送 UTF-8 `MCKURO_DISCOVER_V1`，接收 `{protocolVersion,deviceId,deviceName,port}`。发现广播不含凭据。
- TCP 24680：`POST /api/v1/pair` 请求 `{code,deviceName}`，成功返回 `{token,deviceId,deviceName}`。
- `GET /api/v1/snapshot` 和 `/api/v1/capabilities`：携带 `Authorization: Bearer <token>`。
- `/mcp`：官方 C# SDK 的 Streamable HTTP 协议，需要 MCP 开关开启以及 Agent token。

MCP 提供 `list_capabilities`、`read_snapshot(gameId?, accountKey?)` 与 `cultivation_advisor` prompt。没有游戏操作或账号登录工具。

## 数据边界

鸣潮已有 SQLite 记录可以导出角色、武器、声骸、技能、抽卡、游玩和已保存矩阵记录。打开桌面「挑战探索」会同步已读取的逆境深塔和冥歌海墟记录。每日、战双机体及详情、战双周期挑战在桌面成功读取相关页面后持久捕获。没有访问过的详情可能缺失；角色详情可跨多个采集时间合并，区块 reason 会说明。

战双优先匹配官方启动器中同区服、同角色的数据。每日活跃显示奖励进度，超出上限时另列实际获得值。囚笼和战区的黑卡奖励进度与关卡分数分开记录，后者仍需要有效的库街区登录。

快照按游戏、账号及战双服务器隔离。每部分都有 `status/source/capturedAt/reason/data`；没有采集的数据明确为 unavailable/null，真实零值仍为零。`generatedAt` 只说明快照生成时间。服务不主动联网刷新游戏状态，不输出库街区 token、设备登录码、API Key 或本机路径。

配对手机可查看这台电脑同步的全部账号。同一游戏有多条记录时，先核对区服和 UID，再选择账号。切号、同步、修改设置会清空对话，随行端仅在授权后按工具请求向模型提供所选角色养成与挑战数据。原始快照留在本地，个性化分析期间暂停联网搜索。升级旧测试版后请重新同步一次，离线缓存与当前配对电脑绑定。

MCP 匹配多个账号时只列候选身份，需指定 `accountKey` 才返回所选账号的明细。获得 Agent 令牌的客户端可以分别查询各账号，因此请只授权可信客户端。

## 安装 Skill

将 [`skills/mckuro-advisor`](../skills/mckuro-advisor) 复制到 Agent 的 skills 目录；Codex 可放入 `~/.codex/skills/mckuro-advisor`。Skill 内有 MCP 连接示例与数据分析指引，不含凭据，也不会自动开启 MCP。使用时说“使用 $mckuro-advisor 分析我的养成优先级”。

## 验证与限制

仓库包含 HTTP、UDP 和 MCP 协议测试、账号隔离和缺失数据测试，以及移动端工具调用与 UI 行为测试。模拟数据仅用于测试。

局域网使用 HTTP 传输，请仅在可信网络上配对。设备发现失败时，可手动填写桌面显示的 IPv4 地址和端口。检查防火墙是否允许专用网络上的 TCP 24680 和 UDP 24681，并确认 Wi-Fi 未开启设备隔离。模型和搜索需要另行配置，详见[手机端使用说明](README.md)。
