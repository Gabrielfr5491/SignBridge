"""Private research: longer ordered sign streams from real MINDS isolated clips.

The sequences are synthetic compositions, not real Libras sentences or conversations.
Reuse the signer-disjoint split for exploratory comparisons only; no production
weights. Unknown classes never enter training, including inserted unknown controls.
"""
import argparse, json, hashlib
from collections import defaultdict
from pathlib import Path
import numpy as np
import torch
from torch import nn
from torch.utils.data import DataLoader
from train_minds_sequence_ctc import (SequenceDataset, collate, read_sequences,
                                      UNKNOWN, POSE_SIZE, HAND_SIZE)
from assess_sequence_agreement import load
from assess_minds_temporal_review import segment_decode
from train_continuous_libras import edit_distance

def order_bucket(labels):
    return int(hashlib.sha256(','.join(map(str, labels)).encode()).hexdigest(), 16) % 10

def make_turns(rows, count, split, seed, known, unknown, long_only=False):
    rng=np.random.default_rng(seed)
    by=defaultdict(lambda:defaultdict(list))
    for x,c,p in rows: by[p][c].append(x)
    buckets={'train':range(6),'validation':range(6,8),'test':range(8,10)}[split]
    persons=sorted(by)
    out=[]
    def sample(p,label):
        clips=by[p][label]; x=clips[int(rng.integers(len(clips)))]
        n=int(rng.integers(14,40))
        return x[np.rint(np.linspace(0,len(x)-1,n)).astype(int)].copy()
    def build(p,labels,kind):
        xs=[]; targets=[]
        for i,label in enumerate(labels):
            x=sample(p,label)
            if i:
                # Artificial pause; preserve hand visibility rather than interpolate poses.
                n=int(rng.integers(1,9))
                xs.append(np.repeat(xs[-1][-1:],n,axis=0))
                targets.append(np.zeros(n,dtype=np.int64))
            xs.append(x);targets.append(np.full(len(x),max(0,label),dtype=np.int64))
        return np.concatenate(xs),[v for v in labels if v>0],np.concatenate(targets),kind
    for _ in range(count):
        p=int(rng.choice(persons))
        while True:
            labels=rng.choice(known,size=int(rng.integers(5 if long_only else 2,13))).tolist()
            if order_bucket(labels) in buckets:break
        out.append(build(p,labels,'composed'))
        if split!='train' and len(out)%4==1:
            injected=labels.copy(); injected[int(rng.integers(1,len(injected)))]=int(rng.choice(unknown))
            out.append(build(p,injected,'mixed_unknown'))
    for _ in range(count//5):
        p=int(rng.choice(persons)); x=sample(p,int(rng.choice(known)));j=int(rng.integers(len(x)))
        x=np.repeat(x[j:j+1],int(rng.integers(35,100)),axis=0)
        out.append((x,[],np.zeros(len(x),dtype=np.int64),'frozen'))
    if split!='train':
        for p in persons:
            for c in unknown:
                for x in by[p][c]:
                    out.append((x.copy(),[],np.zeros(len(x),dtype=np.int64),'unknown_real'))
    return out

@torch.no_grad()
def collect(models,rows):
    for model in models:model.eval()
    records=[]
    for x,lengths,y,sizes,_,kinds in DataLoader(SequenceDataset(rows),batch_size=16,collate_fn=collate):
        outputs=[model(x).softmax(-1) for model in models]
        p=outputs[0] if len(outputs)==1 else .8*outputs[0]+.2*outputs[1]
        conf,labels=p.max(-1); offset=0
        for i,(n,size,kind) in enumerate(zip(lengths,sizes,kinds)):
            n,size=int(n),int(size);ref=y[offset:offset+size].tolist();offset+=size
            records.append((kind,ref,labels[i,:n].numpy(),conf[i,:n].numpy()))
    return records

def evaluate(records,q=.7,min_frames=2,bridge=2):
    m={'sequences':0,'exact':0,'edits':0,'words':0,'repeated':0,'repeated_exact':0,
       'frozen':0,'frozen_false':0,'unknown_real':0,'unknown_real_false':0,
       'mixed_unknown':0,'mixed_unknown_emits':0}
    for kind,ref,labels,conf in records:
        guess=segment_decode(labels,conf,q,min_frames,bridge)
        if kind=='composed':
            m['sequences']+=1;m['exact']+=guess==ref;m['edits']+=edit_distance(ref,guess);m['words']+=len(ref)
            if any(a==b for a,b in zip(ref,ref[1:])):
                m['repeated']+=1;m['repeated_exact']+=guess==ref
        elif kind=='mixed_unknown':
            m[kind]+=1;m[kind+'_emits']+=bool(guess)
        else:
            m[kind]+=1;m[kind+'_false']+=bool(guess)
    m['ger']=m['edits']/max(1,m['words'])
    return m

def objective(m):
    return m['ger']+.3*m['unknown_real_false']/max(1,m['unknown_real'])+.3*m['frozen_false']/max(1,m['frozen'])

def tune(records):
    options=[(q,n,b) for q in (.55,.7,.85,.9,.95,.98) for n in (1,2,3) for b in (0,1,2,4)]
    return min(((args,evaluate(records,*args)) for args in options),key=lambda row:objective(row[1]))

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--data',type=Path,required=True);p.add_argument('--conv',type=Path,required=True);p.add_argument('--gru',type=Path,required=True);p.add_argument('--out',type=Path,required=True)
    p.add_argument('--epochs',type=int,default=8);p.add_argument('--count',type=int,default=1100)
    a=p.parse_args();torch.manual_seed(9081);torch.set_num_threads(6);torch.set_num_interop_threads(1)
    raw,labels,skipped=read_sequences(a.data)
    people=sorted({s for _,_,s in raw});unknown=sorted(i for i,n in labels.items() if n in UNKNOWN)
    known=sorted(set(labels)-set(unknown));lookup={c:i+1 for i,c in enumerate(known)};lookup.update({c:-(i+1) for i,c in enumerate(unknown)})
    splits={'train':people[:-4],'validation':people[-4:-2],'test':people[-2:]}
    groups={}
    for split,persons in splits.items():
        groups[split]=make_turns([(x,lookup[y],s) for x,y,s in raw if s in persons],a.count if split=='train' else 240,split,{'train':9081,'validation':9082,'test':9083}[split],list(range(1,len(known)+1)),list(range(-1,-len(unknown)-1,-1)),split!='train')
    base,meta=load(a.conv);gru,gmeta=load(a.gru);assert meta['vocab']==gmeta['vocab']==['<blank>']+[labels[c] for c in known]
    model,_=load(a.conv)
    val_base=collect([base,gru],groups['validation'])
    old_params=(.7,2,2)
    base_fixed=evaluate(val_base,*old_params)
    base_tuned_params,base_tuned=tune(val_base)
    print('baseline validation',base_fixed,base_tuned_params,base_tuned,flush=True)
    dl=DataLoader(SequenceDataset(groups['train'],True,True),batch_size=24,collate_fn=collate,shuffle=True)
    opt=torch.optim.AdamW(model.parameters(),lr=.0005,weight_decay=.001)
    ctc=nn.CTCLoss(blank=0,zero_infinity=False)
    best=None
    # Baseline remains the fallback if extra training fails.
    for epoch in range(a.epochs):
        model.train();loss_sum=0
        for x,lengths,y,sizes,frame,_ in dl:
            out=model(x)
            loss=ctc(out.log_softmax(-1).transpose(0,1),y,lengths,sizes)+.13*nn.functional.cross_entropy(out.transpose(1,2),frame,ignore_index=-100)
            if not torch.isfinite(loss):raise ValueError('non-finite loss')
            opt.zero_grad();loss.backward();nn.utils.clip_grad_norm_(model.parameters(),2.);opt.step();loss_sum+=loss.item()
        rec=collect([model,gru],groups['validation']);params,m=tune(rec)
        key=objective(m)
        if best is None or key<best[0]:
            best=(key,{k:v.clone() for k,v in model.state_dict().items()},params,m,epoch+1)
            a.out.mkdir(parents=True,exist_ok=True)
            torch.save({'state_dict':best[1],'vocab':meta['vocab'],'architecture':'conv','research_only':True,'threshold':params[0]},a.out/'long-turn.pt')
        print('epoch',epoch+1,'loss',round(loss_sum/len(dl),3),'params',params,'metrics',m,flush=True)
    model.load_state_dict(best[1])
    # No tuning on the test set. Both controls and known long sequences are reported.
    test_base=collect([base,gru],groups['test']);test_new=collect([model,gru],groups['test'])
    result={'source':'MINDS-Libras doi:10.5281/zenodo.2667329','research_only':True,'composed_not_natural':True,'test_signers_reused':True,'signers':splits,'raw_clips':len(raw),'skipped':skipped,'train_examples':len(groups['train']),'selected_epoch':best[4],'old_decoder':old_params,'retuned_baseline_decoder':base_tuned_params,'candidate_decoder':best[2],
            'validation':{'old':base_fixed,'tuned_baseline':base_tuned,'candidate':best[3]},
            'test':{'old':evaluate(test_base,*old_params),'tuned_baseline':evaluate(test_base,*base_tuned_params),'candidate':evaluate(test_new,*best[2])}}
    (a.out/'metrics.json').write_text(json.dumps(result,indent=2));print(json.dumps(result,indent=2),flush=True)
if __name__=='__main__':main()
