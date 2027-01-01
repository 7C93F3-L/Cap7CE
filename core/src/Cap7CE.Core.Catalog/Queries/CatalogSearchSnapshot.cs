using Microsoft.Data.Sqlite;

namespace Cap7CE.Core.Catalog;

public sealed partial class CatalogV2Database
{
    private static async Task<IReadOnlyList<CatalogV2VolumeSnapshot>> ReadSearchVolumesAsync(
        SqliteConnection connection, SqliteTransaction? transaction, CancellationToken token)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT volume_id, display_name, file_system, selected, journal_id, checkpoint_usn,
                   journal_first_usn, journal_lowest_valid_usn, state, CASE WHEN processed=0 AND state IN ('building','needsRebuild') THEN (SELECT COUNT(*) FROM catalog_nodes_v2 n WHERE n.volume_id=catalog_volumes_v2.volume_id AND n.exists_flag=1) ELSE processed END, total, catalog_revision
            FROM catalog_volumes_v2 ORDER BY display_name COLLATE NOCASE, volume_id;
            """;
        var values = new List<CatalogV2VolumeSnapshot>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) values.Add(ReadVolume(reader));
        return values;
    }

    private static async Task<CatalogResolvedDirectory?> ResolveSearchDirectoryAsync(
        SqliteConnection connection, SqliteTransaction? transaction, string volumeId, string relativePath, CancellationToken token)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT p.file_reference, p.relative_path
            FROM catalog_directory_paths_v2 p
            JOIN catalog_nodes_v2 n
              ON n.volume_id = p.volume_id AND n.file_reference = p.file_reference
            WHERE p.volume_id = $volume AND p.relative_path = $path COLLATE NOCASE
              AND n.exists_flag = 1 AND n.is_directory = 1
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$volume", volumeId);
        command.Parameters.AddWithValue("$path", relativePath);
        await using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token)
            ? new CatalogResolvedDirectory(
                new CatalogEntryIdentity(volumeId, reader.GetString(0)),
                reader.GetString(1))
            : null;
    }
}
