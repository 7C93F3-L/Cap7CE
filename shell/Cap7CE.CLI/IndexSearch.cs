using System.Text.Json;
using System.Text.Encodings.Web;
using Cap7CE.Core.Catalog;

namespace Cap7CE.CLI;

internal sealed record SearchRequest(string Query, string? Drive = null, string? Ext = null, int Limit = 20, string? Cursor = null);
internal sealed record SearchReply(int ExitCode, object Value)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public string Encode() => JsonSerializer.Serialize(Value, Json);
    public static SearchReply Error(string code, string message, int exit = 3) => new(exit, new { ok = false, code, message });
    public static SearchReply Invalid(string message) => Error("invalid_request", message, 2);
}

internal sealed class IndexSearch(string path)
{
    private sealed record Continuation(string Query, string? Drive, string? Ext, long Revision, CatalogQueryCursorKey Key);
    private static bool Queryable(CatalogV2VolumeSnapshot v) =>
        v.State is CatalogV2VolumeState.Ready or CatalogV2VolumeState.CatchingUp;

    public async Task<SearchReply> RunAsync(SearchRequest request, CancellationToken cancellation)
    {
        var text = request.Query?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 512 || text.Any(char.IsControl) ||
            text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length > CatalogV2Contract.MaximumQueryTerms)
            return SearchReply.Invalid("Provide 1-16 search terms, up to 512 characters.");
        if (request.Limit is < 1 or > 100) return SearchReply.Invalid("limit must be 1-100.");
        var drive = request.Drive?.ToUpperInvariant();
        if (drive is { Length: 1 }) drive += ":";
        if (drive != null && (drive.Length != 2 || !char.IsAsciiLetter(drive[0]) || drive[1] != ':'))
            return SearchReply.Invalid("Use a drive letter, e.g. E.");
        var ext = request.Ext?.ToLowerInvariant();
        if (ext != null)
        {
            if (!ext.StartsWith('.')) ext = "." + ext;
            if (ext.Length is < 2 or > 64 || ext.Skip(1).Any(c => !char.IsLetterOrDigit(c) && c is not ('-' or '_' or '+')))
                return SearchReply.Invalid("Use one extension, e.g. png.");
        }

        Continuation? after = null;
        if (request.Cursor != null)
        {
            try
            {
                if (request.Cursor.Length <= 16384)
                    after = JsonSerializer.Deserialize<Continuation>(Convert.FromBase64String(request.Cursor));
            }
            catch (Exception error) when (error is FormatException or JsonException) { }
            if (after is not { Key: { Name.Length: > 0 and <= 1024, VolumeId.Length: > 0 and <= 64, FileReference.Length: 16 } }
                || after.Query != text || after.Drive != drive || after.Ext != ext || after.Revision < 0
                || !after.Key.FileReference.All(char.IsAsciiHexDigit))
                return SearchReply.Invalid("Repeat the same search with its nextCursor.");
        }

        if (!File.Exists(path)) return SearchReply.Error("index_unavailable", "No accessible index. Check indexing in Cap7CE.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        try
        {
            var reader = new CatalogV2Database.SearchReader(path);
            await reader.ValidateAsync(token);
            var revision = after?.Revision ?? await reader.ReadRevisionAsync(token);
            var selected = (await reader.ReadVolumesAsync(token)).Where(v => v.Selected &&
                (drive == null || v.DisplayName.Equals(drive, StringComparison.OrdinalIgnoreCase))).ToArray();
            var volumes = selected.Select(v => new { drive = v.DisplayName, state = JsonNamingPolicy.CamelCase.ConvertName(v.State.ToString()), queryable = Queryable(v) }).ToArray();
            var roots = selected.Where(Queryable).ToDictionary(v => v.VolumeId, v => v.DisplayName.TrimEnd('\\') + "\\");
            if (roots.Count == 0)
                return new(3, new { ok = false, code = "no_queryable_volume", message = "Check the selected drives and index state in Cap7CE.", volumes });
            if (after != null && !roots.ContainsKey(after.Key.VolumeId))
                return SearchReply.Error("index_changed", "Start again without a cursor.");
            var page = await reader.QueryAsync(new(text, roots.Keys.ToArray(), CatalogQueryScope.AllVolumes(), ext,
                ext == null ? CatalogEntryType.Any : CatalogEntryType.File, request.Limit, after?.Key,
                TextTarget: CatalogQueryTextTarget.NamePathOrKeywords, ExpectedRevision: new(revision), ExcludeHidden: true), token);
            var items = page.Items.Select(item => new
            {
                item.Name, path = roots[item.Identity.VolumeId] + item.RelativePath.TrimStart('\\', '/'),
                kind = item.IsDirectory ? "directory" : "file", item.SizeBytes
            }).ToArray();
            var nextCursor = page.Next == null ? null :
                Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new Continuation(text, drive, ext, revision, page.Next)));
            return new(0, new { ok = true, source = "index", catalogRevision = revision, volumes,
                partial = selected.Any(v => v.State != CatalogV2VolumeState.Ready), items, nextCursor });
        }
        catch (CatalogConcurrencyException) { return SearchReply.Error("index_changed", "Start again without a cursor."); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { return SearchReply.Error("timeout", "Narrow the search or retry later."); }
        catch (ArgumentException) { return SearchReply.Invalid("Invalid query or cursor."); }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        { return SearchReply.Error("index_unavailable", "Cannot read this index. Check its version and status in Cap7CE."); }
    }
}
