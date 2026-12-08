"""Render this project's Qt widgets without interacting with other desktop apps."""
import os
os.environ['QT_QPA_PLATFORM']='offscreen'
from pathlib import Path
import sys
ROOT=Path(__file__).resolve().parent.parent
sys.path.insert(0,str(ROOT/'src/modules'))
from PySide6.QtWidgets import QApplication
from PySide6.QtGui import QFont, QFontDatabase
from remover.gui_app import MainWindow
app=QApplication([])
QFontDatabase.addApplicationFont(str(Path(os.environ['WINDIR'])/'Fonts/msyh.ttc'))
app.setFont(QFont('Microsoft YaHei',9))
window=MainWindow()
window.resize(1249,750)
window.show()
app.processEvents()
window.grab().save(str(ROOT/'artifacts/YOUKAI_PDF批量删页.png'))
window.resize(1040,720)
app.processEvents()
for widget in (window.radio_auto,window.radio_content,window.radio_seq,window.btn_analyze,window.btn_execute,window.edit_out_pdf):
    point=widget.mapTo(window,widget.rect().bottomRight())
    if point.x()>=window.width() or point.y()>=window.height():
        raise RuntimeError('A required action is clipped: '+str(widget))
print('Qt remover actions fit the compact workspace:',window.width(),window.height())
window.close()
