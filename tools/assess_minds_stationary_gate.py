"""Controlled frozen/jittered-frame rejection experiment for the MINDS research model.

The control windows are made from real frames but are synthetic stationary
negatives. This is not evidence on natural idle, arbitrary unknown signs or
physical camera use. Reuses the earlier signer split for exploratory tests.
"""
import argparse
import json
from pathlib import Path

import numpy as np
import torch
from torch.utils.data import TensorDataset

from train_minds_landmarks import POSE_SIZE,HAND_SIZE,FRAMES,read_sequences,score
from train_minds_robust import MotionClassifier


def motion_score(x):
    spans = []
    # Wrist, elbow and head trajectory; include body motion only as evidence
    # of movement, never as a linguistic interpretation.
    spans.extend((np.quantile(x[:, :POSE_SIZE], .9, axis=0) - np.quantile(x[:, :POSE_SIZE], .1, axis=0)).tolist())
    for start in (POSE_SIZE, POSE_SIZE+HAND_SIZE):
        obs = x[x[:,start]>.5,start+1:start+HAND_SIZE]
        if len(obs)>=6:
            spans.extend((np.quantile(obs,.9,axis=0)-np.quantile(obs,.1,axis=0)).tolist())
    return max(spans,default=0.)


def jittered_frozen(x, seed):
    rng=np.random.default_rng(seed)
    result=np.repeat(x[len(x)//2:len(x)//2+1],len(x),axis=0)
    result[:,:POSE_SIZE]+=rng.normal(0,.01,result[:,:POSE_SIZE].shape)
    for start in (POSE_SIZE,POSE_SIZE+HAND_SIZE):
        if result[0,start]>.5:
            result[:,start+1:start+HAND_SIZE]+=rng.normal(0,.01,result[:,start+1:start+HAND_SIZE].shape)
    return result.astype(np.float32)


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument("--data",type=Path,required=True)
    parser.add_argument("--model",type=Path,required=True);parser.add_argument("--out",type=Path,required=True);a=parser.parse_args()
    torch.set_num_threads(4);torch.set_num_interop_threads(1)
    rows, labels,_=read_sequences(a.data);persons=sorted({person for _,_,person in rows});held=3 if len(persons)>=10 else 2
    classes=sorted(labels);lookup={c:i for i,c in enumerate(classes)}
    checkpoint=torch.load(a.model,weights_only=True,map_location="cpu")
    model=MotionClassifier(len(classes));model.load_state_dict(checkpoint["state_dict"])
    def arrays(signers):
        subset=[(x,lookup[y]) for x,y,p in rows if p in signers]
        real=np.stack([x for x,_ in subset]);labels=np.array([y for _,y in subset]);controls=np.stack([jittered_frozen(x,42+i) for i,x in enumerate(real)])
        return real,labels,controls
    valid,_,controls=arrays(persons[-(held+2):-held])
    v=np.array([motion_score(x) for x in valid]);c=np.array([motion_score(x) for x in controls])
    eligible=[t for t in np.arange(.02,.501,.01) if (v>=t).mean()>=.97 and (c>=t).mean()<=.05]
    threshold=float(max(eligible)) if eligible else None
    real,y,negative=arrays(persons[-held:]);tm=np.array([motion_score(x) for x in real]);nm=np.array([motion_score(x) for x in negative])
    data=TensorDataset(torch.from_numpy(real),torch.tensor(y));_,p,_,conf=score(model,data)
    if threshold is None:
        result={"status":"no qualifying validation threshold","test_reused":True}
    else:
        passed=tm>=threshold;accepted=passed & (conf>=.5)
        result={"threshold":threshold,"validation_real_pass":int((v>=threshold).sum()),"validation_real_count":len(v),
                "validation_control_pass":int((c>=threshold).sum()),"validation_control_count":len(c),
                "test_real_pass":int(passed.sum()),"test_real_count":len(real),
                "test_accepted_combined":int(accepted.sum()),"test_correct_accepted":int(((p==y)&accepted).sum()),
                "test_synthetic_stationary_pass":int((nm>=threshold).sum()),"test_synthetic_stationary_count":len(nm),
                "test_reused":True,"production_ready":False}
    a.out.write_text(json.dumps(result,indent=2));print(json.dumps(result),flush=True)
if __name__=="__main__":main()
