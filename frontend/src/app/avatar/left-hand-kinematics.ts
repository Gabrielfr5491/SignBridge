export interface LeftArmPoseTarget {
  shoulderFlexionX: number;
  shoulderAbductionZ: number;
  elbowBendY: number;
  indexCurlZ: number;
}

const NEUTRAL_POSE: LeftArmPoseTarget = {
  shoulderFlexionX: -0.25,
  shoulderAbductionZ: -1.15,
  elbowBendY: 0.45,
  indexCurlZ: 0.12,
};

function clamp(value: number, min: number, max: number): number {
  return Math.min(max, Math.max(min, value));
}

/**
 * Maps echoed left-hand world landmarks (21 points x 3 floats in meters)
 * to anatomical bone rotation deltas on the Ready Player Me / Mixamo avatar rig.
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
  const raiseAmount = clamp(-wristY * 1.4, -0.5, 0.9);
  const lateralSwing = clamp(wristX * 1.2, -0.6, 0.6);

  return {
    shoulderFlexionX: clamp(NEUTRAL_POSE.shoulderFlexionX - raiseAmount * 0.7, -1.35, 0.35),
    shoulderAbductionZ: clamp(NEUTRAL_POSE.shoulderAbductionZ + lateralSwing * 0.45, -1.45, -0.45),
    elbowBendY: clamp(NEUTRAL_POSE.elbowBendY + raiseAmount * 0.75, 0.1, 1.45),
    indexCurlZ: clamp(1.1 - fingerReach * 7.5, 0.05, 1.15),
  };
}

export function getNeutralLeftArmPose(): LeftArmPoseTarget {
  return NEUTRAL_POSE;
}
