using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cap7CE.Core.Catalog;

namespace Cap7CE.CLI;

internal sealed record SearchRequest(string? Query, string? Drive, string? Ext, int? Limit, string? Cursor,
    string? Under, int? Batch)
{
    public SearchRequest Normalize()
    {
        var text = Query?.Trim() ?? "";
        if ((Under == null && text.Length == 0) || text.Length > 512 || text.Any(char.IsControl) ||
            text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length > CatalogV2Contract.MaximumQueryTerms)
            throw new ArgumentException("Provide 1-16 terms up to 512 characters, or specify under.");
        if (Limit is < 1 or > 100) throw new ArgumentException("limit must be 1-100.");
        if (Batch is < 1 or > CatalogV2Database.SearchReader.MaximumBatch || Batch != null && (Limit != null || Cursor != null))
            throw new ArgumentException("Use batch 1-10000 without limit or cursor.");
        var drive = Drive?.ToUpperInvariant();
        if (drive is { Length: 1 }) drive += ":";
        if (drive != null && (drive.Length != 2 || !char.IsAsciiLetter(drive[0]) || drive[1] != ':'))
            throw new ArgumentException("Use a drive letter, e.g. E.");
        var under = Under == null ? null : SearchDirectory.Normalize(Under);
        if (under != null && drive != null && drive != under[..2]) throw new ArgumentException("Drive conflicts with under.");
        var ext = Ext?.ToLowerInvariant();
        if (ext != null)
        {
            if (!ext.StartsWith('.')) ext = "." + ext;
            if (ext.Length is < 2 or > 64 || ext.Skip(1).Any(c => !char.IsLetterOrDigit(c) && c is not ('-' or '_' or '+')))
                throw new ArgumentException("Use one extension, e.g. png.");
        }
        return this with { Query = text, Drive = drive ?? under?[..2], Ext = ext, Under = under };
    }

    private string? ScopeKey => Under == null ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Under)));

    public Continuation? Decode()
    {
        if (Cursor == null) return null;
        Continuation? after = null;
        var prefix = Under == null ? "" : "s1.";
        try
        {
            if (Cursor.Length <= 16384 && Cursor.StartsWith(prefix, StringComparison.Ordinal))
                after = JsonSerializer.Deserialize<Continuation>(Convert.FromBase64String(Cursor[prefix.Length..]));
        }
        catch (Exception error) when (error is FormatException or JsonException) { }
        if (after is not { Key: { Name.Length: > 0 and <= 1024, VolumeId.Length: > 0 and <= 64, FileReference.Length: 16 } }
            || after.Query != Query || after.Drive != Drive || after.Ext != Ext || after.Revision < 0
            || after.Scope != ScopeKey || (after.Root == null) != (Under == null)
            || !after.Key.FileReference.All(char.IsAsciiHexDigit))
            throw new ArgumentException("Repeat the same search with its nextCursor.");
        return after;
    }

    public string? Encode(CatalogV2QueryPage page, CatalogResolvedDirectory? root) => page.Next == null ? null :
        (root == null ? "" : "s1.") + Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(
            new Continuation(Query!, Drive, Ext, page.CatalogRevision, page.Next, ScopeKey, root?.Identity.FileReference)));

    internal sealed record Continuation(string Query, string? Drive, string? Ext, long Revision, CatalogQueryCursorKey Key,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Scope,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Root);
}
