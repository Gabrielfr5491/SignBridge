"""PET-UFPR hand-shape representation transfer to composed MINDS sequences.
No natural conversation claims; frozen source encoder, separate corpus for CTC.
"""
import argparse,json
from pathlib import Path
import numpy as np
import torch
from torch import nn
from torch.utils.data import TensorDataset,DataLoader
from train_ufpr_hand_research import read_pet
from train_minds_sequence_ctc import (read_sequences,UNKNOWN,compose,SequenceDataset,collate,evaluate,FEATURES,POSE_SIZE,HAND_SIZE)

class HandEncoder(nn.Module):
    def __init__(self):
        super().__init__();self.encoder=nn.Sequential(nn.Linear(63,96),nn.LayerNorm(96),nn.GELU(),nn.Linear(96,48),nn.LayerNorm(48),nn.GELU());self.head=nn.Linear(48,21)
    def forward(self,x):return self.head(self.encoder(x))

def hand_geometry(raw,aspect=4/3):
    # Source capture resolution is not specified in each feature record. 4:3 is an
    # experimental assumption; augment horizontal scale so it is not hard-coded into labels.
    xyz=raw[:,:63].reshape(-1,21,3).copy();xyz[:,:,0]*=aspect;xyz[:,:,2]*=aspect;xyz-=xyz[:,:1];xyz/=np.maximum(np.linalg.norm(xyz[:,9],axis=-1),1e-5)[:,None,None];return xyz.reshape(-1,63)

def pretrain(directory,epochs):
    raw,labels,groups=read_pet(directory);classes=sorted(set(labels.tolist()));ids={l:i for i,l in enumerate(classes)};x=torch.tensor(hand_geometry(raw),dtype=torch.float32);y=torch.tensor([ids[l] for l in labels]);enc=HandEncoder();opt=torch.optim.AdamW(enc.parameters(),lr=.002)
    for epoch in range(epochs):
        count=0;total=0;enc.train()
        for a,b in DataLoader(TensorDataset(x,y),batch_size=128,shuffle=True):
            a=a.clone().reshape(-1,21,3);flip=torch.where(torch.rand(len(a),1)<.5,-1.,1.);a[:,:,0]*=flip;a[:,:,0]*=torch.empty(len(a),1).uniform_(.85,1.18);a+=torch.randn_like(a)*.018
            out=enc(a.reshape(-1,63));loss=nn.functional.cross_entropy(out,b);opt.zero_grad();loss.backward();opt.step();count+=int((out.argmax(-1)==b).sum());total+=len(b)
        if (epoch+1)%5==0:print('PET training only',epoch+1,count,total,flush=True)
    enc.eval();return enc,len(raw),len(set(groups))

class TransferCTC(nn.Module):
    def __init__(self,classes,hand):
        super().__init__();self.hand=hand;self.hand.requires_grad_(False);self.project=nn.Linear(FEATURES*2+96,96);self.blocks=nn.ModuleList(nn.Conv1d(96,96,3,dilation=d) for d in (1,2,4,8,16));self.norms=nn.ModuleList(nn.LayerNorm(96) for _ in self.blocks);self.head=nn.Linear(96,classes);self.drop=nn.Dropout(.15)
    def forward(self,x):
        v=torch.cat([torch.zeros_like(x[:,:1]),x[:,1:]-x[:,:-1]],dim=1);embeddings=[]
        for start in (POSE_SIZE,POSE_SIZE+HAND_SIZE):
            v[:,1:,start:start+HAND_SIZE]*=x[:,1:,start:start+1]*x[:,:-1,start:start+1]
            hand=x[:,:,start+3:start+HAND_SIZE];mirrored=hand.clone();mirrored[:,:,0::3]*=-1
            emb=(self.hand.encoder(hand)+self.hand.encoder(mirrored))*.5
            embeddings.append(emb*x[:,:,start:start+1])
        z=self.project(torch.cat([x,v,*embeddings],dim=-1))
        for conv,norm,d in zip(self.blocks,self.norms,(1,2,4,8,16)):
            h=conv(nn.functional.pad(z.transpose(1,2),(2*d,0))).transpose(1,2);z=norm(z+self.drop(nn.functional.gelu(h)))
        return self.head(z)

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--pet',type=Path,required=True);p.add_argument('--data',type=Path,required=True);p.add_argument('--out',type=Path,required=True);p.add_argument('--epochs',type=int,default=12);p.add_argument('--pretrain-epochs',type=int,default=20);a=p.parse_args();torch.set_num_threads(4);torch.set_num_interop_threads(1);torch.manual_seed(616)
    encoder,n,people_pet=pretrain(a.pet,a.pretrain_epochs);raw,labels,skipped=read_sequences(a.data);people=sorted({s for _,_,s in raw});unknown=sorted(i for i,name in labels.items() if name in UNKNOWN);known=sorted(set(labels)-set(unknown));assert len(unknown)==4 and len(known)==16
    lookup={c:i+1 for i,c in enumerate(known)};lookup.update({c:-(i+1) for i,c in enumerate(unknown)});splits={'train':people[:-4],'validation':people[-4:-2],'test':people[-2:]};groups={}
    for split,signers in splits.items():groups[split]=compose([(x,lookup[y],s) for x,y,s in raw if s in signers],1200 if split=='train' else 350,split,{'train':616,'validation':617,'test':618}[split],list(range(1,17)),list(range(-1,-5,-1)))
    # Reset model initialization independently of the number of source-training steps.
    torch.manual_seed(616);model=TransferCTC(17,encoder);opt=torch.optim.AdamW(filter(lambda x:x.requires_grad,model.parameters()),lr=.002);ctc=nn.CTCLoss(blank=0,zero_infinity=False);best=None;best_key=float('inf');dl=DataLoader(SequenceDataset(groups['train'],True,True),batch_size=32,shuffle=True,collate_fn=collate)
    for epoch in range(a.epochs):
        model.train();loss_total=0.
        for x,lengths,y,sizes,frame,_ in dl:
            out=model(x);loss=ctc(out.log_softmax(-1).transpose(0,1),y,lengths,sizes)+.25*nn.functional.cross_entropy(out.transpose(1,2),frame,ignore_index=-100)
            if not torch.isfinite(loss):raise ValueError('nonfinite loss')
            opt.zero_grad();loss.backward();nn.utils.clip_grad_norm_(model.parameters(),2.);opt.step();loss_total+=float(loss.detach())
        scores=evaluate(model,groups['validation']);q,m=min(scores.items(),key=lambda z:z[1]['gloss_error_rate']+.3*z[1]['frozen_false_rate']+.3*z[1]['unknown_false_rate']);key=m['gloss_error_rate']+.3*m['frozen_false_rate']+.3*m['unknown_false_rate']
        if key<best_key:best_key=key;best=({k:v.detach().clone() for k,v in model.state_dict().items()},q,epoch+1)
        print('transfer',epoch+1,round(loss_total/len(dl),3),'val GER',m['gloss_error_rate'],'exact',m['exact'],'unknown false',m['unknown_false'],'threshold',q,flush=True)
    model.load_state_dict(best[0]);q=best[1];result={'production_ready':False,'pet_examples':n,'pet_groups':people_pet,'pretrain_epochs':a.pretrain_epochs,'composed_sequences_not_natural_sentences':True,'split_signers':splits,'vocab':['<blank>']+[labels[c] for c in known],'epoch':best[2],'selected_threshold':q,'validation':evaluate(model,groups['validation'],(0.,q)),'test':evaluate(model,groups['test'],(0.,q))}
    a.out.mkdir(parents=True,exist_ok=True);torch.save({'state_dict':model.state_dict(),'research_only':True,'vocab':result['vocab'],'threshold':q},a.out/'ufpr-transfer-ctc.pt');(a.out/'metrics.json').write_text(json.dumps(result,indent=2));print(json.dumps(result,indent=2))
if __name__=='__main__':main()
