import { createHash } from 'node:crypto';
import { readFileSync, readdirSync } from 'node:fs';
import ts from 'typescript';

function* sourceFiles(directory) {
  for (const entry of readdirSync(directory, { withFileTypes: true })) {
    const file = `${directory}/${entry.name}`;
    if (entry.isDirectory() && file !== 'src/test') {
      yield* sourceFiles(file);
    } else if (entry.isFile() && /\.tsx?$/.test(file)
      && !/\.(test|spec)\.tsx?$/.test(file) && file !== 'src/api/generated.ts') {
      yield file;
    }
  }
}

function comments(file, text) {
  const source = ts.createSourceFile(file, text, ts.ScriptTarget.Latest);
  const scanner = ts.createScanner(ts.ScriptTarget.Latest, false, source.languageVariant, text);
  const positions = [];
  let previousEnd = 0;

  function visit(node) {
    if (ts.isJSDoc(node)) return;
    const children = node.getChildren(source);
    if (children.length) {
      children.forEach(visit);
      return;
    }
    if (node.kind > ts.SyntaxKind.LastToken) return;

    const start = ts.isJsxText(node) ? node.pos : node.getStart(source);
    scanner.resetTokenState(previousEnd);
    while (scanner.getTextPos() < start) {
      const kind = scanner.scan();
      if (kind === ts.SyntaxKind.SingleLineCommentTrivia
        || kind === ts.SyntaxKind.MultiLineCommentTrivia) {
        positions.push({
          start: scanner.getTokenStart(),
          text: scanner.getTokenText().replaceAll('\r\n', '\n'),
        });
      }
      if (kind === ts.SyntaxKind.EndOfFileToken) break;
    }
    previousEnd = node.end;
  }

  visit(source);
  return positions.map(comment => ({
    hash: createHash('sha256').update(comment.text).digest('hex'),
    location: source.getLineAndCharacterOfPosition(comment.start),
  }));
}

const baseline = new Map(Object.entries(JSON.parse(readFileSync('comment-ratchet.json', 'utf8'))));
for (const file of sourceFiles('src')) {
  const remaining = baseline.get(file) ?? [];
  for (const { hash, location } of comments(file, readFileSync(file, 'utf8'))) {
    const index = remaining.indexOf(hash);
    if (index >= 0) {
      remaining.splice(index, 1);
    } else {
      const { line, character } = location;
      console.error(`${file}:${line + 1}:${character + 1} New comment. Remove it or record the decision under docs/.`);
      process.exitCode = 1;
    }
  }
}

for (const [file, hashes] of baseline) {
  if (hashes.length === 0) continue;
  console.error(`${file}: Remove ${hashes.length} unused entries from comment-ratchet.json: ${hashes.join(', ')}.`);
  process.exitCode = 1;
}
