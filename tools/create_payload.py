from pathlib import Path
import hashlib
import json
import zipfile

ROOT=Path(__file__).resolve().parent.parent
folder=ROOT/'发布/YOUKAI'
output=ROOT/'build/standalone'
output.mkdir(parents=True,exist_ok=True)
files=[]
archive=output/'Payload.zip'
with zipfile.ZipFile(archive,'w',zipfile.ZIP_DEFLATED,compresslevel=6) as z:
    for file in sorted(folder.rglob('*')):
        if not file.is_file() or '工作数据' in file.relative_to(folder).parts:
            continue
        relative=file.relative_to(folder).as_posix()
        files.append(dict(Path=relative,Length=file.stat().st_size,Sha256=hashlib.sha256(file.read_bytes()).hexdigest()))
        z.write(file,'YOUKAI/'+relative)
with archive.open('rb') as stream:
    digest=hashlib.sha256()
    for block in iter(lambda: stream.read(1024*1024),b''):
        digest.update(block)
manifest=dict(Version=(ROOT/'VERSION').read_text(encoding='ascii').strip(),ContentId=digest.hexdigest(),Files=files)
(output/'Manifest.json').write_text(json.dumps(manifest,ensure_ascii=False,separators=(',',':')),encoding='utf-8')
print('Bundled',len(files),'files;',sum(f['Length'] for f in files),'uncompressed bytes.')
