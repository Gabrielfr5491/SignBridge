import { readFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import validator from 'gltf-validator';

const files = process.argv.slice(2);
if (files.length === 0) {
  console.error('Usage: node validate-glb.mjs <file1.glb> [file2.glb ...]');
  process.exit(2);
}

let hasErrors = false;

for (const file of files) {
  const fullPath = resolve(file);
  const bytes = new Uint8Array(await readFile(fullPath));
  const report = await validator.validateBytes(bytes, {
    uri: fullPath,
    maxIssues: 50,
  });

  const summary = {
    file,
    mimeType: report.mimeType,
    validatorVersion: report.validatorVersion,
    numErrors: report.issues.numErrors,
    numWarnings: report.issues.numWarnings,
    numInfos: report.issues.numInfos,
    numHints: report.issues.numHints,
    issues: report.issues.messages.slice(0, 15).map((m) => ({
      severity: m.severity,
      code: m.code,
      message: m.message,
      pointer: m.pointer,
    })),
    info: {
      generator: report.info?.generator,
      version: report.info?.version,
      animationCount: report.info?.animationCount,
      totalTriangleCount: report.info?.totalTriangleCount,
    },
  };

  console.log(JSON.stringify(summary, null, 2));
  if (report.issues.numErrors > 0) {
    hasErrors = true;
  }
}

process.exit(hasErrors ? 1 : 0);
