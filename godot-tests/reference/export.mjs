// Runs every reference/*.export.ts against the web version's own code and saves what its default
// export returns as reference/<name>.json, for the C# tests to compare with.
// Usage (from the game folder): node godot-tests/reference/export.mjs [name...]
import { readdirSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { runnerImport } from 'vite';

const dir = dirname(fileURLToPath(import.meta.url));
const only = process.argv.slice(2);
for (const file of readdirSync(dir).filter((f) => f.endsWith('.export.ts'))) {
  const name = file.replace('.export.ts', '');
  if (only.length && !only.includes(name)) continue;
  const { module } = await runnerImport(join(dir, file), { configFile: false, logLevel: 'error' });
  const json = JSON.stringify(await module.default());
  writeFileSync(join(dir, `${name}.json`), json + '\n');
  console.log(`${name}: ${Math.round(json.length / 1024)} KB`);
}