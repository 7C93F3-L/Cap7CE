using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cap7CE.Core.Catalog;
using Cap7CE.Core.Catalog.DirectoryEntries;
using Cap7CE.Core.Catalog.Keywords;
using Cap7CE.Core.Tests;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using var fixture = new TemporaryCatalogFixture();
var path = fixture.DatabasePath;
var cli = args.Length == 0 ? Path.Combine(AppContext.BaseDirectory, "Cap7CE.CLI.exe") : Path.GetFullPath(args.Single());
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
var token = timeout.Token;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
Task<JsonElement> Run(int exit, params string[] arguments) => RunAt(path, exit, arguments);
async Task<JsonElement> RunAt(string catalog, int exit, params string[] arguments)
{
    var start = new ProcessStartInfo(cli)
    {
        UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, CreateNoWindow = true,
        ArgumentList = { "--catalog", catalog, "search" }
    };
    foreach (var arg in arguments) start.ArgumentList.Add(arg);
    using var process = Process.Start(start)!;
    var output = await process.StandardOutput.ReadToEndAsync(token);
    await process.WaitForExitAsync(token);
    Check(process.ExitCode == exit, $"Unexpected exit {process.ExitCode}: {output}");
    return JsonSerializer.Deserialize<JsonElement>(output);
}
byte[] Hash() => SHA256.HashData(File.ReadAllBytes(path));
static string? Cursor(JsonElement response) => response.GetProperty("nextCursor").GetString();
static string FirstPath(JsonElement response) => response.GetProperty("items")[0].GetProperty("path").GetString()!;

await Run(3, "灯");
Check(!File.Exists(path), "Missing database was created");
await Run(2, "灯", "--limit", "101");
await Run(2, "灯", "--drive", "C:\\");
await Run(2, "灯", "--cursor", "invalid");
await Run(2, "灯", "--update", "true");
File.WriteAllText(path, "invalid database");
var invalid = Hash();
await Run(3, "灯");
Check(invalid.SequenceEqual(Hash()), "Invalid database changed");
File.Delete(path);

var db = new CatalogV2Database(path);
await db.InitializeAsync();
await db.RegisterVolumeAsync("v", "E:", "NTFS", true);
await db.BeginBuildAsync("v", "42", 100, 0, 0, 5, false);
await Run(3, "灯");
const string parent = "0000000000000001";
CatalogV2NodeRecord FileNode(int id, string name, int attributes = 32) =>
    new(new("v", id.ToString("x16")), parent, name, Path.GetExtension(name), false, attributes, true, 128, 1, 1);
await db.ApplyBatchAsync(new("v", "42", 100, await db.ReadRevisionAsync(), 100, 0, 0, [
    new(new("v", parent), null, "图片", "", true, 16, true, null, 1, 1),
    FileNode(2, "架子灯1.png"), FileNode(3, "架子灯2.PNG"), FileNode(4, "架子灯3.jpg"), FileNode(5, "架子灯0.png", 34)
]));
await db.CompleteSynchronizationAsync("v");
Check((await new CatalogKeywordStore(path).WriteAsync(new("v", "0000000000000002", "0"), ["测试标签"], null)).Saved,
    "Fixture keyword");
await db.RegisterVolumeAsync("off", "D:", "NTFS", true);
SqliteConnection.ClearAllPools();
var before = Hash();
var first = await Run(0, "架子灯", "--drive", "e", "--ext", "PNG", "--limit", "1");
Check(FirstPath(first) == @"E:\图片\架子灯1.png" && Cursor(first) != null && !first.GetProperty("partial").GetBoolean(), "CLI first page");
Check(FirstPath(await Run(0, "测试标签")) == FirstPath(first), "Keyword search");
var next = await Run(0, "架子灯", "--drive", "E:", "--ext", ".png", "--cursor", Cursor(first)!);
Check(FirstPath(next) == @"E:\图片\架子灯2.PNG" && Cursor(next) == null, "CLI next page");
await Run(2, "other", "--drive", "E", "--ext", "png", "--cursor", Cursor(first)!);
await Run(3, "灯", "--drive", "D");
Check((await Run(0, "图片")).GetProperty("items").GetArrayLength() == 4, "Directory, path and hidden filtering");
Check((await Run(0, "nothing")).GetProperty("items").GetArrayLength() == 0, "No matches");

await using var client = await McpClient.CreateAsync(new StdioClientTransport(new()
{
    Name = "Cap7CE test", Command = cli, Arguments = ["--catalog", path, "mcp"]
}), cancellationToken: token);
var tool = (await client.ListToolsAsync(cancellationToken: token)).Single();
Check(tool.Name == "cap7ce_search" && tool.ProtocolTool.Annotations?.ReadOnlyHint == true, "Only read-only MCP search");
async Task<JsonElement> Call(Dictionary<string, object?> values, bool error = false)
{
    var result = await client.CallToolAsync(tool.Name, values, cancellationToken: token);
    var text = ((TextContentBlock)result.Content.Single()).Text;
    Check((result.IsError == true) == error, $"MCP result: {text}");
    return JsonSerializer.Deserialize<JsonElement>(text);
}
var input = new Dictionary<string, object?> { ["query"] = "架子灯", ["drive"] = "E", ["ext"] = "png", ["limit"] = 1 };
var mcp = await Call(input);
Check(Cursor(mcp) == Cursor(first) && FirstPath(mcp) == FirstPath(first), "CLI and MCP differ");
input["cursor"] = Cursor(mcp);
Check(FirstPath(await Call(input)) == FirstPath(next), "MCP next page");
await Call(new() { ["query"] = "灯", ["catalog"] = "other.db" }, true);
await Call(new() { ["query"] = "" }, true);
using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) { }
Check(Hash().SequenceEqual(before), "Read-only search changed database");
await db.BeginCatchUpAsync("v", "42", 0, 0);
Check((await Call(input, true)).GetProperty("code").GetString() == "index_changed", "Stale cursor");
await using (var writer = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()))
{
    await writer.OpenAsync(token);
    using var transaction = writer.BeginTransaction(deferred: false);
    var concurrent = await Task.WhenAll(Call(new() { ["query"] = "架子灯" }), Run(0, "架子灯"));
    Check(concurrent.All(r => r.GetProperty("partial").GetBoolean() && r.GetProperty("items").GetArrayLength() == 3),
        "Concurrent CLI and MCP reads during a writer transaction");
    transaction.Rollback();
}
using var second = new TemporaryCatalogFixture();
var entries = new CatalogV2Database(second.DatabasePath);
await entries.InitializeAsync(createEntryCatalog: true);
await entries.RegisterVolumeAsync("v", "X:", "NTFS", true);
await using (var build = await entries.BeginSnapshotBuildAsync("v", "42", 1, 0, 0, 2, false, captureFileEntries: true))
{
    var root = new CatalogV2NodeRecord(new("v", parent), parent, ".", "", true, 16, true, null, 1, 1);
    var file = FileNode(2, "a.png");
    var names = new CatalogFileEntryUpdate(file.Identity, new(1, 1, 128), [new(parent, "a.png"), new(parent, "b.png")]);
    await build.AppendWithEntriesAsync(new([root, file], [names]));
    await build.PublishAsync();
}
var linked = await RunAt(second.DatabasePath, 0, "png", "--limit", "1");
var linkedNext = await RunAt(second.DatabasePath, 0, "png", "--cursor", Cursor(linked)!);
Check(FirstPath(linked) == @"X:\a.png" && FirstPath(linkedNext) == @"X:\b.png" && Cursor(linkedNext) == null,
    "Directory-entry paging preserves distinct hard links");
Console.WriteLine("Cap7CE CLI and MCP passed: isolated indexes, keywords, hard links, paging, validation, file release and concurrent writer.");
