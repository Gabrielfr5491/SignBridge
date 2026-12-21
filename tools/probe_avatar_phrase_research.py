"""Private, offline GPL asset research. Exports no service or user data."""
import argparse, concurrent.futures, csv, hashlib, json, pathlib, urllib.parse, urllib.request, time
parser=argparse.ArgumentParser(description="Download a private research sample; not a deployment tool.")
parser.add_argument("--corpus",type=pathlib.Path, required=True,help="Original VLibrasBD v2 CSV legitimately obtained from Mendeley Data.")
parser.add_argument("--out",type=pathlib.Path,required=True,help="A private local folder outside the repository.")
parser.add_argument("--private-research",action="store_true",help="Confirm this is a private offline experiment, not commercial or public redistribution.")
args=parser.parse_args()
if not args.private_research:
    parser.error("Explicit --private-research flag required; no public distribution.")
PRIVATE=args.out.resolve()
repo_root=pathlib.Path(__file__).resolve().parent.parent
if PRIVATE==repo_root or repo_root in PRIVATE.parents:
    parser.error("--out must be outside the repository.")
PRIVATE.mkdir(parents=True,exist_ok=True)
REV = "e4d6db7cb993c70c51722b943be5c868ee8d5600"
SOURCE_REV = "f8ddb378affd0d6da42f04c9fc888dafe1cc1299"
BASE = "https://huggingface.co/datasets/PM-Monte/libras-livre-sinais/resolve/"+REV+"/"
SOURCE = "https://gitlab.lavid.ufpb.br/vlibras-public/vlibras-dictionary/vlibras-dictionary-sources/-/raw/"+SOURCE_REV+"/"
# Exact test inputs chosen for this bounded, nonclinical research sample.
# Reference gloss strings are read ONLY from VLibrasBD v2 (CC BY-SA-4.0),
# preserving its attribution in the generated private manifest.
PHRASES = [
"Preciso de ajuda.","Eu preciso de ajuda.","Quero água.","Água, por favor.",
"Onde fica o banheiro?","Onde é o banheiro?","Estou no balcão.",
"Aguardar atendimento.","Retirar o documento","Não entendi.",
"Você pode repetir, por favor?","Obrigado.","Por favor, entre."
]
def read(url):
    for attempt in range(3):
        try:
            with urllib.request.urlopen(url,timeout=90) as f:return f.read()
        except Exception:
            if attempt==2:raise
            time.sleep(1+attempt)
def persist(path, content):
    target=PRIVATE/path
    target.parent.mkdir(parents=True,exist_ok=True)
    target.write_bytes(content)
    return {"path": path,"size":len(content),"sha256":hashlib.sha256(content).hexdigest()}
def fetch(path):
    body=read(BASE+urllib.parse.quote(path,safe="/"))
    return persist(path,body)
with args.corpus.open(encoding="utf-8") as csvfile:
    rows=list(csv.DictReader(csvfile))
assert hashlib.sha256(args.corpus.read_bytes()).hexdigest()=="de0f1ddf8368b7f343b07c00e5f122ac46193d1aea2c36b642e0805c5c73fcbf","Expected the verified original VLibrasBD v2 CSV"
index=json.loads(read("https://huggingface.co/api/datasets/PM-Monte/libras-livre-sinais"))
assert index["sha"]==REV and index["cardData"]["license"]=="gpl-3.0" and not index["gated"]
names={x["rfilename"].rsplit("/",1)[-1][:-5]:x["rfilename"] for x in index["siblings"] if x["rfilename"].startswith("clips/") and x["rfilename"].endswith(".json")}
records={}
for phrase in PHRASES:
    refs={row["libras-gloss"] for row in rows if row["pt-br"]==phrase}
    assert len(refs)==1,(phrase,refs)
    gloss=refs.pop().split()
    missing=[x for x in gloss if x not in names]
    assert not missing,(phrase,missing)
    records[phrase]=[{"gloss":x,"path":names[x]} for x in gloss]
paths=sorted({x["path"] for row in records.values() for x in row})
upstream_license=read(SOURCE+"LICENSE")
assert b"GNU GENERAL PUBLIC LICENSE" in upstream_license and b"Version 3" in upstream_license
license_record=persist("upstream-LICENSE.txt",upstream_license)
with concurrent.futures.ThreadPoolExecutor(max_workers=4) as ex:
    fetched=[]
    for result in ex.map(fetch,["avatar.glb","LICENSE","README.md"]+paths):
        print(result,flush=True);fetched.append(result)
metadata={"source":"VLibrasBD v2, DOI 10.17632/ryj88ckjww.2 (CC BY-SA-4.0), exact source strings only", "asset_source":"LAViD/UFPB sources GPL-3.0; PM-Monte exported dataset pinned", "source_revision":SOURCE_REV,"asset_revision":REV,"asset_index_size":len(names),"source_license":license_record,"phrases":records,"assets":fetched,"status":"experimental, not linguistic review"}
(PRIVATE/"manifest.json").write_text(json.dumps(metadata,ensure_ascii=False,indent=2))
print("COMPLETE",len(records),len(paths),sum(x["size"] for x in fetched))
