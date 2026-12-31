# Cap7CE 本地搜索

从 2.0.9 起，安装目录中的 `app\cli\Cap7CE.CLI.exe` 自带运行环境。安装时不修改 PATH，不注册或启动 MCP。更新和卸载前请退出 Cap7CE，并关闭调用它的 MCP 会话。

开发构建执行 `npm run build` 后，入口位于 `shell\artifacts\cli\Cap7CE.CLI.exe`，需要 .NET 10 x64 运行时。请保留整个目录。

## 命令行

在安装目录打开 PowerShell，使用建库时的 Windows 账户和普通权限。

```powershell
$cli = (Resolve-Path .\app\cli\Cap7CE.CLI.exe).Path
& $cli search "架子灯" --drive E --ext png --limit 20
```

搜索已有索引中的名称、路径和关键词。按空白分隔的各个词都须命中，最多 16 个词、512 个字符。省略盘符时搜索已选且可查询的卷。默认过滤带隐藏属性的条目。指定扩展名时仅返回文件。每页默认 20 项，范围为 1 到 100。

标准输出为一行 UTF-8 JSON。成功退出码为 0，参数错误为 2，索引不可用、版本变化或超时为 3。调用方按 `ok` 和 `code` 判断结果。建议通过进程参数列表传递字符串。

| 字段 | 含义 |
| --- | --- |
| `items` | 每项含 `name`、`path`、`kind`、`sizeBytes`。空数组表示本页无匹配 |
| `volumes` | 范围内已选卷的盘符、索引记录的状态和可查询性 |
| `partial` | 范围内有卷未就绪或正在追赶更新。即使为 false，磁盘内容仍可能已变化 |
| `catalogRevision` | 本页使用的索引修订号 |
| `nextCursor` | 下一页游标。为 null 时已到末页 |

翻页时保留原查询词、盘符和扩展名，将 `nextCursor` 原样传给 `--cursor`。如果返回 `index_changed`，从第一页重新搜索。仅在本地传递游标，其中包含查询词和索引定位信息。

`index_unavailable` 表示无法打开或识别索引，`no_queryable_volume` 表示指定范围当前没有可查询的卷。可在 Cap7CE 设置中查看索引状态。对耗时查询，约 15 秒后请求取消，收到 `timeout` 后可缩小范围。

## MCP

在支持本地 stdio 的可信客户端中，将 command 换成上述可执行文件的绝对路径。下面的外层配置格式仅作示例。

```json
{
  "mcpServers": {
    "cap7ce": {
      "command": "C:\\Program Files\\Cap7CE\\app\\cli\\Cap7CE.CLI.exe",
      "args": ["mcp"]
    }
  }
}
```

客户端通过标准输入输出启动和管理进程。唯一工具为 `cap7ce_search`，调用参数示例如下。

```json
{"query":"架子灯","drive":"E","ext":"png","limit":20}
```

工具返回的文本为与 CLI 相同的 JSON。下一页用 `cursor` 参数。单个服务进程同时处理一次查询，收到 `busy` 后等上一次完成再试。

## 范围与验证

- 无需打开主窗口。查询不会自行建库、刷新、修复索引、写入关键词、读取匹配文件内容或执行文件。没有网络监听端口。
- 客户端可以查询当前账户索引内的文件名和路径。盘符参数只用于筛选。客户端可能将返回内容发送给模型，请自行判断这些信息是否适合共享。文件名和路径只作为数据处理。
- 默认使用产品宿主的当前用户索引路径。在 `search` 或 `mcp` 前加 `--catalog <本地绝对路径>` 可指定可信测试库。路径无效时直接失败。工具参数不能切换索引。
- `npm run test:cli` 在独立临时目录生成测试数据，通过子进程和 MCP SDK 客户端验证命令行与 stdio。测试不需要正式索引、Reader 服务或主窗口。
