using Microsoft.Data.Sqlite;
using Cap7CE.Core.Catalog.Queries;

namespace Cap7CE.Core.Catalog;

public sealed class CatalogResponseLimitException : Exception;
public sealed class CatalogScopeException : Exception;

public sealed partial class CatalogV2Database
{
    public sealed partial class SearchReader
    {
        public const int MaximumBatch = 10_000;
        public const int MaximumResponseBytes = 8 * 1024 * 1024;
        public static bool Queryable(CatalogV2VolumeSnapshot v) =>
            v.State is CatalogV2VolumeState.Ready or CatalogV2VolumeState.CatchingUp;

        // Volume selection, scope verification and the ordered result share one short read snapshot.
        public async Task<(CatalogV2VolumeSnapshot[] Volumes, CatalogV2QueryPage? Page)> SearchAsync(
            string text, string? drive, string? extension, CatalogResolvedDirectory? directory,
            int limit, bool batch, CatalogQueryCursorKey? after, long? revision, CancellationToken token)
        {
            if ((directory is null && string.IsNullOrWhiteSpace(text)) || (batch && (after != null || revision != null))
                || (after is null) != (revision is null)) throw new ArgumentException("Invalid external search.");
            await using var connection = await database.OpenAsync(true, token);
            return await CatalogQueryExecution.RunAsync<(CatalogV2VolumeSnapshot[], CatalogV2QueryPage?)>(connection, token, async () =>
            {
                using var transaction = connection.BeginTransaction(deferred: true);
                var selected = (await ReadSearchVolumesAsync(connection, transaction, token))
                    .Where(v => v.Selected && (drive == null || v.DisplayName.Equals(drive, StringComparison.OrdinalIgnoreCase))).ToArray();
                var ids = selected.Where(Queryable).Select(v => v.VolumeId).ToArray();
                if (ids.Length == 0 || (batch && selected.Any(v => v.State != CatalogV2VolumeState.Ready)))
                    return (selected, null);
                var scope = CatalogQueryScope.AllVolumes();
                if (directory != null)
                {
                    if (selected.Length != 1 || ids[0] != directory.Identity.VolumeId) throw new CatalogScopeException();
                    var resolved = await ResolveSearchDirectoryAsync(connection, transaction, ids[0], directory.RelativePath, token);
                    if (resolved == null && directory.RelativePath.Length == 0)
                        resolved = await CatalogVolumeRootResolver.ResolveImplicitAsync(connection, transaction, ids[0], token);
                    if (resolved?.Identity != directory.Identity) throw new CatalogScopeException();
                    scope = CatalogQueryScope.Descendants(ids[0], directory.Identity.FileReference);
                }
                if (after != null && !ids.Contains(after.VolumeId)) throw new CatalogConcurrencyException("Volume changed.");
                var query = new CatalogV2Query(text, ids, scope, extension,
                    extension == null ? CatalogEntryType.Any : CatalogEntryType.File, limit, after,
                    TextTarget: CatalogQueryTextTarget.NamePathOrKeywords, ExcludeHidden: true,
                    ExpectedRevision: revision is long value ? new(value) : null);
                ValidateQuery(query, batch ? MaximumBatch : CatalogV2Contract.MaximumPageSize);
                var page = await ReadQueryPageAsync(connection, transaction, query, token, batch ? MaximumResponseBytes : null);
                return (selected, page);
            });
        }
    }
}
