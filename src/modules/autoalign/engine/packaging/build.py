# -*- coding: utf-8 -*-
"""Rebuild distributable from an allowlist. Never archive the project directory."""
import argparse
import hashlib
import importlib.metadata as metadata
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import sysconfig

ROOT = Path(__file__).resolve().parent.parent
BUILD = ROOT / "build"
STAGE = BUILD / "stage"
APP = BUILD / "release/YOUKAI"
DIST = ROOT / "dist"


def run(*cmd):
    print("BUILD:", *map(str, cmd), flush=True)
    subprocess.run(list(map(str, cmd)), cwd=str(ROOT), check=True,
                   env=dict(os.environ, PYTHONUTF8="1"))


def native():
    if sys.version_info[:2] != (3, 8) or sys.maxsize <= 2**32:
        raise RuntimeError('This release is validated with Python 3.8 x64')
    zig = os.environ.get('ZIG') or shutil.which('zig')
    if not zig:
        cache = Path(os.environ['LOCALAPPDATA']) / 'Nuitka/Nuitka/Cache/downloads/pip'
        candidates = sorted(cache.glob('private-*/Lib/site-packages/ziglang/zig.exe'))
        if candidates:
            zig = str(candidates[-1])
    if not zig:
        raise RuntimeError('Set ZIG to the Zig compiler executable (validated: 0.16.0)')
    (BUILD / 'cython').mkdir(parents=True, exist_ok=True)
    for source in ("youkai_ai_detector.py", "src/vision/psd_reader.py"):
        module = source[:-3].replace('/', '.')
        generated = BUILD / 'cython' / (Path(source).stem + '.c')
        binary = generated.with_name(Path(source).stem + sysconfig.get_config_var('EXT_SUFFIX'))
        run(sys.executable, '-m', 'cython', '-3', '--module-name', module, '--output-file', generated, source)
        # CPython 3.8's pyconfig.h only infers MS_WIN64 under MSVC. Omitting it
        # with Zig/MinGW misdeclares pointer/size_t widths and causes import crashes.
        run(zig, 'cc', '-target', 'x86_64-windows-gnu', '-mcpu=baseline', '-DMS_WIN64',
            '-shared', '-O2', '-s', '-Wno-deprecated-declarations',
            '-I', Path(sys.base_prefix) / 'include', '-L', Path(sys.base_prefix) / 'libs',
            generated, '-lpython38', '-o', binary)


def stage():
    STAGE.mkdir(parents=True, exist_ok=True)
    for module, destination in (("youkai_ai_detector", STAGE), ("psd_reader", STAGE / "src/vision")):
        candidates = list((BUILD / "cython").glob(module + "*.pyd"))
        if len(candidates) != 1:
            raise RuntimeError("Expected one native module: " + module)
        destination.mkdir(parents=True, exist_ok=True)
        shutil.copy2(candidates[0], destination / candidates[0].name)
    for package in (STAGE / "src", STAGE / "src/vision"):
        (package / "__init__.py").write_text("", encoding="utf-8")
    shutil.copytree(ROOT / 'src/ui', STAGE / 'src/ui', dirs_exist_ok=True,
                    ignore=shutil.ignore_patterns('__pycache__'))
    shutil.copy2(ROOT / 'src/vision/review_template.html', STAGE / 'src/vision/review_template.html')
    shutil.copy2(ROOT / "packaging/launcher.py", STAGE / "launcher.py")


def licenses():
    target = APP / "第三方许可"
    target.mkdir(parents=True, exist_ok=True)
    # Explicit distributions used by this bundle, including transitive imports.
    names = ['mediapipe', 'numpy', 'Pillow', 'opencv-contrib-python', 'protobuf', 'pywin32',
        'pywin32-ctypes', 'matplotlib', 'absl-py', 'attrs', 'flatbuffers', 'sounddevice', 'cffi',
        'contourpy', 'cycler', 'fonttools', 'kiwisolver', 'packaging', 'pyparsing',
        'python-dateutil', 'six', 'pycparser', 'PyInstaller', 'pyinstaller-hooks-contrib', 'Cython',
        'certifi', 'importlib_resources', 'setuptools', 'zipp', 'typing_extensions']
    manifest = {}
    for name in names:
        d = metadata.distribution(name)
        copied = []
        for item in d.files or []:
            if any(word in item.name.lower() for word in ('license', 'licence', 'copying', 'notice')) and not item.name.endswith(('.py', '.pyc')):
                source = Path(d.locate_file(item))
                if source.is_file():
                    dest = target / name / str(item).replace('../', 'parent/')
                    dest.parent.mkdir(parents=True, exist_ok=True)
                    shutil.copy2(source, dest)
                    copied.append(dest.relative_to(target).as_posix())
        manifest[name] = {"version": d.version, "license": d.metadata.get('License-Expression') or d.metadata.get('License', ''),
                          "homepage": d.metadata.get('Home-page', ''), "notices": copied}
        supplement = ROOT / 'packaging/third_party_licenses' / (name + '-LICENSE.txt')
        if supplement.is_file():
            destination = target / name / 'LICENSE.txt'
            destination.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(supplement, destination)
            copied.append(destination.relative_to(target).as_posix())
    prefix = Path(sys.base_prefix)
    for source in [prefix / 'LICENSE.txt', prefix / 'tcl/tcl8.6/license.terms', prefix / 'tcl/tk8.6/license.terms']:
        if source.exists():
            dest = target / 'Python-Tcl-Tk' / source.relative_to(prefix)
            dest.parent.mkdir(parents=True, exist_ok=True); shutil.copy2(source, dest)
    inno_license = Path(os.environ.get('INNO_SETUP', 'C:/Program Files (x86)/Inno Setup 6/ISCC.exe')).parent / 'license.txt'
    shutil.copy2(inno_license, target / 'Inno-Setup-6-license.txt')
    (target / 'components.json').write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding='utf-8')
    (target / '说明.txt').write_text('第三方组件的权利归各自作者所有。各组件适用其对应许可。\n'
        'YOUKAI 自有扫描算法已编译为本机模块，Photoshop 面板以 JSXBIN 交付。\n'
        'PyInstaller / Cython / Inno Setup 为构建工具，其相关运行时按对应许可分发。\n'
        '本软件与 Adobe、Google 及电竞赛事方不存在本安装包所声称的关联或背书。\n', encoding='utf-8')
    missing = [name for name, item in manifest.items() if not item['notices']]
    if missing:
        raise RuntimeError('Missing third-party license files: ' + ', '.join(missing))


def audit():
    forbidden = {'.py', '.pyc', '.jsx', '.jsxinc', '.psd', '.psb', '.bat', '.pdb', '.c', '.cpp', '.h', '.map'}
    bad = [str(p.relative_to(APP)) for p in APP.rglob('*') if p.is_file() and p.suffix.lower() in forbidden]
    # Third-party source helpers (OpenCV loader) are required by upstream;
    # allow only an explicit path list after inspection, never proprietary sources.
    allowed_vendor_sources = {'_internal/cv2/config.py', '_internal/cv2/config-3.py', '_internal/cv2/load_config_py3.py',
        '_internal/cv2/load_config_py2.py', '_internal/cv2/__init__.py', '_internal/cv2/version.py',
        '_internal/cv2/mat_wrapper/__init__.py', '_internal/cv2/misc/__init__.py',
        '_internal/cv2/misc/version.py', '_internal/cv2/utils/__init__.py',
        '_internal/cv2/gapi/__init__.py', '_internal/cv2/typing/__init__.py', '_internal/cv2/data/__init__.py'}
    bad = [p for p in bad if p.replace('\\', '/') not in allowed_vendor_sources]
    if bad:
        raise RuntimeError('Unexpected source or asset in release: ' + '\n'.join(bad))
    from PyInstaller.archive.readers import ZlibArchiveReader
    archive = BUILD / 'freeze/YOUKAI/PYZ-00.pyz'
    toc = ZlibArchiveReader(str(archive)).toc
    for name in ('youkai_ai_detector', 'src.vision.psd_reader'):
        if name in toc:
            raise RuntimeError('Proprietary source bytecode leaked: ' + name)
    files = []
    for path in sorted(APP.rglob('*')):
        if path.is_file():
            files.append({'path': path.relative_to(APP).as_posix(), 'size': path.stat().st_size,
                          'sha256': hashlib.sha256(path.read_bytes()).hexdigest()})
    (BUILD / 'release-manifest.json').write_text(json.dumps(files, ensure_ascii=False, indent=2), encoding='utf-8')
    print('AUDIT OK:', len(files), 'files; no proprietary Python bytecode, JSX source, templates or player assets', flush=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--skip-native', action='store_true')
    parser.add_argument('--skip-freeze', action='store_true')
    parser.add_argument('--skip-setup', action='store_true')
    parser.add_argument('--skip-jsx', action='store_true', help='Reuse a previously verified JSXBIN when finalizing the installer')
    args = parser.parse_args()
    if not args.skip_native:
        native()
    extension = os.environ.get('ADOBE_EXTENDSCRIPT_EXTENSION')
    if not extension:
        candidates = list((Path.home() / '.vscode/extensions').glob('adobe.extendscript-debug-*'))
        if not candidates:
            raise RuntimeError('Install the Adobe ExtendScript Debugger VS Code extension to compile JSXBIN')
        extension = str(sorted(candidates)[-1])
    if not args.skip_jsx:
        run('node', 'packaging/compile_jsx.js', extension, 'YOUKAI_AutoAlign.jsx', 'build/resources/YOUKAI_AutoAlign.jsxbin')
    if not (BUILD / 'resources/YOUKAI_AutoAlign.jsxbin').read_text(encoding='ascii').startswith('@JSXBIN@'):
        raise RuntimeError('Missing or invalid Photoshop binary')
    if not args.skip_freeze:
        stage()
        run(sys.executable, '-m', 'PyInstaller', '--noconfirm', '--distpath=build/release',
            '--workpath=build/freeze', 'packaging/YOUKAI.spec')
    shutil.copy2(BUILD / 'resources/YOUKAI_AutoAlign.jsxbin', APP / 'YOUKAI_AutoAlign.jsxbin')
    shutil.copy2(ROOT / 'packaging/使用说明.html', APP / '使用说明.html')
    shutil.copy2(ROOT / 'packaging/assets/youkai.ico', APP / 'youkai.ico')
    shutil.copy2(APP / 'YOUKAI.exe', APP / 'YOUKAI_Scan.exe')
    licenses()
    audit()
    if not args.skip_setup:
        from localize_installer import generate
        compiler = Path(os.environ.get('INNO_SETUP', 'C:/Program Files (x86)/Inno Setup 6/ISCC.exe'))
        generate(compiler.parent, BUILD / 'resources/ChineseSimplified.isl')
        run(compiler, 'packaging/installer.iss')
        path = DIST / 'YOUKAI-Setup-1.1.1-beta-x64.exe'
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        path.with_suffix('.sha256').write_text(digest + '  ' + path.name + '\n', encoding='ascii')
        print('INSTALLER:', path, 'SHA256:', digest, flush=True)


if __name__ == '__main__':
    main()
