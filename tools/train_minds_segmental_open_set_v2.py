"""Research-only duration-based sequence decoder for MINDS isolated clips.

Real isolated sign trajectories, synthetic sequence composition. No natural
conversation claim; no production model compatibility; no physical camera test.
Four outer person-disjoint folds, previously examined source corpus: exploratory.
"""
import argparse
import hashlib
import json
import re
from collections import defaultdict
from pathlib import Path

import numpy as np
import pyarrow.parquet as pq
from scipy.spatial.distance import cdist
from sklearn.decomposition import PCA
from sklearn.preprocessing import StandardScaler
from sklearn.svm import SVC

# Training outlier exposure classes are disjoint from BOTH validation and test
# unknown classes. Same 14-class vocabulary for baseline and candidate.
OUTLIER_NAMES = {"Bala", "Banco"}
VAL_UNKNOWN_NAMES = {"Amarelo", "America"}
TEST_UNKNOWN_NAMES = {"Espelho", "Sapo"}

POSE = ("nose", "left_shoulder", "right_shoulder", "left_elbow", "right_elbow",
        "left_wrist", "right_wrist", "left_hip", "right_hip")

HAND = ("wrist", "thumb_cmc", "thumb_mcp", "thumb_ip", "thumb_tip",
        "index_finger_mcp", "index_finger_pip", "index_finger_dip", "index_finger_tip",
        "middle_finger_mcp", "middle_finger_pip", "middle_finger_dip", "middle_finger_tip",
        "ring_finger_mcp", "ring_finger_pip", "ring_finger_dip", "ring_finger_tip",
        "pinky_mcp", "pinky_pip", "pinky_dip", "pinky_tip")

POSE_SIZE = len(POSE) * 2

HAND_SIZE = 66

FEATURES = POSE_SIZE + 2 * HAND_SIZE

FRAMES = 48

ASPECT = 16 / 9

def frame_features(pose, hands):
    """Normalize global pose/wrist locations; retain local finger articulation.
    Match unordered tracked hands to pose wrists by image-space proximity.
    Masks distinguish missing observations from legitimate zero values.
    """
    pose = np.asarray(pose, dtype=np.float32).copy()
    hands = np.asarray(hands, dtype=np.float32).copy()
    pose[:, 0] *= ASPECT
    hands[:, :, 0] *= ASPECT
    hands[:, :, 2] *= ASPECT
    shoulder_width = np.linalg.norm(pose[1] - pose[2])
    if not np.isfinite(pose).all() or not np.isfinite(shoulder_width) or shoulder_width < 1e-5:
        return None
    center = (pose[1] + pose[2]) / 2
    body = (pose - center) / shoulder_width
    available = [i for i, hand in enumerate(hands)
                 if np.isfinite(hand).all() and np.linalg.norm(hand[9] - hand[0]) > 1e-5]
    assignment = {}
    if len(available) == 2:
        costs = [[np.linalg.norm(hands[h, 0, :2] - pose[w]) for w in (5, 6)] for h in available]
        if costs[0][0] + costs[1][1] <= costs[0][1] + costs[1][0]:
            assignment = {0: available[0], 1: available[1]}
        else:
            assignment = {1: available[0], 0: available[1]}
    elif available:
        h = available[0]
        side = int(np.argmin([np.linalg.norm(hands[h, 0, :2] - pose[w]) for w in (5, 6)]))
        assignment = {side: h}
    row = [*body.flatten()]
    for side in (0, 1):
        if side not in assignment:
            row.extend([0.] * HAND_SIZE)
            continue
        hand = hands[assignment[side]]
        pivot = hand[0]
        hand_scale = np.linalg.norm(hand[9] - pivot)
        local = (hand - pivot) / hand_scale
        wrist = (pivot[:2] - center) / shoulder_width
        row.extend([1., *wrist, *local.flatten()])
    return np.clip(np.asarray(row, dtype=np.float32), -10, 10)

def read_sequences(directory):
    cols = ["category", "person", "video_name", "frame"]
    names_pose = [f"pose_{n}_{axis}" for n in POSE for axis in "xy"]
    names_hand = [f"hand_{h}_{n}_{axis}" for h in (0, 1) for n in HAND for axis in "xyz"]
    clips = defaultdict(list)
    metadata = {}
    labels = {}
    for file in sorted(directory.glob("*.selected.parquet")):
        table = pq.read_table(file, columns=cols + names_pose + names_hand)
        pose = np.column_stack([table[n].to_numpy(zero_copy_only=False) for n in names_pose]).reshape(-1, len(POSE), 2)
        hands = np.column_stack([table[n].to_numpy(zero_copy_only=False) for n in names_hand]).reshape(-1, 2, len(HAND), 3)
        categories, persons, videos, frames = [table[n].to_pylist() for n in cols]
        for cat, person, video, time, p, h in zip(categories, persons, videos, frames, pose, hands):
            if cat is None or person is None or video is None or time is None:
                raise ValueError("missing source metadata")
            cat, person, time = int(cat), int(person), int(time)
            match = re.match(r"^(\d{2})(.+?)Sinalizador(\d+)-\d+\.mp4$", Path(video).name)
            if not match or int(match[1]) != cat or int(match[3]) != person:
                raise ValueError("filename/class/signer mismatch")
            if cat in labels and labels[cat] != match[2]:
                raise ValueError("inconsistent label")
            labels[cat] = match[2]
            if video in metadata and metadata[video] != (cat, person):
                raise ValueError("inconsistent video metadata")
            metadata[video] = (cat, person)
            feature = frame_features(p, h)
            if feature is not None:
                clips[video].append((time, feature))
    rows = []
    missing = 0
    for video, seq in clips.items():
        seq.sort(key=lambda x: x[0])
        if len({t for t, _ in seq}) != len(seq):
            raise ValueError("duplicated video/frame")
        x = np.stack([v for _, v in seq])
        visible = (x[:, POSE_SIZE] > 0) | (x[:, POSE_SIZE + HAND_SIZE] > 0)
        if len(x) < 8 or visible.sum() < 4:
            missing += 1
            continue
        first, last = np.flatnonzero(visible)[[0, -1]]
        x = x[max(0, first - 4):min(len(x), last + 5)]
        x = x[np.rint(np.linspace(0, len(x) - 1, FRAMES)).astype(int)]
        cat, person = metadata[video]
        rows.append((x, cat, person))
    return rows, labels, missing + (len(metadata) - len(clips))

def resample(x, count):
    return x[np.rint(np.linspace(0, len(x)-1, count)).astype(int)]

def descriptor(x):
    """Whole temporal window representation; includes trajectory and shape changes."""
    y = resample(x, 8)
    dif = np.diff(y, axis=0)
    for start in (POSE_SIZE, POSE_SIZE+HAND_SIZE):
        dif[:, start:start+HAND_SIZE] *= y[1:, start:start+1] * y[:-1, start:start+1]
    return np.concatenate((y.flatten(), np.abs(dif).mean(0), (y[-1]-y[0]))).astype(np.float32)

def jitter_clip(x, rng):
    z=x.copy()
    # Scale and shift body/wrist in normalized shoulder geometry, not labels.
    z[:, :POSE_SIZE] *= rng.uniform(.92, 1.08)
    z[:, :POSE_SIZE] += rng.normal(0, .025, POSE_SIZE)
    for s in (POSE_SIZE, POSE_SIZE+HAND_SIZE):
        mask=z[:,s:s+1]
        z[:, s+1:s+3] += mask*rng.normal(0, .035, 2)
        z[:, s+3:s+HAND_SIZE] *= rng.uniform(.90, 1.10)
        z[:,s+3:s+HAND_SIZE] += mask*rng.normal(0,.008,(len(z),HAND_SIZE-3))
        if rng.random()<.2:
            j=int(rng.integers(0,len(z)-3))
            z[j:j+3,s:s+HAND_SIZE]=0
    return z

def train_window_rows(rows, known, exposure, seed, add_outliers):
    rng=np.random.default_rng(seed)
    X=[]; y=[]; ref=[]; ref_labels=[]; ref_people=[]
    # Real labeled windows (augmented copies never treated as new people/videos).
    known_rows=[(x,c,p) for x,c,p in rows if c in known]
    for x,c,p in known_rows:
        orig=descriptor(x)
        ref.append(orig);ref_labels.append(c);ref_people.append(p)
        X.append(orig);y.append(c)
        for _ in range(3):
            z=jitter_clip(resample(x,int(rng.integers(18,37))),rng)
            X.append(descriptor(z));y.append(c)
        # A partial clip may contain a valid sign; do not mislabel it as background.
        # Stationary controls are handled by the explicit motion gate.
    # Actual non-vocabulary clips from train signers only.
    if add_outliers:
        for x,c,p in rows:
            if c in exposure:
                X.append(descriptor(x));y.append(0)
                for _ in range(3):
                    X.append(descriptor(jitter_clip(resample(x,int(rng.integers(18,37))),rng)));y.append(0)
    return np.stack(X), np.asarray(y), np.stack(ref), np.asarray(ref_labels), np.asarray(ref_people)

class WindowModel:
    def __init__(self, rows, known, exposure, seed, add_outliers):
        x,y,ref,rlabel,people=train_window_rows(rows,known,exposure,seed,add_outliers)
        self.scaler=StandardScaler().fit(x)
        self.pca=PCA(n_components=48,random_state=seed,svd_solver="randomized").fit(self.standardize(x))
        data=self.transform(x)
        self.model=SVC(C=4.,gamma="scale",class_weight="balanced",probability=True,random_state=seed).fit(data,y)
        self.references=self.transform(ref)
        self.labels=rlabel
        self.radii={}
        for c in known:
            mask=rlabel==c
            distance=cdist(self.references[mask],self.references[mask])
            same_person=people[mask,None]==people[mask][None,:]
            distance[same_person]=np.inf
            scale=np.median(distance.min(1))
            if not np.isfinite(scale) or scale<1e-5:raise ValueError("invalid signer-disjoint radius")
            self.radii[c]=scale
        self.training_count=len(y)

    def standardize(self,x):
        return np.clip(self.scaler.transform(x),-7,7)

    def transform(self,x):
        return self.pca.transform(self.standardize(x))

    def predict(self,x):
        z=self.transform(x)
        prob=self.model.predict_proba(z)
        pick=prob.argmax(1)
        labels=self.model.classes_[pick]
        confidence=prob[np.arange(len(prob)),pick]
        ratio=np.full(len(prob),np.inf)
        for c,radius in self.radii.items():
            mask=labels==c
            if mask.any():
                ratio[mask]=cdist(z[mask],self.references[self.labels==c]).min(1)/radius
        return labels,confidence,ratio

def motion(x):
    """Past-only adjacent movement, excluding hand-loss discontinuities."""
    if len(x)<2:return np.zeros(len(x),dtype=np.float32)
    values=np.abs(np.diff(x,axis=0))
    for s in (POSE_SIZE,POSE_SIZE+HAND_SIZE):
        values[:,s:s+HAND_SIZE]*=x[1:,s:s+1]*x[:-1,s:s+1]
    return np.r_[0.,np.max(values,axis=1)]

def windows(total):
    """Variable durations; no ground-truth sign boundaries at inference."""
    grid=list(range(0,total,4))+[total]
    edges=[]
    for i,a in enumerate(grid[:-1]):
        for j in range(i+1,len(grid)):
            b=grid[j]
            if b-a>40:break
            if b-a>=12 or (b==total and b-a>=8):edges.append((i,j,a,b))
    return grid,edges

def decode_from_scores(x, grid, edges, labels, confidence, ratios):
    """Semi-Markov maximum score path with stationary skip; no oracle boundaries.

    Labels 0 represent background/unknown. A nonstationary 0-window is retained
    as uncertain; low-confidence windows may not silently create a full turn.
    """
    if len(edges)!=len(labels) or len(labels)!=len(confidence) or len(labels)!=len(ratios):
        raise ValueError("score shape mismatch")
    movement=motion(x)
    by_end=defaultdict(list)
    for k,e in enumerate(edges):by_end[e[1]].append((k,e))
    n=len(grid)
    score=np.full(n,-np.inf);score[0]=0.
    path=[None]*n
    for j in range(1,n):
        a,b=grid[j-1],grid[j]
        # Only a genuinely near-stationary segment is skippable without review.
        stationary=float(movement[a:b].max(initial=0))<.018
        if stationary:
            score[j]=score[j-1]-.04*(b-a)
            path[j]=(j-1,None)
        for k,(i,_,a,b) in by_end[j]:
            label=int(labels[k]);p=float(confidence[k]);d=float(ratios[k])
            if label<0 or not np.isfinite(p) or not 0<=p<=1:raise ValueError("invalid score")
            if float(movement[a:b].max(initial=0))<.018:continue
            # Score scales by frames, with mild duration regularization.
            s=score[i]+(b-a)*np.log(max(p,1e-8))-.50-.040*abs((b-a)-26)
            if s>score[j]:
                score[j]=s
                path[j]=(i,(label,p,d,a,b))
    if not np.isfinite(score[-1]):return []
    seq=[];i=n-1
    while i>0:
        item=path[i]
        if item is None:raise RuntimeError("broken decoder path")
        i,seg=item
        if seg is not None:seq.append(seg)
    return seq[::-1]

def decode(x, model):
    g,e=windows(len(x))
    if not e or motion(x).max(initial=0)<.018:return []
    labels,conf,ratio=model.predict(np.stack([descriptor(x[a:b]) for _,_,a,b in e]))
    return decode_from_scores(x,g,e,labels,conf,ratio)

def bucket(labels):
    return int(hashlib.sha256(",".join(map(str,labels)).encode()).hexdigest(),16)%10

def make_turns(rows, known, unknown, count, seed, split):
    rng=np.random.default_rng(seed)
    by=defaultdict(lambda:defaultdict(list))
    for x,c,p in rows:by[p][c].append(x)
    people=sorted(by)
    turns=[]
    # Distinct composition orders for threshold selection and assessment.
    buckets=range(0,5) if split=="validation" else range(5,10)
    def build(p,labels,kind):
        chunks=[]
        for i,label in enumerate(labels):
            if i:
                pause=int(rng.integers(0,6))
                if pause:chunks.append(np.repeat(chunks[-1][-1:],pause,axis=0))
            candidates=by[p][label]
            x=candidates[int(rng.integers(len(candidates)))]
            chunks.append(resample(x,int(rng.integers(16,35))))
        return (np.concatenate(chunks),[c for c in labels if c in known],kind,p)
    for k in range(count):
        p=int(rng.choice(people))
        while True:
            labels=rng.choice(known,size=int(rng.integers(2,6))).tolist()
            if bucket(labels) in buckets:break
        turns.append(build(p,labels,"known"))
        if k%3==0:
            mixed=labels.copy()
            mixed[int(rng.integers(len(mixed)))]=int(rng.choice(unknown))
            turns.append(build(p,mixed,"mixed"))
    for p in people:
        for c in unknown:
            for clip in by[p][c]:
                turns.append((clip.copy(),[],"unknown",p))
    for _ in range(count//5):
        p=int(rng.choice(people));c=int(rng.choice(known));clip=by[p][c][int(rng.integers(len(by[p][c])))]
        j=int(rng.integers(len(clip)))
        turns.append((np.repeat(clip[j:j+1],int(rng.integers(24,100)),axis=0),[],"frozen",p))
    return turns

def edit_distance(a,b):
    prev=list(range(len(b)+1))
    for i,x in enumerate(a,1):
        row=[i]
        for j,y in enumerate(b,1):row.append(min(row[-1]+1,prev[j]+1,prev[j-1]+(x!=y)))
        prev=row
    return prev[-1]

def summarize(records,q,ratio_limit):
    out=dict(known=0,exact_raw=0,edits_raw=0,words=0,accepted=0,correct=0,wrong=0,
             mixed=0,mixed_accepted=0,unknown=0,unknown_accepted=0,frozen=0,frozen_accepted=0,
             mixed_any_known=0,unknown_any_known=0)
    for kind,ref,seq in records:
        raw=[a[0] for a in seq if a[0]>0]
        supported=[a[0]>0 and a[1]>=q and a[2]<=ratio_limit for a in seq]
        accepted=bool(seq) and all(supported)
        if kind=="known":
            out["known"]+=1;out["exact_raw"]+=raw==ref
            out["words"]+=len(ref);out["edits_raw"]+=edit_distance(ref,raw)
            if accepted:
                out["accepted"]+=1;out["correct"]+=raw==ref;out["wrong"]+=raw!=ref
        else:
            out[kind]+=1;out[kind+"_accepted"]+=accepted
            if kind in ("mixed","unknown"):out[kind+"_any_known"]+=any(supported)
    out["raw_ger"]=out["edits_raw"]/max(1,out["words"])
    out["coverage"]=out["accepted"]/max(1,out["known"])
    out["precision"]=out["correct"]/max(1,out["accepted"])
    for kind in ("mixed","unknown","frozen"):out[kind+"_false_rate"]=out[kind+"_accepted"]/max(1,out[kind])
    return out

def tune(records):
    candidates=[]
    for q in (0.,.4,.55,.7,.8,.9,.95):
        for ratio in (99.,2.,1.6,1.3,1.,.8):
            candidates.append(((q,ratio),summarize(records,q,ratio)))
    valid=[v for v in candidates if v[1]["coverage"]>=.1 and v[1]["precision"]>=.9 and
           all(v[1][k+"_false_rate"]<=.1 for k in ("mixed","unknown","frozen"))]
    selected=max(valid,key=lambda v:(v[1]["coverage"],v[1]["precision"])) if valid else None
    # Only diagnostic operating point if no candidate achieves quality gates.
    diagnostic=max(candidates,key=lambda v:(v[1]["correct"]/max(1,v[1]["known"]+v[1]["wrong"]+
        2*(v[1]["mixed_accepted"]+v[1]["unknown_accepted"]+v[1]["frozen_accepted"])),v[1]["precision"]))
    return selected,diagnostic

def collect(turns,model):
    return [(kind,ref,decode(x,model)) for x,ref,kind,_ in turns]

def run_fold(raw,classes,fold,count):
    people=sorted({p for _,_,p in raw})
    if len(people)!=8:raise ValueError("expected eight signers")
    pairs=[people[i:i+2] for i in range(0,8,2)]
    test=pairs[fold];val=pairs[(fold+1)%4]
    train=[p for p in people if p not in test+val]
    named={name:c for c,name in classes.items()}
    exposure=sorted(named[n] for n in OUTLIER_NAMES)
    vu=sorted(named[n] for n in VAL_UNKNOWN_NAMES)
    tu=sorted(named[n] for n in TEST_UNKNOWN_NAMES)
    # Data classes are 1-based; 0 is reserved for reject.
    known=sorted(set(classes)-set(exposure+vu+tu))
    groups={k:[(x,c,p) for x,c,p in raw if p in ps] for k,ps in (("train",train),("validation",val),("test",test))}
    val_turns=make_turns(groups["validation"],known,vu,count,8011+fold,"validation")
    test_turns=make_turns(groups["test"],known,tu,count,8021+fold,"test")
    result={"fold":fold,"signers":{"train":train,"validation":val,"test":test},"vocabulary":[classes[c] for c in known],
            "train_outlier_classes":[classes[c] for c in exposure],"validation_unknown_classes":[classes[c] for c in vu],
            "test_unknown_classes":[classes[c] for c in tu],"modes":{}}
    for mode in ("baseline","outlier_exposure"):
        model=WindowModel(groups["train"],known,exposure,9001+fold,mode=="outlier_exposure")
        val_records=collect(val_turns,model)
        known_clips=[(x,c,p) for x,c,p in groups["test"] if c in known]
        pred,_,_=model.predict(np.stack([descriptor(x) for x,c,p in known_clips]))
        iso={"count":len(known_clips),"correct":int(sum(int(a)==int(b[1]) for a,b in zip(pred,known_clips)))}

        selected,diag=tune(val_records)
        test_records=collect(test_turns,model)
        info={"train_windows":model.training_count,"isolated_test":iso,
              "validation_ungated":summarize(val_records,0.,99.),
              "selected":selected,"diagnostic_validation":diag,
              "test_ungated":summarize(test_records,0.,99.),
              "test_diagnostic":summarize(test_records,*diag[0]),
              "test_selected":summarize(test_records,*selected[0]) if selected else None}
        result["modes"][mode]=info
        print(json.dumps({"fold":fold,"mode":mode,"validation_diagnostic":diag,"test_diagnostic":info["test_diagnostic"],"eligible":selected is not None}),flush=True)
    return result

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--data",type=Path,required=True);p.add_argument("--out",type=Path)
    p.add_argument("--folds",type=int,default=4);p.add_argument("--turns",type=int,default=100)
    a=p.parse_args()
    raw,classes,skipped=read_sequences(a.data)
    # Offset all source identifiers if the source uses zero; reserve 0 for reject.
    if min(classes)==0:
        raw=[(x,c+1,p) for x,c,p in raw];classes={c+1:n for c,n in classes.items()}
    result={"research_only":True,"composed_not_natural":True,"historical_corpus_reused":True,
            "source":"MINDS-Libras DOI 10.5281/zenodo.2667329; private derived MediaPipe coordinates",
            "raw_clips":len(raw),"skipped":skipped,"folds":[],"synthetic_background_training":False}
    for i in range(a.folds):
        result["folds"].append(run_fold(raw,classes,i,a.turns))
        if a.out:a.out.write_text(json.dumps(result,indent=2))
    print(json.dumps(result,indent=2),flush=True)


if __name__=="__main__":main()
