"""Each revision has an immutable PDF alongside its local result."""
from __future__ import annotations

from hashlib import sha256
import json
from pathlib import Path
import uuid

from .core import Cancelled, digest_file
from .pdf_report import export_pdf


def revision(result):
    payload = json.dumps(result,ensure_ascii=False,sort_keys=True,separators=(",",":"))
    return sha256(("proof-report-2\n"+payload).encode("utf8")).hexdigest()


def existing(result,directory):
    root = Path(directory)
    try:
        info = json.loads((root/"report-index.json").read_text(encoding="utf8"))
        name = info["name"]
        if not isinstance(name,str) or not name.startswith("核对报告") or not name.endswith(".pdf"):
            return None
        if Path(name).name != name or info["revision"]!=revision(result):
            return None
        file = root/name
        if file.resolve().parent==root.resolve() and file.is_file() and digest_file(file)==info["sha256"]:
            return file
    except (ValueError,TypeError,KeyError,OSError):
        pass
    return None


def build(result,directory,progress,cancel):
    if cancel():
        raise Cancelled()
    cached=existing(result,directory)
    if cached:
        return cached
    root=Path(directory)
    target=root/"核对报告.pdf"
    # Keep all previous reports, including ones saved under the same name by hand.
    number=1
    while target.exists() or target.is_symlink():
        number+=1
        target=root/("核对报告_%02d.pdf"%number)
    pdf=export_pdf(result,root,target,progress,cancel)
    data={"name":pdf.name,"revision":revision(result),"sha256":digest_file(pdf)}
    tmp=root/("report-"+uuid.uuid4().hex+".tmp")
    tmp.write_text(json.dumps(data,ensure_ascii=False),encoding="utf8")
    tmp.replace(root/"report-index.json")
    return pdf

