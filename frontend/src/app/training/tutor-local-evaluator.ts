import {
  TUTOR_PALETTE,
  TutorEvaluateRequest,
  TutorEvaluateResponse,
  TutorJointFeedback,
} from './training.contracts';

const FINGER_NAMES = ['Thumb', 'Index', 'Middle', 'Ring', 'Pinky'] as const;
const FINGER_SEGMENT_LENGTHS = [0.032, 0.044, 0.048, 0.042, 0.034] as const;
const FINGER_LATERAL_OFFSETS_X = [-0.048, -0.022, 0.0, 0.022, 0.044] as const;
const FINGER_KNUCKLE_HEIGHT_Y = [-0.055, -0.095, -0.1, -0.094, -0.084] as const;

const REVIEWED_FIVE = new Set([
  'GREETING_HELLO',
  'COURTESY_THANK_YOU',
  'VERB_WANT',
  'NOUN_WATER',
  'VERB_HELP',
]);

interface Vec3 {
  x: number;
  y: number;
  z: number;
}

interface Quat {
  x: number;
  y: number;
  z: number;
  w: number;
}

export interface TutorLocaleProvenance {
  variantStatus: string;
  provenanceNote: string;
  isUnvalidatedRegionalPilot: boolean;
}

export function describeLocalTutorProvenance(
  conceptId: string,
  locale?: string,
): TutorLocaleProvenance {
  const normalizedLocale = (locale ?? 'LIBRAS-BR').trim().toUpperCase() || 'LIBRAS-BR';

  if (normalizedLocale === 'LIBRAS-BA') {
    return {
      variantStatus: 'REGIONAL_PILOT_UNVALIDATED',
      provenanceNote:
        'Piloto Libras (BA): variantes regionais aceitas; diferenças ainda não validadas com sinalizantes surdos da Bahia não são marcadas como erro.',
      isUnvalidatedRegionalPilot: true,
    };
  }

  if (normalizedLocale === 'LIBRAS-SP') {
    return {
      variantStatus: 'REGIONAL_PILOT_UNVALIDATED',
      provenanceNote:
        'Variante Libras (SP): referência em validação regional; formas regionais válidas são aceitas.',
      isUnvalidatedRegionalPilot: true,
    };
  }

  if (normalizedLocale === 'ASL-US') {
    return {
      variantStatus: 'ASL_SEPARATE_TRACK',
      provenanceNote:
        'Referência ASL (US) independente de Libras; aguardando revisão com sinalizantes surdos de ASL.',
      isUnvalidatedRegionalPilot: false,
    };
  }

  const isPilotReviewed = REVIEWED_FIVE.has(conceptId.trim().toUpperCase());
  return isPilotReviewed
    ? {
        variantStatus: 'REVIEWED',
        provenanceNote: 'Sinal revisado do piloto inicial (LIBRAS-BR · postura de mão).',
        isUnvalidatedRegionalPilot: false,
      }
    : {
        variantStatus: 'REVIEWED',
        provenanceNote: 'Referência inicial do catálogo SignBridge (LIBRAS-BR).',
        isUnvalidatedRegionalPilot: false,
      };
}

function resolveCurlProfileDegrees(conceptId: string, locale?: string): readonly number[] {
  const normalizedConcept = conceptId.trim().toUpperCase();
  const normalizedLocale = (locale ?? 'LIBRAS-BR').trim().toUpperCase();

  if (
    normalizedLocale === 'LIBRAS-BA' &&
    (normalizedConcept === 'NOUN_HOME' ||
      normalizedConcept === 'NOUN_FAMILY' ||
      normalizedConcept === 'NOUN_WORK')
  ) {
    return [18, 12, 14, 16, 18];
  }

  if (
    normalizedConcept === 'PRONOUN_I' ||
    normalizedConcept === 'PRONOUN_YOU' ||
    normalizedConcept === 'VERB_ASK' ||
    normalizedConcept === 'VERB_TELL'
  ) {
    return [24, 4, 65, 70, 70];
  }

  if (
    normalizedConcept === 'SYMPTOM_PAIN' ||
    normalizedConcept === 'URGENCY_EMERGENCY' ||
    normalizedConcept === 'VERB_WANT'
  ) {
    return [28, 42, 46, 48, 48];
  }

  if (normalizedConcept.startsWith('NUMBER_')) {
    return [8, 4, 4, 4, 4];
  }

  return [14, 4, 6, 8, 10];
}

export function getLocalReferenceHandMediaPipe(
  conceptId: string,
  leftHanded: boolean,
  locale?: string,
): number[] {
  const curlPerFingerDeg = resolveCurlProfileDegrees(conceptId, locale);
  const handednessSign = leftHanded ? -1 : 1;

  const wristX = 0.18 * handednessSign;
  const wristY = 0.08;
  const wristZ = -0.25;

  const flat = new Array<number>(21 * 3).fill(0);
  flat[0] = wristX;
  flat[1] = wristY;
  flat[2] = wristZ;

  for (let finger = 0; finger < 5; finger++) {
    const curX = wristX + FINGER_LATERAL_OFFSETS_X[finger] * handednessSign;
    let curY = wristY + FINGER_KNUCKLE_HEIGHT_Y[finger];
    let curZ = wristZ;

    const mcpIdx = (1 + finger * 4) * 3;
    flat[mcpIdx] = curX;
    flat[mcpIdx + 1] = curY;
    flat[mcpIdx + 2] = curZ;

    const stepAngleDeg = curlPerFingerDeg[finger];
    let cumulativeDeg = stepAngleDeg * 0.25;
    const segLen = FINGER_SEGMENT_LENGTHS[finger];

    for (let phalanx = 1; phalanx <= 3; phalanx++) {
      cumulativeDeg += stepAngleDeg;
      const rad = (cumulativeDeg * Math.PI) / 180;
      curY += -segLen * Math.cos(rad);
      curZ += -segLen * Math.sin(rad);

      const idx = (1 + finger * 4 + phalanx) * 3;
      flat[idx] = curX;
      flat[idx + 1] = curY;
      flat[idx + 2] = curZ;
    }
  }

  return flat;
}

function toGltfVectors(flat63: readonly number[]): Vec3[] {
  const vectors: Vec3[] = [];
  for (let i = 0; i < 21; i++) {
    const offset = i * 3;
    vectors.push({
      x: flat63[offset] ?? 0,
      y: -(flat63[offset + 1] ?? 0),
      z: -(flat63[offset + 2] ?? 0),
    });
  }
  return vectors;
}

function subVec(a: Vec3, b: Vec3): Vec3 {
  return { x: a.x - b.x, y: a.y - b.y, z: a.z - b.z };
}

function computeBendQuaternion(a: Vec3, b: Vec3): Quat {
  const lenSqA = a.x * a.x + a.y * a.y + a.z * a.z;
  const lenSqB = b.x * b.x + b.y * b.y + b.z * b.z;
  if (lenSqA <= 1e-10 || lenSqB <= 1e-10) {
    return { x: 0, y: 0, z: 0, w: 1 };
  }
  const lenA = Math.sqrt(lenSqA);
  const lenB = Math.sqrt(lenSqB);
  const dot = Math.max(-1, Math.min(1, (a.x * b.x + a.y * b.y + a.z * b.z) / (lenA * lenB)));
  const bendRad = Math.acos(dot);
  const half = bendRad * 0.5;
  return { x: Math.sin(half), y: 0, z: 0, w: Math.cos(half) };
}

function computeHandJointQuaternions(
  hand21Gltf: readonly Vec3[],
  isLeftHand: boolean,
): Map<string, Quat> {
  const handPrefix = isLeftHand ? 'LeftHand' : 'RightHand';
  const wrist = hand21Gltf[0];
  const map = new Map<string, Quat>();

  for (let finger = 0; finger < FINGER_NAMES.length; finger++) {
    const idx = 1 + finger * 4;
    const fingerName = FINGER_NAMES[finger];
    const palmToKnuckle = subVec(hand21Gltf[idx], wrist);
    const proximal = subVec(hand21Gltf[idx + 1], hand21Gltf[idx]);
    const intermediate = subVec(hand21Gltf[idx + 2], hand21Gltf[idx + 1]);
    const distal = subVec(hand21Gltf[idx + 3], hand21Gltf[idx + 2]);

    map.set(`${handPrefix}${fingerName}1`, computeBendQuaternion(palmToKnuckle, proximal));
    map.set(`${handPrefix}${fingerName}2`, computeBendQuaternion(proximal, intermediate));
    map.set(`${handPrefix}${fingerName}3`, computeBendQuaternion(intermediate, distal));
  }

  return map;
}

function angularErrorDegrees(q1: Quat, q2: Quat): number {
  const norm1 = Math.sqrt(q1.x * q1.x + q1.y * q1.y + q1.z * q1.z + q1.w * q1.w);
  const norm2 = Math.sqrt(q2.x * q2.x + q2.y * q2.y + q2.z * q2.z + q2.w * q2.w);
  const dot = (q1.x * q2.x + q1.y * q2.y + q1.z * q2.z + q1.w * q2.w) / (norm1 * norm2);
  const absDot = Math.min(1, Math.abs(dot));
  return 2 * Math.acos(absDot) * (180 / Math.PI);
}

function classifyBand(deg: number): 'Green' | 'Amber' | 'Red' {
  if (deg < 10) {
    return 'Green';
  }
  if (deg <= 25) {
    return 'Amber';
  }
  return 'Red';
}

function bandColorHex(band: 'Green' | 'Amber' | 'Red'): string {
  if (band === 'Green') {
    return TUTOR_PALETTE.GREEN;
  }
  if (band === 'Amber') {
    return TUTOR_PALETTE.AMBER;
  }
  return TUTOR_PALETTE.RED;
}

function parseJointName(jointName: string): { fingerName: string; phalanxIndex: number } {
  const trimmed = jointName.startsWith('LeftHand')
    ? jointName.slice('LeftHand'.length)
    : jointName.startsWith('RightHand')
      ? jointName.slice('RightHand'.length)
      : jointName;
  const lastChar = trimmed.charAt(trimmed.length - 1);
  if (trimmed.length >= 2 && lastChar >= '1' && lastChar <= '9') {
    return { fingerName: trimmed.slice(0, -1), phalanxIndex: Number(lastChar) };
  }
  return { fingerName: trimmed, phalanxIndex: 1 };
}

function swapHandPrefix(jointName: string): string {
  if (jointName.startsWith('Left')) {
    return `Right${jointName.slice('Left'.length)}`;
  }
  if (jointName.startsWith('Right')) {
    return `Left${jointName.slice('Right'.length)}`;
  }
  return jointName;
}

function buildConcreteGuidance(
  overallBand: string,
  joints: readonly TutorJointFeedback[],
  isUnvalidatedRegionalPilot: boolean,
): {
  humanSummary: string;
  primaryFinger: string | null;
  primaryFingerLabelPt: string | null;
  primaryInstructionPt: string;
} {
  if (overallBand === 'Green') {
    return {
      humanSummary: 'A posição da mão está próxima da referência.',
      primaryFinger: null,
      primaryFingerLabelPt: null,
      primaryInstructionPt:
        'Mantenha essa posição inicial e observe o movimento completo do sinal.',
    };
  }

  let worst: TutorJointFeedback | null = null;
  for (const joint of joints) {
    if (!worst || joint.angularErrorDegrees > worst.angularErrorDegrees) {
      worst = joint;
    }
  }

  const fingerKey = worst?.fingerName ?? null;
  const fingerPtMap: Record<string, string> = {
    Thumb: 'polegar',
    Index: 'indicador',
    Middle: 'dedo médio',
    Ring: 'anelar',
    Pinky: 'dedo mínimo',
  };
  const fingerTitleMap: Record<string, string> = {
    Thumb: 'Polegar',
    Index: 'Indicador',
    Middle: 'Médio',
    Ring: 'Anelar',
    Pinky: 'Mínimo',
  };

  const fingerPt = (fingerKey && fingerPtMap[fingerKey]) ?? 'dedo';
  const fingerTitlePt = (fingerKey && fingerTitleMap[fingerKey]) ?? 'Mão';

  if (isUnvalidatedRegionalPilot && overallBand === 'Red') {
    return {
      humanSummary: 'Variante regional em revisão (diferença não marcada como erro).',
      primaryFinger: fingerKey,
      primaryFingerLabelPt: fingerTitlePt,
      primaryInstructionPt: `Se estiver praticando a forma padrão, ajuste a posição do ${fingerPt} na direção da seta.`,
    };
  }

  return {
    humanSummary: `Ajuste sugerido no ${fingerPt}.`,
    primaryFinger: fingerKey,
    primaryFingerLabelPt: fingerTitlePt,
    primaryInstructionPt: fingerKey
      ? `Ajuste a posição do ${fingerPt} na direção da seta.`
      : 'Aproxime a mão do modelo de referência.',
  };
}

export function evaluateTutorPoseLocally(request: TutorEvaluateRequest): TutorEvaluateResponse {
  const t0 = typeof performance !== 'undefined' ? performance.now() : 0;
  const conceptId = request.conceptId.trim().toUpperCase();
  const normalizedLocale = (request.locale ?? 'LIBRAS-BR').trim().toUpperCase() || 'LIBRAS-BR';
  const provenance = describeLocalTutorProvenance(conceptId, normalizedLocale);

  const studentJoints = computeHandJointQuaternions(
    toGltfVectors(request.studentHandWorldLandmarks),
    request.isLeftHand,
  );

  const candidateTargets: readonly number[][] =
    request.targetHandWorldLandmarks && request.targetHandWorldLandmarks.length >= 63
      ? [[...request.targetHandWorldLandmarks]]
      : normalizedLocale === 'LIBRAS-BA' || normalizedLocale === 'LIBRAS-SP'
        ? [
            getLocalReferenceHandMediaPipe(conceptId, false, normalizedLocale),
            getLocalReferenceHandMediaPipe(conceptId, false, 'LIBRAS-BR'),
          ]
        : [getLocalReferenceHandMediaPipe(conceptId, false, normalizedLocale)];

  let bestResult: {
    joints: TutorJointFeedback[];
    redHints: string[];
    averageErrorDegrees: number;
    maxErrorDegrees: number;
    worstJointName: string;
    rawBand: 'Green' | 'Amber' | 'Red';
  } | null = null;

  for (const target63 of candidateTargets) {
    const targetJoints = computeHandJointQuaternions(toGltfVectors(target63), false);
    const joints: TutorJointFeedback[] = [];
    const redHints: string[] = [];
    let errorSum = 0;
    let maxError = -1;
    let worstJointName = '';

    for (const [targetJointName, targetRot] of targetJoints.entries()) {
      const resolvedName = request.mirrorTargetForLeftHanded
        ? studentJoints.has(swapHandPrefix(targetJointName))
          ? swapHandPrefix(targetJointName)
          : targetJointName
        : targetJointName;

      const studentRot = studentJoints.get(resolvedName) ?? { x: 0, y: 0, z: 0, w: 1 };
      const effectiveTarget: Quat = request.mirrorTargetForLeftHanded
        ? { x: targetRot.x, y: -targetRot.y, z: -targetRot.z, w: targetRot.w }
        : targetRot;

      const errDeg = angularErrorDegrees(studentRot, effectiveTarget);
      const band = classifyBand(errDeg);
      const colorHex = bandColorHex(band);
      const hint =
        band === 'Red'
          ? `Ajuste a articulação '${resolvedName}': desvio de ${errDeg.toFixed(1)}° (acima de 25°).`
          : null;

      const parsed = parseJointName(resolvedName);
      joints.push({
        jointName: resolvedName,
        fingerName: parsed.fingerName,
        phalanxIndex: parsed.phalanxIndex,
        angularErrorDegrees: Number(errDeg.toFixed(2)),
        band,
        colorHex,
        hint,
      });

      if (hint) {
        redHints.push(hint);
      }

      errorSum += errDeg;
      if (errDeg > maxError) {
        maxError = errDeg;
        worstJointName = resolvedName;
      }
    }

    const avgError = errorSum / Math.max(1, joints.length);
    const rawBand = classifyBand(maxError);

    if (!bestResult || maxError < bestResult.maxErrorDegrees) {
      bestResult = {
        joints,
        redHints,
        averageErrorDegrees: Number(avgError.toFixed(2)),
        maxErrorDegrees: Number(maxError.toFixed(2)),
        worstJointName,
        rawBand,
      };
    }
  }

  const chosen = bestResult!;
  let effectiveBand: string = chosen.rawBand;
  let effectiveColorHex = bandColorHex(chosen.rawBand);
  if (provenance.isUnvalidatedRegionalPilot && chosen.rawBand === 'Red') {
    effectiveBand = 'Amber';
    effectiveColorHex = TUTOR_PALETTE.AMBER;
  }

  const guidance = buildConcreteGuidance(
    chosen.rawBand,
    chosen.joints,
    provenance.isUnvalidatedRegionalPilot,
  );
  const elapsedMs = typeof performance !== 'undefined' ? performance.now() - t0 : 0.3;

  return {
    conceptId,
    mirrorTargetForLeftHanded: request.mirrorTargetForLeftHanded,
    overallBand: effectiveBand,
    overallColorHex: effectiveColorHex,
    averageErrorDegrees: chosen.averageErrorDegrees,
    maxErrorDegrees: chosen.maxErrorDegrees,
    worstJointName: chosen.worstJointName,
    serverEvaluationMs: Number(Math.max(0.1, elapsedMs).toFixed(3)),
    joints: chosen.joints,
    redHints: chosen.redHints,
    humanSummary: guidance.humanSummary,
    primaryFingerToAdjust: guidance.primaryFinger,
    primaryFingerLabelPt: guidance.primaryFingerLabelPt,
    primaryInstructionPt: guidance.primaryInstructionPt,
    variantStatus: provenance.variantStatus,
    provenanceNote: provenance.provenanceNote,
  };
}
