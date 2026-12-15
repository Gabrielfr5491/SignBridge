// Independent, paired usability trials. No participant identifiers or message content.
import { readFileSync } from "node:fs";
import { pathToFileURL } from "node:url";

export function compare(pairs) {
  if (!Array.isArray(pairs) || !pairs.length)
    throw new Error("Inclua ao menos uma comparação.");
  const totals = () => ({
    understood: 0,
    abandoned: 0,
    corrections: 0,
    wrongConfirmed: 0,
    independent: 0,
    completedSeconds: 0,
    completed: 0,
    criticalEvents: 0,
  });
  const groups = { options: totals(), camera: totals() };
  let cameraFirst = 0;
  for (const pair of pairs) {
    if (pair.authorized !== true || !Object.hasOwn(groups, pair.first))
      throw new Error("Confira autorização e ordem dos testes.");
    if (pair.first === "camera") cameraFirst++;
    for (const [mode, t] of Object.entries(groups)) {
      const sample = pair[mode];
      if (
        !sample ||
        ![
          "visitorUnderstood",
          "staffUnderstood",
          "abandoned",
          "independent",
          "critical",
        ].every((k) => typeof sample[k] === "boolean") ||
        !["corrections", "wrongConfirmed"].every(
          (k) => Number.isSafeInteger(sample[k]) && sample[k] >= 0,
        ) ||
        !Number.isFinite(sample.seconds) ||
        sample.seconds < 0
      )
        throw new Error("Observação incompleta ou inválida.");
      t.corrections += sample.corrections;
      t.wrongConfirmed += sample.wrongConfirmed;
      if (sample.critical) t.criticalEvents++;
      if (sample.abandoned) {
        t.abandoned++;
        continue;
      }
      t.completed++;
      t.completedSeconds += sample.seconds;
      if (sample.independent) t.independent++;
      if (sample.visitorUnderstood && sample.staffUnderstood) t.understood++;
    }
  }
  for (const t of Object.values(groups))
    t.meanSeconds = t.completed ? t.completedSeconds / t.completed : null;
  const { options, camera } = groups;
  const stop = options.criticalEvents + camera.criticalEvents > 0;
  const regression =
    ["abandoned", "wrongConfirmed", "corrections"].some(
      (k) => camera[k] > options[k],
    ) ||
    camera.understood < options.understood ||
    camera.independent < options.independent;
  const gain =
    camera.understood > options.understood ||
    camera.independent > options.independent ||
    (camera.meanSeconds !== null &&
      options.meanSeconds !== null &&
      camera.meanSeconds < options.meanSeconds);
  const balanced =
    cameraFirst > 0 &&
    cameraFirst < pairs.length &&
    Math.abs(2 * cameraFirst - pairs.length) <= 1;
  return {
    pairs: pairs.length,
    cameraFirst,
    balanced,
    ...groups,
    recommendation: stop
      ? "Suspender e investigar incidente crítico."
      : !balanced || regression || !gain
        ? "Manter opções sem câmera."
        : "Revisar critérios com a unidade antes de decidir.",
  };
}
if (
  process.argv[1] &&
  import.meta.url === pathToFileURL(process.argv[1]).href
) {
  console.log(
    JSON.stringify(
      compare(JSON.parse(readFileSync(process.argv[2], "utf8"))),
      null,
      2,
    ),
  );
}
