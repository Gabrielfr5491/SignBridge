"""Research-only whole-turn abstention; calibrate on validation, never test.

Real clips are composed artificially; the same two test signers were used
in prior experiments. Mixed turns containing one unknown sign are unsafe even
when the recognized subset matches the expected known signs.
"""
import argparse,json
from pathlib import Path
import numpy as np
import torch
from torch.utils.data import DataLoader
from train_minds_sequence_ctc import read_sequences,UNKNOWN,SequenceDataset,collate
from train_minds_long_turn import make_turns
from assess_sequence_agreement import load
from assess_minds_temporal_review import segment_decode

@torch.no_grad()
def collect_review(models,rows,params):
    records=[]
    for model in models:model.eval()
    for x,lengths,y,sizes,_,kinds in DataLoader(SequenceDataset(rows),batch_size=16,collate_fn=collate):
        expert=[m(x).softmax(-1) for m in models]
        ensemble=.8*expert[0]+.2*expert[1]
        offset=0
        for i,(n,size,kind) in enumerate(zip(lengths,sizes,kinds)):
            n,size=int(n),int(size);ref=y[offset:offset+size].tolist();offset+=size
            def decode(p):
                conf,idx=p.max(-1)
                return segment_decode(idx.tolist(),conf.tolist(),*params)
            pp=ensemble[i,:n];guess=decode(pp)
            agreement=guess==decode(expert[0][i,:n])==decode(expert[1][i,:n])
            conf,idx=pp.max(-1);nonblank=idx!=0
            # Lowest decile reflects uncertain portions rather than mean confidence alone.
            quality=float(torch.quantile(conf[nonblank],.1)) if nonblank.any() else 0.
            # Long runs of blank must not be confused with a complete known turn.
            blank_run=longest_blank_run(idx.tolist())
            records.append((kind,ref,guess,agreement,quality,blank_run))
    return records

def longest_blank_run(labels):
    best=run=0
    for label in labels:
        run=run+1 if label==0 else 0
        best=max(best,run)
    return best

def review(records,q,max_blank,agreement_required):
    m={'known':0,'accepted':0,'exact_accepted':0,'wrong_accepted':0,'mixed':0,'mixed_accepted':0,'unknown':0,'unknown_accepted':0,'frozen':0,'frozen_accepted':0}
    for kind,ref,guess,agreement,quality,blank in records:
        accept=bool(guess) and quality>=q and blank<=max_blank and (agreement or not agreement_required)
        if kind=='composed':
            m['known']+=1;m['accepted']+=accept;m['exact_accepted']+=accept and guess==ref;m['wrong_accepted']+=accept and guess!=ref
        else:
            k={'mixed_unknown':'mixed','unknown_real':'unknown','frozen':'frozen'}[kind]
            m[k]+=1;m[k+'_accepted']+=accept
    m['precision']=m['exact_accepted']/max(1,m['accepted'])
    m['coverage']=m['accepted']/max(1,m['known'])
    return m

def select(records):
    candidates=[]
    for q in (0.,.3,.4,.5,.6,.7,.8,.9):
        for max_blank in (15,25,40,60,100,10000):
            for agreement in (False,True):
                args=(q,max_blank,agreement);m=review(records,*args)
                if m['precision']>=.9 and m['coverage']>=.1 and m['mixed_accepted']<=.1*m['mixed'] and m['unknown_accepted']<=.1*m['unknown'] and m['frozen_accepted']==0:
                    candidates.append((args,m))
    return max(candidates,key=lambda row:row[1]['coverage']) if candidates else None

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--data',type=Path,required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--gru',type=Path,required=True);p.add_argument('--metrics',type=Path,required=True);p.add_argument('--out',type=Path,required=True)
    a=p.parse_args();torch.set_num_threads(4)
    models=[load(a.candidate)[0],load(a.gru)[0]];params=json.loads(a.metrics.read_text())['candidate_decoder']
    raw,labels,_=read_sequences(a.data);people=sorted({s for _,_,s in raw});unknown=sorted(i for i,n in labels.items() if n in UNKNOWN);known=sorted(set(labels)-set(unknown));lookup={c:i+1 for i,c in enumerate(known)};lookup.update({c:-(i+1) for i,c in enumerate(unknown)})
    result={'research_only':True,'composed_not_natural':True,'test_signers_reused':True,'required_validation_precision':.9,'required_min_coverage':.1,'max_unknown_and_mixed_accept_rate':.1}
    selected=None
    for split,persons,seed in [('validation',people[-4:-2],9082),('test',people[-2:],9083)]:
        rows=make_turns([(x,lookup[y],s) for x,y,s in raw if s in persons],240,split,seed,list(range(1,len(known)+1)),list(range(-1,-len(unknown)-1,-1)),True)
        rec=collect_review(models,rows,params)
        if split=='validation':
            selected=select(rec)
            result['selected']=selected[0] if selected else None
        result[split]={'no_gate':review(rec,0.,10000,False),'strict_agreement':review(rec,0.,10000,True),'selected':review(rec,*selected[0]) if selected else None}
    a.out.write_text(json.dumps(result,indent=2));print(json.dumps(result,indent=2),flush=True)
if __name__=='__main__':main()
