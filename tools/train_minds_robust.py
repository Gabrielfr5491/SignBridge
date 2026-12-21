"""Exploratory robustness training on the same MINDS signer split as the first run.
Prior test results have been seen; this test is a reused research benchmark,
not a new independent confirmation. No weights deployed.
"""
import argparse
import json
from pathlib import Path

import numpy as np
import torch
from torch import nn
from torch.utils.data import DataLoader, TensorDataset

from train_minds_landmarks import POSE_SIZE, HAND_SIZE, FEATURES, FRAMES, read_sequences, score


def augment(x):
    x = x.clone()
    batch, length, _ = x.shape
    # Monotone time warp; preserve sequence direction.
    grid = torch.linspace(0, 1, length, device=x.device)[None].repeat(batch, 1)
    exponent = torch.empty(batch, 1, device=x.device).uniform_(.82, 1.22)
    indices = (grid.pow(exponent) * (length - 1)).round().long()
    x = x.gather(1, indices[..., None].expand(-1, -1, x.shape[-1]))
    # Slight body scale/position changes in normalized coordinates.
    x[:, :, :POSE_SIZE] *= torch.empty(batch, 1, 1).uniform_(.9, 1.1)
    x[:, :, :POSE_SIZE] += torch.randn(batch, 1, POSE_SIZE) * .025
    for start in (POSE_SIZE, POSE_SIZE + HAND_SIZE):
        visible = x[:, :, start:start + 1]
        values = x[:, :, start + 1:start + HAND_SIZE]
        values += torch.randn_like(values) * .015 * visible
        values *= torch.empty(batch, 1, 1).uniform_(.94, 1.06)
        values *= visible
        # Simulate short tracking loss for a single detected hand; never
        # fabricate landmarks or turn a missing mask into a detection.
        for i in range(batch):
            if torch.rand(()) < .35:
                begin = int(torch.randint(0, length - 5, (1,)))
                width = int(torch.randint(2, 6, (1,)))
                x[i, begin:begin + width, start:start + HAND_SIZE] = 0
    return x


class MotionClassifier(nn.Module):
    def __init__(self, classes):
        super().__init__()
        self.conv = nn.Sequential(nn.Conv1d(FEATURES * 2, 96, 5, padding=2),
                                    nn.GroupNorm(8, 96), nn.GELU(),
                                    nn.Conv1d(96, 128, 5, padding=2),
                                    nn.GroupNorm(8, 128), nn.GELU(),
                                    nn.Dropout(.15))
        self.gru = nn.GRU(128, 64, batch_first=True, bidirectional=True)
        self.attn = nn.Linear(128, 1)
        self.head = nn.Sequential(nn.Dropout(.25), nn.Linear(128, classes))
    def forward(self, x):
        velocity = torch.cat([torch.zeros_like(x[:, :1]), x[:, 1:] - x[:, :-1]], dim=1)
        for start in (POSE_SIZE, POSE_SIZE+HAND_SIZE):
            mask = x[:, 1:, start:start+1] * x[:, :-1, start:start+1]
            velocity[:, 1:, start:start+HAND_SIZE] *= mask
        z = self.conv(torch.cat([x, velocity], dim=-1).transpose(1,2)).transpose(1,2)
        hidden,_ = self.gru(z)
        attended=(hidden * self.attn(hidden).softmax(dim=1)).sum(dim=1)
        return self.head(attended)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data",type=Path,required=True)
    parser.add_argument("--out",type=Path,required=True)
    parser.add_argument("--epochs",type=int,default=35)
    args=parser.parse_args()
    torch.set_num_threads(4);torch.set_num_interop_threads(1);torch.manual_seed(123)
    rows, labels, skipped=read_sequences(args.data)
    people=sorted({p for _,_,p in rows})
    held=3 if len(people)>=10 else 2
    splits={"train":people[:-(held+2)],"validation":people[-(held+2):-held],"test":people[-held:]}
    classes=sorted(labels); lookup={c:i for i,c in enumerate(classes)}
    groups={}
    for split, signers in splits.items():
        subset=[(x,lookup[y]) for x,y,p in rows if p in signers]
        groups[split]=TensorDataset(torch.from_numpy(np.stack([x for x,_ in subset])),torch.tensor([y for _,y in subset],dtype=torch.long))
    model=MotionClassifier(len(classes)); opt=torch.optim.AdamW(model.parameters(),lr=.0015)
    best=None;best_score=-1
    for epoch in range(args.epochs):
        model.train()
        for x,y in DataLoader(groups["train"],batch_size=32,shuffle=True):
            opt.zero_grad()
            loss=nn.functional.cross_entropy(model(augment(x)),y)
            loss.backward()
            nn.utils.clip_grad_norm_(model.parameters(),1)
            opt.step()
        validated,*_=score(model,groups["validation"])
        if validated["macro_accuracy"]>best_score:
            best_score=validated["macro_accuracy"];best=({k:v.detach().clone() for k,v in model.state_dict().items()},epoch+1)
        if (epoch+1)%5==0:print(epoch+1,validated["accuracy"],flush=True)
    model.load_state_dict(best[0])
    validation,vp,vy,vc=score(model,groups["validation"])
    threshold=None
    for q in (.5,.6,.7,.8,.9,.95):
        mask=vc>=q
        if mask.mean()>=.25 and (vp[mask]==vy[mask]).mean()>=.9:
            threshold=q;break
    test,tp,ty,tc=score(model,groups["test"])
    control=torch.stack([x[FRAMES//2].repeat(FRAMES,1) for x,_ in groups["test"]])
    with torch.no_grad():
        confidence=torch.cat([model(x).softmax(-1).max(-1).values for x in DataLoader(control,batch_size=64)]).numpy()
    result={"epoch":best[1],"validation":validation,"test":test,"signers":people,
            "split_signer_ids":splits,"source_labels":{str(lookup[c]):labels[c] for c in classes},"production_ready":False,
            "test_reused":True,"static_simulated_controls":len(control),
            "static_control_confidence_ge_0_5":int((confidence>=.5).sum()),"validation_threshold":threshold}
    if threshold is not None:
        mask=tc>=threshold
        result["threshold_test"]={"accepted":int(mask.sum()),"correct":int(((tp==ty)&mask).sum()),
                                  "accuracy_accepted":float((tp[mask]==ty[mask]).mean()) if mask.any() else None,
                                  "frozen_controls_accepted":int((confidence>=threshold).sum())}
    args.out.mkdir(parents=True,exist_ok=True)
    torch.save({"state_dict":model.state_dict(),"classes":[labels[c] for c in classes],"research_only":True,
                "architecture":"temporal-motion-gru","features":FEATURES,"frames":FRAMES},args.out/"motion-candidate.pt")
    (args.out/"metrics.json").write_text(json.dumps(result,indent=2))
    print(json.dumps({k:({i:j for i,j in v.items() if i!="per_class"} if k in ("validation","test") else v) for k,v in result.items()}),flush=True)
if __name__=="__main__":main()
