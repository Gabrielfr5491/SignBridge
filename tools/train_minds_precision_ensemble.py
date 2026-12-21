"""Research-only multi-view classification, with signer-disjoint calibration.

Real isolated MINDS landmarks; composed turns are not natural Libras.
Mask-specific preprocessing and conservative rejection. No weights saved.
"""
import argparse
import json
from pathlib import Path
import numpy as np
from scipy.spatial.distance import cdist
from sklearn.preprocessing import StandardScaler
from sklearn.decomposition import PCA
from sklearn.svm import SVC
from train_minds_segmental_open_set_v2 import (
    POSE_SIZE,HAND_SIZE,read_sequences,jitter_clip,resample,motion,windows,
    decode_from_scores,make_turns,summarize,tune,OUTLIER_NAMES,VAL_UNKNOWN_NAMES,
    TEST_UNKNOWN_NAMES,WindowModel,descriptor,decode,
)

def interp_hand(side):
    """Interpolate observed hand shape within the clip; reliability gates later.
    Never use binary presence itself as a classification feature."""
    actual=side[:,0]>.5
    if not actual.any():
        return np.zeros((len(side),HAND_SIZE-3),np.float32)
    idx=np.flatnonzero(actual); shape=side[:,3:]
    return np.stack([np.interp(np.arange(len(side)),idx,shape[idx,j])
                     for j in range(shape.shape[1])],axis=1).astype(np.float32)

def pool(z):
    a=resample(z,12)
    d=np.diff(a,axis=0)
    return np.r_[a.ravel(),d.mean(0),np.abs(d).mean(0),a.std(0)]

def views(x):
    x=np.asarray(x,np.float32)
    body=x[:,:POSE_SIZE].reshape(-1,9,2)
    # Preserve both wrists and original left/right direction. Shoulder motion
    # is normalized by frame_features; use stable wrist trajectories despite
    # hand landmarker gaps.
    pos=np.c_[body.reshape(len(x),-1),body[:,5]-body[:,6],
              body[:,5]-body[:,3],body[:,6]-body[:,4]]
    shapes=[]; reliability=[]
    for k in (POSE_SIZE,POSE_SIZE+HAND_SIZE):
        h=x[:,k:k+HAND_SIZE]
        reliability.append(float((h[:,0]>.5).mean()))
        sh=interp_hand(h).reshape(-1,21,3)
        # Hand geometry complements coordinates without encoding visibility.
        tips=sh[:,[4,8,12,16,20],:]
        pairs=np.stack([np.linalg.norm(tips[:,i]-tips[:,j],axis=1) for i in range(5) for j in range(i+1,5)],axis=1)
        lengths=np.linalg.norm(tips,axis=2)
        shapes.append(np.c_[sh.reshape(len(x),-1),pairs,lengths])
    # Independent body/trajectory and complementary hand-shape representations.
    return [pool(pos),np.r_[pool(pos),pool(shapes[0]),pool(shapes[1])],
            np.r_[pool(pos),pool(shapes[1])]], reliability

def gap_augmentation(x,rng):
    z=jitter_clip(resample(x,int(rng.integers(24,53))),rng)
    # Random short contiguous dropouts; no fabricated labels, no full
    # permanent hand-removal for signs that may be genuinely bimanual.
    for s in (POSE_SIZE,POSE_SIZE+HAND_SIZE):
        if rng.random()<.65:
            n=max(2,int(len(z)*rng.uniform(.08,.28))); i=int(rng.integers(0,len(z)-n+1))
            z[i:i+n,s:s+HAND_SIZE]=0
    return z

class Stream:
    def __init__(self,x,y,ref,labels,persons,seed):
        self.scaler=StandardScaler().fit(x)
        self.pca=PCA(n_components=min(48,len(x)-1,x.shape[1]),
                     random_state=seed,svd_solver='randomized').fit(self.scaler.transform(x).clip(-7,7))
        self.model=SVC(C=6,gamma='scale',class_weight='balanced',probability=True,random_state=seed).fit(self.transform(x),y)
        self.refs=self.transform(ref); self.labels=labels; self.radii={}
        for c in set(labels):
            m=labels==c; D=cdist(self.refs[m],self.refs[m])
            D[persons[m,None]==persons[m][None,:]]=np.inf
            self.radii[c]=max(1e-6,float(np.median(D.min(1))))
    def transform(self,x):return self.pca.transform(self.scaler.transform(x).clip(-7,7))
    def predict(self,x):
        z=self.transform(x); p=self.model.predict_proba(z)
        return z,p
    def ratio(self,z,labels):
        d=np.full(len(z),np.inf)
        for c,r in self.radii.items():
            m=labels==c
            if m.any():d[m]=cdist(z[m],self.refs[self.labels==c]).min(1)/r
        return d

class Ensemble:
    def __init__(self,rows,known,exposure,seed):
        rng=np.random.default_rng(seed)
        orig=[(x,c,p) for x,c,p in rows if c in known]
        refs=[views(x)[0] for x,_,_ in orig]
        labels=np.array([c for _,c,_ in orig]); persons=np.array([p for _,_,p in orig])
        xs=[]; ys=[]
        for x,c,p in rows:
            if c not in known+exposure:continue
            for v in [x]+[gap_augmentation(x,rng) for _ in range(5)]:
                xs.append(views(v)[0]);ys.append(c if c in known else 0)
        ys=np.array(ys); self.streams=[]
        for i in range(3):
            self.streams.append(Stream(np.stack([a[i] for a in xs]),ys,
                                       np.stack([a[i] for a in refs]),labels,persons,seed+i))
        self.classes=self.streams[0].model.classes_
        assert all(np.array_equal(self.classes,s.model.classes_) for s in self.streams)
        self.training_count=len(ys)
    def predict(self,clips):
        f=[views(x) for x in clips]; zs=[]; probs=[]
        for i,s in enumerate(self.streams):
            z,p=s.predict(np.stack([a[0][i] for a in f]));zs.append(z);probs.append(p)
        reliability=np.asarray([a[1] for a in f])
        # Weight hand views by detection reliability; body remains available.
        w=np.c_[np.full(len(f),.30),.45*(.2+.8*reliability.mean(1)),.25*(.2+.8*reliability[:,1])]
        w/=w.sum(1,keepdims=True)
        p=(np.stack(probs,axis=1)*w[:,:,None]).sum(1)
        pick=p.argmax(1); lab=self.classes[pick]; conf=p[np.arange(len(p)),pick]
        ratios=np.stack([s.ratio(z,lab) for s,z in zip(self.streams,zs)],axis=1)
        # Distinct view agreement is reflected in confidence; it may be
        # lowered but never boosted by the reliability/consensus gate.
        vote=np.stack([v.argmax(1)==pick for v in probs],axis=1)
        agree=(vote*w).sum(1)
        confidence=conf*(.55+.45*agree)
        ratio=(ratios*w).sum(1)
        return lab,confidence,ratio

def predict_decoded(x,model):
    g,e=windows(len(x))
    if not e or motion(x).max(initial=0)<.018:return []
    pred=model.predict([x[a:b] for _,_,a,b in e])
    return decode_from_scores(x,g,e,*pred)

def gap_control(x):
    z=x.copy(); n=max(2,len(x)//4); s=POSE_SIZE+HAND_SIZE
    z[len(x)//2:len(x)//2+n,s:s+HAND_SIZE]=0
    return z

def fold(raw,classes,n,count):
    ps=sorted({p for _,_,p in raw});pairs=[ps[i:i+2] for i in range(0,8,2)]
    te=pairs[n];va=pairs[(n+1)%4];tr=[p for p in ps if p not in te+va]
    named={v:k for k,v in classes.items()}
    exposure=sorted(named[v] for v in OUTLIER_NAMES)
    vu=sorted(named[v] for v in VAL_UNKNOWN_NAMES);tu=sorted(named[v] for v in TEST_UNKNOWN_NAMES)
    known=sorted(set(classes)-set(exposure+vu+tu))
    rows=lambda pp:[(x,c,p) for x,c,p in raw if p in pp]
    vv=make_turns(rows(va),known,vu,count,8011+n,'validation')
    tt=make_turns(rows(te),known,tu,count,8021+n,'test')
    result={'fold':n,'train_signers':len(tr),'val_signers':len(va),'test_signers':len(te),'modes':{}}
    for mode in ('baseline','ensemble','ensemble_with_outliers'):
        model=WindowModel(rows(tr),known,exposure,9001+n,False) if mode=='baseline' else Ensemble(rows(tr),known,exposure if mode=='ensemble_with_outliers' else [],9001+n)
        dec=decode if mode=='baseline' else predict_decoded
        predict=(lambda a:model.predict(np.stack([descriptor(x) for x in a]))) if mode=='baseline' else model.predict
        v=[(kind,ref,dec(x,model)) for x,ref,kind,_ in vv]
        t=[(kind,ref,dec(x,model)) for x,ref,kind,_ in tt]
        sel,diag=tune(v)
        known_clips=[(x,c) for x,c,p in rows(te) if c in known]; y=np.array([c for x,c in known_clips])
        pred=predict([x for x,c in known_clips])[0]; drop=predict([gap_control(x) for x,c in known_clips])[0]
        info={'test_raw':summarize(t,0,99),'validation_gate':sel,'test_gate':summarize(t,*sel[0]) if sel else None,
              'validation_diagnostic':diag,'test_diagnostic':summarize(t,*diag[0]),
              'isolated_test':{'n':len(y),'correct':int((pred==y).sum()),'drop_right_correct':int((drop==y).sum())}}
        result['modes'][mode]=info;print(json.dumps({'fold':n,'mode':mode,**info}),flush=True)
    return result

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--data',type=Path,required=True);p.add_argument('--out',type=Path,required=True);p.add_argument('--folds',type=int,default=4);p.add_argument('--turns',type=int,default=60)
    args=p.parse_args();raw,classes,skips=read_sequences(args.data)
    if min(classes)==0:raw=[(x,c+1,p) for x,c,p in raw];classes={c+1:n for c,n in classes.items()}
    if len(raw)!=800 or len(classes)!=20:raise ValueError(f'Unexpected source: {len(raw)} clips, {len(classes)} signs')
    result={'research_only':True,'not_natural_conversation':True,'reused_corpus':True,'n_clips':len(raw),'skipped':skips,'folds':[]}
    for i in range(args.folds):
        result['folds'].append(fold(raw,classes,i,args.turns));args.out.write_text(json.dumps(result,indent=2))
