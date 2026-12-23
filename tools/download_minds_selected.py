"""Retrieve public Parquet row-group ranges for MINDS-Libras hand/pose research.
Source: danielelvs/minds_mediapipe (MediaPipe derivative of MINDS-Libras).
Do not redistribute source recordings or landmark data.
"""
import argparse
import concurrent.futures
import json
import os
import struct
import threading
from pathlib import Path

import fsspec
import pyarrow.parquet as pq
import requests

BASE = "https://huggingface.co/datasets/danielelvs/minds_mediapipe/resolve/refs%2Fconvert%2Fparquet/default/train/"
FILES = (("0000.parquet",477040746),("0001.parquet",478995237),("0002.parquet",352396492))
THREAD = threading.local()

def range_read(url,start,end):
    if not hasattr(THREAD,"session"): THREAD.session=requests.Session()
    r=THREAD.session.get(url,headers={"Range":f"bytes={start}-{end-1}"},timeout=(15,60))
    if r.status_code != 206 or len(r.content) != end-start:
        raise RuntimeError(f"range request failed ({r.status_code}, {len(r.content)} bytes)")
    if not r.headers.get("Content-Range","").startswith(f"bytes {start}-{end-1}/"):
        raise RuntimeError("range response offset mismatch")
    return r.content

def prepare(out, filename, size):
    url=BASE+filename
    fs=fsspec.filesystem("http",client_kwargs={"trust_env":True})
    with fs.open(url,"rb",size=size,block_size=1024*1024,cache_type="readahead") as stream:
        p=pq.ParquetFile(stream)
        meta=p.metadata
        selected=[n for n in p.schema_arrow.names if n in ("category","video_name","frame","person","missing_hand") or n.startswith("hand_") or n.startswith("pose_")]
        assert all(i in selected for i in ("category","video_name","person","frame","hand_0_wrist_x","hand_1_wrist_x","pose_left_wrist_x"))
        columns=[p.schema_arrow.names.index(n) for n in selected]
        ranges=[]
        for group in range(meta.num_row_groups):
            r=meta.row_group(group)
            spans=[]
            for idx in columns:
                col=r.column(idx)
                start=min(v for v in (col.dictionary_page_offset,col.data_page_offset) if v is not None and v>0)
                spans.append((start,start+col.total_compressed_size))
            # Coalesce neighboring data pages in the same group; no face
            # data are selected. Fetch only these public byte ranges.
            for s,e in sorted(spans):
                if ranges and s<=ranges[-1][1]+2048:
                    ranges[-1]=(ranges[-1][0],max(e,ranges[-1][1]))
                else:
                    ranges.append((s,e))
        stream.seek(size-8)
        footer=stream.read(8)
        count=struct.unpack("<I",footer[:4])[0]
        assert footer[-4:]==b"PAR1"
        stream.seek(size-8-count)
        metadata=stream.read(count+8)
        p_rows=meta.num_rows
    path=out/filename
    with path.open("wb") as f:
        f.truncate(size); f.write(b"PAR1"); f.seek(size-len(metadata)); f.write(metadata)
    byte_count=sum(e-s for s,e in ranges)
    print(filename,"rows",p_rows,"selected columns",len(selected),"ranges",len(ranges),"bytes",byte_count,flush=True)
    with concurrent.futures.ThreadPoolExecutor(max_workers=6) as pool:
        def get(r):
            start,end=r
            return start,range_read(url,start,end)
        with path.open("r+b") as dest:
            for i,(start,data) in enumerate(pool.map(get,ranges),1):
                dest.seek(start);dest.write(data)
                if i%20==0: print(filename,i,"/",len(ranges),flush=True)
    # Materialize only selected columns into a compact local Parquet file.
    table=pq.read_table(path,columns=selected)
    assert table.num_rows==p_rows
    compact=out/(filename+".selected.parquet")
    pq.write_table(table,compact,compression="zstd")
    path.unlink()
    return {"source":url,"source_bytes":size,"selected_rows":p_rows,"range_bytes":byte_count,"file":compact.name}

if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument("--out",required=True,type=Path);a=parser.parse_args()
    a.out.mkdir(parents=True,exist_ok=True)
    records=[]
    for name,size in FILES:
        records.append(prepare(a.out,name,size))
    (a.out/"manifest.json").write_text(json.dumps(records,indent=2))
