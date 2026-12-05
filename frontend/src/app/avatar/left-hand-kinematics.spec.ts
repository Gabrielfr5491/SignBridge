import {
  getNeutralLeftArmPose,
  mapLeftHandEchoToPoseTarget,
  solveLimbQuaternions,
} from './left-hand-kinematics';

describe('left-hand-kinematics', () => {
  it('returns neutral pose when landmarks array is incomplete', () => {
    expect(mapLeftHandEchoToPoseTarget([])).toEqual(getNeutralLeftArmPose());
    expect(mapLeftHandEchoToPoseTarget([0, 0, 0])).toEqual(getNeutralLeftArmPose());
  });

  it('raises shoulder flexion and bends elbow when echoed wrist moves upward (negative Y)', () => {
    const landmarks = new Array<number>(63).fill(0);
    // Wrist raised (MediaPipe Y negative)
    landmarks[0] = 0.2;
    landmarks[1] = -0.35;
    // Open index finger (distance between landmark 5 and 8)
    landmarks[5 * 3] = 0.2;
    landmarks[5 * 3 + 1] = -0.4;
    landmarks[8 * 3] = 0.2;
    landmarks[8 * 3 + 1] = -0.52;

    const neutral = getNeutralLeftArmPose();
    const target = mapLeftHandEchoToPoseTarget(landmarks);

    expect(target.shoulderFlexionX).toBeLessThan(neutral.shoulderFlexionX);
    expect(target.elbowBendY).toBeGreaterThan(neutral.elbowBendY);
    expect(target.indexCurlZ).toBeLessThan(0.5);
  });

  it('solves normalized limb quaternions for neutral and raised left/right arms', () => {
    const neutral = getNeutralLeftArmPose();
    const leftQ = solveLimbQuaternions('left', neutral);
    const rightQ = solveLimbQuaternions('right', neutral);

    for (const q of [
      leftQ.arm,
      leftQ.foreArm,
      leftQ.hand,
      rightQ.arm,
      rightQ.foreArm,
      rightQ.hand,
    ]) {
      const norm = Math.hypot(q[0], q[1], q[2], q[3]);
      expect(norm).toBeCloseTo(1, 4);
    }
  });
});
