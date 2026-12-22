import * as THREE from 'three';
import { SignPlayer, readSignClip, versionedClipUrl } from './sign-player';

const FRAME = 1 / 60;

/** Sinal que sobe a mão até `height` (0,6 s), segura até 1,4 s e desce até 2 s. */
function signGltf(height: number, face: Record<string, number[]> = {}) {
  const clip = new THREE.AnimationClip('sinal', 2, [
    new THREE.VectorKeyframeTrack(
      'hand.position',
      [0, 0.6, 1.4, 2],
      [0, 0, 0, 0, height, 0, 0, height, 0, 0, 0, 0],
    ),
  ]);
  const extras = { signStart: 0.6, signEnd: 1.4, faceFps: 1, face };
  return { animations: [clip], parser: { json: { animations: [{ extras }] } } };
}

function setup() {
  const root = new THREE.Group();
  const hand = new THREE.Object3D();
  hand.name = 'hand';
  root.add(hand);
  const player = new SignPlayer(root);
  const run = (seconds: number, onFrame?: () => void) => {
    for (let t = 0; t < seconds; t += FRAME) {
      player.update(FRAME);
      onFrame?.();
    }
  };
  return { hand, player, run };
}

describe('SignPlayer', () => {
  it('chains signs without lowering the hands between them', () => {
    const { hand, player, run } = setup();
    player.play(readSignClip(signGltf(1)), 0.25);
    while (!player.isSignDone) player.update(FRAME);
    expect(hand.position.y).toBeCloseTo(1, 2);

    let lowest = Infinity;
    player.play(readSignClip(signGltf(1)), 0.25);
    run(0.6, () => (lowest = Math.min(lowest, hand.position.y)));
    expect(lowest).toBeGreaterThan(0.75);
    expect(player.isSignDone).toBe(false);
  });

  it('raises and lowers the hands without jumping', () => {
    const { hand, player, run } = setup();
    let previous = 0;
    let biggestStep = 0;
    const measure = () => {
      biggestStep = Math.max(biggestStep, Math.abs(hand.position.y - previous));
      previous = hand.position.y;
    };
    player.play(readSignClip(signGltf(1)), 0.25);
    while (!player.isSignDone) {
      player.update(FRAME);
      measure();
    }
    player.release();
    expect(player.isResting).toBe(false);
    run(1, measure);

    expect(player.isResting).toBe(true);
    expect(hand.position.y).toBeCloseTo(0, 3);
    expect(biggestStep).toBeLessThan(0.1);
  });

  it('follows the face of the sign and relaxes it afterwards', () => {
    const { player, run } = setup();
    player.setSentenceFace([0, 0.5]);
    player.play(readSignClip(signGltf(1, { eyeBlinkLeft: [0.8, 0.8, 0.8], naoExiste: [1] })), 0.25);
    run(0.8);
    expect(player.faceWeights[0]).toBeCloseTo(0.8, 2);
    expect(player.faceWeights[1]).toBeCloseTo(0.5, 2);

    player.setSentenceFace([]);
    player.release();
    run(0.5);
    expect(Math.max(...player.faceWeights)).toBeLessThan(0.01);
  });

  it('plays slower when asked', () => {
    const { player, run } = setup();
    player.speed = 0.5;
    player.play(readSignClip(signGltf(1)), 0.25);
    run(1.2);
    expect(player.isSignDone).toBe(false);
    run(1.3);
    expect(player.isSignDone).toBe(true);
  });

  it('plays a clip without sign marks from start to end', () => {
    const gltf = signGltf(1);
    const sign = readSignClip({ animations: gltf.animations, parser: { json: {} } });
    expect(sign.start).toBe(0);
    expect(sign.end).toBeCloseTo(1.78);
    expect(() => readSignClip({ animations: [], parser: { json: {} } })).toThrow();
  });

  it('asks for the current sign library, not a copy cached by the browser', () => {
    expect(versionedClipUrl('http://x/api/clips/letters/a.glb?locale=LIBRAS-BR')).toMatch(
      /a\.glb\?locale=LIBRAS-BR&v=\d+$/,
    );
    expect(versionedClipUrl('/api/clips/signs/OI.glb')).toMatch(/OI\.glb\?v=\d+$/);
    expect(versionedClipUrl('/api/training/clips/x.glb')).toBe('/api/training/clips/x.glb');
  });
});
