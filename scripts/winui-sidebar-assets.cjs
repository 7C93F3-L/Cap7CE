const fs = require('node:fs'), path = require('node:path'), assert = require('node:assert/strict');
module.exports = (root, output) => {
  const icons = [['logo','logo-cap7ce.svg'],['folder','icon-stable-folder.svg'],['settings','icon-stable-settings.svg']]
    .map(([name,file]) => {
      const svg = fs.readFileSync(path.join(root,'resources/icons',file),'utf8');
      const viewBox = svg.match(/viewBox="([^"]+)"/)[1].split(/\s+/).map(Number);
      const paths = [...svg.matchAll(/<path\b[^>]*\bd="([^"]+)"/g)].map(match => match[1]);
      // The wordmark has separate glyphs in one coordinate system. Each must start at an absolute position.
      const validPaths = name === 'logo'
        ? paths.length > 0 && paths.every(d => /^M/.test(d)) && !/\btransform\s*=/.test(svg)
        : paths.length === 1;
      assert(viewBox.length === 4 && viewBox[0] === 0 && viewBox[1] === 0 && validPaths,
        `${file}: unsupported native sidebar geometry`);
      return { name, width:viewBox[2], height:viewBox[3], path:paths.join(' ') };
    });
  fs.writeFileSync(path.join(output,'sidebar-icons.json'),JSON.stringify(icons));
};
