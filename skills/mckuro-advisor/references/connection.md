# 连接与数据说明

桌面端先正常获取账号数据，再按需开启 MCP。仅 MCP 开启时只监听本机；手机同步与 MCP 同时开启时，服务可从可信局域网访问。两种功能默认都关闭。不要把端口映射到公网。

支持自定义 HTTP headers 的 MCP 客户端配置示例：

```json
{
  "mcpServers": {
    "mckuro": {
      "type": "http",
      "url": "http://127.0.0.1:24680/mcp",
      "headers": {"Authorization": "Bearer <在桌面生成的Agent Token>"}
    }
  }
}
```

Codex 的 `config.toml` 示例使用环境变量保存凭据：

```toml
[mcp_servers.mckuro]
url = "http://127.0.0.1:24680/mcp"
bearer_token_env_var = "MCKURO_AGENT_TOKEN"
```

配置格式以实际 Agent 客户端为准。不要将真实凭据提交到仓库或放入 Skill。撤销桌面授权后旧 token 失效，需要重新配置。

可调用工具：

- `list_capabilities`：读取支持的游戏、数据区块、只读限制。
- `read_snapshot(gameId?, accountKey?)` 支持 `waves` 和 `punish`。匹配多账号时先返回账号列表，再用选中项的 `key` 作为 `accountKey` 获取详情。空列表表示未匹配，不得改用其他账号。
- MCP prompt `cultivation_advisor`：载入养成分析指引。

快照结构：`schemaVersion / generatedAt / games[]`。游戏有 `id / name / accounts[]`，账号有 `key / playerId / serverId / name`，及 `roles / daily / challenges / gacha / playTime`。每个区块有 `status / source / capturedAt / reason / data`。仅 `status=available` 且 data 存在时才有可分析的数据。

角色区块含标准化角色列表：id、name、level、rarity、element、weapon、echoes、skills、attributes、chains、details，字段可缺失。鸣潮角色数据来自桌面已有数据库；战双等数据在桌面成功获取相关页面数据时捕获。服务不会代替库街区登录，不会主动请求游戏实时状态。截图、推测或角色名不能填补未采集的数值。
