const fs = require('node:fs'), path = require('node:path');

// The portable payload remains complete. Only the NSIS staging copy omits identical binaries.
module.exports = (payload, stage) => {
  const host = path.join(payload, 'core/artifacts/development-product-host');
  const cli = path.join(payload, 'cli');
  const shared = new Set();
  let bytes = 0;
  for (const entry of fs.readdirSync(cli, { withFileTypes: true })) {
    const name = entry.name;
    if (!entry.isFile() || !/^[a-z0-9_][a-z0-9_.-]*\.(dll|exe)$/i.test(name) || /^Cap7CE\.CLI\./i.test(name)) continue;
    const source = path.join(host, name), target = path.join(cli, name);
    if (!fs.existsSync(source) || !fs.lstatSync(source).isFile()) continue;
    const original = fs.readFileSync(target);
    if (!original.equals(fs.readFileSync(source))) continue;
    shared.add(target);
    bytes += original.length;
  }
  if (!shared.has(path.join(cli, 'coreclr.dll'))) throw Error('CLI and Core runtime builds must match.');
  const names = [...shared].map(file => path.basename(file)).sort();
  const include = path.join(stage, 'cli-runtime.nsh');
  fs.writeFileSync(include, names.map(name => '!insertmacro ShareCliFile "' + name + '"\n').join(''));
  console.log('CLI shared runtime:', names.length, 'files,', bytes, 'bytes');
  return { shared, include, names };
};
