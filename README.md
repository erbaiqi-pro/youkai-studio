# YOUKAI 创作工具箱 1.0.3

YOUKAI 是面向 Windows x64 的设计与批处理工具箱。七个工具共享一个工作台，可在左侧切换，也可以按 `Ctrl+K` 搜索工具，回车打开。

## 功能

| 工具 | 用途 |
| --- | --- |
| 素材命名 | 根据 Excel、CSV 或 TSV 匹配卡号和姓名，批量改名、整理文件夹，或用 Photoshop 将 TIF 转为 PSD |
| 自动铺量 | 离线识别人脸锚点，拖动定位线校对，再在 Photoshop 中试铺和批量导出 |
| PDF 自检 | 导入修图反馈、本地对照两版稿件、按需使用 DeepSeek 初审，导出 PDF 和 HTML 报告 |
| PDF 批量删页 | 根据表格标记、卡号或序号匹配页面，确认后另存 PDF |
| PDF 转 PPT | 合并 PDF，裁掉印刷标记，将页面作为高清图片放入 PPT |
| AI 批量导出 PDF | 使用本机 Illustrator 的 Adobe PDF 预设，按文件夹批量导出 PDF |
| 卡鉴 | 按文件名或连续导出序号配对正反面，支持启扉卡双正面，按表格命名规则输出副本和清单 |

## 下载与使用

在 [GitHub Releases](https://github.com/erbaiqi-pro/youkai-studio/releases/latest) 下载并运行 `YOUKAI-Setup-x64.exe`。支持 Windows 10/11 x64。Photoshop 和 Illustrator 相关功能使用本机安装的 Adobe 应用。

PDF 自检的本地核对与报告导出可离线使用。可选的截图识别与视觉初审在确认后调用 DeepSeek，详见[PDF 自检指南](开发文档/模块使用说明/03_PDF自检.md)。需要联网更新时，点击左侧「检查更新」。软件从 GitHub 查询正式版本，并在下载后校验安装包。

快捷键 `Ctrl+Home` 返回工作台。在工作台按数字 1 到 7 可打开对应工具。工作结果与日志可从左侧「工作目录」查看。

## 源码与许可

Windows 主界面在 `src/`，单文件启动器在 `launcher/`。重建程序和安装包的方法见 [GitHub 发布与更新](开发文档/GitHub发布与更新.md)。

YOUKAI 原创代码使用 [MIT 许可证](LICENSE.txt)。第三方组件适用 [各自的许可](THIRD-PARTY-NOTICES.md)。

