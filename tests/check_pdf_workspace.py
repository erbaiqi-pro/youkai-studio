"""Windows UI regression with hidden Tk, local browser printing and a mocked AI transport."""
from pathlib import Path
import time,os,sys,tkinter as tk,struct,ctypes,tempfile
if __name__!="__main__" or sys.platform!="win32":
    raise SystemExit("Run this Windows smoke test with python tests/check_pdf_workspace.py")
root=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(root/"src/modules"),str(root/"dev_dependencies/pdfium-python")]
from tkinter import messagebox,ttk,filedialog
from unittest.mock import patch
from pdfcheck.gui import App
from pdfcheck import deepseek
from pdfcheck.review import read_result
from pdfcheck.workspace import Action
from test_pdf_core import make_pdf
from PIL import Image
import json

scratch=tempfile.TemporaryDirectory(prefix='youkai-ui-')
d=Path(scratch.name)
os.environ["YOUKAI_DATA"]=str(d)
old=d/"旧稿.pdf"
new=d/"新稿.pdf"
make_pdf(old,[{}]*6)
make_pdf(new,[{},{"text":"X"},{},{},{},{}])
top=tk.Toplevel
class Hide(top):
    def __init__(self,*a,**kw):
        super().__init__(*a,**kw)
        self.attributes("-alpha",0)
tk.Toplevel=Hide
messages=[]
messagebox.showwarning=messagebox.showerror=lambda *a,**kw:messages.append(str(a))
messagebox.askyesno=lambda *a,**kw:True
def children(w):
    for c in w.winfo_children():
        yield c
        yield from children(c)
def modal():
    app.update()
    return [w for w in app.winfo_children() if isinstance(w,Hide)][-1]
def modal_btn(w,name):
    return next(b for b in children(w) if isinstance(b,ttk.Button) and b["text"]==name)
def wait():
    t=time.time()
    while app.busy and time.time()-t<40:
        app.update()
        time.sleep(.02)
    app.update()
    assert not app.busy and not errors,(app.status.get(),errors)
def drop(tile,path):
    # Deliver a normal Explorer DROPFILES object to our own file slot.
    kernel=ctypes.windll.kernel32
    kernel.GlobalAlloc.restype=ctypes.c_void_p
    kernel.GlobalLock.restype=ctypes.c_void_p
    kernel.GlobalLock.argtypes=[ctypes.c_void_p]
    kernel.GlobalUnlock.argtypes=[ctypes.c_void_p]
    data=struct.pack("<5I",20,0,0,0,1)+(str(path)+"\0\0").encode("utf-16-le")
    block=kernel.GlobalAlloc(0x42,len(data))
    addr=kernel.GlobalLock(block)
    ctypes.memmove(addr,data,len(data))
    kernel.GlobalUnlock(block)
    ctypes.windll.user32.SendMessageW(ctypes.c_void_p(tile.winfo_id()),0x233,ctypes.c_void_p(block),0)
    time.sleep(.14)
    app.update()
app=App()
app.geometry("1049x610+0+0")
app.attributes("-alpha",0)
errors=[]
app.report_callback_exception=lambda *args: errors.append(args)
app.update()
drop(app.tiles[0],old)
drop(app.tiles[1],new)
assert app.old.get()==str(old) and app.new.get()==str(new),(app.old.get(),app.new.get())
app.swap_button.invoke()
assert app.new.get()==str(old)
app.swap()
app.settings_button.invoke()
w=modal()
modal_btn(w,"完成").invoke()
app.secret.set("sk-test-12345")
app.plan_button.invoke()
w=modal()
box=next(c for c in children(w) if isinstance(c,tk.Text))
def popup():
    app.update()
    assert not errors, errors
    return next(c for c in w.winfo_children() if isinstance(c,Hide))
def paste_key():
    box.focus_force()
    app.update()
    box.event_generate("<Control-KeyPress-v>")
    app.update()
def content():
    return box.get("1.0","end-1c")
def fake_shot(image,key):
    assert image.getpixel((5,5))==(13,22,33) and image.size==(500,190)
    return "002\t转正",{"002":[{"label":"行","image":"example"}]},112
# Leave the system clipboard untouched. Tk reads the selection a second time
# through Tcl when our handler falls through to native text paste.
app.tk.eval("rename ::tk::GetSelection ::tk::savedSelection; proc ::tk::GetSelection {w kind args} {return $::testClipboard}")
app.tk.setvar("testClipboard","001\t改图")
try:
    with patch.object(box,"clipboard_get",return_value="001\t改图"),patch("PIL.ImageGrab.grabclipboard") as grab:
        paste_key()
        assert content()=="001\t改图",(content(),errors)
        grab.assert_not_called()
finally:
    app.tk.eval("rename ::tk::GetSelection {}; rename ::tk::savedSelection ::tk::GetSelection")
with patch.object(box,"clipboard_get",side_effect=tk.TclError()), \
     patch("PIL.ImageGrab.grabclipboard",side_effect=lambda:Image.new("RGB",(500,190),(13,22,33))), \
     patch.object(deepseek,"read_screenshot",side_effect=fake_shot) as reader:
    paste_key()
    confirm=popup()
    assert any(getattr(c,"image",None) for c in children(confirm))
    assert modal_btn(confirm,"发送截图识别").winfo_ismapped()
    assert modal_btn(w,"保存反馈").winfo_ismapped()
    print("Feedback and preview sizes",w.winfo_geometry(),confirm.winfo_geometry())
    reader.assert_not_called()
    with patch.object(messagebox,"askyesno",return_value=False):
        modal_btn(confirm,"发送截图识别").invoke()
    modal_btn(confirm,"取消").invoke()
    reader.assert_not_called()
    assert content()=="001\t改图"
    modal_btn(w,"粘贴截图").invoke()
    modal_btn(popup(),"发送截图识别").invoke()
    assert app.busy and str(box["state"])=="disabled"
    wait()
    assert str(box["state"])=="normal"
    assert reader.call_count==1 and content()=="001\t改图\n002\t转正",(content(),errors)
    reader.side_effect=ValueError("截图识别测试失败")
    box.event_generate("<<Paste>>")
    modal_btn(popup(),"发送截图识别").invoke()
    wait()
    assert "截图识别测试失败" in messages.pop() and content()=="001\t改图\n002\t转正"
    assert str(box["state"])=="normal"
with patch("PIL.ImageGrab.grabclipboard",return_value=None):
    modal_btn(w,"粘贴截图").invoke()
    assert content()=="001\t改图\n002\t转正" and not app.busy
modal_btn(w,"保存反馈").invoke()
assert "002" in app.refs and app.plan=="001\t改图\n002\t转正"
app.plan_button.invoke()
w=modal()
box=next(c for c in children(w) if isinstance(c,tk.Text))
sample=d/"本地.png"
Image.new("RGB",(500,190),(13,22,33)).save(sample)
with patch.object(filedialog,"askopenfilename",return_value=str(sample)),patch.object(deepseek,"read_screenshot",side_effect=fake_shot):
    modal_btn(w,"选择图片").invoke()
    modal_btn(popup(),"发送截图识别").invoke()
    wait()
    assert content()=="002\t转正"
modal_btn(w,"清空").invoke()
modal_btn(w,"保存反馈").invoke()
assert not app.plan and not app.refs
print("PASS Ctrl+V, text, image preview, opt-in, append, cancellation, failure, file selection")
app.plan_button.invoke()
w=modal()
box=next(c for c in children(w) if isinstance(c,tk.Text))
box.insert("1.0","001 换图\n002 换图\n003 放大\n004 调整排版\n005 调整文字")
modal_btn(w,"保存反馈").invoke()
app.update()
assert "反馈 5 条"==app.plan_button.text
print('PASS drag, swap, settings and feedback')
app.start()
wait()
assert app.screen=="summary" and app.report_current(),(messages,errors)
assert app.report_button.winfo_ismapped()
assert app.report_button.winfo_rooty()-app.winfo_rooty()+app.report_button.winfo_height()<=610
before=app.report_file
with patch("os.startfile") as opener:
    app.open_report()
    assert opener.call_count==1
app.inspect(0)
app.update()
app.focus_index(0)
app.update()
assert app.mark_bar.winfo_ismapped()
app.mark("unexpected")
app.update()
app.review_note()
w=modal()
box=[c for c in children(w) if isinstance(c,tk.Text)][-1]
box.insert("end","测试审核意见")
modal_btn(w,"保存意见").invoke()
app.summary_view()
app.update()
assert not app.report_current()
with patch("os.startfile") as opener:
    app.open_report()
    wait()
    assert opener.call_count==1 and before!=app.report_file and before.exists()
print("PASS manual marks, notes, open and update")
app.inspect(2)
app.update()
orig=deepseek.review_batch
def stub(*args):
    def response(key,body):
        return {"choices":[{"finish_reason":"stop","message":{"content":json.dumps({"checks":[{"task":"画面","status":"待确认","evidence":"示例证据"}]})}}]}
    return orig(*args,transport=response)
app.secret.set("sk-test-12345")
with patch.object(deepseek,"review_batch",stub):
    app.cloud_dialog()
    w=modal()
    scope=next(c for c in children(w) if isinstance(c,ttk.Combobox))
    assert scope.get().startswith("仅当前页"),scope.get()
    modal_btn(w,"确认送审范围").invoke()
    wait()
    assert app.screen=="inspect" and app.report_current() and "ai" in app.result["pages"][2],(messages,app.status.get())
app.summary_view()
app.update()
app.new_check()
assert not app.plan and not app.new.get()
with patch.object(filedialog,"askopenfilename",return_value=str(before.parent/"result.json")):
    app.load()
    app.update()
assert app.screen=="summary" and app.report_current()
print('PASS simulated AI, auto refresh, saved result')
app.new_check()
app.old.set(str(old))
app.new.set(str(new))
with patch("pdfcheck.auto_report.export_pdf",side_effect=ValueError('测试排版失败')):
    app.start()
    wait()
    assert app.screen=="summary" and not app.report_current()
assert len(messages)==1 and "测试排版失败" in messages[0],(messages,errors)
app.new_check(True)
app.start()
app.cancel_task()
wait()
assert app.screen=="setup" and not errors
print('PASS failure fallback and cancellation')
app.destroy()
scratch.cleanup()
