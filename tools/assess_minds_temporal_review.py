"""Compare temporal hysteresis/short-gap repair on composed MINDS utterances.
Not natural Libras. Validation chooses parameters; existing held-out signer split
is reused for exploratory comparison, not independent confirmation.
"""
import argparse,itertools,json
from pathlib import Path
import numpy as np
import torch
from torch.utils.data import DataLoader
from train_minds_sequence_ctc import read_sequences,UNKNOWN,compose,SequenceDataset,collate,collapse
from assess_sequence_agreement import load
from assess_minds_prefix_beam import metrics

def segment_decode(labels,confidence,threshold=.95,min_frames=1,bridge=0):
    """Merge repeated predictions only across short blank gaps; keep longer
    pauses and explicit different signs. Never bridge a different label.
    """
    runs=[]
    current=0;start=0
    for i,(label,score) in enumerate(zip(labels,confidence)):
        label=int(label) if score>=threshold else 0
        if label!=current:
            if current:runs.append([current,start,i-1])
            current=label;start=i
    if current:runs.append([current,start,len(labels)-1])
    merged=[]
    for label,start,end in runs:
        if merged and label==merged[-1][0] and start-merged[-1][2]-1<=bridge:
            merged[-1][2]=end
        else:merged.append([label,start,end])
    return [label for label,start,end in merged if end-start+1>=min_frames]

@torch.no_grad()
def collect(models,rows):
    records=[]
    for x,lengths,y,sizes,frame,kinds in DataLoader(SequenceDataset(rows),batch_size=24,collate_fn=collate):
        outs=[model(x).softmax(-1) for model,_ in models]
        probs=[outs[0], outs[1], .8*outs[0]+.2*outs[1],.5*outs[0]+.5*outs[1]]
        decoded=[q.max(-1) for q in probs]
        offset=0
        for i,(n,size,kind) in enumerate(zip(lengths,sizes,kinds)):
            n=int(n);ref=y[offset:offset+int(size)].tolist();offset+=int(size)
            arrays=[(z.indices[i,:n].numpy(),z.values[i,:n].numpy()) for z in decoded]
            old=collapse(outs[0][i,:n],models[0][1]['threshold'])
            records.append((kind,ref,old,arrays))
    return records

def evaluate(rows,args):
    mode,q,min_frames,bridge=args
    return metrics([(kind,ref,segment_decode(*arr[mode],q,min_frames,bridge),0.,0.,old) for kind,ref,old,arr in rows])

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--data',type=Path,required=True);p.add_argument('--checkpoints',type=Path,nargs=2,required=True);p.add_argument('--out',type=Path,required=True);a=p.parse_args();torch.set_num_threads(4)
    models=[load(x) for x in a.checkpoints];assert models[0][1]['vocab']==models[1][1]['vocab']
    raw,labels,_=read_sequences(a.data);people=sorted({s for _,_,s in raw});unknown=sorted(i for i,name in labels.items() if name in UNKNOWN);known=sorted(set(labels)-set(unknown));lookup={c:i+1 for i,c in enumerate(known)};lookup.update({c:-(i+1) for i,c in enumerate(unknown)})
    result={'research_only':True,'composed_not_natural':True,'test_split_reused':True,'checkpoint_names':[p.parent.name for p in a.checkpoints]}
    opts=list(itertools.product(range(4),(.55,.7,.85,.9,.95,.98),(1,2,3),(0,1,2,4)))
    for split,ps,seed in [('validation',people[-4:-2],617),('test',people[-2:],618)]:
        rows=compose([(x,lookup[y],s) for x,y,s in raw if s in ps],350,split,seed,list(range(1,len(known)+1)),list(range(-1,-len(unknown)-1,-1)))
        records=collect(models,rows)
        if split=='validation':
            options=[(args,evaluate(records,args)) for args in opts]
            # Similar unknown/frozen penalty as prior training, not just exact-match maximization.
            selected,best=min(options,key=lambda z:z[1]['ger']+.3*z[1]['unknown_false']/40+.3*z[1]['frozen_false']/87)
            result['selected']=dict(model=selected[0],threshold=selected[1],min_frames=selected[2],bridge=selected[3])
        result[split]={'baseline':evaluate(records,(0,models[0][1]['threshold'],1,0)),'candidate':evaluate(records,selected)}
        print(split,json.dumps(result[split]),flush=True)
    a.out.write_text(json.dumps(result,indent=2))
if __name__=='__main__':main()
