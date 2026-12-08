"""Prepare the source-only GitHub upload and matching Release assets."""
from pathlib import Path
import hashlib
import shutil
import zipfile


ROOT = Path(__file__).resolve().parent.parent
VERSION = (ROOT / 'VERSION').read_text(encoding='ascii').strip()
PUBLISH = ROOT / '发布'


def source_files():
    root_files = [
        '.gitignore', 'VERSION', 'README.md', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.md',
        '启动YOUKAI.cmd', 'build.ps1', 'build_single.ps1', 'build_installer.ps1',
        '开发文档/GitHub发布与更新.md',
    ]
    if (ROOT / 'update-repository.txt').is_file():
        root_files.append('update-repository.txt')
    yield from (ROOT / name for name in root_files)
    directories = ('src', 'launcher', 'assets', 'installer', 'licenses', 'tools',
                   'dev_dependencies', '开发文档/模块使用说明')
    for name in directories:
        for path in sorted((ROOT / name).rglob('*')):
            relative = path.relative_to(ROOT)
            if path.is_file() and not any(part.startswith('.') or part == '__pycache__' for part in relative.parts):
                if path.suffix.lower() not in ('.pyc', '.pyo', '.pyd', '.exe', '.pdb', '.zip', '.psd', '.psb'):
                    yield path
    for path in sorted((ROOT / 'tests').iterdir()):
        if path.is_file() and path.suffix in ('.cs', '.ps1', '.py'):
            yield path


def sha256(path):
    digest = hashlib.sha256()
    with path.open('rb') as file:
        for block in iter(lambda: file.read(1024 * 1024), b''):
            digest.update(block)
    return digest.hexdigest()


def main():
    targets = {
        PUBLISH / ('YOUKAI_创作工具箱_' + VERSION + '_安装包.exe'): 'YOUKAI-Setup-x64.exe',
    }
    digests = {}
    for path in targets:
        expected = path.with_suffix('.exe.sha256').read_text(encoding='utf-8').split()[0]
        actual = sha256(path)
        if actual != expected:
            raise ValueError('Release checksum mismatch: ' + str(path))
        digests[path] = actual

    output = PUBLISH / ('YOUKAI_GitHub_源码包_v' + VERSION + '.zip')
    staged = output.with_suffix('.zip.part')
    try:
        with zipfile.ZipFile(staged, 'w', compression=zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
            for path in source_files():
                if path.stat().st_size >= 100 * 1024 * 1024:
                    raise ValueError('GitHub source file is too large: ' + str(path.relative_to(ROOT)))
                archive.write(path, path.relative_to(ROOT).as_posix())
        staged.replace(output)
    finally:
        staged.unlink(missing_ok=True)

    assets = PUBLISH / ('GitHub-Release-v' + VERSION)
    assets.mkdir(exist_ok=True)
    for path, name in targets.items():
        temporary = assets / (name + '.part')
        try:
            shutil.copyfile(path, temporary)
            temporary.replace(assets / name)
        finally:
            temporary.unlink(missing_ok=True)
        (assets / (name + '.sha256')).write_text(digests[path] + '  ' + name + '\n', encoding='ascii')
    print('GitHub sources:', output)
    print('GitHub Release v' + VERSION + ':', assets)


if __name__ == '__main__':
    main()
