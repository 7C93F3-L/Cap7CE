using System.Text.Json;
using Cap7CE.Core.Catalog;
using Reader = Cap7CE.Core.Catalog.CatalogV2Database.SearchReader;

namespace Cap7CE.CLI;

internal sealed class IndexSearch(string path)
{
    public async Task<SearchReply> RunAsync(SearchRequest request, CancellationToken cancellation)
    {
        SearchRequest.Continuation? after;
        try
        {
            request = request.Normalize();
            after = request.Decode();
        }
        catch (ArgumentException error) { return SearchReply.Invalid(error.Message); }
        if (!File.Exists(path)) return SearchReply.Error("index_unavailable", "No accessible index. Check indexing in Cap7CE.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        try
        {
            var reader = new CatalogV2Database.SearchReader(path);
            await reader.ValidateAsync(token);
            var root = request.Under == null ? null : SearchDirectory.Capture(request.Under, token);
            if (root != null && after != null && (after.Root != root.Identity.FileReference || after.Key.VolumeId != root.Identity.VolumeId))
                throw new CatalogScopeException();
            var batch = request.Batch.HasValue;
            var (selected, page) = await reader.SearchAsync(request.Query!, request.Drive, request.Ext, root,
                request.Batch ?? request.Limit ?? 20, batch, after?.Key, after?.Revision, token);
            var volumes = selected.Select(v => new { drive = v.DisplayName,
                state = JsonNamingPolicy.CamelCase.ConvertName(v.State.ToString()), queryable = Reader.Queryable(v) }).ToArray();
            var roots = selected.Where(Reader.Queryable).ToDictionary(v => v.VolumeId, v => v.DisplayName.TrimEnd('\\') + "\\");
            if (roots.Count == 0)
                return new(3, new { ok = false, code = "no_queryable_volume", message = "Check the selected drives and index state in Cap7CE.", volumes });
            if (page == null)
                return new(3, new { ok = false, code = "index_not_ready", message = "Batch requires all selected drives in scope to be ready.", volumes });
            if (root != null)
            {
                if (SearchDirectory.Capture(request.Under!, token) != root)
                    return SearchReply.Error("scope_changed", "The directory changed during the search.");
                var prefix = root.RelativePath.Length == 0 ? "" : root.RelativePath + "\\";
                if (page.Items.Any(item => item.Identity.VolumeId != root.Identity.VolumeId ||
                    !item.RelativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                    !SearchDirectory.ValidRelative(item.RelativePath))) throw new CatalogScopeException();
            }
            if (batch && page.Next != null)
                return SearchReply.Error("batch_limit_exceeded", "Narrow the search or increase batch up to 10000.");
            var items = page.Items.Select(item => new
            {
                item.Name, path = roots[item.Identity.VolumeId] + item.RelativePath.TrimStart('\\', '/'),
                kind = item.IsDirectory ? "directory" : "file", item.SizeBytes
            }).ToArray();
            var reply = new SearchReply(0, new { ok = true, source = "index", catalogRevision = page.CatalogRevision, volumes,
                partial = selected.Any(v => v.State != CatalogV2VolumeState.Ready), items, nextCursor = request.Encode(page, root) });
            if (batch) reply = reply.Bounded();
            token.ThrowIfCancellationRequested();
            return reply;
        }
        catch (CatalogScopeException)
        {
            return SearchReply.Error(after == null ? "scope_unavailable" : "scope_changed",
                "Check the local directory, permissions, drive identity and indexed path.");
        }
        catch (CatalogResponseLimitException) { return SearchReply.Error("response_too_large", "Batch JSON exceeds 8 MiB."); }
        catch (CatalogConcurrencyException) { return SearchReply.Error("index_changed", "Start again without a cursor."); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { return SearchReply.Error("timeout", "Narrow the search or retry later."); }
        catch (ArgumentException) { return SearchReply.Invalid("Invalid query or cursor."); }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        { return SearchReply.Error("index_unavailable", "Cannot read this index. Check its version and status in Cap7CE."); }
    }
}
