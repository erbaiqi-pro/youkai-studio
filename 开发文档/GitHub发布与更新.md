# GitHub 发布与更新

公开仓库保存源码和构建脚本。Windows 安装包随 GitHub Release 发布，应用左侧的「检查更新」从这里读取正式版本。

## 构建

开发环境为 Windows x64、PowerShell 7、Python 3.8 x64 和 .NET Framework 4.x。制作安装包还需要 Inno Setup 6。

1. 如果本地 `release/YOUKAI` 缺少离线运行库，把本地完整版放到 `发布/YOUKAI_完整版.exe`。也可以先安装 GitHub 发布的安装包，再将安装目录中的 `YOUKAI.exe` 复制到这个位置。构建时会从中恢复已有的工作模块和离线模型。
2. 只修改 C# 时，可以沿用现有 Python 工作进程。修改 Python 工作界面后，先安装 `dev_dependencies/requirements-workers.txt` 的依赖，再执行 `./build.ps1 -SkipRemover`。改动删页进程后则执行 `./build.ps1`。
3. 执行 `./build_installer.ps1` 生成单文件版及安装包。运行 `python tools/package_github.py` 可生成源码 ZIP 和 Release 附件。

自动铺量的引擎源码在 `src/modules/autoalign/engine`。普通构建会同步校对页和帮助文件。修改 Photoshop JSX 或原生扫描模块时，按该目录 `packaging/README.md` 的说明重建，再更新 `release/YOUKAI/modules/autoalign`。

## 发布

在根目录 `VERSION` 填写版本号，例如 `1.0` 或 `1.0.1`。提交源码后创建对应的正式版标签，例如 `v1.0`。将 `发布/GitHub-Release-v版本号` 中的 `YOUKAI-Setup-x64.exe` 和它的 `.sha256` 文件上传到 Release。更新程序按这个固定的英文文件名查找安装包。

`update-repository.txt` 指定默认更新仓库。应用读取公开 Release 的版本号、安装包大小和 SHA-256，在下载完成后校验安装包。
