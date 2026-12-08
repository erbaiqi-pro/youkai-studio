"""Run the actual single EXE from folders containing no adjacent runtime files."""
from pathlib import Path
import json
import shutil
import subprocess
import time
import hashlib

ROOT=Path(__file__).resolve().parent.parent


def main():
    case=ROOT/'artifacts'/('standalone-'+time.strftime('%Y%m%d-%H%M%S'))
    first=case/'最初位置'
    moved=case/'移动后的桌面'
    first.mkdir(parents=True)
    moved.mkdir()
    exe=first/'YOUKAI.exe'
    shutil.copy2(ROOT/'发布/YOUKAI_完整版.exe',exe)
    cache=case/'应用缓存'
    data=cache/'工作数据'
    results=[]

    def run(label,expected_reuse):
        before=time.monotonic()
        assert list(exe.parent.iterdir())==[exe], 'Test must contain only the one EXE'
        smoke=data/'smoke-result.json'
        if smoke.exists():
            smoke.unlink()
        process=subprocess.run([str(exe),'--cache-root',str(cache),'--smoke-test'],cwd=str(case),timeout=150,creationflags=subprocess.CREATE_NO_WINDOW)
        if process.returncode:
            log=cache/'启动错误.log'
            raise RuntimeError(log.read_text(encoding='utf-8-sig') if log.exists() else 'Launcher exited '+str(process.returncode))
        launch=json.loads((data/'launcher-result.json').read_text(encoding='utf-8-sig'))
        result=json.loads(smoke.read_text(encoding='utf-8-sig'))
        assert Path(launch['entry'])==exe
        assert launch['cacheReused']==expected_reuse,launch
        for key in ('ok','naming','autoalign','pdf','remover','pdfToPpt','aiToPdf','embedded'):
            assert result.get(key) is True,(label,key,result)
        results.append(dict(case=label,passed=True,seconds=round(time.monotonic()-before,2),entry=str(exe),cache_reused=launch['cacheReused'],modules=result))
        print('PASS:',label,flush=True)
        return launch

    launch=run('one EXE, no adjacent modules, first launch',False)
    runtime=Path(launch['runtime'])
    manifest=json.loads((runtime/'.payload-manifest.json').read_text(encoding='utf-8-sig'))
    work_marker=data/'用户结果_保留.txt'
    work_marker.write_text('user data must remain unchanged',encoding='utf-8')

    def old_cache(content_id,extra=False):
        folder=cache/'apps'/content_id[:20]
        folder.mkdir()
        entries=[]
        for relative in ('YOUKAI.exe','LICENSE.txt'):
            shutil.copy2(runtime/relative,folder/relative)
            file=folder/relative
            entries.append(dict(Path=relative,Length=file.stat().st_size,Sha256=hashlib.sha256(file.read_bytes()).hexdigest()))
        (folder/'.complete').write_text(content_id,encoding='utf-8')
        (folder/'.payload-manifest.json').write_text(json.dumps(dict(Version=manifest['Version'],ContentId=content_id,Files=entries)),encoding='utf-8')
        if extra:
            (folder/'个人素材.txt').write_text('do not delete',encoding='utf-8')
        return folder

    stale=old_cache('1'*64)
    protected=old_cache('2'*64,extra=True)
    # A same-length test executable that exits before the ready handshake simulates
    # a startup failure without triggering the launcher's missing-file repair.
    failing_source=case/'StartupFailure.cs'
    failing_source.write_text('class StartupFailure { static int Main() { return 7; } }',encoding='utf-8')
    compiler=Path(__import__('os').environ['WINDIR'])/'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    failing_exe=case/'StartupFailure.exe'
    subprocess.run([str(compiler),'/nologo','/target:exe','/out:'+str(failing_exe),str(failing_source)],check=True,creationflags=subprocess.CREATE_NO_WINDOW)
    runtime_exe=runtime/'YOUKAI.exe'
    original=runtime_exe.read_bytes()
    try:
        runtime_exe.write_bytes(failing_exe.read_bytes().ljust(len(original),b'\0'))
        failed=subprocess.run([str(exe),'--cache-root',str(cache),'--smoke-test'],timeout=60,creationflags=subprocess.CREATE_NO_WINDOW)
        assert failed.returncode!=0 and stale.is_dir() and protected.is_dir(),'Startup failure must preserve old caches'
        print('PASS: failed startup preserves all old caches',flush=True)
        results.append(dict(case='failed startup preserves old caches',passed=True))
    finally:
        runtime_exe.write_bytes(original)
    shutil.move(exe,moved/'YOUKAI.exe')
    exe=moved/'YOUKAI.exe'
    launch=run('move only the EXE, reuse cache, open every module',True)
    assert not stale.exists(),'Successfully started update must remove the idle known cache'
    assert (protected/'个人素材.txt').read_text(encoding='utf-8')=='do not delete'
    assert (protected/'YOUKAI.exe').is_file(),'An unexpected file preserves the entire old cache'
    assert work_marker.read_text(encoding='utf-8')=='user data must remain unchanged'
    cleanup=json.loads((data/'cache-cleanup.json').read_text(encoding='utf-8-sig'))
    assert any(row['Status']=='已清理' and row['Path']==str(stale) for row in cleanup['Entries'])
    print('PASS: successful startup removes only idle app cache; personal files and work data preserved',flush=True)
    results.append(dict(case='successful startup removes only owned cache and preserves user data',passed=True))
    missing=Path(launch['runtime'])/'runtime/YOUKAI.Worker.exe'
    shutil.move(missing,case/'temporarily-missing-worker.exe')
    run('restore a missing cached worker automatically',False)
    assert missing.is_file()
    report=ROOT/'artifacts/单文件移动与修复验证.json'
    report.write_text(json.dumps(results,ensure_ascii=False,indent=2),encoding='utf-8')
    print('All standalone distribution regressions passed.',flush=True)


if __name__=='__main__':
    main()
