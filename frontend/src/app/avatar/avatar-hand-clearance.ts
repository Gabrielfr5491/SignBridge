import * as THREE from 'three';

type FindBone = (name: string) => THREE.Bone | undefined;

interface ArmProbe {
  forearm: THREE.Bone;
  hand: THREE.Bone;
  points: readonly THREE.Bone[];
  rawForearm: THREE.Quaternion;
  rawHand: THREE.Quaternion;
  corrected: boolean;
}

// Coordinates in brunette-t.glb's neutral avatar space, fitted to shirt and face bounds.
// The mesh surface itself is not a collider: keep a shallow contact band for signs that touch it.
const TORSO = { x: 0.168, y: 0.235, z: 0.105, frontOffset: 0.035, heightOffset: -0.115 };
const HEAD = { x: 0.088, y: 0.132, z: 0.108, frontOffset: 0.025, heightOffset: 0.062 };
const CONTACT_BAND = 0.009;
const MAX_ROTATION = 0.53;

/** Needed forward displacement for an interior probe; shallow contact and outside points are left alone. */
function interiorPush(point: THREE.Vector3, center: THREE.Vector3, shape: typeof TORSO): number {
  const u = (point.x - center.x) / shape.x;
  const v = (point.y - center.y - shape.heightOffset) / shape.y;
  const radial = 1 - u * u - v * v;
  if (radial <= 0) return 0;
  const radius = shape.z * Math.sqrt(radial);
  const depth = point.z - center.z - shape.frontOffset;
  if (depth <= -radius || depth >= radius - CONTACT_BAND) return 0;
  return radius - CONTACT_BAND * 0.5 - depth;
}

/**
 * Post-processes posed bones without translating joints, spreading the hands, or changing the
 * finger pose. Restore before each mixer update so the correction never accumulates.
 */
export class AvatarHandClearance {
  private readonly arms: ArmProbe[] = [];
  private readonly torsoBone: THREE.Bone | undefined;
  private readonly headBone: THREE.Bone | undefined;
  private readonly inverseRoot = new THREE.Matrix4();
  private readonly torsoCenter = new THREE.Vector3();
  private readonly headCenter = new THREE.Vector3();
  private readonly point = new THREE.Vector3();
  private readonly elbow = new THREE.Vector3();
  private readonly wrist = new THREE.Vector3();
  private readonly from = new THREE.Vector3();
  private readonly targetPoint = new THREE.Vector3();
  private readonly towards = new THREE.Vector3();
  private readonly parentWorld = new THREE.Quaternion();
  private readonly forearmWorld = new THREE.Quaternion();
  private readonly handWorld = new THREE.Quaternion();
  private readonly delta = new THREE.Quaternion();
  private readonly identity = new THREE.Quaternion();

  constructor(
    private readonly root: THREE.Object3D,
    findBone: FindBone,
  ) {
    this.torsoBone = findBone('Spine2');
    this.headBone = findBone('Head');
    for (const side of ['Left', 'Right']) {
      const forearm = findBone(`${side}ForeArm`);
      const hand = findBone(`${side}Hand`);
      if (!forearm || !hand || hand.parent !== forearm || !forearm.parent) continue;
      const joints = ['Thumb3', 'Index3', 'Middle3', 'Ring3', 'Pinky3']
        .map((finger) => findBone(`${side}Hand${finger}`))
        .filter((bone): bone is THREE.Bone => !!bone);
      this.arms.push({
        forearm,
        hand,
        points: [hand, ...joints],
        rawForearm: new THREE.Quaternion(),
        rawHand: new THREE.Quaternion(),
        corrected: false,
      });
    }
  }

  restore(): void {
    for (const arm of this.arms) {
      if (!arm.corrected) continue;
      arm.forearm.quaternion.copy(arm.rawForearm);
      arm.hand.quaternion.copy(arm.rawHand);
      arm.corrected = false;
    }
  }

  apply(): void {
    if (!this.arms.length || (!this.torsoBone && !this.headBone)) return;
    this.root.updateWorldMatrix(true, false);
    this.inverseRoot.copy(this.root.matrixWorld).invert();
    this.torsoBone?.getWorldPosition(this.torsoCenter).applyMatrix4(this.inverseRoot);
    this.headBone?.getWorldPosition(this.headCenter).applyMatrix4(this.inverseRoot);

    for (const arm of this.arms) {
      if (arm.corrected) continue;
      let push = 0;
      for (const probe of arm.points) {
        probe.getWorldPosition(this.point).applyMatrix4(this.inverseRoot);
        push = Math.max(
          push,
          this.torsoBone ? interiorPush(this.point, this.torsoCenter, TORSO) : 0,
          this.headBone ? interiorPush(this.point, this.headCenter, HEAD) : 0,
        );
      }
      if (push <= 0) continue;

      arm.forearm.getWorldPosition(this.elbow);
      arm.hand.getWorldPosition(this.wrist);
      this.from.subVectors(this.wrist, this.elbow);
      this.targetPoint.copy(this.wrist).applyMatrix4(this.inverseRoot);
      this.targetPoint.z += push;
      this.targetPoint.applyMatrix4(this.root.matrixWorld);
      this.towards.subVectors(this.targetPoint, this.elbow);
      if (this.from.lengthSq() < 1e-8 || this.towards.lengthSq() < 1e-8) continue;

      this.delta.setFromUnitVectors(this.from.normalize(), this.towards.normalize());
      const angle = 2 * Math.acos(Math.min(1, Math.abs(this.delta.w)));
      if (angle > MAX_ROTATION) this.delta.slerp(this.identity, 1 - MAX_ROTATION / angle);

      arm.rawForearm.copy(arm.forearm.quaternion);
      arm.rawHand.copy(arm.hand.quaternion);
      arm.hand.getWorldQuaternion(this.handWorld);
      arm.forearm.getWorldQuaternion(this.forearmWorld).premultiply(this.delta);
      arm.forearm.parent!.getWorldQuaternion(this.parentWorld).invert();
      arm.forearm.quaternion.copy(this.parentWorld.multiply(this.forearmWorld));
      arm.hand.quaternion.copy(this.forearmWorld.invert().multiply(this.handWorld));
      arm.corrected = true;
    }
  }
}
