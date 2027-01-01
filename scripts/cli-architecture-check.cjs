const fs = require('node:fs'), path = require('node:path'), assert = require('node:assert/strict');
const root = path.resolve(__dirname, '..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8');
const project = read('shell/Cap7CE.CLI/Cap7CE.CLI.csproj');
assert.deepEqual([...project.matchAll(/ProjectReference Include="([^"]+)"/g)].map(m => m[1]),
  ['../../core/src/Cap7CE.Core.Catalog/Cap7CE.Core.Catalog.csproj']);
const limits = { 'CliHelp.cs': 40, 'IndexSearch.cs': 85, 'Program.cs': 55, 'SearchDirectory.cs': 85,
  'SearchReply.cs': 40, 'SearchRequest.cs': 75, 'SearchServer.cs': 65 };
const files = fs.readdirSync(path.join(root, 'shell/Cap7CE.CLI'), { recursive: true }).filter(f => f.endsWith('.cs'));
assert.deepEqual(files.sort(), Object.keys(limits));
for (const file of files) {
  const source = read('shell/Cap7CE.CLI/' + file);
  if (file !== 'SearchDirectory.cs') assert(!/DllImport|LibraryImport|CreateFile/.test(source));
  assert(source.split(/\r?\n/).length <= limits[file], file + ' exceeds CLI boundary');
  assert(!/Core\.Host|Core\.Reader|Microsoft\.Data\.Sqlite|Process\.|HttpClient|InitializeAsync|new CatalogV2Database\(|File\.(?!Exists)|\bDirectory\.|ReadFile|WriteFile|DeviceIoControl|FileStream|EnumerateFiles/.test(source), file + ' must only query an existing index');
}
const guard = read('shell/Cap7CE.CLI/SearchDirectory.cs');
for (const marker of ['readAttributes | listDirectory', '3, openReparsePoint | backupSemantics',
  'id.Serial != rootId.Serial', 'tag.Attributes & 0x00441410', 'GetDriveTypeW(root) is not (2 or 3)']) assert(guard.includes(marker));
const external = read('core/src/Cap7CE.Core.Catalog/Queries/CatalogExternalSearch.cs');
assert.deepEqual([...external.matchAll(/database\.(\w+)Async\(/g)].map(m => m[1]), ['Open']);
for (const marker of ['database.OpenAsync(true, token)', 'BeginTransaction(deferred: true)',
  'ReadSearchVolumesAsync(connection, transaction', 'ResolveSearchDirectoryAsync(connection, transaction',
  'resolved?.Identity != directory.Identity', 'CatalogQueryScope.Descendants(', 'ReadQueryPageAsync(connection, transaction',
  'MaximumBatch = 10_000', 'MaximumResponseBytes = 8 * 1024 * 1024', 'ExpectedRevision: revision'])
  assert(external.includes(marker), 'Missing external search guard: ' + marker);
assert(!/ExecuteNonQuery|OpenAsync\(false|System\.IO|new SqliteConnection/.test(external));
const access = read('core/src/Cap7CE.Core.Catalog/CatalogV2Access.cs');
assert(access.includes('ExternalReader && !readOnly') && access.includes('pooling && !ExternalReader'));
assert.deepEqual([...access.matchAll(/database\.(\w+)Async\(/g)].map(m => m[1]), ['ReadRevision', 'ReadVolumes', 'Query']);
assert(read('shell/Cap7CE.CLI/IndexSearch.cs').includes('new CatalogV2Database.SearchReader(path)'));
console.log('External search boundary passed.');
