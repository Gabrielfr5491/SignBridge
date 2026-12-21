import json, time, argparse, random, torch
from pathlib import Path
from train_text_gloss import *
p=argparse.ArgumentParser()
p.add_argument('--csv',type=Path,required=True); p.add_argument('--out',type=Path,required=True); p.add_argument('--reverse',action='store_true'); p.add_argument('--max-train',type=int,default=20000); p.add_argument('--epochs',type=int,default=3)
a=p.parse_args()
torch.manual_seed(42); torch.set_num_threads(4); torch.set_num_interop_threads(1)
groups,audit=load_pairs(a.csv,a.reverse)
# Choose a deterministic sample of short conversational sentences (rather than
# training on long government articles first); split already grouped by input.
# Apply the same length criterion across train/validation/test.
groups={k:[(s,t) for s,t in r if max(len(tokenize(s)),len(tokenize(t)))<=16] for k,r in groups.items()}
rng=random.Random(42)
rng.shuffle(groups['train']); groups['train']=groups['train'][:a.max_train]
audit['short_sentence_split_sizes']={k:len(v) for k,v in groups.items()}
src=make_vocab((s for s,_ in groups['train']),3); tgt=make_vocab((t for _,t in groups['train']),3)
si,ti=[{t:i for i,t in enumerate(v)} for v in (src,tgt)]
net=SentenceTranslator(len(src),len(tgt)); optim=torch.optim.AdamW(net.parameters(),lr=.001)
lossfn=torch.nn.CrossEntropyLoss(ignore_index=PAD)
# Pre-tokenize once and stratify by max sequence length; avoid padded-long batches.
rows=[(encode(s,si), encode(t,ti)) for s,t in groups['train']]
buckets=defaultdict(list)
for s,t in rows: buckets[(max(len(s),len(t))+3)//4].append((s,t))
def batches():
 b=[]
 for group in buckets.values():
  rng.shuffle(group)
  b.extend(group[i:i+64] for i in range(0,len(group),64))
 rng.shuffle(b)
 return b
out=a.out; out.mkdir(parents=True,exist_ok=True)
print(json.dumps({'audit':audit,'source_vocab':len(src),'target_vocab':len(tgt),'direction':str(out)}),flush=True)
best_error=float('inf'); start=time.time()
for e in range(a.epochs):
 net.train()
 for j,g in enumerate(batches()):
  s=pad_sequence([z[0] for z in g],batch_first=True,padding_value=PAD)
  t=pad_sequence([z[1] for z in g],batch_first=True,padding_value=PAD)
  pred=net(s,t[:,:-1]); loss=lossfn(pred.reshape(-1,len(tgt)),t[:,1:].reshape(-1))
  optim.zero_grad(); loss.backward(); torch.nn.utils.clip_grad_norm_(net.parameters(),1); optim.step()
  if j%50==0: print(f'epoch {e+1} batch {j} loss {loss.item():.3f} seconds {time.time()-start:.1f}',flush=True)
 val=evaluate(net,groups['validation'],si,ti,tgt,250); print('validation',e+1,val,flush=True)
 if val['token_error_rate'] < best_error:
  best_error=val['token_error_rate']
  torch.save({'state_dict':net.state_dict(),'source_vocab':src,'target_vocab':tgt,'research_only':True,'direction':'gloss-to-pt' if a.reverse else 'pt-to-gloss','source_license':'CC BY-SA 4.0','dataset':'10.17632/ryj88ckjww.2','epoch':e+1},out/'candidate.pt')
  (out/'validation.json').write_text(json.dumps({'audit':audit,'validation':val,'epoch':e+1},indent=2))
weights=torch.load(out/'candidate.pt',weights_only=True); net.load_state_dict(weights['state_dict'])
test=evaluate(net,groups['test'],si,ti,tgt,500)
metrics={'audit':audit,'test':test,'validation':json.loads((out/'validation.json').read_text())['validation'],'epoch':weights['epoch'],'production_ready':False,'dataset':'10.17632/ryj88ckjww.2'}
(out/'metrics.json').write_text(json.dumps(metrics,indent=2));print(json.dumps(metrics),flush=True)
