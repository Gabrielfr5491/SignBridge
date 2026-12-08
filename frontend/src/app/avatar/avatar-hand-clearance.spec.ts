import * as THREE from 'three';
import { AvatarHandClearance } from './avatar-hand-clearance';

function pose(z: number, y = 1.3) {
  const root = new THREE.Group();
  const torso = new THREE.Bone();
  torso.position.set(0, 1.344, 0.007);
  const head = new THREE.Bone();
  head.position.set(0, 1.557, 0.025);
  const elbow = new THREE.Bone();
  elbow.position.set(0.25, y, z);
  const wrist = new THREE.Bone();
  wrist.position.x = -0.25;
  wrist.rotation.x = 0.25;
  elbow.add(wrist);
  root.add(torso, head, elbow);
  const index = new THREE.Bone();
  index.position.x = -0.035;
  wrist.add(index);
  const bones = new Map([
    ['Spine2', torso],
    ['Head', head],
    ['LeftForeArm', elbow],
    ['LeftHand', wrist],
    ['LeftHandIndex3', index],
  ]);
  return {
    root,
    elbow,
    wrist,
    index,
    guard: new AvatarHandClearance(root, (name) => bones.get(name)),
  };
}

const world = (bone: THREE.Bone): THREE.Vector3 => bone.getWorldPosition(new THREE.Vector3());

describe('AvatarHandClearance', () => {
  it.each([1.3, 1.62])(
    'removes a deep intersection near y=%s and preserves the hand shape',
    (y) => {
      const { elbow, wrist, index, guard } = pose(0.068, y);
      const rawWrist = world(wrist);
      const rawOrientation = wrist.getWorldQuaternion(new THREE.Quaternion());
      const rawFinger = index.quaternion.clone();
      guard.apply();
      expect(world(wrist).z).toBeGreaterThan(0.134);
      expect(world(wrist).distanceTo(world(elbow))).toBeCloseTo(0.25, 5);
      expect(rawOrientation.angleTo(wrist.getWorldQuaternion(new THREE.Quaternion()))).toBeLessThan(
        1e-6,
      );
      expect(index.quaternion.toArray()).toEqual(rawFinger.toArray());

      for (let i = 0; i < 4; i++) {
        guard.restore();
        expect(world(wrist).distanceTo(rawWrist)).toBeLessThan(1e-6);
        guard.apply();
        expect(world(wrist).z).toBeGreaterThan(0.134);
      }
    },
  );

  it('does not move a shallow touch on the torso', () => {
    const { wrist, guard } = pose(0.142);
    const before = world(wrist);
    guard.apply();
    expect(world(wrist).distanceTo(before)).toBeLessThan(1e-6);
  });

  it('keeps a hand beside the face unchanged', () => {
    const { wrist, guard } = pose(0.07, 1.62);
    wrist.position.x = -0.12;
    const before = world(wrist);
    guard.apply();
    expect(world(wrist).distanceTo(before)).toBeLessThan(1e-6);
  });

  it('uses avatar-local front when the whole avatar is rotated', () => {
    const { root, wrist, guard } = pose(0.07);
    root.rotation.y = Math.PI / 2;
    const before = world(wrist);
    guard.apply();
    expect(world(wrist).x).toBeGreaterThan(before.x + 0.05);
  });
});
