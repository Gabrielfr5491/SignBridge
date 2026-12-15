// Node 24. Read only separately consented research data, never operational sessions.
import { readFileSync, writeFileSync } from "node:fs";
import {
  feature,
  rank,
  vector,
  suggest,
  version,
} from "../frontend/src/app/atendimento/recognition.ts";

function check(ok, message) {
  if (!ok) throw new Error(message);
}
const positives = ["retirar-documento", "horario", "recepcao"];
const negatives = ["pausa", "fora", "parcial", "parecida"];
const samples = JSON.parse(readFileSync(process.argv[2], "utf8"));
const people = new Map();
const rows = samples.map((s) => {
  check(
    s.authorized === true &&
      typeof s.signer === "string" &&
      s.signer.trim() &&
      ["train", "validation", "test"].includes(s.split) &&
      [...positives, ...negatives].includes(s.label),
    "Confira autorização, participante, conjunto e classe.",
  );
  check(
    !people.has(s.signer.trim()) || people.get(s.signer.trim()) === s.split,
    "Participante repetido entre conjuntos.",
  );
  people.set(s.signer.trim(), s.split);
  check(
    Array.isArray(s.frames) && s.frames.length > 0 && s.frames.length <= 360,
    "Janela inválida.",
  );
  const features = s.frames.map(feature);
  const tracking = features.filter(Boolean).length / features.length;
  return {
    split: s.split,
    label: s.label,
    vector: vector(features),
    tracking,
    latency: s.latencyMs,
    duration: s.durationMs,
  };
});
const train = rows.filter((r) => r.split === "train" && r.vector);
const labels = positives.filter((id) => train.some((r) => r.label === id));
check(
  labels.includes(positives[0]),
  "O treino deve incluir retirada de documento com movimento válido.",
);
const validation = rows.filter((r) => r.split === "validation");
const test = rows.filter((r) => r.split === "test");
for (const set of [validation, test]) {
  for (const label of [...labels, ...negatives]) {
    check(
      set.some((r) => r.label === label),
      "São necessárias amostras independentes de " +
        label +
        " em validação e teste.",
    );
  }
}
const centers = labels.map((label) => {
  const group = train.filter((r) => r.label === label);
  check(
    group.length >= 2,
    "Cada centro requer pelo menos duas amostras autorizadas.",
  );
  return group[0].vector.map(
    (_, j) => group.reduce((v, r) => v + r.vector[j], 0) / group.length,
  );
});
const model = { version, labels, centers, threshold: 0, margin: 0 };
let best = 0;
// Select operating point on validation only. Reject candidates with any false acceptance.
for (const margin of [0.005, 0.01, 0.02, 0.04, 0.08]) {
  for (const row of validation.filter(
    (r) => r.vector && labels.includes(r.label),
  )) {
    const threshold = Math.max(1e-6, rank(row.vector, model)[0].distance);
    const candidate = { ...model, threshold, margin };
    const accepted = validation.filter((r) => suggest(r.vector, candidate));
    if (
      accepted.length > best &&
      accepted.every((r) => suggest(r.vector, candidate) === r.label) &&
      labels.every((label) => accepted.some((r) => r.label === label))
    ) {
      best = accepted.length;
      Object.assign(model, { threshold, margin });
    }
  }
}
check(
  best > 0,
  "Nenhum limiar de recusa adequado na validação. Mantenha a seleção manual.",
);
const report = {
  version,
  counts: {},
  pauseMs: 0,
  falseDuringPause: 0,
  testSigners: [...people.values()].filter((split) => split === "test").length,
};
const latencies = [];
for (const row of test) {
  const data = (report.counts[row.label] ??= {
    correct: 0,
    wrong: 0,
    refused: 0,
    trackingLoss: 0,
  });
  const prediction = suggest(row.vector, model);
  if (!prediction) data.refused++;
  else if (prediction === row.label) data.correct++;
  else data.wrong++;
  if (row.tracking < 0.8) data.trackingLoss++;
  if (row.label === "pausa") {
    if (Number.isFinite(row.duration) && row.duration > 0)
      report.pauseMs += row.duration;
    if (prediction) report.falseDuringPause++;
  }
  if (Number.isFinite(row.latency) && row.latency >= 0)
    latencies.push(row.latency);
}
latencies.sort((a, b) => a - b);
report.latencyMs = {
  n: latencies.length,
  p50: latencies[Math.floor(latencies.length * 0.5)] ?? null,
  p95: latencies[Math.floor(latencies.length * 0.95)] ?? null,
};
report.falsePerPauseMinute = report.pauseMs
  ? (60000 * report.falseDuringPause) / report.pauseMs
  : null;
console.log(JSON.stringify(report, null, 2));
check(
  Object.values(report.counts).every((d) => !d.wrong) &&
    labels.every((label) => report.counts[label].correct > 0),
  "Teste independente reprovado. Nenhum modelo emitido.",
);
writeFileSync(process.argv[3], JSON.stringify(model), {
  flag: "wx",
  mode: 0o600,
});
