// @vitest-environment node
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { expect, it } from 'vitest';

const script = fileURLToPath(new URL('../scripts/comment-ratchet.mjs', import.meta.url));

function lint(files: Record<string, string>, baseline: Record<string, string[]> = {}) {
  const root = mkdtempSync(join(tmpdir(), 'workbench-comment-ratchet-'));
  try {
    for (const [path, source] of Object.entries(files)) {
      const file = join(root, path);
      mkdirSync(dirname(file), { recursive: true });
      writeFileSync(file, source);
    }
    writeFileSync(join(root, 'comment-ratchet.json'), JSON.stringify(baseline));
    const result = spawnSync(process.execPath, [script], {
      cwd: root, encoding: 'utf8', timeout: 10_000,
    });
    if (result.error) throw result.error;
    return result;
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
}

it('rejects comments in source while accepting comment markers in literals and JSX text', () => {
  const clean = [
    "const url = 'https://example.invalid';",
    'const pattern = /[/*]/;',
    'const literal = `/* text */`;',
    'const element = <div>/* text */</div>;',
  ].join('\n');
  expect(lint({ 'src/example.tsx': clean }).status).toBe(0);

  const result = lint({
    'src/example.tsx': [
      clean,
      '/** Documented */',
      'const next = <div>{/* Hidden */}</div>;',
      'const template = `x ${/* Interpolation */ 1}`;',
      'const n = 1; // Trailing',
      '// Final',
    ].join('\n'),
  });
  expect(result.status).toBe(1);
  expect(result.stderr.match(/src\/example\.tsx:\d+:\d+/g)).toHaveLength(5);
});

it('grandfathers an exact count per file and requires pruning removed exceptions', () => {
  const path = 'src/example.ts';
  const comment = '// Existing directive';
  const hash = createHash('sha256').update(comment).digest('hex');
  const baseline = { [path]: [hash] };
  const withException = { [path]: `\n${comment}\nexport const n = 1;\n` };
  expect(lint(withException, baseline).status).toBe(0);
  const violations: Record<string, string>[] = [
    { [path]: `${withException[path]}${comment}\n` },
    { [path]: withException[path].replace('Existing', 'Edited') },
    { [path]: 'export const n = 1;', 'src/other.ts': withException[path] },
    { [path]: 'export const n = 1;' },
  ];
  for (const files of violations) {
    expect(lint(files, baseline).status).toBe(1);
  }
});
