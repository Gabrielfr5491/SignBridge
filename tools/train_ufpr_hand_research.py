"""UFPR hand-shape research: all PET partial coordinate files + all IN_2i JPEGs.
The official IN_2i source is cropped silhouette pairs, not natural sentences or RGB camera
frames. No raw signer data/weights are distributed or used for production.
"""
import argparse, hashlib, io, json, pickle, re, tarfile
from collections import Counter, defaultdict
from pathlib import Path
import numpy as np
from PIL import Image
from skimage.feature import hog
from sklearn.base import clone
from sklearn.metrics import accuracy_score, balanced_accuracy_score, confusion_matrix
from sklearn.model_selection import LeaveOneGroupOut
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler, Normalizer
from sklearn.svm import SVC
from sklearn.ensemble import ExtraTreesClassifier
from sklearn.neural_network import MLPClassifier
import joblib

class PrimitiveUnpickler(pickle.Unpickler):
    def find_class(self,module,name):raise ValueError('Object construction forbidden')
    def persistent_load(self,pid):raise ValueError('Persistent references forbidden')

def read_pet(directory):
    rows=[];files=sorted(directory.glob('partial_*.pickle'));fingerprints=set()
    if len(files)!=14:raise ValueError('expected all 14 participant files')
    for p in files:
        raw=p.read_bytes();digest=hashlib.sha256(raw).hexdigest()
        if digest in fingerprints or len(raw)>2_000_000:raise ValueError('duplicate or unexpectedly large file')
        fingerprints.add(digest);obj=PrimitiveUnpickler(io.BytesIO(raw)).load()
        if type(obj)!=dict or set(obj)!= {'features','labels'}:raise ValueError('unexpected format')
        x=np.asarray(obj['features'],dtype=np.float32);y=np.asarray(obj['labels']);
        if x.ndim!=2 or x.shape[1]!=64 or len(x)!=len(y) or not np.isfinite(x).all() or not np.isin(x[:,-1],[0,1]).all():raise ValueError('invalid landmarks')
        if set(y)!=set('ABCDEFGILMNOPQRSTUVWY'):raise ValueError('unexpected labels')
        rows.extend((f,l,p.stem) for f,l in zip(x,y))
    if len(rows)!=5801:raise ValueError('expected 5801 examples')
    x,y,g=zip(*rows);return np.stack(x),np.asarray(y),np.asarray(g)

def pet_features(x,mode):
    if mode=='raw':return x.copy()
    points=x[:,:63].reshape(-1,21,3).copy();points-=points[:,:1];scale=np.linalg.norm(points[:,9],axis=-1);scale=np.maximum(scale,1e-5);points/=scale[:,None,None]
    # Mirroring approximately aligns the hands; keep image-coordinate palm orientation.
    points[:,:,0]*=np.where(x[:,63]>0,-1,1)[:,None]
    base=points.reshape(-1,63)
    if mode=='geometry':return base
    idx,jdx=np.triu_indices(21,1);dist=np.linalg.norm(points[:,idx]-points[:,jdx],axis=-1)
    return np.concatenate([base,dist],axis=-1)

def silhouette(jpg):
    im=Image.open(io.BytesIO(jpg)).convert('L');a=np.array(im);mask=a>127
    if not mask.any():raise ValueError('empty hand silhouette')
    yy,xx=np.nonzero(mask);crop=Image.fromarray((mask[yy.min():yy.max()+1,xx.min():xx.max()+1]*255).astype('uint8'))
    crop.thumbnail((72,72),Image.Resampling.NEAREST);canvas=Image.new('L',(80,80));canvas.paste(crop,((80-crop.width)//2,(80-crop.height)//2));arr=np.asarray(canvas,dtype=np.float32)/255
    return np.concatenate([hog(arr,orientations=8,pixels_per_cell=(10,10),cells_per_block=(2,2),feature_vector=True),arr.mean(axis=0),arr.mean(axis=1),[crop.width/72,crop.height/72,arr.mean()]])

PAT=re.compile(r'^IN_2i/(C\d+)_0?(\d+)_(\d+)/cropped_out_(\d+)\.jpg$')
def read_in2i(path):
    grouped=defaultdict(list)
    with tarfile.open(path,'r:gz') as tar:
        for m in tar:
            if not m.isfile():continue
            match=PAT.fullmatch(m.name)
            if match is None or m.size>2_000_000:raise ValueError('unexpected archive member')
            g,repetition,label,frame=match.groups();f=tar.extractfile(m);grouped[(g,int(repetition),int(label))].append((int(frame),silhouette(f.read())))
    if len(grouped)!=610 or sum(map(len,grouped.values()))!=1220 or any(len(x)!=2 for x in grouped.values()):raise ValueError('incomplete silhouette dataset')
    a=[];b=[];y=[];groups=[]
    for (g,r,label),items in sorted(grouped.items()):
        items.sort(key=lambda e:e[0]);a.append(items[0][1]);b.append(items[1][1]);y.append(label);groups.append(g)
    return np.stack(a),np.stack(b),np.asarray(y),np.asarray(groups)

def assess(x,y,groups,model):
    result={'folds':[]};pred=np.empty_like(y)
    for train,test in LeaveOneGroupOut().split(x,y,groups):
        candidate=clone(model);candidate.fit(x[train],y[train]);p=candidate.predict(x[test]);pred[test]=p
        result['folds'].append({'signer_group':str(groups[test[0]]),'count':int(len(test)),'correct':int(sum(p==y[test]))})
    labels=sorted(set(y.tolist()));result.update(correct=int(sum(pred==y)),count=len(y),accuracy=float(accuracy_score(y,pred)),balanced_accuracy=float(balanced_accuracy_score(y,pred)),per_class={str(l):{'correct':int(sum((pred==y)&(y==l))),'count':int(sum(y==l))} for l in labels},confusion=confusion_matrix(y,pred,labels=labels).tolist());return result

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--pet',type=Path,required=True);p.add_argument('--in2i',type=Path,required=True);p.add_argument('--out',type=Path,required=True);a=p.parse_args();a.out.mkdir(parents=True,exist_ok=True)
    result={'research_only':True,'production_ready':False,'pet':{},'in2i':{}}
    x,y,g=read_pet(a.pet);result['pet']['samples']=len(y);result['pet']['groups']=len(set(g));result['pet']['classes']=sorted(set(y.tolist()))
    candidates=[('raw_svm','raw',make_pipeline(StandardScaler(),SVC(C=5,gamma='scale'))),('geometry_svm','geometry',make_pipeline(StandardScaler(),SVC(C=5,gamma='scale'))),('geometry_distances_svm','distance',make_pipeline(StandardScaler(),SVC(C=5,gamma='scale'))),('geometry_trees','geometry',ExtraTreesClassifier(n_estimators=150,min_samples_leaf=2,n_jobs=3,random_state=21))]
    for name,mode,model in candidates:
        f=pet_features(x,mode);m=assess(f,y,g,model);result['pet'][name]=m;print(name,m['correct'],m['count'],m['accuracy'],flush=True)
    # Refit all authorized examples for a private experimental checkpoint only.
    # Selection on this exploratory benchmark is not an independent validation.
    name,mode,model=max(candidates,key=lambda c:result['pet'][c[0]]['balanced_accuracy']);model.fit(pet_features(x,mode),y);joblib.dump({'research_only':True,'mode':mode,'model':model},a.out/'pet-alphabet-candidate.joblib');result['pet']['selected']=name
    front,side,y,g=read_in2i(a.in2i);result['in2i'].update(clips=len(y),images=len(y)*2,groups=len(set(g)),classes=sorted(set(y.tolist())))
    model=make_pipeline(Normalizer(),SVC(C=10,gamma='scale'))
    for name,f in [('first_view',front),('second_view',side),('paired_views',np.concatenate([front,side],axis=-1))]:
        m=assess(f,y,g,model);result['in2i'][name]=m;print(name,m['correct'],m['count'],m['accuracy'],flush=True)
    f=np.concatenate([front,side],axis=-1);model.fit(f,y);joblib.dump({'research_only':True,'mode':'paired_silhouettes','model':model},a.out/'in2i-handshape-candidate.joblib')
    (a.out/'metrics.json').write_text(json.dumps(result,indent=2));print('complete',flush=True)
if __name__=='__main__':main()
