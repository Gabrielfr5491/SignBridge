import { Injectable, computed, signal } from '@angular/core';
import { atRest } from '../atendimento/turn-detector';
import { phraseFrame } from '../atendimento/personal-model';
import type { HolisticFramePayload } from '../contracts/holistic.contracts';
import {
  hasMeaningfulMovement,
  parsePhrases,
  suggest,
  type Clip,
} from '../translation/phrase-model';
import type { TrainingFrameInput } from './training.contracts';

const key = 'signbridge.studio-personal-v1';
const dimension = 186;
const examplesPerLabel = 3;
const maxLabels = 6;

interface Group {
  label: string;
  train: Clip[];
  validated: boolean;
}

function compact(clip: Clip): Clip {
  return Array.from({ length: 32 }, (_, i) =>
    clip[Math.round((i * (clip.length - 1)) / 31)].map((v) => Math.round(v * 10000) / 10000),
  );
}

function isClip(clip: unknown): clip is Clip {
  return (
    Array.isArray(clip) &&
    clip.length === 32 &&
    clip.every(
      (row) =>
        Array.isArray(row) &&
        row.length === dimension &&
        row.every(
          (value) => typeof value === 'number' && Number.isFinite(value) && Math.abs(value) < 100,
        ),
    )
  );
}

function normalizeLabel(raw: string): string | null {
  const label = raw.normalize('NFC').trim().replace(/\s+/g, ' ');
  return label.length <= 80 && /[\p{L}\p{N}]/u.test(label) ? label : null;
}

// Same representation as the live reader. Ignore idle frames at the start and
// end; tracking loss within an attempted utterance cannot count as a sign.
export function studioClip(frames: readonly TrainingFrameInput[]): Clip | null {
  const rows: Clip = [];
  let started = false;
  let invalid = 0;
  let previousTime = -Infinity;
  let gapSince: number | null = null;
  let restSince: number | null = null;
  for (const frame of frames) {
    if (!Number.isFinite(frame.timestampMs) || frame.timestampMs <= previousTime) return null;
    if (started && frame.timestampMs - previousTime > 650) return null;
    previousTime = frame.timestampMs;
    const payload: HolisticFramePayload = {
      ...frame,
      sessionId: 'studio',
      sourceLanguage: 'LIBRAS-BR',
      isMirrored: true,
    };
    if (payload.poseWorldLandmarks.length === 99 && atRest(payload)) {
      if (started) restSince ??= frame.timestampMs;
      continue;
    }
    const row = phraseFrame(payload);
    if (!row) {
      if (started) {
        invalid++;
        gapSince ??= frame.timestampMs;
        if (frame.timestampMs - gapSince > 250) return null;
      }
      continue;
    }
    if (restSince !== null && frame.timestampMs - restSince > 850) return null;
    if (gapSince !== null && frame.timestampMs - gapSince > 250) return null;
    gapSince = null;
    restSince = null;
    started = true;
    if (row.length !== dimension || row.some((v) => !Number.isFinite(v) || Math.abs(v) >= 100))
      return null;
    rows.push(row);
  }
  return rows.length >= 8 && invalid <= rows.length / 4 && hasMeaningfulMovement(rows)
    ? compact(rows)
    : null;
}

/** Local, closed-set exemplar training. No frame upload or global ONNX mutation. */
@Injectable({ providedIn: 'root' })
export class StudioPersonalModel {
  private readonly groups = signal<readonly Group[]>([]);
  readonly validating = signal(false);
  readonly saved = signal(false);
  readonly labels = computed(() =>
    this.groups().map(({ label, train, validated }) => ({
      label,
      examples: train.length,
      validated,
    })),
  );
  readonly canValidate = computed(
    () =>
      this.groups().length >= 2 && this.groups().every((g) => g.train.length === examplesPerLabel),
  );
  readonly ready = computed(
    () => this.validating() && this.canValidate() && this.groups().every((g) => g.validated),
  );
  constructor() {
    try {
      const raw = localStorage.getItem(key);
      if (!raw || raw.length > 2_000_000) return;
      const parsed = JSON.parse(raw) as { version?: number; groups?: Group[] };
      if (
        parsed.version !== 1 ||
        !Array.isArray(parsed.groups) ||
        parsed.groups.length < 2 ||
        parsed.groups.length > maxLabels
      )
        return;
      if (
        parsed.groups.some(
          (g) =>
            !g ||
            typeof g.label !== 'string' ||
            normalizeLabel(g.label) !== g.label ||
            !Array.isArray(g.train) ||
            g.train.length !== examplesPerLabel ||
            !g.train.every(isClip) ||
            g.validated !== true,
        )
      )
        return;
      const labels = parsePhrases(parsed.groups.map((g) => g.label).join('\n'));
      if (typeof labels === 'string') return;
      this.groups.set(parsed.groups);
      this.validating.set(true);
      this.saved.set(true);
    } catch {
      /* Private browsing / unavailable storage: memory only. */
    }
  }

  capture(
    rawLabel: string,
    frames: readonly TrainingFrameInput[],
  ): { ok: boolean; message: string } {
    const label = normalizeLabel(rawLabel);
    const clip = studioClip(frames);
    if (!label || !clip)
      return {
        ok: false,
        message:
          'Captura insuficiente ou parada. Enquadre o corpo e repita o sinal ou a frase em movimento.',
      };
    if (this.ready())
      return {
        ok: false,
        message: 'O treino está validado. Reabra ou apague o treino para alterar os exemplos.',
      };
    const groups = this.groups();
    const index = groups.findIndex(
      (g) => g.label.toLocaleLowerCase('pt-BR') === label.toLocaleLowerCase('pt-BR'),
    );
    const fingerprint = JSON.stringify(clip);
    if (groups.some((g) => g.train.some((existing) => JSON.stringify(existing) === fingerprint)))
      return { ok: false, message: 'Esta captura já foi usada. Faça uma nova gravação.' };
    if (this.validating()) {
      if (index < 0)
        return {
          ok: false,
          message: 'Escolha uma das frases ou sinais do treino para a conferência.',
        };
      if (groups[index].validated)
        return { ok: false, message: 'Este item já foi conferido. Teste outro.' };
      const recognized = this.classify(clip);
      if (recognized !== groups[index].label)
        return {
          ok: false,
          message:
            'Conferência não aprovada. A gravação de teste não foi usada para treinar. Repita ou reabra o treino.',
        };
      this.groups.update((old) => old.map((g, i) => (i === index ? { ...g, validated: true } : g)));
      return {
        ok: true,
        message: this.ready()
          ? 'Treino pessoal pronto. Você já pode usar no Tradutor.'
          : 'Conferência aprovada, sem incorporar a amostra de teste.',
      };
    }
    if (index < 0 && groups.length >= maxLabels)
      return {
        ok: false,
        message: 'O treino pessoal aceita até seis itens. Apague ou reabra o treino.',
      };
    if (index >= 0 && groups[index].train.length >= examplesPerLabel)
      return {
        ok: false,
        message: 'Este item já tem três exemplos. Grave outro, ou comece a conferência.',
      };
    if (
      index < 0 &&
      groups.length &&
      typeof parsePhrases([...groups.map((g) => g.label), label].join('\n')) === 'string'
    )
      return { ok: false, message: 'Use um nome distinto para cada sinal ou frase.' };
    this.groups.update((old) =>
      index < 0
        ? [...old, { label, train: [clip], validated: false }]
        : old.map((g, i) => (i === index ? { ...g, train: [...g.train, clip] } : g)),
    );
    return {
      ok: true,
      message:
        'Exemplo incorporado ao treino local. Faça três capturas diferentes de pelo menos dois itens.',
    };
  }

  beginValidation(): boolean {
    if (!this.canValidate() || this.validating()) return false;
    this.validating.set(true);
    return true;
  }

  private classify(clip: Clip): string | null {
    if (!hasMeaningfulMovement(clip)) return null;
    return suggest(new Map(this.groups().map((g) => [g.label, g.train])), clip);
  }

  recognize(clip: Clip): string | null {
    return this.ready() ? this.classify(clip) : null;
  }

  saveLocally(): boolean {
    if (!this.ready()) return false;
    try {
      localStorage.setItem(key, JSON.stringify({ version: 1, groups: this.groups() }));
      this.saved.set(true);
      return true;
    } catch {
      return false;
    }
  }

  removeLabel(label: string): void {
    if (this.validating()) return;
    this.forgetSaved();
    this.groups.update((old) => old.filter((g) => g.label !== label));
  }

  reopen(): void {
    this.forgetSaved();
    this.validating.set(false);
    this.groups.update((old) => old.map((g) => ({ ...g, validated: false })));
  }

  forgetSaved(): void {
    try {
      localStorage.removeItem(key);
    } catch {
      /* storage unavailable */
    }
    this.saved.set(false);
  }

  clear(): void {
    this.forgetSaved();
    this.validating.set(false);
    this.groups.set([]);
  }
}
