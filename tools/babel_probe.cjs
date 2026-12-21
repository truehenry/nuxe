/* Offline analysis of captured public scripts. The output is a test artifact. */
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');

if (process.argv.length !== 5) {
  throw new Error('Usage: node babel_probe.cjs <babel.js> <input-dir> <output-dir>');
}

const Babel = require(path.resolve(process.argv[2]));
const inputDirectory = process.argv[3];
const outputDirectory = process.argv[4];
const inputManifest = JSON.parse(fs.readFileSync(path.join(inputDirectory, 'manifest.json'), 'utf8'));
if (inputManifest.length === 0) throw new Error('No captured scripts in input manifest');

fs.mkdirSync(outputDirectory, { recursive: true });
const manifest = [];
const analyses = [];
const watched = new Set([
  'BigInt', 'BigInt64Array', 'BigUint64Array', 'Promise', 'Symbol',
  'URL', 'URLSearchParams', 'TextEncoder', 'TextDecoder', 'AbortController',
  'ReadableStream', 'IntersectionObserver', 'ResizeObserver', 'fetch',
  'globalThis', 'Proxy', 'Reflect', 'WeakMap', 'Map', 'Set'
]);

for (const asset of inputManifest) {
  const source = fs.readFileSync(path.join(inputDirectory, asset.file), 'utf8');
  const inputHash = crypto.createHash('sha256').update(source).digest('hex');
  if (inputHash !== asset.sha256) throw new Error(`Hash mismatch for ${asset.file}`);

  const found = new Set();
  let bigintLiterals = 0;
  let imports = 0;
  const inventory = () => ({
    visitor: {
      ReferencedIdentifier(nodePath) {
        if (watched.has(nodePath.node.name) && !nodePath.scope.hasBinding(nodePath.node.name, true)) {
          found.add(nodePath.node.name);
        }
      },
      BigIntLiteral() { bigintLiterals++; },
      CallExpression(nodePath) {
        if (nodePath.node.callee.type === 'Import') imports++;
      },
      ImportExpression() { imports++; }
    }
  });

  for (const [name, targets] of [
    ['edge14', { edge: '14' }],
    ['es5', { ie: '11' }]
  ]) {
    const transformed = Babel.transform(source, {
      sourceType: 'module',
      comments: false,
      compact: false,
      presets: [['env', { targets, modules: 'systemjs' }]],
      plugins: name === 'edge14' ? [inventory] : []
    });
    const filename = `${name}-${asset.file}`;
    fs.writeFileSync(path.join(outputDirectory, filename), transformed.code, 'utf8');
    const sha256 = crypto.createHash('sha256').update(transformed.code).digest('hex');
    manifest.push({ file: filename, url: `${asset.url} [Babel ${name}]`, sha256 });
  }
  analyses.push({
    source: asset.url,
    sourceSha256: inputHash,
    unboundNames: [...found].sort(),
    bigintLiterals,
    dynamicImports: imports
  });
}

fs.writeFileSync(path.join(outputDirectory, 'manifest.json'), JSON.stringify(manifest, null, 2));
fs.writeFileSync(path.join(outputDirectory, 'analysis.json'), JSON.stringify({
  babelVersion: Babel.version,
  systemModuleLoaderRequired: true,
  analysis: analyses
}, null, 2));
console.log(JSON.stringify({ babelVersion: Babel.version, analysis: analyses }, null, 2));
