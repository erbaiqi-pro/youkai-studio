using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
namespace CardAssets
{
    public static class NativeScript
    {
        public static void Export(string path, IEnumerable<Job> jobs)
        {
            string payload = "var jobs = [\n" + String.Join(",\n", jobs.Select(j => "{source:" + Photoshop.Js(j.Source) + ",target:" + Photoshop.Js(j.Target) + ",convert:" + (j.Convert ? "true" : "false") + ",size:" + j.Size + "}")) + "\n];\n";
            File.WriteAllText(path, "#target photoshop\n(function(){\n" + payload + Body + "\n})();\n", new UTF8Encoding(true));
        }
        public static void ExportStandalone(string path)
        {
            File.WriteAllText(path, "#target photoshop\n(function(){\n" + @"
var sourceFolder = Folder.selectDialog('选择 TIF 素材目录（处理本层文件）');
if (!sourceFolder) return;
var outputFolder = Folder.selectDialog('选择 PSD 输出目录，原 TIF 会保留');
if (!outputFolder) return;
if (sourceFolder.fsName.toLowerCase() === outputFolder.fsName.toLowerCase()) { alert('请选择不同的输出目录。'); return; }
var files = sourceFolder.getFiles(function(f){return f instanceof File && /\.tiff?$/i.test(f.name);});
files.sort(function(a,b){return a.name.toLowerCase()<b.name.toLowerCase()?-1:1;});
var jobs=[];
for(var i=0;i<files.length;i++) jobs.push({source:files[i].fsName,target:outputFolder.fsName+'/'+decodeURI(files[i].name).replace(/\.tiff?$/i,'.psd'),convert:true,size:files[i].length});
" + Body + "\n})();\n", new UTF8Encoding(true));
        }
        public const string Body = @"
if (!jobs.length) { alert('没有可处理的文件。'); return; }
if (!confirm('将处理 '+jobs.length+' 个文件。\n原素材保留，已有目标文件跳过。\n使用 Photoshop 原生存储为 PSD，是否继续？')) return;
var outDir = new File(jobs[0].target).parent;
if (!outDir.exists && !outDir.create()) { alert('无法创建输出目录。'); return; }
var stamp = new Date().getTime()+'_'+Math.floor(Math.random()*1000000);
var report = new File(outDir.fsName+'/PS处理记录_'+stamp+'.csv');
report.encoding = 'UTF8';
if (report.exists || !report.open('w')) { alert('无法创建处理记录。'); return; }
report.write('\uFEFF'); report.writeln('源文件,输出文件,结果,说明');
function csv(s) { s=String(s); if (/^[=+@\-\t\r]/.test(s)) s=""'""+s; return '""'+s.replace(/""/g,'""""')+'""'; }
function log(j,status,note) { report.writeln([csv(j.source),csv(j.target),csv(status),csv(note)].join(',')); }
var oldDialogs = app.displayDialogs, previous = app.documents.length ? app.activeDocument : null;
var ok=0, failed=0, skipped=0, stopping=false;
var win=new Window('palette','TIF / 素材批处理');
win.orientation='column'; var label=win.add('statictext',undefined,'准备处理…'); label.preferredSize=[420,24];
var progress=win.add('progressbar',undefined,0,jobs.length); progress.preferredSize=[420,16];
var stop=win.add('button',undefined,'当前文件完成后停止'); stop.onClick=function(){stopping=true;stop.enabled=false;};
win.onClose=function(){stopping=true;}; win.show();
try {
 app.displayDialogs=DialogModes.NO;
 for(var n=0;n<jobs.length;n++) {
  var j=jobs[n], src=new File(j.source), dst=new File(j.target), doc=null, tmp=null, tempOwned=false;
  if(stopping){skipped++;log(j,'未处理','用户停止任务');continue;}
  label.text=(n+1)+' / '+jobs.length+'  '+decodeURI(dst.name); win.update();
  try {
   if(!src.exists) throw new Error('源文件不存在');
   if(src.length!==j.size) throw new Error('源文件大小在预览后发生变化，请重新导出脚本');
   if(dst.exists || new Folder(dst.fsName).exists){skipped++;log(j,'跳过','目标已存在');continue;}
   if(!dst.parent.exists && !dst.parent.create()) throw new Error('无法创建输出目录');
   var key=dst.fsName.toLowerCase(); var duplicate=false;
   for(var k=0;k<jobs.length;k++) if(k!==n && new File(jobs[k].target).fsName.toLowerCase()===key) duplicate=true;
   if(duplicate) throw new Error('多个素材产生同一个目标文件名');
   tmp=new File(dst.parent.fsName+'/.cardassets-'+stamp+'-'+n+(j.convert?'.psd':'.tmp'));
   if(tmp.exists) throw new Error('临时文件已存在，请重新运行');
   tempOwned=true;
   if(j.convert) {
    for(var d=0;d<app.documents.length;d++) {
     var opened=''; try{opened=app.documents[d].fullName.fsName;}catch(ignore){}
     if(opened.toLowerCase()===src.fsName.toLowerCase()) throw new Error('素材已在 Photoshop 中打开，请保存并关闭此素材后重试');
    }
    doc=app.open(src);
    if(doc.width.as('px')>30000 || doc.height.as('px')>30000) throw new Error('尺寸超过 PSD 上限，请使用 PSB');
    var options=new PhotoshopSaveOptions(); options.layers=true; options.alphaChannels=true;
    options.annotations=true; options.embedColorProfile=true; options.spotColors=true;
    doc.saveAs(tmp,options,true,Extension.LOWERCASE);
    doc.close(SaveOptions.DONOTSAVECHANGES); doc=null;
   } else if(!src.copy(tmp.fsName)) throw new Error('复制文件失败：'+src.error);
   if(!tmp.exists || tmp.length===0) throw new Error('没有生成有效文件');
   if(new File(dst.fsName).exists) throw new Error('目标文件已存在，停止输出以避免覆盖');
   if(!tmp.rename(decodeURI(dst.name))) throw new Error('无法完成输出：'+tmp.error);
   tmp=null; ok++; log(j,'成功','原素材保留');
  } catch(e) {failed++;log(j,'失败',e.message||String(e));}
  finally {if(doc){try{doc.close(SaveOptions.DONOTSAVECHANGES);}catch(ignore2){}} if(tempOwned && tmp && tmp.exists) tmp.remove(); progress.value=n+1;win.update();}
 }
} finally {
 app.displayDialogs=oldDialogs;
 if(previous){try{app.activeDocument=previous;}catch(ignore3){}}
 report.close(); win.close();
}
alert('处理结束\n成功：'+ok+'\n失败：'+failed+'\n跳过 / 未处理：'+skipped+'\n\n记录：'+report.fsName);
";
    }
}
