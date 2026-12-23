"""Research-only 20-class isolated recognition on real MINDS landmarks.
Reused corpus and prior fixed split, plus four exploratory signer-disjoint folds.
No continuous conversation claim, no weights exported.
"""
import argparse,json
from pathlib import Path
import numpy as np
from train_minds_segmental_open_set_v2 import read_sequences, WindowModel, descriptor

def metrics(model,rows,q,r):
    y=np.array([c for _,c,_ in rows])
    p,cf,d=model.predict(np.stack([descriptor(x) for x,_,_ in rows]))
    eligible=(p>0)&(cf>=q)&(d<=r)
    return {"clips":len(y),"correct":int((p==y).sum()),"accuracy":float((p==y).mean()),
            "accepted":int(eligible.sum()),"correct_accepted":int(((p==y)&eligible).sum()),
            "coverage":float(eligible.mean()),"precision":float((p[eligible]==y[eligible]).mean()) if eligible.any() else None}

def run(raw,classes,train,validation,test,seed):
    rows={k:[(x,c,p) for x,c,p in raw if p in ps] for k,ps in (("train",train),("validation",validation),("test",test))}
    model=WindowModel(rows["train"],sorted(classes),[],seed,False)
    options=[]
    for q in (0.,.4,.55,.7,.8,.9,.95):
        for r in (99.,2.,1.6,1.3,1.,.8):
            m=metrics(model,rows["validation"],q,r)
            if m["coverage"]>=.25 and m["precision"] is not None and m["precision"]>=.9:
                options.append(((q,r),m))
    selected=max(options,key=lambda t:(t[1]["coverage"],t[1]["precision"])) if options else None
    return {"signers":{"train":train,"validation":validation,"test":test},"train_windows":model.training_count,
            "validation":metrics(model,rows["validation"],0.,99.),"test":metrics(model,rows["test"],0.,99.),
            "selected":selected,"test_selected":metrics(model,rows["test"],*selected[0]) if selected else None}

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument("--data",required=True,type=Path);p.add_argument("--out",required=True,type=Path);a=p.parse_args()
    raw,classes,skipped=read_sequences(a.data)
    if min(classes)==0:
        raw=[(x,c+1,p) for x,c,p in raw];classes={c+1:n for c,n in classes.items()}
    people=sorted({p for _,_,p in raw});pairs=[people[i:i+2] for i in range(0,8,2)]
    result={"research_only":True,"isolated_not_conversation":True,"historical_test_reused":True,
            "clips":len(raw),"signers":people,"classes":classes,"skipped":skipped,"folds":[]}
    result["fixed_prior_split"]=run(raw,classes,people[:-4],people[-4:-2],people[-2:],11700)
    print("fixed",json.dumps(result["fixed_prior_split"]),flush=True)
    a.out.write_text(json.dumps(result,indent=2))
    for fold,test in enumerate(pairs):
        validation=pairs[(fold+1)%4];train=[p for p in people if p not in validation+test]
        row=run(raw,classes,train,validation,test,11701+fold);result["folds"].append(row)
        print(fold,json.dumps(row),flush=True);a.out.write_text(json.dumps(result,indent=2))
if __name__=="__main__":main()
