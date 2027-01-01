using Microsoft.Data.Sqlite;

namespace Cap7CE.Core.Catalog;

public sealed partial class CatalogV2Database
{
    private bool ExternalReader { get; init; }

    public static string DefaultCatalogPath()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local)) throw new InvalidOperationException("local-app-data-unavailable");
        return Path.Combine(local, "Cap7CE", "Core", "v1", "catalog.db");
    }

    internal Task<SqliteConnection> OpenAsync(bool readOnly, CancellationToken token, bool requireExisting = false, bool pooling = true)
    {
        // An idle external client must not retain a file handle across Catalog maintenance.
        if (ExternalReader && !readOnly) throw new InvalidOperationException("External queries require read-only access.");
        return CatalogV2Connection.OpenAsync(databasePath, readOnly, requireExisting, pooling && !ExternalReader, token);
    }

    public sealed partial class SearchReader(string path)
    {
        private readonly CatalogV2Database database = new(path) { ExternalReader = true };

        public async Task ValidateAsync(CancellationToken token) =>
            await new DirectoryEntries.CatalogFileEntryActivation(database).ReadEnabledAsync(token);

        public Task<long> ReadRevisionAsync(CancellationToken token) => database.ReadRevisionAsync(token);
        public Task<IReadOnlyList<CatalogV2VolumeSnapshot>> ReadVolumesAsync(CancellationToken token) =>
            database.ReadVolumesAsync(token);
        public Task<CatalogV2QueryPage> QueryAsync(CatalogV2Query query, CancellationToken token) =>
            database.QueryAsync(query, token);
    }
}
