// Three GLTFLoader expands a multi-primitive mesh to a Group. The exported
// source name then resolves to the Group instead of its morph-capable children.
// Target every actual primitive that contains the exact named shape.
import * as THREE from 'three';
export function bindClipToScene(source, scene) {
  const tracks=[];
  let remapped=0;
  for (const original of source.tracks) {
    const parsed=THREE.PropertyBinding.parseTrackName(original.name);
    const target=THREE.PropertyBinding.findNode(scene,parsed.nodeName);
    if (!target) throw Error('Nó não encontrado '+original.name);
    if(parsed.propertyName==='morphTargetInfluences'){
      const candidates=[];
      const check=x=>{
        if(x.isMesh && x.morphTargetInfluences && x.morphTargetDictionary
            && Object.hasOwn(x.morphTargetDictionary,parsed.propertyIndex))candidates.push(x);
      };
      check(target);
      if(!candidates.length && target.isGroup)target.traverse(x=>{if(x!==target)check(x);});
      if(!candidates.length)throw Error('Morph ausente '+original.name);
      for(const mesh of candidates){
        const t=original.clone();
        t.name=mesh.uuid+'.morphTargetInfluences['+parsed.propertyIndex+']';
        tracks.push(t);
      }
      remapped++;
    }else{
      if(target[parsed.propertyName]==null)throw Error('Propriedade não encontrada '+original.name);
      tracks.push(original.clone());
    }
  }
  const result=new THREE.AnimationClip(source.name,source.duration,tracks,source.blendMode);
  if(!result.validate())throw Error('Clipe inválido '+source.name);
  return {clip:result,remapped};
}
