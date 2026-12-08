# YOUKAI 安装包构建

唯一对外安装文件是 `dist/YOUKAI-Setup-1.1.1-beta-x64.exe`。不要分发项目、build、tests、diagnostics、materials 或 archive 目录；这些目录中有开发源码及测试素材。1.1.0 历史安装包已移至 archive/releases/1.1.0。

2026-10-16 图标更新：主程序、扫描入口、桌面窗口和安装程序共用 `packaging/assets/youkai.ico`，原样复用 YOUKAI 当前安装包图标。修改前的 1.1.1 包保存在 `archive/releases/1.1.1-before-icon-20261016`。版本号保持 1.1.1 beta，重新生成安装包与校验值。

## 构建环境

已验证 Python 3.8 x64、Cython 3.0.12、Zig 0.16.0、PyInstaller 6.21.0、Adobe ExtendScript Debugger 2.1.0、Node 24.18.0、Inno Setup 6.7.3。应用依赖见根目录 requirements.txt，构建依赖见 requirements-build.txt。

`ZIG` 可指定 zig.exe 完整路径；默认先查 PATH，再查本机已有编译工具缓存。`ADOBE_EXTENDSCRIPT_EXTENSION` 可指定 Adobe 扩展目录；`INNO_SETUP` 可指定 ISCC.exe。正常完整构建：

```powershell
.venv/Scripts/python.exe packaging/build.py
```

默认重新编译 Cython 与 JSXBIN，生成运行目录、收集许可证、检查自有源码泄漏，再封装安装 EXE 和 SHA-256。`--skip-native/--skip-jsx/--skip-freeze` 仅用于本次开发调试复用已验证中间结果，不应在更改对应源文件后使用。

## 路径和数据

- `build/cython`：C 源码和本机 pyd 中间结果，禁止对外分发。
- `build/stage`：只允许引导/UI 入口、两个编译模块及空包标记。
- `src/ui`：桌面界面源码；构建时进入 stage，随引导入口打包，不包含视觉算法源码。
- `build/release/YOUKAI`：发行运行目录，安装包输入。
- `build/release-manifest.json`：逐文件大小与 SHA-256。
- 默认安装到当前用户 LocalAppData/Programs/YOUKAI，不需要管理员权限。
- 扫描请求及日志在 AppData/Roaming/YOUKAI；扫描索引及校对图在用户素材目录。
- 安装目录只有运行依赖、JSXBIN、第三方组件许可和说明，不附带赛事素材、模板或 Photoshop。

## 两个已修正的构建问题

1. Python 3.8 的 Windows 头文件在非 MSVC 编译时不会自动设定 MS_WIN64。Zig 必须明确传入 `-DMS_WIN64`，否则出现指针/size_t 宽度错误及加载崩溃。Cython 构建启用了 x64 baseline CPU，不绑定开发机器的高阶指令集。
2. MediaPipe 0.10.5 的原生模型读取不兼容部分中文绝对路径。独立扫描进程以资源目录作为工作目录，用 Python 读取图配置，以 ASCII 相对模型路径交给原生库。资源不复制到全局目录，不要求安装目录可写，不改变系统区域设置。

## 验证

```powershell
node tests/test_alignment.js
python -m unittest discover -s tests -p 'test_*.py'
python tests/verify_distribution.py
python tests/verify_installer.py
```

最后一项会实际安装到项目内专属测试目录并注册当前用户卸载项；若发现已有用户安装或测试目录，则拒绝覆盖。只卸载本测试刚创建的安装。重新执行前先核对上次状态，不要盲目删除目录或注册表。

Photoshop 面板测试使用 `tests/packaged_panel_ui.jsx` 建立临时文档，经发行 EXE 打开面板、正常关闭后，再用 `tests/packaged_panel_cleanup.jsx` 清理。`tests/packaged_photoshop_probe.jsx` 执行已编译的铺量验证脚本。

旧 Nuitka 实验已移至 `archive/build-experiments/nuitka`，不能替代当前 `build/cython`。测试素材位于 `materials/fixtures/txst` 和 `materials/fixtures/txst2`。

## 保护边界

自有扫描算法为 Cython 本机模块；Photoshop 部分为 Adobe JSXBIN。自有 .py/.pyc/.jsx/.jsxinc 均不进入发行包。OpenCV 必需的公开加载辅助代码及第三方 Python 字节码仍按各自许可打包。

任何完全离线运行的客户端都不能承诺不可逆向。本版无激活限制、无联网后台、无发布者签名。付费授权、签名证书、跨机器及其他 PS 版本测试属于后续发布工作。
