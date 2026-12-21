"""Research-only whole-turn refiner over a causal MINDS model.
Uses real isolated clips composed into artificial sequences; no natural-sentence
claim and no new production weights. Reference test people were reused.
"""
import argparse,json
from pathlib import Path
import torch
from torch import nn
from torch.utils.data import DataLoader
from torch.nn.utils.rnn import pack_padded_sequence,pad_packed_sequence
from train_minds_sequence_ctc import (read_sequences,UNKNOWN,compose,SequenceDataset,collate,collapse,FEATURES,edit_distance)
from assess_sequence_agreement import load

class WholeTurnRefiner(nn.Module):
    """Refine only a finished turn. Packed lengths exclude batch padding.
    The causal backbone remains frozen; recurrent correction sees both
    preceding and following frames, never auto-sends a prediction.
    """
    def __init__(self,base,classes):
        super().__init__();self.base=base
        for p in base.parameters():p.requires_grad=False
        self.proj=nn.Sequential(nn.Linear(FEATURES+classes,96),nn.LayerNorm(96),nn.GELU())
        self.recurrent=nn.GRU(96,64,bidirectional=True,batch_first=True)
        self.head=nn.Linear(128,classes);self.dropout=nn.Dropout(.2)
        nn.init.zeros_(self.head.weight);nn.init.zeros_(self.head.bias)
    def forward(self,x,lengths):
        self.base.eval()
        with torch.no_grad():logits=self.base(x)
        h=self.proj(torch.cat([x,logits],-1))
        packed=pack_padded_sequence(h,lengths.cpu(),batch_first=True,enforce_sorted=False)
        out,_=self.recurrent(packed)
        out,_=pad_packed_sequence(out,batch_first=True,total_length=x.shape[1])
        return logits+self.head(self.dropout(out))

@torch.no_grad()
def evaluate(model,rows,thresholds):
    model.eval();results={q:dict(exact=0,words=0,edits=0,sequences=0,unknown=0,unknown_false=0,frozen=0,frozen_false=0) for q in thresholds}
    for x,lengths,y,sizes,_,kinds in DataLoader(SequenceDataset(rows),batch_size=32,collate_fn=collate):
        probs=model(x,lengths).softmax(-1);offset=0
        for p,n,size,kind in zip(probs,lengths,sizes,kinds):
            ref=y[offset:offset+int(size)].tolist();offset+=int(size)
            for q,m in results.items():
                result=collapse(p[:n],q)
                if kind=='composed':
                    m['sequences']+=1;m['exact']+=result==ref;m['words']+=len(ref);m['edits']+=edit_distance(ref,result)
                else:
                    k='frozen' if kind=='frozen' else 'unknown';m[k]+=1;m[k+'_false']+=bool(result)
    for m in results.values():m['ger']=m['edits']/max(m['words'],1)
    return results

def key(m):return m['ger']+.3*m['unknown_false']/max(1,m['unknown'])+.3*m['frozen_false']/max(1,m['frozen'])

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--data',type=Path,required=True);p.add_argument('--checkpoint',type=Path,required=True);p.add_argument('--out',type=Path,required=True);p.add_argument('--epochs',type=int,default=12);a=p.parse_args()
    torch.set_num_threads(4);torch.manual_seed(98)
    base,ckpt=load(a.checkpoint);model=WholeTurnRefiner(base,len(ckpt['vocab']))
    raw,labels,_=read_sequences(a.data);people=sorted({s for _,_,s in raw});unknown=sorted(i for i,name in labels.items() if name in UNKNOWN);known=sorted(set(labels)-set(unknown));lookup={c:i+1 for i,c in enumerate(known)};lookup.update({c:-(i+1) for i,c in enumerate(unknown)})
    groups={}
    for split,ps,seed,count in [('train',people[:-4],721,1800),('validation',people[-4:-2],617,350),('test',people[-2:],618,350)]:
        groups[split]=compose([(x,lookup[y],s) for x,y,s in raw if s in ps],count,split,seed,list(range(1,len(known)+1)),list(range(-1,-len(unknown)-1,-1)))
    opts=(.5,.7,.85,.9,.95,.98);loss_ctc=nn.CTCLoss(blank=0);optim=torch.optim.AdamW((p for p in model.parameters() if p.requires_grad),lr=.001)
    baseline={g:evaluate(model,groups[g],(ckpt['threshold'],)) for g in ('validation','test')}
    best=(float('inf'),None,None,None);loader=DataLoader(SequenceDataset(groups['train'],True,True),batch_size=32,shuffle=True,collate_fn=collate)
    for e in range(a.epochs):
        model.train();tot=0.
        for x,n,y,ys,frames,_ in loader:
            out=model(x,n);loss=loss_ctc(out.log_softmax(-1).transpose(0,1),y,n,ys)+.12*nn.functional.cross_entropy(out.transpose(1,2),frames,ignore_index=-100)
            if not torch.isfinite(loss):raise ValueError('non-finite loss')
            optim.zero_grad();loss.backward();nn.utils.clip_grad_norm_(model.parameters(),2);optim.step();tot+=float(loss.detach())
        candidates=evaluate(model,groups['validation'],opts);q,m=min(candidates.items(),key=lambda t:key(t[1]))
        print(e+1,round(tot/len(loader),3),q,m,flush=True)
        if key(m)<best[0]:best=(key(m),{k:v.detach().clone() for k,v in model.state_dict().items()},q,e+1)
    model.load_state_dict(best[1]);metrics={'research_only':True,'composed_not_natural':True,'test_split_reused':True,'epoch':best[3],'threshold':best[2],'baseline':baseline,'validation':evaluate(model,groups['validation'],(best[2],)),'test':evaluate(model,groups['test'],(best[2],))}
    a.out.mkdir(parents=True,exist_ok=True);(a.out/'metrics.json').write_text(json.dumps(metrics,indent=2));torch.save({'state_dict':model.state_dict(),'research_only':True,'threshold':best[2],'vocab':ckpt['vocab']},a.out/'whole-turn.pt');print(json.dumps(metrics,indent=2))
if __name__=='__main__':main()
