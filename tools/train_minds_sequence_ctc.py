"""Research: streaming ordered-sign recognition from COMPOSED real isolated clips.
Not natural Libras sentences; not compatible with production feature layout.
No data or weights are uploaded. Split source persons before composing sequences.
"""
import argparse, hashlib, json, random
from collections import defaultdict
from pathlib import Path
import numpy as np
import torch
from torch import nn
from torch.utils.data import Dataset, DataLoader
from torch.nn.utils.rnn import pad_sequence
from train_minds_landmarks import read_sequences, FEATURES, POSE_SIZE, HAND_SIZE
from train_continuous_libras import edit_distance

# Prespecified vocabulary exclusions: real moving unknown-sign controls.
UNKNOWN = {'Amarelo', 'America', 'Espelho', 'Sapo'}

def partition_order(tokens):
    return int(hashlib.sha256(','.join(map(str,tokens)).encode()).hexdigest(),16)%10

def compose(rows, count, split, seed, classes, unknown, negatives=True):
    """Compose only clips of the same person; order combinations never cross splits."""
    rng=np.random.default_rng(seed)
    by_person=defaultdict(lambda:defaultdict(list))
    for x,y,p in rows: by_person[p][y].append(x)
    people=sorted(by_person)
    combos=[]
    desired={'train':range(0,6),'validation':range(6,8),'test':range(8,10)}[split]
    for _ in range(count):
        p=int(rng.choice(people))
        while True:
            labels=rng.choice(classes,size=int(rng.integers(2,6))).tolist()
            if partition_order(labels) in desired: break
        xs=[]; ys=[]
        for y in labels:
            original=by_person[p][y][int(rng.integers(len(by_person[p][y])))]
            n=int(rng.integers(18,33)); x=original[np.rint(np.linspace(0,len(original)-1,n)).astype(int)].copy()
            # Artificial pause: hold end pose. Do not invent hand coordinates or detection masks.
            pause=int(rng.integers(0,7)); frozen=np.repeat(x[-1:],pause,axis=0)
            xs.extend([x,frozen]); ys.extend([np.full(n,y,dtype=np.int64),np.zeros(pause,dtype=np.int64)])
        combos.append((np.concatenate(xs),labels,np.concatenate(ys),'composed'))
    if negatives:
        for _ in range(count//4):
            p=int(rng.choice(people)); c=int(rng.choice(classes)); clip=by_person[p][c][int(rng.integers(len(by_person[p][c])))]
            x=np.repeat(clip[int(rng.integers(len(clip))):][:1],int(rng.integers(20,60)),axis=0)
            combos.append((x,[],np.zeros(len(x),dtype=np.int64),'frozen'))
        # Held-out classes are never used for training, including negatives.
        if split!='train':
            for p in people:
                for c in unknown:
                    for clip in by_person[p][c]: combos.append((clip.copy(),[],np.zeros(len(clip),dtype=np.int64),'unknown_real'))
    return combos

class SequenceDataset(Dataset):
    def __init__(self, rows, augment=False, geometry=False):self.rows=rows;self.augment=augment;self.geometry=geometry
    def __len__(self):return len(self.rows)
    def __getitem__(self,i):
        x,y,frame,kind=self.rows[i]; x=torch.tensor(x,dtype=torch.float32)
        if self.augment:
            # Augment normalized torso and wrist geometry independently of fingers.
            if self.geometry:
                x[:,:POSE_SIZE]*=float(torch.empty(()).uniform_(.85,1.15))
                x[:,:POSE_SIZE]+=torch.randn(POSE_SIZE)*.04
            for start in (POSE_SIZE,POSE_SIZE+HAND_SIZE):
                visible=x[:,start:start+1]
                if self.geometry:
                    x[:,start+1:start+3]+=torch.randn(2)*.07*visible
                    x[:,start+3:start+HAND_SIZE]*=float(torch.empty(()).uniform_(.88,1.12))
                x[:,start+1:start+HAND_SIZE]+=torch.randn_like(x[:,start+1:start+HAND_SIZE])*.012*visible
                if torch.rand(())<.3 and len(x)>8:
                    offset=int(torch.randint(0,len(x)-4,()).item());x[offset:offset+4,start:start+HAND_SIZE]=0
        return x,torch.tensor(y,dtype=torch.long),torch.from_numpy(frame),kind

def collate(batch):
    x,y,frame,kind=zip(*batch); lengths=torch.tensor([len(z) for z in x]); sizes=torch.tensor([len(z) for z in y]);
    return pad_sequence(x,batch_first=True),lengths,torch.cat(y),sizes,pad_sequence(frame,batch_first=True,padding_value=-100),kind

class StreamingCTC(nn.Module):
    def __init__(self, classes):
        super().__init__();self.project=nn.Sequential(nn.Linear(FEATURES*2,96),nn.LayerNorm(96),nn.GELU());self.gru=nn.GRU(96,96,batch_first=True);self.head=nn.Linear(96,classes);self.dropout=nn.Dropout(.15)
    def forward(self,x):
        logits,_=self.step(x)
        return logits
    def step(self,x,state=None):
        """One or more fresh frames; retain hidden state and last frame across chunks.
        Reset state at a verified turn boundary, not on every camera frame.
        """
        previous,hidden=(x[:,:1],None) if state is None else state
        before=torch.cat([previous,x[:,:-1]],dim=1)
        v=x-before
        for start in (POSE_SIZE,POSE_SIZE+HAND_SIZE):
            v[:,:,start:start+HAND_SIZE]*=x[:,:,start:start+1]*before[:,:,start:start+1]
        h,new_hidden=self.gru(self.project(torch.cat([x,v],dim=-1)),hidden)
        return self.head(self.dropout(h)),(x[:,-1:],new_hidden)

class CausalConvCTC(nn.Module):
    """Finite past-only receptive field; avoids accumulating signer-specific state."""
    def __init__(self, classes):
        super().__init__();self.project=nn.Linear(FEATURES*2,96);self.blocks=nn.ModuleList(nn.Conv1d(96,96,3,dilation=d) for d in (1,2,4,8,16));self.norms=nn.ModuleList(nn.LayerNorm(96) for _ in self.blocks);self.head=nn.Linear(96,classes); self.drop=nn.Dropout(.15)
    def forward(self,x):
        v=torch.cat([torch.zeros_like(x[:,:1]),x[:,1:]-x[:,:-1]],dim=1)
        for start in (POSE_SIZE,POSE_SIZE+HAND_SIZE):v[:,1:,start:start+HAND_SIZE]*=x[:,1:,start:start+1]*x[:,:-1,start:start+1]
        z=self.project(torch.cat([x,v],dim=-1))
        for conv,norm,d in zip(self.blocks,self.norms,(1,2,4,8,16)):
            h=conv(nn.functional.pad(z.transpose(1,2),(2*d,0))).transpose(1,2)
            z=norm(z+self.drop(nn.functional.gelu(h)))
        return self.head(z)

class IncrementalDecoder:
    """Retain CTC state across chunks; output hypotheses only, never send messages."""
    def __init__(self,threshold=0.):
        if not 0<=threshold<=1:raise ValueError('invalid confidence threshold')
        self.threshold=threshold;self.prev=0
    def push(self,probs):
        conf,idx=probs.max(dim=-1);out=[]
        for label,score in zip(idx.tolist(),conf.tolist()):
            label=label if score>=self.threshold else 0
            if label and label!=self.prev:out.append(label)
            self.prev=label
        return out
    def reset(self):self.prev=0

def collapse(probs,threshold=0.):return IncrementalDecoder(threshold).push(probs)

@torch.no_grad()
def evaluate(model,rows,thresholds=(0.,.5,.7,.85,.95)):
    model.eval(); scores={q:{'edits':0,'words':0,'exact':0,'sequences':0,'frozen_false':0,'frozen':0,'unknown_false':0,'unknown':0,'repeated_exact':0,'repeated':0,'insertions_on_empty':0} for q in thresholds}
    for x,lengths,y,sizes,frame,kinds in DataLoader(SequenceDataset(rows),batch_size=32,collate_fn=collate):
        probs=model(x).softmax(-1);offset=0
        for p,n,size,kind in zip(probs,lengths,sizes,kinds):
            ref=y[offset:offset+int(size)].tolist();offset+=int(size)
            for q,m in scores.items():
                guess=collapse(p[:n],q)
                if kind=='composed':
                    m['sequences']+=1;m['words']+=len(ref);m['edits']+=edit_distance(ref,guess);m['exact']+=ref==guess
                    if any(a==b for a,b in zip(ref,ref[1:])):m['repeated']+=1;m['repeated_exact']+=ref==guess
                else:
                    key='frozen' if kind=='frozen' else 'unknown';m[key]+=1;m[key+'_false']+=bool(guess);m['insertions_on_empty']+=len(guess)
    for m in scores.values():m['gloss_error_rate']=m['edits']/max(1,m['words']);m['exact_sequence_rate']=m['exact']/max(1,m['sequences']);m['frozen_false_rate']=m['frozen_false']/max(1,m['frozen']);m['unknown_false_rate']=m['unknown_false']/max(1,m['unknown'])
    return scores

def pretrain_isolated(model,rows,epochs):
    """Transfer the recognition of real single clips before learning transitions."""
    opt=torch.optim.AdamW(model.parameters(),lr=.002)
    dl=DataLoader(SequenceDataset(rows,True,True),batch_size=32,shuffle=True,collate_fn=collate)
    for epoch in range(epochs):
        model.train();correct=total=0
        for x,lengths,y,sizes,frames,_ in dl:
            out=model(x);logits=out[:,len(x[0])//3:].mean(1)
            labels=frames[:,0];loss=nn.functional.cross_entropy(logits,labels)
            opt.zero_grad();loss.backward();nn.utils.clip_grad_norm_(model.parameters(),2.);opt.step()
            correct+=int((logits.argmax(-1)==labels).sum());total+=len(labels)
        if (epoch+1)%5==0:print('pretrain',epoch+1,correct,total,flush=True)

def train(train_rows,val,classes,epochs,frame_weight=.13,architecture="gru",isolated=None,pretrain_epochs=0):
    model=(CausalConvCTC if architecture=="conv" else StreamingCTC)(classes);
    if pretrain_epochs:pretrain_isolated(model,isolated,pretrain_epochs)
    opt=torch.optim.AdamW(model.parameters(),lr=.002);ctc=nn.CTCLoss(blank=0,zero_infinity=False);best=None;best_key=float('inf')
    dl=DataLoader(SequenceDataset(train_rows,True,architecture=="conv" or pretrain_epochs>0),batch_size=32,shuffle=True,collate_fn=collate)
    for epoch in range(epochs):
        model.train(); total=0
        for x,lengths,y,sizes,frame,_ in dl:
            out=model(x);loss=ctc(out.log_softmax(-1).transpose(0,1),y,lengths,sizes)+frame_weight*nn.functional.cross_entropy(out.transpose(1,2),frame,ignore_index=-100)
            if not torch.isfinite(loss):raise ValueError('nonfinite loss')
            opt.zero_grad();loss.backward();nn.utils.clip_grad_norm_(model.parameters(),2.);opt.step();total+=float(loss.detach())
        metrics=evaluate(model,val);q,m=min(metrics.items(),key=lambda z:z[1]['gloss_error_rate']+.3*z[1]['frozen_false_rate']+.3*z[1]['unknown_false_rate']);key=m['gloss_error_rate']+.3*m['frozen_false_rate']+.3*m['unknown_false_rate']
        if key<best_key:best_key=key;best=({k:v.detach().clone() for k,v in model.state_dict().items()},q,epoch+1)
        print('epoch',epoch+1,'loss',round(total/len(dl),3),'val GER',round(m['gloss_error_rate'],3),'exact',m['exact'],'unknown false',m['unknown_false'],'threshold',q,flush=True)
    model.load_state_dict(best[0]);return model,best[1],best[2]

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--data',type=Path,required=True);p.add_argument('--out',type=Path,required=True);p.add_argument('--epochs',type=int,default=15);p.add_argument('--count',type=int,default=1500);p.add_argument('--frame-weight',type=float,default=.13);p.add_argument('--architecture',choices=['gru','conv'],default='gru');p.add_argument('--pretrain-epochs',type=int,default=0);a=p.parse_args();torch.manual_seed(616);torch.set_num_threads(4);torch.set_num_interop_threads(1)
    raw,labels,skipped=read_sequences(a.data);people=sorted({s for _,_,s in raw});assert len(people)>=8
    exclusion=sorted([i for i,name in labels.items() if name in UNKNOWN]);assert len(exclusion)==4
    classes=sorted(set(labels)-set(exclusion));lookup={c:i+1 for i,c in enumerate(classes)};lookup.update({c:-(i+1) for i,c in enumerate(exclusion)})
    splits={'train':people[:-4],'validation':people[-4:-2],'test':people[-2:]};groups={}
    for split,signers in splits.items():
        rs=[(x,lookup[y],s) for x,y,s in raw if s in signers];groups[split]=compose(rs,a.count if split=='train' else 350,split,{'train':616,'validation':617,'test':618}[split],list(range(1,len(classes)+1)),list(range(-1,-len(exclusion)-1,-1)))
    isolated=[]
    for x,y,person in raw:
        if person in splits['train'] and y in classes:
            idx=lookup[y];isolated.append((x,[idx],np.full(len(x),idx,dtype=np.int64),'isolated'))
            frozen=np.repeat(x[len(x)//2:len(x)//2+1],len(x),axis=0);isolated.append((frozen,[],np.zeros(len(x),dtype=np.int64),'frozen'))
    model,q,epoch=train(groups['train'],groups['validation'],len(classes)+1,a.epochs,a.frame_weight,a.architecture,isolated,a.pretrain_epochs)
    result={'source':'MINDS-Libras https://doi.org/10.5281/zenodo.2667329','composed_sequences_not_natural_sentences':True,'signers':splits,'raw_clips':len(raw),'skipped':skipped,'vocab':['<blank>']+[labels[c] for c in classes],'unknown_classes':[labels[c] for c in exclusion],'train_sequences':a.count,'frame_weight':a.frame_weight,'architecture':a.architecture,'pretrain_epochs':a.pretrain_epochs,'epoch':epoch,'selected_threshold':q,'validation':evaluate(model,groups['validation'],(0.,q)),'test':evaluate(model,groups['test'],(0.,q)),'production_ready':False}
    a.out.mkdir(parents=True,exist_ok=True);torch.save({'state_dict':model.state_dict(),'vocab':result['vocab'],'architecture':a.architecture,'research_only':True,'threshold':q},a.out/'stream-ctc.pt');(a.out/'metrics.json').write_text(json.dumps(result,indent=2));print(json.dumps(result,indent=2),flush=True)
if __name__=='__main__':main()
