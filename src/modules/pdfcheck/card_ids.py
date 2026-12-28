"""Cross-check card families against local PDF samples before assigning the feedback."""
from __future__ import annotations

import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

from PIL import Image

# The Windows OCR engine is optional. Only a fixed local command is run; no
# document text, filenames or feedback are interpolated into shell commands.
OCR_SCRIPT = r"""$ErrorActionPreference="Stop"
[Console]::OutputEncoding=[System.Text.UTF8Encoding]::new($false)
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null=[Windows.Storage.StorageFile,Windows.Storage,ContentType=WindowsRuntime]
$null=[Windows.Storage.Streams.IRandomAccessStream,Windows.Storage.Streams,ContentType=WindowsRuntime]
$null=[Windows.Graphics.Imaging.BitmapDecoder,Windows.Graphics.Imaging,ContentType=WindowsRuntime]
$null=[Windows.Graphics.Imaging.SoftwareBitmap,Windows.Graphics.Imaging,ContentType=WindowsRuntime]
$null=[Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]
$null=[Windows.Media.Ocr.OcrResult,Windows.Foundation,ContentType=WindowsRuntime]
$async=([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {$_.Name -eq 'AsTask' -and $_.GetParameters().Length -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation'+[char]96+'1'} |Select-Object -First 1)
function Wait-OcrValue($op,[type]$type){
  $job=$async.MakeGenericMethod($type).Invoke($null,@($op))
  $job.GetAwaiter().GetResult()
}
$engine=[Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
$file=Wait-OcrValue ([Windows.Storage.StorageFile]::GetFileFromPathAsync($env:YOUKAI_PROBE)) ([Windows.Storage.StorageFile])
$stream=Wait-OcrValue ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
$decoder=Wait-OcrValue ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
$bmp=Wait-OcrValue ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
$scan=Wait-OcrValue ($engine.RecognizeAsync($bmp)) ([Windows.Media.Ocr.OcrResult])
foreach($line in $scan.Lines){
  foreach($word in $line.Words){
    Write-Output ("{0}|{1}|{2}" -f [int]$word.BoundingRect.X,[int]$word.BoundingRect.Y,$word.Text)
  }
}
$bmp.Dispose()
$stream.Dispose()"""


def read_sample(canvas):
    if sys.platform!="win32":
        return ""
    powershell=Path(os.environ["SystemRoot"])/"System32/WindowsPowerShell/v1.0/powershell.exe"
    try:
        with tempfile.TemporaryDirectory(prefix="yk-codes-") as tmp:
            sample=Path(tmp)/"codes.png"
            canvas.save(sample)
            env=dict(os.environ,YOUKAI_PROBE=str(sample))
            env.pop("DEEPSEEK_API_KEY",None)
            call=subprocess.run([str(powershell),"-NoProfile","-NonInteractive","-Command",OCR_SCRIPT],
                    stdin=subprocess.DEVNULL,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL,
                    creationflags=subprocess.CREATE_NO_WINDOW,env=env,timeout=10)
            return call.stdout.decode("utf8","replace") if call.returncode==0 else ""
    except (OSError,subprocess.SubprocessError):
        return ""


def series(code):
    match=re.fullmatch(r"([A-Z0-9_.-]*[A-Z][A-Z_.-]*)([0-9]{2,})",code.upper())
    return match[1] if match and len(match[1])>=2 else None


def sample_families(plan):
    return {p:series(row["code"]) for p,row in plan.items() if p and series(row["code"])}


def validate_codes(plan,scans):
    """Require repeated distinct page numbers to avoid blocking on one uncertain OCR hit."""
    requested=sample_families(plan)
    if not requested:
        return None
    families={}
    for (side,no),words in scans.items():
        for word in words:
            for code in re.findall(r"[A-Z0-9_.-]+",word.upper()):
                prefix=series(code)
                if prefix and int(code[len(prefix):])==no:
                    families.setdefault((side,prefix),set()).add(no)
    checks=[]
    for (side,prefix),numbers in families.items():
        if len(numbers)<2:
            continue
        expected={requested[n] for n in numbers if n in requested}
        if len(expected)==1 and prefix not in expected and not any(
                (side,f) in families for f in expected):
            raise ValueError("反馈卡号与%s PDF 不一致。\n反馈为 %s，页面抽检读到 %s（第 %s 页）。\n"
                             "已暂停套用反馈。请核对是否选错系列或截图。如确定只按页码对照，请把卡号改成实际旧页码。"
                             %(side,next(iter(expected)),prefix,"、".join(map(str,sorted(numbers)))))
        if prefix in expected:
            checks.append("%s %s（%d 页）"%(side,prefix,len(numbers)))
    return "卡号系列抽检　"+"，".join(checks) if checks else "卡号系列未能可靠识别，请按旧版页码核实反馈。"


def check_family(plan,pairs,descriptors,preview):
    families=sample_families(plan)
    if not families:
        return None
    samples=[(i,j) for i,j in pairs if i is not None and i+1 in families and j is not None]
    if len(samples)>5:
        samples=[samples[round(i*(len(samples)-1)/4)] for i in range(5)]
    if not samples:
        return None
    scans={}
    canvas=None
    for row,(i,j) in enumerate(samples):
        for side,page in enumerate((i,j)):
            key=(("旧版","新版")[side],i+1)
            text=descriptors[side][page]["text"]
            scans[key]=[text]
            if not re.search(r"[A-Za-z][A-Za-z_.-]*\d{2,}",text):
                if canvas is None:
                    canvas=Image.new("RGB",(2220,600*len(samples)),"white")
                img=preview(side,page)
                img.thumbnail((1090,577))
                canvas.paste(img,(side*1110,row*600))
    if canvas:
        for line in read_sample(canvas).splitlines():
            parts=line.split("|",2)
            if len(parts)==3 and parts[0].isdigit() and parts[1].isdigit():
                col,row=int(parts[0])//1110,int(parts[1])//600
                if row<len(samples) and col<2:
                    scans[(("旧版","新版")[col],samples[row][0]+1)].append(parts[2])
    return validate_codes(plan,scans)

