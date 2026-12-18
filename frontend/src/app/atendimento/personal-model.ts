import type { HolisticFramePayload } from '../contracts/holistic.contracts';
import {
  features,
  suggest,
  parsePhrases,
  type Clip,
  type Examples,
} from '../translation/phrase-model';

// Keep the order of the movement. Facial coefficients supplement matching, never determine meaning.
export function phraseFrame(frame: HolisticFramePayload) {
  const row = features(frame);
  if (!row) return null;
  const face = frame.faceBlendshapes;
  for (let i = 0; i < 52; i++) row.push(Number.isFinite(face?.[i]) ? 0.25 * face[i] : 0);
  return row;
}

export class PersonalModel {
  private readonly examples: Examples = new Map();
  step = 0;
  constructor(readonly labels: string[]) {}
  snapshot() {
    if (!this.ready) throw Error('Incomplete');
    // Retain only the 32 time points used by DTW. No image, audio or source video.
    return {
      version: 1,
      labels: this.labels,
      clips: this.labels.map((label) =>
        this.examples
          .get(label)
          ?.map((clip) =>
            Array.from({ length: 32 }, (_, i) =>
              clip[Math.round((i * (clip.length - 1)) / 31)].map(
                (v) => Math.round(v * 10000) / 10000,
              ),
            ),
          ),
      ),
    };
  }
  static restore(data: { version: number; labels: string[]; clips: Clip[][] }) {
    if (
      data?.version !== 1 ||
      !Array.isArray(data.labels) ||
      !Array.isArray(data.clips) ||
      data.labels.length !== data.clips.length
    )
      throw Error('Invalid version');
    const labels = parsePhrases(data.labels.join('\n'));
    if (typeof labels === 'string' || labels.length !== data.labels.length)
      throw Error('Invalid phrases');
    const model = new PersonalModel(labels);
    for (const [i, group] of data.clips.entries()) {
      if (
        !Array.isArray(group) ||
        group.length !== 3 ||
        group.some(
          (clip) =>
            !Array.isArray(clip) ||
            clip.length !== 32 ||
            clip.some(
              (row) => !Array.isArray(row) || row.length !== 186 || !row.every(Number.isFinite),
            ),
        )
      )
        throw Error('Invalid examples');
      model.examples.set(labels[i], group);
    }
    model.step = 4 * labels.length;
    return model;
  }
  get ready() {
    return this.step === this.labels.length * 4;
  }
  get checking() {
    return this.step >= this.labels.length * 3 && !this.ready;
  }
  get target() {
    return this.ready
      ? null
      : this.labels[this.checking ? this.step - this.labels.length * 3 : Math.floor(this.step / 3)];
  }
  read(clip: Clip) {
    if (
      clip.length < 8 ||
      !clip.some((row) => row.slice(0, 12).some((v, i) => Math.abs(v - clip[0][i]) > 0.12))
    )
      return { error: 'Movimento insuficiente. Repita a frase inteira.' };
    const label = this.target;
    if (!label) {
      const phrase = suggest(this.examples, clip);
      return phrase ? { phrase } : { error: 'Movimento desconhecido ou ambíguo. Tente novamente.' };
    }
    if (this.checking) {
      if (suggest(this.examples, clip) !== label)
        return { error: 'A conferência falhou. Repita a frase ou refaça o treino.' };
    } else {
      const samples = this.examples.get(label) ?? [];
      samples.push(clip);
      this.examples.set(label, samples);
    }
    this.step++;
    return {
      progress: this.ready
        ? 'Conferência concluída. Sinalize uma das frases treinadas.'
        : 'Etapa concluída. Baixe as mãos para continuar.',
    };
  }
}
