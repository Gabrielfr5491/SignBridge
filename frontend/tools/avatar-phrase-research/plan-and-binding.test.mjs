import test from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import {planPhrase} from './phrase-plan.mjs';
import {bindClipToScene} from './bind-clip.mjs';

// Deliberately synthetic labels, not signed language claims or corpus records.
const fixture={phrases:{'Teste?':[
  {gloss:'FIXTURE_A',path:'test/A.json'},
  {gloss:'FIXTURE_NON_MANUAL',path:'test/B.json'},
]}};
test('reference lookup preserves exact order and annotation',()=>{
 const result=planPhrase(' Teste? ',fixture);
 assert.deepEqual(result.items.map(x=>x.gloss),['FIXTURE_A','FIXTURE_NON_MANUAL']);
 assert.equal(result.status,'EXPERIMENTAL_UNREVIEWED');
 result.items[0].gloss='changed';
 assert.equal(fixture.phrases['Teste?'][0].gloss,'FIXTURE_A');
});
test('no punctuation changes, fuzzy guessing, or regional substitution',()=>{
 for(const phrase of ['Teste.','Teste','teste?','Outra?','constructor'])assert.equal(planPhrase(phrase,fixture),null);
 assert.equal(planPhrase('Teste?',fixture,'ASL-US'),null);
 assert.equal(planPhrase('Teste?',fixture,'LIBRAS-BA'),null);
});
function mesh(name){
 const geo=new THREE.BufferGeometry();geo.setAttribute('position',new THREE.Float32BufferAttribute([0,0,0,1,0,0,0,1,0],3));
 const attr=new THREE.Float32BufferAttribute([0,0,0,0,0,0,0,.1,0],3);attr.name='shape';
 geo.morphAttributes.position=[attr];
 const m=new THREE.Mesh(geo,new THREE.MeshBasicMaterial());m.name=name;return m;
}
function clip(track){
 return new THREE.AnimationClip('fixture',1,[new THREE.NumberKeyframeTrack(track,[0,1],[0,.8])]);
}
test('multi-primitive mesh group animates each actual morph target, with source untouched',()=>{
 const scene=new THREE.Group();const parent=new THREE.Group();parent.name='face';
 const a=mesh('partA'),b=mesh('partB');parent.add(a,b);scene.add(parent);
 const source=clip('face.morphTargetInfluences[shape]');
 const bound=bindClipToScene(source,scene);
 assert.equal(bound.remapped,1);assert.equal(bound.clip.tracks.length,2);
 assert.equal(source.tracks[0].name,'face.morphTargetInfluences[shape]');
 const mixer=new THREE.AnimationMixer(scene);mixer.clipAction(bound.clip).play();mixer.update(.5);
 assert.ok(Math.abs(a.morphTargetInfluences[0]-.4)<1e-5);
 assert.ok(Math.abs(b.morphTargetInfluences[0]-.4)<1e-5);
});
test('direct morph target mesh and missing nodes/targets',()=>{
 const scene=new THREE.Group();scene.add(mesh('face'));
 assert.equal(bindClipToScene(clip('face.morphTargetInfluences[shape]'),scene).clip.tracks.length,1);
 assert.throws(()=>bindClipToScene(clip('face.morphTargetInfluences[absent]'),scene),/Morph ausente/);
 assert.throws(()=>bindClipToScene(clip('absent.morphTargetInfluences[shape]'),scene),/Nó não encontrado/);
});
test('nonfacial tracks retain their intended target',()=>{
 const scene=new THREE.Group();const bone=new THREE.Bone();bone.name='arm';scene.add(bone);
 const source=new THREE.AnimationClip('fixture',1,[new THREE.QuaternionKeyframeTrack('arm.quaternion',[0,1],[0,0,0,1,0,0,1,0])]);
 const bound=bindClipToScene(source,scene);
 assert.equal(bound.remapped,0);assert.equal(bound.clip.tracks[0].name,'arm.quaternion');
});
