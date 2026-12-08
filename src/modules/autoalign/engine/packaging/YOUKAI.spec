# -*- mode: python ; coding: utf-8 -*-
from pathlib import Path
from PyInstaller.utils.hooks import collect_data_files, collect_submodules, copy_metadata

project = Path(SPECPATH).parent
stage = project / 'build' / 'stage'
native = list(stage.rglob('*.pyd'))
assert len(native) == 2, 'Compile exactly the two proprietary modules before packaging'
datas = collect_data_files('mediapipe', includes=['modules/face_detection/*.tflite',
    'modules/face_detection/*.binarypb', 'modules/face_landmark/*.tflite', 'modules/face_landmark/*.binarypb'])
datas += [(str(project / 'src/vision/review_template.html'), 'src/vision')]
for distribution in ('mediapipe', 'numpy', 'Pillow', 'protobuf', 'matplotlib'):
    datas += copy_metadata(distribution)
# Native modules hide Python imports from static analysis; enumerate them explicitly.
hidden = ['youkai_ai_detector', 'src.vision.psd_reader', 'cv2', 'numpy', 'PIL.Image',
    'PIL.ImageCms', 'PIL.ImageOps', 'tempfile', 'shutil', 'argparse', 'struct', 'zlib']
hidden += collect_submodules('mediapipe', filter=lambda name: not name.endswith('_test') and '.test' not in name)
a = Analysis([str(stage / 'launcher.py')], pathex=[str(stage)], binaries=[], datas=datas,
    hiddenimports=hidden, hookspath=[], hooksconfig={'matplotlib': {'backends': ['Agg']}},
    runtime_hooks=[], excludes=['pytest', 'IPython', 'notebook', 'pandas', 'scipy', 'skimage',
        'torch', 'tensorflow', 'jax', 'jaxlib', 'PyQt5', 'PyQt6', 'PySide2', 'PySide6'],
    noarchive=False, optimize=0)
for name, origin, kind in a.pure:
    assert name not in ('youkai_ai_detector', 'src.vision.psd_reader'), 'Source algorithm leaked into bytecode archive: ' + name
for name in ('youkai_ai_detector', 'psd_reader'):
    assert any(name in item[0] and item[0].endswith('.pyd') for item in a.binaries), 'Missing compiled module: ' + name
pyz = PYZ(a.pure)
exe = EXE(pyz, a.scripts, [], exclude_binaries=True, name='YOUKAI', debug=False,
    bootloader_ignore_signals=False, strip=False, upx=False, console=False,
    disable_windowed_traceback=False, target_arch=None, codesign_identity=None,
    entitlements_file=None, version=str(project / 'packaging/version_info.txt'),
    icon=str(project / 'packaging/assets/youkai.ico'))
coll = COLLECT(exe, a.binaries, a.datas, strip=False, upx=False, name='YOUKAI')
