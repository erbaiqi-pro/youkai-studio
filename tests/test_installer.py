"""Verify the distributable installer, actual shortcuts, startup and uninstall."""
from pathlib import Path
import ctypes
import hashlib
import json
import subprocess
import time
import winreg

ROOT = Path(__file__).resolve().parent.parent
APP_NAME = 'YOUKAI 创作工具箱'
REG_KEY = r'Software\Microsoft\Windows\CurrentVersion\Uninstall\com.youkai.studio.desktop_is1'


def digest(path):
    result = hashlib.sha256()
    with path.open('rb') as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            result.update(block)
    return result.hexdigest()


def special_folder(number):
    value = ctypes.create_unicode_buffer(32768)
    if ctypes.windll.shell32.SHGetFolderPathW(None, number, None, 0, value):
        raise OSError('Could not resolve Windows shortcut folder')
    return Path(value.value)


def registered():
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, REG_KEY, 0, winreg.KEY_READ | winreg.KEY_WOW64_64KEY) as key:
            return {name: winreg.QueryValueEx(key, name)[0] for name in ('DisplayName', 'DisplayVersion', 'Publisher', 'InstallLocation')}
    except FileNotFoundError:
        return None


def main():
    version = (ROOT / 'VERSION').read_text(encoding='ascii').strip()
    installer = ROOT / '发布' / ('YOUKAI_创作工具箱_' + version + '_安装包.exe')
    case = ROOT / 'artifacts' / ('installer-' + time.strftime('%Y%m%d-%H%M%S'))
    case.mkdir(parents=True)
    install = case / '安装目录'
    desktop = special_folder(0x10) / (APP_NAME + '.lnk')
    group = special_folder(0x02) / APP_NAME
    assert registered() is None, 'An existing installation must not be altered by this test'
    assert not desktop.exists() and not group.exists(), 'Existing shortcuts must not be altered by this test'
    results = []

    def check(condition, name):
        if not condition:
            raise AssertionError(name)
        results.append(dict(check=name, passed=True))
        print('PASS:', name, flush=True)

    def run(command, timeout=120):
        return subprocess.run([str(arg) for arg in command], cwd=str(case), timeout=timeout, creationflags=subprocess.CREATE_NO_WINDOW).returncode

    def uninstall():
        uninstaller = install / 'unins000.exe'
        assert str(uninstaller.resolve()).startswith(str(case.resolve()) + '\\'), 'Uninstall target must stay inside the test directory'
        return run([uninstaller, '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/LOG=' + str(case / 'uninstall.log')])

    # Python 3.8 does not have Path.is_relative_to.
    expected_prefix = str(case.resolve()) + '\\'
    assert str(install.resolve()).startswith(expected_prefix)
    try:
        check(digest(installer) == installer.with_suffix('.exe.sha256').read_text(encoding='utf-8-sig').split()[0], 'Installer checksum')
        code = run([installer, '/SP-', '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/NOCLOSEAPPLICATIONS', '/DIR=' + str(install), '/TASKS=desktopicon', '/LOG=' + str(case / 'install.log')])
        check(code == 0, 'Install to a Chinese path without elevation')
        check(digest(install / 'YOUKAI.exe') == digest(ROOT / '发布/YOUKAI_完整版.exe'), 'Installed application matches the complete offline executable')
        check((install / 'LICENSE.txt').read_bytes() == (ROOT / 'LICENSE.txt').read_bytes() and (install / 'licenses/MIT-zh-CN.txt').read_bytes() == (ROOT / 'licenses/MIT-zh-CN.txt').read_bytes(), 'Original YOUKAI English and Chinese MIT licenses preserved')
        check('2026 二百七' in (install / 'LICENSE.txt').read_text(encoding='utf-8-sig'), 'Copyright holder is 二百七')
        check((install / 'licenses/INNO-SETUP-LICENSE.txt').is_file() and (install / '第三方许可/自动铺量').is_dir() and (install / '第三方许可/PDF自检').is_dir(), 'Third party notices installed')
        check(desktop.is_file() and (group / (APP_NAME + '.lnk')).is_file() and (group / ('卸载 ' + APP_NAME + '.lnk')).is_file(), 'Desktop, Start Menu and uninstall shortcuts created')
        registration = registered()
        check(registration is not None and registration['DisplayVersion'] == version and registration['Publisher'] == '二百七' and Path(registration['InstallLocation']).resolve() == install.resolve(), 'Windows installed-app registration')
        cache = case / '应用缓存'
        code = run([install / 'YOUKAI.exe', '--cache-root', cache, '--smoke-test'], timeout=150)
        state = json.loads((cache / '工作数据/smoke-result.json').read_text(encoding='utf-8-sig'))
        check(code == 0 and all(state.get(key) is True for key in ('ok', 'naming', 'autoalign', 'pdf', 'remover', 'pdfToPpt', 'aiToPdf', 'embedded')), 'Installed application opens all six tools')
        marker = cache / '工作数据/保留数据验证.txt'
        marker.write_text('user data is preserved', encoding='utf-8')
        check(uninstall() == 0, 'Silent uninstall succeeds')
        check(not (install / 'YOUKAI.exe').exists() and not desktop.exists() and not group.exists() and registered() is None, 'Uninstall removes only the test application, shortcuts and registration')
        check(marker.read_text(encoding='utf-8') == 'user data is preserved', 'Uninstall preserves work data')
    finally:
        # Clean up a failed test only when its registration belongs to our exact target.
        registration = registered()
        if registration is not None and Path(registration['InstallLocation']).resolve() == install.resolve() and (install / 'unins000.exe').is_file():
            uninstall()
        (case / 'results.json').write_text(json.dumps(results, ensure_ascii=False, indent=2), encoding='utf-8')
    (ROOT / 'artifacts/安装包验证.json').write_text(json.dumps(dict(installer=str(installer), version=version, author='二百七', checks=results, test_directory=str(case)), ensure_ascii=False, indent=2), encoding='utf-8')
    print('SUCCESS:', len(results), 'installer checks.', flush=True)


if __name__ == '__main__':
    main()
