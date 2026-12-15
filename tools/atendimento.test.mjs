import { test } from "node:test";
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { mkdtempSync, writeFileSync, readFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import {
  feature,
  vector,
  suggest,
  validModel,
} from "../frontend/src/app/atendimento/recognition.ts";

// Artificial trajectories exercise the software only. Never distribute these as trained weights.
function frames(step) {
  return Array.from({ length: 12 }, (_, n) => {
    const poseWorldLandmarks = Array(99).fill(0);
    poseWorldLandmarks[45] = n * step;
    return {
      poseWorldLandmarks,
      leftHandWorldLandmarks: Array(63).fill(0),
      rightHandWorldLandmarks: [],
    };
  });
}
function run(rows) {
  const dir = mkdtempSync(join(tmpdir(), "desk-"));
  const output = join(dir, "model.json");
  const input = join(dir, "in.json");
  writeFileSync(input, JSON.stringify(rows));
  return {
    ...spawnSync(
      process.execPath,
      [
        fileURLToPath(new URL("./atendimento.mjs", import.meta.url)),
        input,
        output,
      ],
      { encoding: "utf8" },
    ),
    output,
  };
}
const sample = (split, label, step) => ({
  authorized: true,
  signer: split,
  split,
  label,
  frames: frames(step),
});
const label = "retirar-documento";
const rows = [
  sample("train", label, 0.03),
  sample("train", label, 0.031),
  ...["validation", "test"].flatMap((split) => [
    sample(split, label, 0.03),
    sample(split, "pausa", 0),
    sample(split, "fora", -0.04),
    sample(split, "parcial", 0.08),
    sample(split, "parecida", 0.04),
  ]),
];
test("rejeita ausência de consentimento e interseção de participantes", () => {
  assert.match(
    run([...rows, { ...rows[0], authorized: false }]).stderr,
    /autorização/,
  );
  assert.match(
    run([...rows, { ...rows[0], signer: "test" }]).stderr,
    /repetido/,
  );
});
test("usa o mesmo classificador no navegador e no treino e recusa sinais ambíguos", () => {
  const result = run(rows);
  assert.equal(result.status, 0, result.stderr);
  const model = JSON.parse(readFileSync(result.output, "utf8"));
  assert.equal(validModel(model, [label]), true);
  assert.equal(validModel(model, ["horario"]), false);
  const input = vector(frames(0.03).map(feature));
  assert.equal(suggest(input, model), label);
  assert.equal(suggest(vector(frames(0).map(feature)), model), null);
  assert.equal(
    suggest(vector(frames(0.03).map(feature).concat(null)), model),
    null,
  );
  assert.equal(
    suggest(input, {
      ...model,
      labels: [label, "horario"],
      centers: [...model.centers, ...model.centers],
    }),
    null,
  );
  assert.equal(JSON.parse(result.stdout).counts.pausa.refused, 1);
});

import { compare } from "./atendimento-avaliar.mjs";
test("avalia compreensão bilateral, abandono e incidentes sem expor participantes", () => {
  const options = {
    visitorUnderstood: true,
    staffUnderstood: true,
    abandoned: false,
    independent: true,
    critical: false,
    corrections: 0,
    wrongConfirmed: 0,
    seconds: 45,
  };
  const pair = {
    authorized: true,
    first: "options",
    options,
    camera: { ...options, seconds: 40 },
  };
  const second = { ...pair, first: "camera" };
  assert.equal(compare([pair, second]).balanced, true);
  const missed = compare([
    pair,
    { ...second, camera: { ...options, staffUnderstood: false } },
  ]);
  assert.equal(missed.camera.understood, 1);
  assert.match(missed.recommendation, /sem câmera/);
  const stopped = compare([
    { ...pair, options: { ...options, abandoned: true, critical: true } },
  ]);
  assert.equal(stopped.options.meanSeconds, null);
  assert.match(stopped.recommendation, /Suspender/);
  assert.throws(() => compare([{ ...pair, authorized: false }]));
});
