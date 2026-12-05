export interface LeftArmPoseTarget {
  shoulderFlexionX: number;
  shoulderAbductionZ: number;
  elbowBendY: number;
  indexCurlZ: number;
}

export interface LimbQuaternions {
  arm: [number, number, number, number];
  foreArm: [number, number, number, number];
  hand: [number, number, number, number];
}

const NEUTRAL_POSE: LeftArmPoseTarget = {
  shoulderFlexionX: 1.22,
  shoulderAbductionZ: 0.22,
  elbowBendY: 0.82,
  indexCurlZ: 0.32,
};

// Cumulative world-space bind quaternions of RightShoulder / LeftShoulder in brunette-t.glb
const RIGHT_SHOULDER_WORLD_BIND: readonly [number, number, number, number] = normalizeQuat([
  0.4117063, -0.5591579, 0.5360453, 0.4800998,
]);
const LEFT_SHOULDER_WORLD_BIND: readonly [number, number, number, number] = normalizeQuat([
  0.4117035, 0.5591605, -0.5360426, 0.4801021,
]);

function clamp(value: number, min: number, max: number): number {
  return Math.min(max, Math.max(min, value));
}

function normalizeVec(
  v: readonly [number, number, number],
  fallback: readonly [number, number, number],
): [number, number, number] {
  const len = Math.hypot(v[0], v[1], v[2]);
  if (len > 1e-5 && Number.isFinite(len)) {
    return [v[0] / len, v[1] / len, v[2] / len];
  }
  const flen = Math.hypot(fallback[0], fallback[1], fallback[2]) || 1;
  return [fallback[0] / flen, fallback[1] / flen, fallback[2] / flen];
}

function cross(
  a: readonly [number, number, number],
  b: readonly [number, number, number],
): [number, number, number] {
  return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
}

function dot(a: readonly [number, number, number], b: readonly [number, number, number]): number {
  return a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
}

function normalizeQuat(
  q: readonly [number, number, number, number],
): [number, number, number, number] {
  const len = Math.hypot(q[0], q[1], q[2], q[3]) || 1;
  return [q[0] / len, q[1] / len, q[2] / len, q[3] / len];
}

function mulQuat(
  a: readonly [number, number, number, number],
  b: readonly [number, number, number, number],
): [number, number, number, number] {
  const [ax, ay, az, aw] = a;
  const [bx, by, bz, bw] = b;
  return normalizeQuat([
    aw * bx + ax * bw + ay * bz - az * by,
    aw * by - ax * bz + ay * bw + az * bx,
    aw * bz + ax * by - ay * bx + az * bw,
    aw * bw - ax * bx - ay * by - az * bz,
  ]);
}

function conjQuat(q: readonly [number, number, number, number]): [number, number, number, number] {
  return [-q[0], -q[1], -q[2], q[3]];
}

function basisToQuaternion(
  desiredY: readonly [number, number, number],
  desiredZHint: readonly [number, number, number],
): [number, number, number, number] {
  const y = normalizeVec(desiredY, [0, 1, 0]);
  let zHint = normalizeVec(desiredZHint, [0, 0, 1]);

  if (Math.abs(dot(y, zHint)) > 0.985) {
    zHint = Math.abs(y[2]) < 0.9 ? [0, 0, 1] : [1, 0, 0];
  }

  const x = normalizeVec(cross(y, zHint), [1, 0, 0]);
  const z = normalizeVec(cross(x, y), [0, 0, 1]);

  const m00 = x[0],
    m10 = x[1],
    m20 = x[2];
  const m01 = y[0],
    m11 = y[1],
    m21 = y[2];
  const m02 = z[0],
    m12 = z[1],
    m22 = z[2];

  const trace = m00 + m11 + m22;
  if (trace > 0) {
    const s = Math.sqrt(trace + 1) * 2;
    return normalizeQuat([(m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, 0.25 * s]);
  }
  if (m00 > m11 && m00 > m22) {
    const s = Math.sqrt(1 + m00 - m11 - m22) * 2;
    return normalizeQuat([0.25 * s, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s]);
  }
  if (m11 > m22) {
    const s = Math.sqrt(1 + m11 - m00 - m22) * 2;
    return normalizeQuat([(m01 + m10) / s, 0.25 * s, (m12 + m21) / s, (m02 - m20) / s]);
  }
  const s = Math.sqrt(1 + m22 - m00 - m11) * 2;
  return normalizeQuat([(m02 + m20) / s, (m12 + m21) / s, 0.25 * s, (m10 - m01) / s]);
}

/**
 * Solves glTF local quaternions for Arm, ForeArm, and Hand on brunette-t.glb
 * so elbows rest cleanly below the shoulders and hands always remain in front of the torso.
 */
export function solveLimbQuaternions(
  side: 'left' | 'right',
  pose: LeftArmPoseTarget,
): LimbQuaternions {
  const isLeft = side === 'left';
  const sign = isLeft ? 1 : -1;
  const shoulderWorld = isLeft ? LEFT_SHOULDER_WORLD_BIND : RIGHT_SHOULDER_WORLD_BIND;

  // Lower shoulderFlexionX lifts arm slightly forward without raising elbows awkwardly.
  const raiseRatio = clamp(
    (NEUTRAL_POSE.shoulderFlexionX - pose.shoulderFlexionX) / 0.85,
    -0.25,
    1,
  );
  const lateralSwing = clamp(
    pose.shoulderAbductionZ - NEUTRAL_POSE.shoulderAbductionZ,
    -0.35,
    0.35,
  );

  const upperDir = normalizeVec(
    [
      sign * (0.18 + Math.max(0, -lateralSwing) * 0.22),
      -0.96 + Math.max(0, raiseRatio) * 0.14,
      clamp(0.14 + Math.max(0, raiseRatio) * 0.24, 0.08, 0.45),
    ],
    [sign * 0.18, -0.96, 0.14],
  );

  const elbowRaise = clamp((pose.elbowBendY - 0.55) / 1.0, 0, 1);
  const foreDir = normalizeVec(
    [
      -sign * clamp(0.22 - lateralSwing * 0.35, 0.05, 0.48),
      clamp(0.08 + elbowRaise * 0.68, -0.1, 0.86),
      clamp(0.96 - elbowRaise * 0.38, 0.45, 0.98),
    ],
    [-sign * 0.24, 0.12, 0.96],
  );

  const palmNormal = normalizeVec(
    [-sign * (0.92 - elbowRaise * 0.55), 0.2 - elbowRaise * 0.45, 0.32 + elbowRaise * 0.55],
    [-sign * 0.92, 0.22, 0.32],
  );

  let z1Hint: readonly [number, number, number] = [-foreDir[0], -foreDir[1], -foreDir[2]];
  if (Math.abs(dot(upperDir, z1Hint)) > 0.94) {
    z1Hint = [sign * 0.3, 0, -1];
  }

  const armWorld = basisToQuaternion(upperDir, z1Hint);
  const foreWorld = basisToQuaternion(foreDir, palmNormal);
  const handWorld = foreWorld;

  return {
    arm: mulQuat(conjQuat(shoulderWorld), armWorld),
    foreArm: mulQuat(conjQuat(armWorld), foreWorld),
    hand: mulQuat(conjQuat(foreWorld), handWorld),
  };
}

/**
 * Maps echoed left-hand world landmarks (21 points x 3 floats in meters)
 * to anatomical upper-limb pose parameters for brunette-t.glb.
 */
export function mapLeftHandEchoToPoseTarget(
  leftHandWorldLandmarks: readonly number[],
): LeftArmPoseTarget {
  if (leftHandWorldLandmarks.length < 63) {
    return NEUTRAL_POSE;
  }

  // Landmark 0 = wrist; Landmark 8 = index finger tip; Landmark 5 = index MCP
  const wristX = leftHandWorldLandmarks[0] ?? 0;
  const wristY = leftHandWorldLandmarks[1] ?? 0;
  const indexMcpX = leftHandWorldLandmarks[5 * 3] ?? 0;
  const indexMcpY = leftHandWorldLandmarks[5 * 3 + 1] ?? 0;
  const indexTipX = leftHandWorldLandmarks[8 * 3] ?? 0;
  const indexTipY = leftHandWorldLandmarks[8 * 3 + 1] ?? 0;

  const dx = indexTipX - indexMcpX;
  const dy = indexTipY - indexMcpY;
  const fingerReach = Math.hypot(dx, dy);

  // MediaPipe world Y grows downward; raising hand gives negative wristY
  const raiseAmount = clamp(-wristY * 1.4, -0.35, 0.95);
  const lateralSwing = clamp(wristX * 1.0, -0.35, 0.35);

  return {
    shoulderFlexionX: clamp(NEUTRAL_POSE.shoulderFlexionX - raiseAmount * 0.65, 0.45, 1.45),
    shoulderAbductionZ: clamp(NEUTRAL_POSE.shoulderAbductionZ + lateralSwing * 0.55, -0.15, 0.6),
    elbowBendY: clamp(NEUTRAL_POSE.elbowBendY + raiseAmount * 0.72, 0.5, 1.6),
    indexCurlZ: clamp(1.15 - fingerReach * 7.5, 0.08, 1.2),
  };
}

export function getNeutralLeftArmPose(): LeftArmPoseTarget {
  return NEUTRAL_POSE;
}
