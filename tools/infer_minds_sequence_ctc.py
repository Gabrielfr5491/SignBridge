"""Offline research inference for locally generated MINDS sequence checkpoints.
Input is a finite (frames,150) normalized image-feature array, NOT raw camera
frames or the public SignBridge feature layout. Never sends messages.
"""
import argparse,json
from pathlib import Path
import numpy as np
import torch
from train_minds_sequence_ctc import StreamingCTC,CausalConvCTC,IncrementalDecoder,FEATURES

@torch.no_grad()
def recognize(model,x,threshold,architecture,chunk_size):
    decoder=IncrementalDecoder(threshold);state=None;history=x[:0];tokens=[]
    # Conv has 63-frame receptive field and one additional frame for velocity.
    for chunk in x.split(chunk_size):
        if architecture=='gru':
            logits,state=model.step(chunk[None],state)
        else:
            joined=torch.cat([history,chunk]);logits=model(joined[None])[:,-len(chunk):];history=joined[-64:]
        tokens.extend(decoder.push(logits[0].softmax(-1)))
    return tokens

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--checkpoint',type=Path,required=True);p.add_argument('--features',type=Path,required=True);p.add_argument('--chunk-size',type=int,default=8);a=p.parse_args()
    if not 1<=a.chunk_size<=256:p.error('chunk-size must be 1..256')
    ckpt=torch.load(a.checkpoint,map_location='cpu',weights_only=True)
    if ckpt.get('research_only') is not True:raise ValueError('requires explicitly marked research checkpoint')
    arch=ckpt.get('architecture','gru');models={'gru':StreamingCTC,'conv':CausalConvCTC}
    if arch not in models:raise ValueError('unknown architecture')
    vocab=ckpt['vocab'];model=models[arch](len(vocab));model.load_state_dict(ckpt['state_dict']);model.eval()
    array=np.load(a.features,allow_pickle=False)
    if array.ndim!=2 or array.shape[1]!=FEATURES or not 1<=len(array)<=10000 or not np.isfinite(array).all():raise ValueError('invalid research feature array')
    torch.set_num_threads(2)
    ids=recognize(model,torch.tensor(array,dtype=torch.float32),float(ckpt['threshold']),arch,a.chunk_size)
    print(json.dumps({'hypothesis':[vocab[i] for i in ids],'confirmed':False,'production_ready':False,'warning':'Composed isolated-clip research only; not a natural Libras translation.'},ensure_ascii=False))
if __name__=='__main__':main()
