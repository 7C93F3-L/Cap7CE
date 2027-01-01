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
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
var token = timeout.Token;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
Task<JsonElement> Run(int exit, params string[] arguments) => RunAt(path, exit, arguments);
async Task<JsonElement> RunAt(string catalog, int exit, params string[] arguments) =>
    JsonSerializer.Deserialize<JsonElement>(await RunCommand(exit, ["--catalog", catalog, "search", .. arguments]));
async Task<string> RunCommand(int exit, params string[] arguments)
{
    var start = new ProcessStartInfo(cli)
    {
        UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, CreateNoWindow = true
    };
    foreach (var arg in arguments) start.ArgumentList.Add(arg);
    using var process = Process.Start(start)!;
    var output = await process.StandardOutput.ReadToEndAsync(token);
    await process.WaitForExitAsync(token);
    Check(process.ExitCode == exit, $"Unexpected exit {process.ExitCode}: {output[..Math.Min(output.Length, 200)]}");
    return output.TrimEnd();
}
byte[] Hash() => SHA256.HashData(File.ReadAllBytes(path));
static string? Cursor(JsonElement response) => response.GetProperty("nextCursor").GetString();
static string FirstPath(JsonElement response) => response.GetProperty("items")[0].GetProperty("path").GetString()!;

var version = await RunCommand(0, "--version");
Check(version.Length > 0 && version == FileVersionInfo.GetVersionInfo(cli).ProductVersion, "CLI version must match the binary");
var help = await RunCommand(0, "--help");
Check(help.Contains("--version") && help.Contains("CLI_MCP.md") && help == await RunCommand(0, "search", "--help"), "CLI guide");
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
static bool Error(JsonElement reply, string code) =>
    !reply.GetProperty("ok").GetBoolean() && reply.GetProperty("code").GetString() == code && !reply.TryGetProperty("items", out _);
Check(Error(await Run(3, "灯", "--batch", "20"), "index_not_ready"), "Partial batch");
Check(Error(await Call(new() { ["query"] = "灯", ["batch"] = 10 }, true), "index_not_ready"), "Partial MCP batch");
Check((await RunAt(second.DatabasePath, 0, "png", "--batch", "2")).GetProperty("items").GetArrayLength() == 2, "Hard link batch");
await Run(2, "--batch", "5");
await Run(2, "png", "--batch", "10001");
await Run(2, "png", "--batch", "0");
await Run(2, "png", "--batch", "2", "--limit", "20");
await Run(2, "png", "--batch", "2", "--cursor", Cursor(first)!);
await Run(2, "png", "--under", @"C:\temp\..\other");
await Run(2, "--under", @"\\server\share");
await Run(2, "--under", "relative");
await Run(2, "--under", @"C:\", "--drive", "D");
await Run(2, "--under", @"C:\", "--under", @"C:\");
await Call(new() { ["query"] = "png", ["under"] = null }, true);
await Call(new() { ["query"] = "png", ["batch"] = 7, ["limit"] = 20 }, true);
await Call(new() { ["query"] = "png", ["under"] = @"C:\", ["drive"] = "X" }, true);

var under = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(path)!, "资料")).FullName;
var sibling = Directory.CreateDirectory(under + "备份").FullName;
var sub = Directory.CreateDirectory(Path.Combine(under, "展会")).FullName;
var real = Cap7CE.CLI.SearchDirectory.Capture(under, token);
var volume = real.Identity.VolumeId;
var drive = under[..2];
var folders = new Dictionary<string, CatalogEntryIdentity>();
var nodes = new List<CatalogV2NodeRecord>();
foreach (var leaf in new[] { sub, sibling })
{
    for (var current = new DirectoryInfo(leaf); current != null; current = current.Parent)
    {
        if (folders.ContainsKey(current.FullName)) break;
        folders[current.FullName] = Cap7CE.CLI.SearchDirectory.Capture(current.FullName, token).Identity;
    }
}
foreach (var (folder, id) in folders)
{
    var info = new DirectoryInfo(folder);
    nodes.Add(new(id, info.Parent == null ? id.FileReference : folders[info.Parent.FullName].FileReference,
        info.Parent == null ? "." : info.Name, "", true, 16, true, null, 1, 1));
}
CatalogV2NodeRecord Sample(int i, string folder, string name, int attr = 32) =>
    new(new(volume, (0x70000000 + i).ToString("X16")), folders[folder].FileReference,
        name, Path.GetExtension(name), false, attr, true, 1024, 1, 1);
nodes.Add(Sample(0, sibling, "asset.png"));
nodes.Add(Sample(1, sub, "hidden.png", 34));
nodes.Add(Sample(2, under, "direct.jpg"));
await db.RegisterVolumeAsync(volume, drive, "NTFS", true);
await using (var build = await db.BeginSnapshotBuildAsync(volume, "43", 1, 0, 0, 20_000 + nodes.Count, false))
{
    await build.AppendAsync(nodes);
    await build.AppendAsync(Enumerable.Range(1, 10000).Select(i => Sample(10 + i, sub, $"asset-{i:D5}.png")).ToArray());
    var longName = new string('图', 150);
    await build.AppendAsync(Enumerable.Range(1, 10000).Select(i => Sample(20000 + i, sub, $"{longName}{i:D5}.txt")).ToArray());
    await build.PublishAsync();
}
SqliteConnection.ClearAllPools();
var baseline = Hash();
var scopePage = await Run(0, "展会", "--under", under, "--ext", "png", "--limit", "20");
var scopedToken = Cursor(scopePage)!;
Check(scopedToken.StartsWith("s1.") && FirstPath(scopePage) == Path.Combine(sub, "asset-00001.png"), "Scoped first page");
var scopedNext = await Call(new() { ["query"] = "展会", ["under"] = under, ["ext"] = ".PNG", ["cursor"] = scopedToken });
Check(FirstPath(scopedNext) == Path.Combine(sub, "asset-00021.png"), "MCP scoped continuation");
await Run(2, "展会", "--under", sibling, "--ext", "png", "--cursor", scopedToken);
await Run(2, "展会", "--drive", drive, "--ext", "png", "--cursor", scopedToken);
await Run(2, "架子灯", "--under", under, "--ext", "png", "--cursor", Cursor(first)!);
var all = await Run(0, "--under", under + "\\", "--ext", "png", "--batch", "10000");
var paths = all.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("path").GetString()).ToArray();
Check(Cursor(all) == null && !all.GetProperty("partial").GetBoolean() &&
    paths.SequenceEqual(Enumerable.Range(1, 10000).Select(i => Path.Combine(sub, $"asset-{i:D5}.png"))), "Complete 10k batch");
Check(Error(await Run(3, "--under", under, "--ext", "png", "--batch", "9999"), "batch_limit_exceeded"), "Count limit");
Check(Error(await Run(3, "--under", under, "--ext", "txt", "--batch", "10000"), "response_too_large"), "Encoded byte limit");
Check(Error(await Call(new() { ["under"] = under, ["batch"] = 5000 }, true), "batch_limit_exceeded"), "MCP batch overflow");
var jpg = await Call(new() { ["under"] = under, ["batch"] = 1, ["ext"] = "jpg" });
Check(FirstPath(jpg) == Path.Combine(under, "direct.jpg") && Cursor(jpg) == null, "MCP query-free batch");
Check(FirstPath(await Run(0, "--under", sibling, "--limit", "1")) == Path.Combine(sibling, "asset.png"), "No query page");
Check((await Run(0, "--under", under, "--ext", "pdf", "--batch", "1")).GetProperty("items").GetArrayLength() == 0, "Empty batch");
Check(Error(await Run(3, "--under", Directory.CreateDirectory(under + "-new").FullName), "scope_unavailable"), "Unindexed");
Check(FirstPath(await Run(0, "direct.jpg", "--under", drive + "\\", "--batch", "1")) ==
    Path.Combine(under, "direct.jpg"), "Drive root");
Check(Error(await Run(3, "--under", path), "scope_unavailable"), "File as directory");
Check(Hash().SequenceEqual(baseline), "Batch mutated database");
try
{
    await db.QueryAsync(new("", [volume], CatalogQueryScope.AllVolumes(), null, CatalogEntryType.Any, 201, null));
    throw new InvalidOperationException("Regular Catalog page limit was widened");
}
catch (ArgumentException) { }
await db.RegisterVolumeAsync("noise", "Z:", "NTFS", false);
Check(Error(await Run(3, "展会", "--under", under, "--ext", "png", "--cursor", scopedToken), "index_changed"), "Unrelated revision");
var load = Call(new() { ["under"] = under, ["ext"] = "png", ["batch"] = 10000 });
var changes = 0;
while (!load.IsCompleted && changes < 25)
{
    var changed = Sample(2, under, $"direct-{changes}.jpg");
    await db.ApplyMaintenanceBatchAsync(new(volume, "43", 1 + changes, await db.ReadRevisionAsync(),
        2 + changes, 0, 0, [changed]), token);
    changes++;
    await Task.Delay(5, token);
}
var concurrentBatch = await load;
Check(changes > 0 && concurrentBatch.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("path").GetString())
    .SequenceEqual(paths), "Complete MCP batch during unrelated index writes");
Directory.Move(under, under + "-old");
Check(Error(await Run(3, "--under", under), "scope_unavailable"), "Missing root");
Directory.CreateDirectory(under);
Check(Error(await Call(new() { ["under"] = under, ["query"] = "展会", ["ext"] = "png", ["cursor"] = scopedToken }, true),
    "scope_changed"), "Replaced directory");
Check(Error(await Run(3, "--under", under, "--batch", "1"), "scope_unavailable"), "Reused stale indexed path");
Console.WriteLine("Cap7CE CLI and MCP passed: scoped searches, complete 10000-item batch, size limits, replacement and isolated indexes, keywords, hard links, paging, validation, file release and concurrent writer.");
