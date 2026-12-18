import type { HolisticFramePayload } from '../contracts/holistic.contracts';
import { features, suggest, type Clip, type Examples } from '../translation/phrase-model';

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
