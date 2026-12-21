"""Download only published, pinned research files; not raw multi-GB video archive."""
import argparse,hashlib,json,urllib.request
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor

REV='aeff670831a34d4e9a45503f47ce21c25370f40d'
REPO='PETComputacaoUFPR/tradutor_libras'
IN2I='https://www.inf.ufpr.br/vri/alumni/2013-AndresPorfirio/preprocessed_database_IN_2i_first_experiment.tar.gz'
IN2I_SHA='52b915384c07750d6546154c7d69d1ff6168a0cd609740b9dc4251b15a3c91d9'
PET_SHA='36f8fa94fbbb986491a9760eea9e3a8acd5d52dcd66f194896748506f8865e02'
def fetch(url,limit):
    with urllib.request.urlopen(url,timeout=60) as r:
        b=r.read(limit+1)
    if len(b)>limit:raise ValueError('unexpected download size')
    return b

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--out',type=Path,required=True);p.add_argument('--research-only',action='store_true',required=True,help='acknowledge dataset use is private research, not commercial deployment');a=p.parse_args();a.out.mkdir(parents=True,exist_ok=True)
    tree=json.loads(fetch(f'https://api.github.com/repos/{REPO}/git/trees/{REV}?recursive=1',2_000_000));assert tree['sha']==REV and not tree['truncated'];entries=[f for f in tree['tree'] if f['path'].startswith('datasets/data/partial_') and f['path'].endswith('.pickle')];assert len(entries)==14
    def download(f):
        path=Path(f['path']);assert len(path.parts)==3 and path.parts[:2]==('datasets','data');b=fetch(f'https://raw.githubusercontent.com/{REPO}/{REV}/{f["path"]}',2_000_000);assert len(b)==f['size'] and hashlib.sha1(b'blob '+str(len(b)).encode()+b'\0'+b).hexdigest()==f['sha'];target=a.out/'pet'/path;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(b);return target
    with ThreadPoolExecutor(max_workers=4) as pool:files=sorted(pool.map(download,entries))
    h=hashlib.sha256()
    for f in files:h.update(f.name.encode()+b'\0'+hashlib.sha256(f.read_bytes()).digest())
    if h.hexdigest()!=PET_SHA:raise ValueError('PET digest mismatch')
    b=fetch(IN2I,10_000_000)
    if hashlib.sha256(b).hexdigest()!=IN2I_SHA:raise ValueError('IN_2i digest mismatch')
    (a.out/'in2i.tar.gz').write_bytes(b);print('Verified 14 PET partial files and full IN_2i archive; private research only.')
if __name__=='__main__':main()
