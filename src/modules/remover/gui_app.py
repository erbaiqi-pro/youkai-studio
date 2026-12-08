# -*- coding: utf-8 -*-
"""
PDF 页面智能批量删除工具 - 桌面 GUI 程序
基于 PySide6 构建，专为卡牌排版与报表整理设计，防错防漏。
"""

import os
import sys
from typing import List, Dict, Any, Set
from PySide6.QtWidgets import (
    QApplication, QMainWindow, QWidget, QVBoxLayout, QHBoxLayout,
    QLabel, QLineEdit, QPushButton, QFileDialog, QTableWidget,
    QTableWidgetItem, QHeaderView, QRadioButton, QButtonGroup,
    QSpinBox, QTextEdit, QProgressBar, QMessageBox, QGroupBox,
    QSplitter, QCheckBox, QFrame
)
from PySide6.QtCore import Qt, QThread, Signal, QUrl
from PySide6.QtGui import QFont, QIcon, QColor, QDesktopServices

from .pdf_remover_core import ExcelParser, PdfProcessor


MODERN_STYLE = """
QMainWindow {
    background-color: #f4f6f9;
}
QGroupBox {
    font-weight: bold;
    font-size: 13px;
    border: 1px solid #dcdfe6;
    border-radius: 8px;
    margin-top: 12px;
    padding-top: 14px;
    background-color: #ffffff;
}
QGroupBox::title {
    subcontrol-origin: margin;
    subcontrol-position: top left;
    left: 14px;
    padding: 0 5px;
    color: #303133;
}
QLineEdit {
    border: 1px solid #dcdfe6;
    border-radius: 6px;
    padding: 6px 10px;
    background-color: #fcfcfc;
    font-size: 12px;
}
QLineEdit:focus {
    border-color: #409eff;
    background-color: #ffffff;
}
QPushButton {
    background-color: #409eff;
    color: white;
    border-radius: 6px;
    padding: 7px 16px;
    font-weight: bold;
    font-size: 12px;
    border: none;
}
QPushButton:hover {
    background-color: #66b1ff;
}
QPushButton:pressed {
    background-color: #3a8ee6;
}
QPushButton#btn_analyze {
    background-color: #e6a23c;
}
QPushButton#btn_analyze:hover {
    background-color: #ebb563;
}
QPushButton#btn_execute {
    background-color: #f56c6c;
    font-size: 14px;
    padding: 10px 24px;
}
QPushButton#btn_execute:hover {
    background-color: #f78989;
}
QPushButton#btn_secondary {
    background-color: #909399;
}
QPushButton#btn_secondary:hover {
    background-color: #a6a9ad;
}
QTableWidget {
    border: 1px solid #ebeef5;
    border-radius: 6px;
    background-color: #ffffff;
    gridline-color: #f2f6fc;
    selection-background-color: #ecf5ff;
    selection-color: #409eff;
    font-size: 12px;
}
QHeaderView::section {
    background-color: #fafafa;
    color: #606266;
    font-weight: bold;
    border: none;
    border-bottom: 1px solid #ebeef5;
    padding: 6px;
}
QProgressBar {
    border: 1px solid #dcdfe6;
    border-radius: 6px;
    text-align: center;
    background-color: #f5f7fa;
    height: 18px;
}
QProgressBar::chunk {
    background-color: #67c23a;
    border-radius: 5px;
}
QTextEdit {
    background-color: #1e1e1e;
    color: #d4d4d4;
    font-family: Consolas, "Courier New", monospace;
    font-size: 11px;
    border-radius: 6px;
    padding: 6px;
}
"""


class DropLineEdit(QLineEdit):
    """支持拖拽文件的输入框"""
    file_dropped = Signal(str)

    def __init__(self, placeholder="", parent=None):
        super().__init__(parent)
        self.setPlaceholderText(placeholder)
        self.setAcceptDrops(True)

    def dragEnterEvent(self, event):
        if event.mimeData().hasUrls():
            event.acceptProposedAction()
        else:
            event.ignore()

    def dropEvent(self, event):
        for url in event.mimeData().urls():
            file_path = url.toLocalFile()
            if os.path.isfile(file_path):
                self.setText(file_path)
                self.file_dropped.emit(file_path)
                break


class WorkerThread(QThread):
    """后台执行线程，避免大文件卡顿主界面"""
    log_signal = Signal(str)
    progress_signal = Signal(int)
    done_signal = Signal(dict)
    error_signal = Signal(str)

    def __init__(self, action: str, params: dict):
        super().__init__()
        self.action = action
        self.params = params

    def run(self):
        try:
            if self.action == "analyze":
                excel_path = self.params["excel_path"]
                pdf_path = self.params["pdf_path"]
                match_mode = self.params["match_mode"]
                page_offset = self.params["page_offset"]

                self.log_signal.emit(f"开始解析 Excel 文件: {os.path.basename(excel_path)}...")
                items = ExcelParser.parse(excel_path)
                deleted_items = ExcelParser.select_items(items, match_mode)
                if match_mode == 'seq':
                    self.log_signal.emit(f"序号模式：列出全部 {len(deleted_items)} 行，不要求底色或删除线。请勾选要删除的行。")
                else:
                    self.log_signal.emit(f"Excel 解析完毕: 共扫描 {len(items)} 项，识别到 {len(deleted_items)} 项标记为作废/删除。")

                matches = []
                if pdf_path and os.path.exists(pdf_path):
                    self.log_signal.emit(f"正在与 PDF 页面匹配 ({match_mode} 模式)...")
                    matches = PdfProcessor.match_pages_to_delete(
                        pdf_path=pdf_path,
                        delete_items=deleted_items,
                        match_mode=match_mode,
                        page_offset=page_offset
                    )
                    self.log_signal.emit("PDF 页面匹配计算完成。")
                else:
                    self.log_signal.emit("尚未选择 PDF 文件，暂不计算具体页码对应。")

                self.done_signal.emit({
                    "all_items": items,
                    "match_mode": match_mode,
                    "deleted_items": deleted_items,
                    "matches": matches
                })

            elif self.action == "execute":
                pdf_path = self.params["pdf_path"]
                out_path = self.params["out_path"]
                pages_to_remove = self.params["pages_to_remove"]

                self.log_signal.emit(f"开始生成新 PDF，待剔除页码: {sorted(list(pages_to_remove))}")
                res = PdfProcessor.execute_delete(pdf_path, out_path, pages_to_remove)
                self.log_signal.emit(f"处理成功！原页数: {res['original_pages']}，剔除页数: {res['deleted_pages']}，新文件页数: {res['retained_pages']}")
                self.done_signal.emit(res)

        except Exception as e:
            self.error_signal.emit(str(e))


class MainWindow(QMainWindow):
    def __init__(self):
        super().__init__()
        self.setWindowTitle("PDF 页面智能批量删除工具 (序号映射修复版)")
        self.resize(1000, 780)
        from .style import STYLE
        self.setStyleSheet(STYLE)

        self.last_parsed_matches = []
        self._busy = False
        self.init_ui()
        self.btn_execute.setEnabled(False)
        for edit in (self.edit_excel, self.edit_pdf):
            edit.textChanged.connect(self.invalidate_analysis)
        self.spin_offset.valueChanged.connect(self.invalidate_analysis)
        self.btn_group_mode.buttonClicked.connect(self.invalidate_analysis)
        self.table.setEditTriggers(QTableWidget.NoEditTriggers)

    def init_ui(self):
        central_widget = QWidget()
        self.setCentralWidget(central_widget)
        main_layout = QVBoxLayout(central_widget)
        main_layout.setContentsMargins(16, 12, 16, 12)
        main_layout.setSpacing(10)

        # 1. 文件选择区
        file_group = QGroupBox("第一步：选择排版文件（支持直接将文件拖拽进输入框）")
        file_layout = QVBoxLayout(file_group)

        # Excel 路径
        h1 = QHBoxLayout()
        h1.addWidget(QLabel("Excel 选手清单:"))
        self.edit_excel = DropLineEdit("拖拽 .xlsx 文件至此，或点击右侧浏览...")
        h1.addWidget(self.edit_excel, 1)
        btn_browse_excel = QPushButton("浏览...")
        btn_browse_excel.clicked.connect(self.browse_excel)
        h1.addWidget(btn_browse_excel)
        file_layout.addLayout(h1)

        # PDF 路径
        h2 = QHBoxLayout()
        h2.addWidget(QLabel("原始 PDF 文件:"))
        self.edit_pdf = DropLineEdit("拖拽 .pdf 文件至此，或点击右侧浏览...")
        h2.addWidget(self.edit_pdf, 1)
        btn_browse_pdf = QPushButton("浏览...")
        btn_browse_pdf.clicked.connect(self.browse_pdf)
        h2.addWidget(btn_browse_pdf)
        file_layout.addLayout(h2)

        main_layout.addWidget(file_group)

        # 2. 匹配规则与控制栏
        opt_group = QGroupBox("第二步：页面匹配规则与智能识别")
        opt_layout = QVBoxLayout(opt_group)
        modes_layout = QHBoxLayout()
        opt_layout.addLayout(modes_layout)

        self.radio_auto = QRadioButton("自动智能（优先内容，无文字按序号）")
        self.radio_content = QRadioButton("卡号 / 姓名精准检索")
        self.radio_seq = QRadioButton("序号对应页码（列出全部行）")
        self.radio_seq.setToolTip("不要求底色或删除线；按 Excel 序号 + 偏移量对应 PDF 页码。无标记的行请手动勾选。")
        self.radio_auto.setChecked(True)

        self.btn_group_mode = QButtonGroup(self)
        self.btn_group_mode.addButton(self.radio_auto, 0)
        self.btn_group_mode.addButton(self.radio_content, 1)
        self.btn_group_mode.addButton(self.radio_seq, 2)

        modes_layout.addWidget(self.radio_auto)
        modes_layout.addWidget(self.radio_content)
        modes_layout.addWidget(self.radio_seq)

        options_actions = QHBoxLayout()
        opt_layout.addLayout(options_actions)
        options_actions.addWidget(QLabel("封面页偏移量:"))
        self.spin_offset = QSpinBox()
        self.spin_offset.setRange(-10, 100)
        self.spin_offset.setValue(0)
        self.spin_offset.setToolTip("若 PDF 前面有 1 页封面，则填 1；默认第 1 项即第 1 页，填 0")
        options_actions.addWidget(self.spin_offset)

        options_actions.addStretch()
        self.btn_analyze = QPushButton("① 分析 Excel 并匹配页码")
        self.btn_analyze.setObjectName("btn_analyze")
        self.btn_analyze.clicked.connect(self.start_analyze)
        options_actions.addWidget(self.btn_analyze)

        main_layout.addWidget(opt_group)

        # 3. 待删除数据表格核对区（核心防错）
        table_group = QGroupBox("第三步：核对待删除项（打勾项将被删除，请仔细核对选手与卡号）")
        table_layout = QVBoxLayout(table_group)

        top_table_bar = QHBoxLayout()
        self.lbl_table_summary = QLabel("暂无待处理数据，请先点击【分析 Excel】")
        self.lbl_table_summary.setStyleSheet("color: #a0a6ae; font-size: 12px;")
        top_table_bar.addWidget(self.lbl_table_summary)
        top_table_bar.addStretch()

        btn_select_all = QPushButton("全选")
        btn_select_all.setObjectName("btn_secondary")
        btn_select_all.clicked.connect(self.select_all_items)
        top_table_bar.addWidget(btn_select_all)

        btn_deselect_all = QPushButton("全不选")
        btn_deselect_all.setObjectName("btn_secondary")
        btn_deselect_all.clicked.connect(self.deselect_all_items)
        top_table_bar.addWidget(btn_deselect_all)

        table_layout.addLayout(top_table_bar)

        self.table = QTableWidget()
        self.table.setColumnCount(7)
        self.table.setHorizontalHeaderLabels([
            "删除勾选", "表格序号", "卡号/编号", "战队", "选手ID/姓名", "PDF 目标页码", "标记 / 选择说明"
        ])
        self.table.horizontalHeader().setSectionResizeMode(QHeaderView.Stretch)
        self.table.horizontalHeader().setSectionResizeMode(0, QHeaderView.ResizeToContents)
        self.table.horizontalHeader().setSectionResizeMode(1, QHeaderView.ResizeToContents)
        self.table.horizontalHeader().setSectionResizeMode(5, QHeaderView.ResizeToContents)
        table_layout.addWidget(self.table)

        main_layout.addWidget(table_group, 1)

        # 4. 执行导出区
        exec_group = QGroupBox("第四步：执行删除并导出")
        exec_layout = QHBoxLayout(exec_group)

        exec_layout.addWidget(QLabel("新文件保存至:"))
        self.edit_out_pdf = QLineEdit()
        self.edit_out_pdf.setPlaceholderText("默认保存至原 PDF 相同目录下的 xxx_已剔除.pdf")
        exec_layout.addWidget(self.edit_out_pdf, 1)

        btn_browse_out = QPushButton("更改路径...")
        btn_browse_out.clicked.connect(self.browse_output)
        exec_layout.addWidget(btn_browse_out)

        self.btn_execute = QPushButton("② 开始安全剔除并导出新 PDF")
        self.btn_execute.setObjectName("btn_execute")
        self.btn_execute.clicked.connect(self.start_execute)
        exec_layout.addWidget(self.btn_execute)

        main_layout.addWidget(exec_group)

        # 5. 日志与进度输出
        log_group = QGroupBox("执行日志与状态")
        log_layout = QVBoxLayout(log_group)
        self.log_text = QTextEdit()
        self.log_text.setReadOnly(True)
        self.log_text.setMaximumHeight(100)
        log_layout.addWidget(self.log_text)
        main_layout.addWidget(log_group)

        self.append_log("系统就绪。请选择 Excel 选手清单与原始 PDF 文件开始操作。")

    def append_log(self, msg: str):
        self.log_text.append(f">> {msg}")
        self.log_text.verticalScrollBar().setValue(self.log_text.verticalScrollBar().maximum())

    def browse_excel(self):
        file_path, _ = QFileDialog.getOpenFileName(
            self, "选择 Excel 清单文件", "", "Excel 文件 (*.xlsx)"
        )
        if file_path:
            self.edit_excel.setText(file_path)

    def browse_pdf(self):
        file_path, _ = QFileDialog.getOpenFileName(
            self, "选择原始 PDF 文件", "", "PDF 文件 (*.pdf)"
        )
        if file_path:
            self.edit_pdf.setText(file_path)
            # 自动生成默认输出路径
            base, ext = os.path.splitext(file_path)
            self.edit_out_pdf.setText(f"{base}_已剔除作废页{ext}")

    def browse_output(self):
        file_path, _ = QFileDialog.getSaveFileName(
            self, "另存为新 PDF 文件", self.edit_out_pdf.text() or "", "PDF 文件 (*.pdf)"
        )
        if file_path:
            self.edit_out_pdf.setText(file_path)

    def get_match_mode(self) -> str:
        idx = self.btn_group_mode.checkedId()
        if idx == 1:
            return "content"
        elif idx == 2:
            return "seq"
        return "auto"

    def invalidate_analysis(self, *args):
        self.last_parsed_matches = []
        self.table.setRowCount(0)
        self.btn_execute.setEnabled(False)
        self.lbl_table_summary.setText('文件或匹配规则已更新，请重新分析；序号模式不要求底色或删除线。')

    def set_busy(self, busy):
        self._busy = busy
        for group in self.centralWidget().findChildren(QGroupBox):
            group.setEnabled(not busy)
        self.btn_analyze.setEnabled(not busy)
        self.btn_execute.setEnabled(not busy and any(m.get('status') == 'matched' for m in self.last_parsed_matches))

    def selected_pages(self):
        pages = set()
        for row in range(self.table.rowCount()):
            check = self.table.item(row, 0)
            if check and check.flags() & Qt.ItemIsUserCheckable and check.checkState() == Qt.Checked:
                page = check.data(Qt.UserRole)
                if isinstance(page, int) and page > 0:
                    pages.add(page)
        return pages

    def closeEvent(self, event):
        if self._busy:
            QMessageBox.information(self, '正在处理', '请等待当前处理完成后再关闭程序。')
            event.ignore()
        else:
            super().closeEvent(event)

    def start_analyze(self):
        if self._busy:
            return
        excel_path = self.edit_excel.text().strip()
        pdf_path = self.edit_pdf.text().strip()

        if not excel_path or not os.path.exists(excel_path):
            QMessageBox.warning(self, "提示", "请先选择有效的 Excel 清单文件！")
            return

        self.invalidate_analysis()
        self.set_busy(True)
        self.append_log("正在解析数据，请稍候...")

        params = {
            "excel_path": excel_path,
            "pdf_path": pdf_path,
            "match_mode": self.get_match_mode(),
            "page_offset": self.spin_offset.value()
        }

        self.worker = WorkerThread("analyze", params)
        self.worker.log_signal.connect(self.append_log)
        self.worker.done_signal.connect(self.on_analyze_done)
        self.worker.error_signal.connect(self.on_worker_error)
        self.worker.start()

    def on_analyze_done(self, data: dict):
        self.set_busy(False)
        self.btn_execute.setEnabled(False)
        deleted_items = data.get("deleted_items", [])
        matches = data.get("matches", [])
        self.last_parsed_matches = matches

        self.table.setRowCount(0)
        if not deleted_items:
            self.lbl_table_summary.setText("没有可列出的项目。无标记清单请选择“序号对应页码”。")
            QMessageBox.information(self, "分析结果", "当前模式没有找到项目。若要按未标记的序号删除，请选择“序号对应页码（列出全部行）”后重新分析。")
            return

        self.lbl_table_summary.setText(f"共列出 {len(deleted_items)} 项；只删除勾选项。无标记行需手动勾选，未匹配行不可勾选。")
        self.table.setRowCount(len(deleted_items))

        # Excel row identity is unique even when card IDs are blank or duplicated.
        match_map = {m['item']['row_num']: m for m in matches if m.get('item')}

        for row, item in enumerate(deleted_items):
            # 勾选框
            chk_item = QTableWidgetItem()
            m = match_map.get(item['row_num'])
            page_num = m.get('target_page_num') if m and m.get('status') == 'matched' else None
            chk_item.setData(Qt.UserRole, page_num)
            chk_item.setFlags(Qt.ItemIsEnabled | Qt.ItemIsSelectable | (Qt.ItemIsUserCheckable if page_num else Qt.NoItemFlags))
            chk_item.setCheckState(Qt.Checked if page_num and item.get('is_deleted') else Qt.Unchecked)
            self.table.setItem(row, 0, chk_item)

            # 序号
            self.table.setItem(row, 1, QTableWidgetItem(str(item['seq_num']) if item['seq_num'] is not None else item.get('seq_raw', '无效')))
            # 卡号
            self.table.setItem(row, 2, QTableWidgetItem(item["card_id"]))
            # 战队
            self.table.setItem(row, 3, QTableWidgetItem(item["team"]))
            # 选手
            self.table.setItem(row, 4, QTableWidgetItem(item["player"]))

            # PDF 目标页码
            target_page_str = "未关联PDF"
            if m:
                if m.get("target_page_num"):
                    target_page_str = f"第 {m['target_page_num']} 页"
                else:
                    target_page_str = f"未找到 ({m.get('matched_by', '')})"
            page_item = QTableWidgetItem(target_page_str)
            page_item.setForeground(QColor("#f56c6c"))
            self.table.setItem(row, 5, page_item)

            # 原因
            reason_str = " + ".join(item.get("delete_reasons", [])) or "无样式标记；勾选后才删除"
            self.table.setItem(row, 6, QTableWidgetItem(reason_str))

        self.btn_execute.setEnabled(any(m.get('status') == 'matched' for m in matches))
        self.append_log(f"分析完成！已列出 {len(deleted_items)} 个候选项。请勾选要删除的序号并核对页码。")

    def select_all_items(self):
        for r in range(self.table.rowCount()):
            item = self.table.item(r, 0)
            if item and item.flags() & Qt.ItemIsUserCheckable:
                item.setCheckState(Qt.Checked)

    def deselect_all_items(self):
        for r in range(self.table.rowCount()):
            item = self.table.item(r, 0)
            if item:
                item.setCheckState(Qt.Unchecked)

    def start_execute(self):
        if self._busy:
            return
        pdf_path = self.edit_pdf.text().strip()
        if not pdf_path or not os.path.exists(pdf_path):
            QMessageBox.warning(self, "提示", "请先选择有效的原始 PDF 文件！")
            return

        out_path = self.edit_out_pdf.text().strip()
        if not out_path:
            base, ext = os.path.splitext(pdf_path)
            out_path = f"{base}_已剔除作废页{ext}"
            self.edit_out_pdf.setText(out_path)

        # 收集被勾选的页码
        pages_to_remove = self.selected_pages()

        if not pages_to_remove:
            QMessageBox.warning(self, "提示", "未勾选任何有效的待删除 PDF 页面！请核对列表中的【PDF 目标页码】。")
            return

        # 二次安全弹窗确认
        reply = QMessageBox.question(
            self, "确认删除",
            f"确定要从 PDF 中删除选中的 {len(pages_to_remove)} 个页面吗？\n\n"
            f"目标页码: {sorted(list(pages_to_remove))}\n\n"
            f"原 PDF 文件将完整保留，新文件将生成至:\n{out_path}",
            QMessageBox.Yes | QMessageBox.No, QMessageBox.Yes
        )

        if reply != QMessageBox.Yes:
            return

        self.set_busy(True)
        self.append_log("正在执行页面剔除生成新 PDF...")

        params = {
            "pdf_path": pdf_path,
            "out_path": out_path,
            "pages_to_remove": pages_to_remove
        }

        self.worker = WorkerThread("execute", params)
        self.worker.log_signal.connect(self.append_log)
        self.worker.done_signal.connect(self.on_execute_done)
        self.worker.error_signal.connect(self.on_worker_error)
        self.worker.start()

    def on_execute_done(self, res: dict):
        self.set_busy(False)
        out_path = res["output_path"]

        msg = (
            f"【处理完成】\n\n"
            f"原始总页数: {res['original_pages']} 页\n"
            f"成功剔除: {res['deleted_pages']} 页\n"
            f"新文件保留: {res['retained_pages']} 页\n\n"
            f"新文件已保存至:\n{out_path}"
        )

        box = QMessageBox(self)
        box.setWindowTitle("导出成功")
        box.setIcon(QMessageBox.Information)
        box.setText(msg)
        btn_open_folder = box.addButton("打开所在文件夹", QMessageBox.ActionRole)
        btn_open_pdf = box.addButton("打开新 PDF", QMessageBox.ActionRole)
        box.addButton("完成", QMessageBox.RejectRole)
        box.exec()

        if box.clickedButton() == btn_open_folder:
            folder = os.path.dirname(os.path.abspath(out_path))
            QDesktopServices.openUrl(QUrl.fromLocalFile(folder))
        elif box.clickedButton() == btn_open_pdf:
            QDesktopServices.openUrl(QUrl.fromLocalFile(os.path.abspath(out_path)))

    def on_worker_error(self, err_msg: str):
        self.set_busy(False)
        self.append_log(f"错误: {err_msg}")
        QMessageBox.critical(self, "发生错误", f"处理过程中发生错误:\n{err_msg}")


def main():
    app = QApplication(sys.argv)
    window = MainWindow()
    window.show()
    sys.exit(app.exec())


if __name__ == "__main__":
    main()
