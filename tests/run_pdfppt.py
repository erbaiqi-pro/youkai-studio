"""Actual embedded UI conversion and cancellation regression; uses archived PDFs."""
from pathlib import Path
import json, os, subprocess, sys, time

ROOT=Path(__file__).resolve().parent.parent
release=ROOT/'release/YOUKAI'
if '--skip-build' not in sys.argv or not (release/'YOUKAI.exe').is_file():
    subprocess.run(['powershell.exe','-NoProfile','-ExecutionPolicy','Bypass','-File',str(ROOT/'build.ps1'),'-SkipWorker'],check=True)
csc=Path(os.environ['WINDIR'])/'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll','System.Web.Extensions.dll','System.Xml.dll']
test=release/'PdfPptIntegrationTests.exe'
subprocess.run([str(csc),'/nologo','/utf8output','/codepage:65001','/target:winexe','/platform:x64','/out:'+str(test),'/reference:'+str(release/'YOUKAI.exe')]+['/reference:'+r for r in refs]+[str(ROOT/'tests/PdfPptIntegrationTests.cs')],check=True)
case=ROOT/'artifacts'/('pdfppt-'+time.strftime('%Y%m%d-%H%M%S'))
env=dict(os.environ);env['YOUKAI_DATA_ROOT']=str(case/'工作数据')
placement=release/'ImagePlacementTests.exe'
subprocess.run([str(csc),'/nologo','/utf8output','/codepage:65001','/target:exe','/platform:x64','/out:'+str(placement),'/reference:'+str(release/'YOUKAI.exe')]+['/reference:'+r for r in refs]+[str(ROOT/'tests/ImagePlacementTests.cs')],check=True)
geometry=subprocess.run([str(placement),str(case/'image-placement'),str(ROOT/'归档/示例与原稿/PDF转PPT')],env=env,cwd=release,creationflags=subprocess.CREATE_NO_WINDOW,timeout=60)
geometry_report=case/'image-placement/image-placement-test.json'
print(geometry_report.read_text(encoding='utf-8-sig') if geometry_report.exists() else 'No geometry report')
if geometry.returncode:raise SystemExit(geometry.returncode)
process=subprocess.run([str(test),str(case),str(ROOT/'归档/示例与原稿/PDF转PPT')],env=env,cwd=release,creationflags=subprocess.CREATE_NO_WINDOW,timeout=300)
report=case/('integration-test.json' if process.returncode==0 else 'integration-test-error.txt')
print(report.read_text(encoding='utf-8-sig') if report.exists() else 'No report')
if process.returncode:raise SystemExit(process.returncode)
print('PASS: default and custom image dimensions, aspect fit, centering, validation, embedded conversion, navigation, cancellation')
