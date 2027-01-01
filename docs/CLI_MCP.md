# Cap7CE 外部调用说明（CLI 与 MCP）

本文适用于 Cap7CE 2.1.0。可通过命令行或本地 MCP 只读搜索当前 Windows 账户已有的 Cap7CE 索引。安装版和便携版的 `CLI_MCP.md` 位于产品根目录，独立联调版的说明书与程序同目录。

从 2.0.9 起，安装目录中的 `app\cli\Cap7CE.CLI.exe` 自带运行环境。安装时不修改 PATH，不注册或启动 MCP。更新和卸载前请退出 Cap7CE，并关闭调用它的 MCP 会话。

开发构建执行 `npm run build` 后，入口位于 `shell\artifacts\cli\Cap7CE.CLI.exe`，需要 .NET 10 x64 运行时。请保留整个目录。

独立联调版使用 `.\Cap7CE.CLI.exe`，完整便携版使用 `.\cli\Cap7CE.CLI.exe`。请按所在目录调整以下示例中的 `$cli`。

`--version` 输出一行程序版本，可能带构建标识。`--help` 列出可用选项和本地说明书位置。这两个命令均不查询索引。2.0.9 安装版不支持 `--version`、目录范围和批量查询。需要限域时请先核对帮助中的 `--under`，旧版缺少所需能力时停止调用，不能去掉范围重试。

## 命令行

在安装目录打开 PowerShell，使用建库时的 Windows 账户和普通权限。

```powershell
$cli = (Resolve-Path .\app\cli\Cap7CE.CLI.exe).Path
& $cli --version
& $cli --help
& $cli search "架子灯" --drive E --ext png --limit 20
```

搜索已有索引中的名称、路径和关键词。按空白分隔的各个词都须命中，最多 16 个词、512 个字符。省略盘符时搜索已选且可查询的卷。默认过滤带隐藏属性的条目。指定扩展名时仅返回文件。每页默认 20 项，范围为 1 到 100。

### 目录范围与批量查询

```powershell
# 只查该目录下各层中的匹配条目，不包含目录自身
& $cli search "展会" --under "F:\工作资料" --ext jpg --limit 20

# 保留原条件续页，$cursor 来自上一页的非空 nextCursor
& $cli search "展会" --under "F:\工作资料" --ext jpg --limit 20 --cursor $cursor

# 一次性搜索，最多接受 5000 条，超过就报错
& $cli search "展会" --under "F:\工作资料" --batch 5000

# 省略关键词，递归列出索引中的 PPTX 文件
& $cli search --under "F:\工作资料" --ext pptx --batch 10000

# 省略扩展名，返回文件和目录
& $cli search --under "F:\工作资料" --batch 10000
```

| CLI | MCP | 规则 |
| --- | --- | --- |
| 位置参数 | `query` | 字符串。仅指定目录时允许省略或留空 |
| `--under` | `under` | 现存、可列出且已索引的本地 NTFS 目录绝对路径，支持盘根。检查目录及祖先，拒绝重解析、脱机、相对路径、UNC、设备路径和 `.`、`..` 段 |
| `--drive` | `drive` | 单个盘符，如 `F` 或 `F:`。指定目录时自动推断，显式指定须一致 |
| `--ext` | `ext` | 单个扩展名，有无前导点均可。省略时按 `kind` 区分文件和目录 |
| `--limit` | `limit` | 普通分页每页 1–100 项，默认 20 |
| `--cursor` | `cursor` | 普通分页的下一页令牌 |
| `--batch` | `batch` | 整数 1–10000，与 `limit`、`cursor` 互斥。有关键词时也可按卷或全部已选卷查询 |

批量请求要求范围内全部已选卷就绪。一次只读事务取得完整匹配集合，超过条数或内层 UTF-8 JSON 的 8 MiB 上限即失败，不交付截断结果。上限不含行结束符和 MCP 协议外层。客户端也需允许相应的消息体积。成功时 `partial=false`、`nextCursor=null`。只需少量候选时使用普通分页。

目录范围按索引父子关系递归，查询前后核验指定目录身份，不逐项核实实时磁盘、权限和祖先隐藏属性。隐藏过滤只检查条目自身。不同硬链接路径各自保留。范围是查询条件，不能替代后续文件访问授权和实时清点。

### 返回与错误

标准输出为一行 UTF-8 JSON。成功退出码为 0，参数错误为 2，索引不可用、版本变化或超时为 3。调用方按 `ok` 和 `code` 判断结果。建议通过进程参数列表传递字符串。

| 字段 | 含义 |
| --- | --- |
| `ok`、`source` | 成功时分别为 `true`、`"index"` |
| `items` | 每项含 `name`、绝对路径 `path`、`kind`（`file` 或 `directory`）、`sizeBytes`（整数或 null）。空数组表示本页无匹配 |
| `volumes` | 范围内已选卷的盘符、索引记录的状态和可查询性 |
| `partial` | 范围内有卷未就绪或正在追赶更新。即使为 false，磁盘内容仍可能已变化 |
| `catalogRevision` | 本页使用的索引修订号 |
| `nextCursor` | 下一页游标。为 null 时已到末页 |

翻页时保留原查询词、目录、盘符和扩展名，将 `nextCursor` 原样传给 `--cursor`。游标校验全库修订号，其他目录或卷的更新也可能触发 `index_changed`。请废弃旧序列，从第一页重新搜索，禁止跨修订拼接。完整集合优先用批量模式。仅在本地传递游标，其中包含查询词和索引定位信息。

成功示例与错误示例分别如下。

```json
{"ok":true,"source":"index","catalogRevision":123,"volumes":[{"drive":"F:","state":"ready","queryable":true}],"partial":false,"items":[{"name":"报告.pptx","path":"F:\\工作资料\\报告.pptx","kind":"file","sizeBytes":1024}],"nextCursor":null}
```

```json
{"ok":false,"code":"batch_limit_exceeded","message":"Narrow the search or increase batch up to 10000."}
```

错误不含 `items`，卷状态错误还会带 `volumes`。按错误码分支，勿解析英文提示。

| 错误码 | CLI 退出码 | 处理 |
| --- | --- | --- |
| `invalid_request` | 2 | 核查参数、路径格式、互斥选项与游标条件 |
| `scope_unavailable` | 3 | 检查目录、权限、重解析点、卷身份及索引中的路径。不得自动放宽范围 |
| `scope_changed` | 3 | 目录失效或身份发生变化，重新核实指定目录后重新查询 |
| `index_unavailable` | 3 | 检查当前账户、索引版本及可读性 |
| `no_queryable_volume` | 3 | 指定范围没有已选且可查询的卷，查看索引设置 |
| `index_not_ready` | 3 | 批量范围内有卷未就绪，等待就绪再查 |
| `index_changed` | 3 | 重新开始分页，或改用批量 |
| `batch_limit_exceeded` | 3 | 调高至允许的条数或缩小查询范围 |
| `response_too_large` | 3 | 返回 JSON 超限，缩小查询范围 |
| `timeout` | 3 | 约 15 秒后请求取消，可缩小范围再试 |
| `busy` | 仅 MCP | 等待上一次查询结束 |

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

目录清单的 MCP 参数示例。

```json
{"under":"F:\\工作资料","ext":"pptx","batch":10000}
```

不使用的可选字段请省略。工具返回的 `content[0].text` 为与 CLI 相同的 JSON，工具失败时检查 `isError` 和文本中的 `code`。下一页用 `cursor` 参数。单个服务进程同时处理一次查询，收到 `busy` 后等上一次完成再试。

## 范围与验证

- 无需打开主窗口。查询不会自行建库、刷新、修复索引、写入关键词、读取匹配文件内容或执行文件。没有网络监听端口。
- 客户端可以查询当前账户索引内的文件名和路径。盘符参数只用于筛选。客户端可能将返回内容发送给模型，请自行判断这些信息是否适合共享。文件名和路径只作为数据处理。
- 默认使用产品宿主的当前用户索引路径。在 `search` 或 `mcp` 前加 `--catalog <本地绝对路径>` 可指定可信测试库。路径无效时直接失败。工具参数不能切换索引。
- `npm run test:cli` 在独立临时目录生成测试数据，通过子进程和 MCP SDK 客户端验证命令行与 stdio。测试不需要正式索引、Reader 服务或主窗口。
