"""Compare two preselected experimental candidates on the same composed MINDS benchmark.
Agreement is a conservative review gate, not linguistic validation.
"""
import argparse,json
from pathlib import Path
import torch
from torch.utils.data import DataLoader
from train_minds_sequence_ctc import (read_sequences, UNKNOWN, compose, StreamingCTC,
    CausalConvCTC, SequenceDataset, collate, collapse)

def load(path):
    checkpoint=torch.load(path,map_location='cpu',weights_only=True)
    assert checkpoint['research_only'] is True
    model={'gru':StreamingCTC,'conv':CausalConvCTC}[checkpoint.get('architecture','gru')](len(checkpoint['vocab']))
    model.load_state_dict(checkpoint['state_dict']);return model.eval(),checkpoint

@torch.no_grad()
def assess(models,rows):
    results={'composed':0,'accepted':0,'exact_accepted':0,'wrong_accepted':0,'frozen':0,'frozen_accepted':0,'unknown':0,'unknown_accepted':0}
    for x,lengths,y,sizes,frame,kinds in DataLoader(SequenceDataset(rows),batch_size=32,collate_fn=collate):
        outputs=[(model(x).softmax(-1),ckpt['threshold']) for model,ckpt in models]; offset=0
        for i,(length,size,kind) in enumerate(zip(lengths,sizes,kinds)):
            ref=y[offset:offset+int(size)].tolist();offset+=int(size)
            guesses=[collapse(p[i,:length],q) for p,q in outputs];accepted=bool(guesses[0]) and all(g==guesses[0] for g in guesses[1:]);
            if kind=='composed':
                results['composed']+=1;results['accepted']+=accepted;results['exact_accepted']+=accepted and guesses[0]==ref;results['wrong_accepted']+=accepted and guesses[0]!=ref
            else:
                k='frozen' if kind=='frozen' else 'unknown';results[k]+=1;results[k+'_accepted']+=accepted
    return results

def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--data',type=Path,required=True);parser.add_argument('--checkpoints',type=Path,nargs=2,required=True);parser.add_argument('--out',type=Path,required=True);a=parser.parse_args();torch.set_num_threads(4)
    models=[load(p) for p in a.checkpoints];assert models[0][1]['vocab']==models[1][1]['vocab']
    raw,labels,_=read_sequences(a.data);people=sorted({s for _,_,s in raw});unknown=sorted(i for i,name in labels.items() if name in UNKNOWN);known=sorted(set(labels)-set(unknown));lookup={c:i+1 for i,c in enumerate(known)};lookup.update({c:-(i+1) for i,c in enumerate(unknown)})
    result={'production_ready':False,'composed_sequences_not_natural_sentences':True}
    for split,ps,seed in [('validation',people[-4:-2],617),('test',people[-2:],618)]:
        rows=compose([(x,lookup[y],s) for x,y,s in raw if s in ps],350,split,seed,list(range(1,len(known)+1)),list(range(-1,-len(unknown)-1,-1)));result[split]=assess(models,rows)
    a.out.write_text(json.dumps(result,indent=2));print(json.dumps(result,indent=2))
if __name__=='__main__':main()
