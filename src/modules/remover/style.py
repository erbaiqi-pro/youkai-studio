STYLE = '''
QWidget { background: #101113; color: #ececec; font-family: "Microsoft YaHei"; font-size: 12px; }
QGroupBox { background: #191b1f; border: 1px solid #34373e; border-radius: 9px; margin-top: 12px; padding: 15px 10px 10px; font-weight: bold; }
QGroupBox::title { subcontrol-origin: margin; subcontrol-position: top left; left: 14px; padding: 0 6px; color: #f5ff00; background: #101113; }
QLabel, QRadioButton { background: transparent; }
QLineEdit, QSpinBox { background: #101113; border: 1px solid #34373e; border-radius: 5px; padding: 7px 10px; selection-background-color: #f5ff00; selection-color: #101113; }
QLineEdit:focus, QSpinBox:focus { border-color: #f5ff00; }
QPushButton { background: #2a2d32; color: #ececec; border: 1px solid #3a3e45; border-radius: 6px; padding: 8px 15px; font-weight: bold; }
QPushButton:hover { background: #363a40; border-color: #f5ff00; }
QPushButton:pressed { background: #484d23; }
QPushButton:disabled { color: #6d7279; background: #202226; border-color: #2a2d32; }
QPushButton#btn_analyze, QPushButton#btn_execute { background: #f5ff00; color: #101113; border-color: #f5ff00; }
QPushButton#btn_analyze:hover, QPushButton#btn_execute:hover { background: #ffffff; }
QPushButton#btn_analyze:disabled, QPushButton#btn_execute:disabled { color: #777c83; background: #292c31; border-color: #34373e; }
QTableWidget { background: #141619; alternate-background-color: #1b1d21; border: 1px solid #34373e; gridline-color: #2c2f35; selection-background-color: #43471c; selection-color: #f5ff00; }
QHeaderView::section { background: #25282d; color: #a0a6ae; padding: 8px; border: 0; border-right: 1px solid #34373e; border-bottom: 1px solid #34373e; }
QTableCornerButton::section { background: #25282d; border: none; }
QRadioButton::indicator, QCheckBox::indicator { width: 14px; height: 14px; border: 1px solid #737982; background: #101113; }
QRadioButton::indicator { border-radius: 7px; }
QRadioButton::indicator:checked, QCheckBox::indicator:checked { background: #f5ff00; border: 2px solid #939b0a; }
QTextEdit { background: #101113; color: #a0a6ae; border: 1px solid #34373e; border-radius: 5px; padding: 6px; font-family: Consolas, "Microsoft YaHei"; }
QScrollBar:vertical { width: 10px; background: #191b1f; } QScrollBar::handle:vertical { background: #444951; min-height: 24px; border-radius: 4px; }
QToolTip { color: #ececec; background: #25282d; border: 1px solid #626970; }
'''
