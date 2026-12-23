"""Research on differing hand visibility across real MINDS signers.

Ablations are not valid language-preserving transformations for every sign.
The held-out source corpus has been inspected repeatedly: no independent audit.
No weights published and no identity recognition; aggregate tracking visibility.
"""
import argparse,json
from pathlib import Path
import numpy as np
from train_minds_segmental_open_set_v2 import read_sequences,POSE_SIZE,HAND_SIZE,WindowModel,descriptor
from assess_minds_full_vocabulary_svm import run

def drop_auxiliary_hand(x,side):
    z=x.copy()
    start=POSE_SIZE+side*HAND_SIZE
    z[:,start:start+HAND_SIZE]=0.
    return z

def reflect_and_swap(x):
    z=x.copy()
    body=x[:,:POSE_SIZE].reshape(-1,9,2).copy()
    body=body[:,[0,2,1,4,3,6,5,8,7]]
    body[:,:,0]*=-1
    z[:,:POSE_SIZE]=body.reshape(-1,POSE_SIZE)
    for side in (0,1):
        s=POSE_SIZE+side*HAND_SIZE
        other=POSE_SIZE+(1-side)*HAND_SIZE
        h=x[:,other:other+HAND_SIZE].copy()
        h[:,1]*=-1
        h[:,3::3]*=-1
        z[:,s:s+HAND_SIZE]=h
    return z

def dominant_only(x):
    values=[]
    for side in (0,1):
        s=POSE_SIZE+side*HAND_SIZE
        hand=x[:,s:s+HAND_SIZE]
        valid=(hand[1:,0]>0)&(hand[:-1,0]>0)
        if valid.any():
            score=float(np.linalg.norm(np.diff(hand[:,1:],axis=0)[valid],axis=1).mean())*float(valid.mean())
        else:score=0.
        values.append(score+.02*float(hand[:,0].mean()))
    z=reflect_and_swap(x) if values[0]>values[1] else x
    return drop_auxiliary_hand(z,0)

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument("--data",required=True,type=Path);p.add_argument("--out",required=True,type=Path);a=p.parse_args()
    raw,classes,_=read_sequences(a.data)
    if min(classes)==0:
        raw=[(x,c+1,p) for x,c,p in raw];classes={c+1:n for c,n in classes.items()}
    people=sorted({p for _,_,p in raw});pairs=[people[i:i+2] for i in range(0,8,2)]
    visibility=[{"person_code":p,"left_fraction":float(np.concatenate([x[:,POSE_SIZE] for x,_,s in raw if p==s]).mean()),
                 "right_fraction":float(np.concatenate([x[:,POSE_SIZE+HAND_SIZE] for x,_,s in raw if p==s]).mean())} for p in people]
    result={"research_only":True,"historical_test_reused":True,"isolated_not_conversation":True,
            "visibility":visibility,"modes":{}}
    for mode,transform in (("right_only",lambda x:drop_auxiliary_hand(x,0)),("dominant_only",dominant_only)):
        rows=[(transform(x),c,p) for x,c,p in raw]
        m={"fixed_prior_split":run(rows,classes,people[:-4],people[-4:-2],people[-2:],11700),"folds":[]}
        result["modes"][mode]=m
        print(mode,"fixed",json.dumps(m["fixed_prior_split"]),flush=True)
        a.out.write_text(json.dumps(result,indent=2))
        for fold,test in enumerate(pairs):
            val=pairs[(fold+1)%4];train=[p for p in people if p not in val+test]
            row=run(rows,classes,train,val,test,11701+fold);m["folds"].append(row)
            print(mode,fold,json.dumps(row),flush=True)
            a.out.write_text(json.dumps(result,indent=2))
if __name__=="__main__":main()
