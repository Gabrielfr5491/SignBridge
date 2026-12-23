import argparse, hashlib, json
from pathlib import Path
import sentencepiece as sp
import torch
from torch.nn.utils.rnn import pad_sequence
from train_text_gloss import BOS, EOS, PAD, MAX_TOKENS, SentenceTranslator, edit_distance, load_pairs, tokenize

parser=argparse.ArgumentParser(description="Reevaluate prior subword checkpoints on the unchanged validation set")
parser.add_argument("--csv",type=Path,required=True);parser.add_argument("--previous",type=Path,required=True);parser.add_argument("--out",type=Path,required=True)
args=parser.parse_args()
torch.set_num_threads(2)
torch.set_num_interop_threads(1)
summary={}
for direction in ("forward","reverse"):
 groups,_=load_pairs(args.csv,reverse=direction=="reverse")
 data=sorted([(s,t) for s,t in groups["validation"] if max(len(tokenize(s)),len(tokenize(t)))<=16],key=lambda pair:hashlib.sha256(pair[0].encode()).digest())[:250]
 folder=args.previous/(direction+"-subword")
 tokenizer=sp.SentencePieceProcessor(model_file=str(folder/"tokenizer.model"))
 checkpoint=torch.load(folder/"candidate.pt",weights_only=True,map_location="cpu")
 model=SentenceTranslator(len(tokenizer),len(tokenizer));model.target=model.source;model.load_state_dict(checkpoint["state_dict"]);model.eval()
 correct=errors=length=0
 with torch.no_grad():
  for offset in range(0,len(data),32):
   chunk=data[offset:offset+32]
   source=pad_sequence([torch.tensor([BOS,*tokenizer.encode(s),EOS]) for s,_ in chunk],batch_first=True,padding_value=PAD)
   padding=source.eq(PAD)
   memory=model.transformer.encoder(model.source(source)+model.position(torch.arange(source.shape[1])),src_key_padding_mask=padding)
   seq=torch.full((len(chunk),1),BOS,dtype=torch.long);ended=torch.zeros(len(chunk),dtype=torch.bool)
   for _ in range(MAX_TOKENS+1):
    mask=torch.ones((seq.shape[1],seq.shape[1]),dtype=torch.bool).triu(1)
    hidden=model.transformer.decoder(model.target(seq)+model.position(torch.arange(seq.shape[1])),memory,tgt_mask=mask,tgt_key_padding_mask=seq.eq(PAD),memory_key_padding_mask=padding)
    logits=model.output(hidden[:,-1]);logits[:,BOS]=logits[:,PAD]=float('-inf')
    nxt=logits.argmax(-1);nxt[ended]=PAD;seq=torch.cat([seq,nxt[:,None]],1);ended|=nxt.eq(EOS)
    if ended.all():break
   for (_,ref),ids in zip(chunk,seq.tolist()):
    out=[]
    for i in ids[1:]:
     if i==EOS:break
     if i!=PAD:out.append(i)
    hyp=tokenize(tokenizer.decode(out).casefold());reference=tokenize(ref.casefold());errors+=edit_distance(reference,hyp);length+=len(reference);correct+=hyp==reference
 summary[direction]={"sentence_count":len(data),"token_error_casefold":errors/length,"exact_casefold":correct/len(data)}
print(json.dumps(summary,indent=2))
args.out.write_text(json.dumps(summary,indent=2))
