"""Evaluate whole-turn CTC prefix decoding on composed REAL MINDS clips.
Research only: constructed sequences aren't natural Libras sentences.
No data or weights distributed.
"""
import argparse,json,math
from pathlib import Path
import numpy as np
import torch
from torch.utils.data import DataLoader
from train_minds_sequence_ctc import read_sequences,UNKNOWN,compose,SequenceDataset,collate,collapse,edit_distance
from assess_sequence_agreement import load

NEG=-math.inf

def add(a,b):
    if a==NEG:return b
    if b==NEG:return a
    if b>a:a,b=b,a
    return a+math.log1p(math.exp(b-a))

class PrefixBeam:
    """CTC search merges paths representing the same label sequence.
    State survives chunk edges; blank separates two genuine repeats.
    """
    def __init__(self,width=6):
        if width<2:raise ValueError('width must be >=2')
        self.width=width
        self.reset()
    def reset(self):self.beams={(): (0.,NEG)}
    def push(self,log_probs):
        for row in log_probs:
            nxt={}
            # CTC blank and most likely non-blank extensions, plus repeat path.
            labels=np.argsort(row[1:])[-min(self.width,len(row)-1):]+1
            for prefix,(blank,nonblank) in self.beams.items():
                total=add(blank,nonblank)
                p,q=nxt.get(prefix,(NEG,NEG))
                nxt[prefix]=(add(p,total+float(row[0])),q)
                last=prefix[-1] if prefix else -1
                if last!=-1:
                    p,q=nxt[prefix]
                    nxt[prefix]=(p,add(q,nonblank+float(row[last])))
                for label in labels:
                    label=int(label);new=prefix+(label,)
                    prev=blank if label==last else total
                    if prev==NEG:continue
                    p,q=nxt.get(new,(NEG,NEG))
                    nxt[new]=(p,add(q,prev+float(row[label])))
            self.beams=dict(sorted(nxt.items(),key=lambda z:add(*z[1]),reverse=True)[:self.width])
        return self.best()
    def best(self):
        ordered=sorted(((prefix,add(*pair)) for prefix,pair in self.beams.items()),key=lambda z:z[1],reverse=True)
        prefix,score=ordered[0]
        margin=score-ordered[1][1] if len(ordered)>1 else 0.
        return list(prefix),margin

def collect(models,rows):
    records=[]
    with torch.no_grad():
        for x,lengths,y,sizes,frame,kinds in DataLoader(SequenceDataset(rows),batch_size=24,collate_fn=collate):
            outputs=[model(x).softmax(-1) for model,ckpt in models]
            offset=0
            for i,(n,size,kind) in enumerate(zip(lengths,sizes,kinds)):
                n=int(n);ref=y[offset:offset+int(size)].tolist();offset+=int(size)
                # Equal posterior mixture; no language model or context guesses.
                combined=torch.stack([a[i,:n] for a in outputs]).mean(0)
                guess,margin=PrefixBeam().push(combined.clamp_min(1e-12).log().numpy())
                first=outputs[0][i,:n]
                old=collapse(first,models[0][1]['threshold'])
                # Mean non-blank probability where any class dominates blank.
                conf=combined[:,1:].max(-1).values
                support=conf[conf>combined[:,0]]
                confidence=float(support.mean()) if len(support) else 0.
                records.append((kind,ref,guess,margin,confidence,old))
    return records

def metrics(records,min_margin=0.,min_conf=0.,baseline=False):
    m=dict(sequences=0,exact=0,accepted=0,wrong_accepted=0,words=0,edits=0,unknown=0,unknown_false=0,frozen=0,frozen_false=0)
    for kind,ref,guess,margin,conf,old in records:
        guess=old if baseline else guess if margin>=min_margin and conf>=min_conf else []
        if kind=='composed':
            m['sequences']+=1;m['exact']+=guess==ref;m['accepted']+=bool(guess);m['wrong_accepted']+=bool(guess) and guess!=ref
            m['words']+=len(ref);m['edits']+=edit_distance(ref,guess)
        else:
            k='frozen' if kind=='frozen' else 'unknown';m[k]+=1;m[k+'_false']+=bool(guess)
    m['ger']=m['edits']/max(m['words'],1)
    return m

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--data',type=Path,required=True);p.add_argument('--checkpoints',type=Path,nargs='+',required=True);p.add_argument('--out',type=Path,required=True);a=p.parse_args();torch.set_num_threads(4)
    models=[load(x) for x in a.checkpoints];assert all(c['vocab']==models[0][1]['vocab'] for _,c in models)
    raw,labels,_=read_sequences(a.data);people=sorted({s for _,_,s in raw});unknown=sorted(i for i,name in labels.items() if name in UNKNOWN);known=sorted(set(labels)-set(unknown));lookup={c:i+1 for i,c in enumerate(known)};lookup.update({c:-(i+1) for i,c in enumerate(unknown)})
    result={'research_only':True,'composed_not_natural':True,'checkpoints':[p.parent.name for p in a.checkpoints]}
    gate=None
    for split,ps,seed in [('validation',people[-4:-2],617),('test',people[-2:],618)]:
        rows=compose([(x,lookup[y],s) for x,y,s in raw if s in ps],350,split,seed,list(range(1,len(known)+1)),list(range(-1,-len(unknown)-1,-1)))
        records=collect(models,rows)
        if split=='validation':
            options=[(m,c,metrics(records,m,c)) for m in (0,.2,.5,1,2,3,5) for c in (0,.4,.5,.6,.7,.8,.9)]
            # Choose using only validation. Reject >80% of actual unseen moving signs and all frozen controls.
            gate=max((z for z in options if z[2]['unknown_false']<=.2*z[2]['unknown'] and z[2]['frozen_false']==0),key=lambda z:(z[2]['exact'],-z[2]['wrong_accepted']),default=(1e6,1,metrics(records,1e6,1)))[:2]
            result['gate']=gate
        result[split]={'baseline':metrics(records,baseline=True),'beam':metrics(records),'gated_beam':metrics(records,*gate)}
        print(split,json.dumps(result[split]),flush=True)
    a.out.write_text(json.dumps(result,indent=2))
if __name__=='__main__':main()
