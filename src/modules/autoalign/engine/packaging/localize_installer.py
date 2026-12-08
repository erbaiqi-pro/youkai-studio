"""Merge installed Chinese strings with the installed Inno version's message keys."""
from pathlib import Path

EXTRA = {
    'UninstallAppFullTitle': '%1 卸载',
    'WizardUninstalling': '卸载进度',
    'StatusUninstalling': '正在卸载 %1...',
    'WindowsVersionNotSupported': '本程序不支持您当前使用的 Windows 版本。',
    'WinVersionTooLowError': '本程序需要 %1 %2 或更新版本。',
    'WinVersionTooHighError': '本程序不能安装在 %1 %2 或更新版本上。',
    'UninstallAppRunningError': '卸载程序检测到 %1 正在运行。%n%n请先关闭它的所有窗口，再点击“确定”继续，或点击“取消”退出。',
    'UninstallDisplayNameMark32Bit': '32 位',
    'UninstallDisplayNameMark64Bit': '64 位',
    'UninstallDisplayNameMarkAllUsers': '所有用户',
    'UninstallDisplayNameMarkCurrentUser': '当前用户',
    'UninstallProgram': '卸载 %1',
}


def generate(inno, output):
    translations = {}
    section = ''
    for line in (inno / 'Languages/ChineseSimplified.isl').read_text(encoding='utf-8-sig').splitlines():
        if line.startswith('['): section = line
        if '=' in line and not line.startswith(';'):
            key, value = line.split('=', 1); translations[(section, key)] = value
    result = ['; YOUKAI build: Inno English keys + installed Chinese translation.']
    for line in (inno / 'Default.isl').read_text(encoding='utf-8-sig').splitlines():
        if line.startswith('['): section = line
        if '=' in line and not line.startswith(';'):
            key, value = line.split('=', 1)
            value = translations.get((section, key), value)
            if section == '[Messages]': value = EXTRA.get(key, value)
            line = key + '=' + value
        result.append(line)
    output.write_text('\n'.join(result) + '\n', encoding='utf-8-sig')
