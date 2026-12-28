"""Create a clean, self-contained portable folder and archive."""
from pathlib import Path
import hashlib
import importlib.metadata
import shutil
import zipfile
import sys

ROOT=Path(__file__).resolve().parent.parent
source=ROOT/'release/YOUKAI'
destination=ROOT/'发布/YOUKAI'
destination.mkdir(parents=True,exist_ok=True)
shutil.copy2(source/'YOUKAI.exe',destination/'YOUKAI.exe')
shutil.copy2(source/'pdfium.dll',destination/'pdfium.dll')
for name in ('runtime','modules','使用说明','第三方许可'):
    shutil.copytree(source/name,destination/name,dirs_exist_ok=True)
shutil.copy2(ROOT/'README.md',destination/'使用说明.md')
shutil.copy2(ROOT/'LICENSE.txt',destination/'LICENSE.txt')
shutil.copy2(ROOT/'THIRD-PARTY-NOTICES.md',destination/'THIRD-PARTY-NOTICES.md')
shutil.copytree(ROOT/'licenses',destination/'licenses',dirs_exist_ok=True)
for old in ('验证记录.md','界面预览.png'):
    (destination/old).unlink(missing_ok=True)
repository=ROOT/'update-repository.txt'
(destination/'update-repository.txt').write_bytes(repository.read_bytes() if repository.is_file() else b'')
licenses=destination/'第三方许可/集成运行库'
licenses.mkdir(parents=True,exist_ok=True)
records=[]
for package in ('PySide6','PySide6-Essentials','shiboken6','openpyxl','et-xmlfile','pypdf','numpy','Pillow','opencv-contrib-python'):
    try:
        distribution=importlib.metadata.distribution(package)
        records.append(dict(name=package,version=distribution.version))
        for item in distribution.files or []:
            if any(word in item.name.lower() for word in ('license','copying','notice')):
                path=Path(distribution.locate_file(item))
                if path.is_file():
                    output=licenses/package/str(item).replace('..','_')
                    output.parent.mkdir(parents=True,exist_ok=True)
                    shutil.copy2(path,output)
    except importlib.metadata.PackageNotFoundError:
        pass
import json
(licenses/'components.json').write_text(json.dumps(records,ensure_ascii=False,indent=2),encoding='utf-8')
if '--folder-only' in sys.argv:
    print('Complete portable folder prepared.')
    sys.exit(0)
version=(ROOT/'VERSION').read_text(encoding='ascii').strip()
archive=ROOT/'发布'/('YOUKAI_'+version+'_六合一便携版.zip')
with zipfile.ZipFile(archive,'w',zipfile.ZIP_DEFLATED,compresslevel=6) as z:
    for path in sorted(destination.rglob('*')):
        if path.is_file() and '工作数据' not in path.parts:
            z.write(path,path.relative_to(destination.parent))
digest=hashlib.sha256(archive.read_bytes()).hexdigest()
archive.with_suffix('.zip.sha256').write_text(digest+'  '+archive.name+'\n',encoding='utf-8')
print('Portable program:',destination/'YOUKAI.exe')
print('Archive:',archive,'bytes:',archive.stat().st_size)
print('SHA256:',digest)
