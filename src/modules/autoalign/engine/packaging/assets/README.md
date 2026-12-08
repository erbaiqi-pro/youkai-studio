# YOUKAI 系列图标

`youkai.ico` 原样复用自 YOUKAI 项目的 `源码/installers/windows/icon.ico`，与 `安装包/YOUKAI_1.0_Setup.exe` 内嵌图标逐帧校验一致。

SHA-256：`45f376065ad216311c9af9d5e76acb0b0e6f0f78487e9b156c94f625a555fae7`

自动铺量的主 EXE、扫描入口、窗口图标和安装 EXE 共用这一份图标。安装器生成的应用快捷方式明确指定安装目录中的 `youkai.ico`，卸载列表沿用主 EXE 的图标。重新打包即可同步，独立构建不依赖相邻 YOUKAI 文件夹。
