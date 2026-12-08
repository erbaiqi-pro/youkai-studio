/** YOUKAI 1.1.1: compact native panel; validated preview/export transform. */
#target photoshop
#include "src/ps_bridge/alignment_core.jsxinc"
#include "src/ps_bridge/photoshop_pipeline.jsxinc"

(function(){
    var oldUnits=app.preferences.rulerUnits,oldType=app.preferences.typeUnits,oldDialogs=app.displayDialogs;
    var preview=null,template=null,win=null;
    var scriptFolder=(new File($.fileName)).parent;
    try{
        if(!app.documents.length){alert('请先打开底模 PSD。');return;}
        app.preferences.rulerUnits=Units.PIXELS;app.preferences.typeUnits=TypeUnits.PIXELS;
        app.displayDialogs=DialogModes.NO;template=app.activeDocument;
        var paths=[],files=[],anchors=null,offsetX=0,offsetY=0,scale=100,busy=false,panels=[];
        win=new Window('dialog','YOUKAI · 自动铺量 1.1.1');
        win.orientation='column';win.alignChildren=['fill','top'];win.spacing=6;win.margins=12;
        function row(parent){var r=parent.add('group');r.alignChildren=['left','center'];r.spacing=6;return r;}
        function panel(title){var p=win.add('panel',undefined,title);p.orientation='column';p.alignChildren=['fill','top'];p.margins=10;p.spacing=6;panels.push(p);return p;}
        function field(parent,label,value,width){parent.add('statictext',undefined,label);var f=parent.add('edittext',undefined,value);f.characters=width||7;return f;}
        var header=row(win),brand=header.add('statictext',undefined,'YOUKAI / 自动铺量');
        try{brand.graphics.font=ScriptUI.newFont(brand.graphics.font.name,'BOLD',14);}catch(fontError){}
        var help=header.add('button',undefined,'使用说明');header.alignment=['fill','top'];
        help.onClick=function(){var f=new File(scriptFolder.fsName+'/使用说明.html');if(!f.exists)f=new File(scriptFolder.fsName+'/packaging/使用说明.html');if(f.exists)f.execute();};
        var p=panel('01  模板');
        var templateLabel=p.add('statictext',undefined,'当前：'+template.name.substring(0,60));templateLabel.helpTip=template.name;
        var lr=row(p);lr.add('statictext',undefined,'替换人物层');
        var layerSelect=lr.add('dropdownlist');layerSelect.preferredSize=[400,24];
        function listLayers(container,path,prefix){
            for(var i=0;i<container.layers.length;i++){
                var l=container.layers[i],next=path.concat([i]);
                if(l.typename==='LayerSet')listLayers(l,next,prefix+l.name+' / ');
                else if(l.kind===LayerKind.NORMAL || l.kind===LayerKind.SMARTOBJECT){layerSelect.add('item',prefix+l.name);paths.push(next);}
            }
        }
        listLayers(template,[],'');
        if(!paths.length)throw new Error('模板中没有可替换的像素图层或智能对象');
        var selected=-1,found=false;
        for(var li=0;li<paths.length;li++){
            var candidate=YoukaiPS.layerAt(template,paths[li]);
            var eligible=!candidate.isBackgroundLayer && !/^(图层 ?0|背景|Layer ?0|Background)$/i.test(candidate.name) && !/(贴纸|logo|水印|文案)/i.test(candidate.name);
            if(eligible && candidate.id===template.activeLayer.id){selected=li;found=true;break;}
            if(!found && eligible && candidate.visible){selected=li;found=true;}
        }
        if(selected>=0)layerSelect.selection=selected;
        var h=[],v=[];
        for(var gi=0;gi<template.guides.length;gi++){
            var g=template.guides[gi],val=g.coordinate.as('px');
            if(g.direction===Direction.HORIZONTAL)h.push(val);else v.push(val);
        }
        h.sort(function(a,b){return a-b;});v.sort(function(a,b){return a-b;});
        var gr=row(p),topInput=field(gr,'发顶 Y',h.length===2?String(h[0]):''),chinInput=field(gr,'下巴 Y',h.length===2?String(h[1]):''),centerInput=field(gr,'中轴 X',v.length===1?String(v[0]):'');
        gr.helpTip='像素坐标。横线：'+h.join(', ')+'；竖线：'+v.join(', ')+'。多余参考线请自行指定。';
        if(v.length===2){var midpoint=p.add('button',undefined,'使用双竖线中点');midpoint.helpTip=String((v[0]+v[1])/2)+' px';midpoint.onClick=function(){centerInput.text=String((v[0]+v[1])/2);changed();};}
        var hideOld=p.add('checkbox',undefined,'隐藏选中的原人物层');hideOld.value=true;
        p=panel('02  素材');
        var ir=row(p),input=field(ir,'素材目录','',36),browseInput=ir.add('button',undefined,'选择');
        var ar=row(p),scan=ar.add('button',undefined,'扫描本目录'),refresh=ar.add('button',undefined,'刷新索引'),review=ar.add('button',undefined,'校对锚点');
        var aiStatus=p.add('statictext',undefined,'请选择素材目录。');aiStatus.preferredSize=[500,18];
        var strategy=p.add('dropdownlist',undefined,['AI：发顶 / 下巴 / 鼻梁对齐','几何：匹配参考人物身长','几何：保持素材尺寸']);strategy.selection=0;
        var fr=row(p);fr.add('statictext',undefined,'试铺素材');var fileSelect=fr.add('dropdownlist');fileSelect.preferredSize=[400,24];
        p=panel('微调');p.helpTip='已有预览时自动更新。缩放保持下巴与鼻梁定位，非 100% 时发顶会离开发顶线。';
        var tr=row(p),left=tr.add('button',undefined,'←'),right=tr.add('button',undefined,'→'),up=tr.add('button',undefined,'↑'),down=tr.add('button',undefined,'↓');
        left.preferredSize=right.preferredSize=up.preferredSize=down.preferredSize=[35,25];
        var step=field(tr,'步长 px','1',4),smaller=tr.add('button',undefined,'− 2%'),larger=tr.add('button',undefined,'＋ 2%'),reset=tr.add('button',undefined,'重置');
        var tuner=p.add('statictext',undefined,'X 0 px  |  Y 0 px  |  缩放 100%');
        p=panel('03  导出');
        var or=row(p),output=field(or,'输出目录','',36),browseOutput=or.add('button',undefined,'选择');
        var formats=row(p),psd=formats.add('checkbox',undefined,'PSD 保留图层'),png=formats.add('checkbox',undefined,'PNG'),jpg=formats.add('checkbox',undefined,'JPG');psd.value=true;
        formats.helpTip='每批建立新子目录。PNG 保留模板背景与透明区域；源文件不会保存覆盖。';
        var progress=win.add('progressbar',undefined,0,100),status=win.add('statictext',undefined,'就绪 · 先校对锚点，再试铺');status.preferredSize=[500,20];
        var br=row(win),close=br.add('button',undefined,'关闭',{name:'cancel'}),previewButton=br.add('button',undefined,'试铺所选素材'),run=br.add('button',undefined,'批量导出'),openOutput=br.add('button',undefined,'打开成品');
        var lastOutput=null;openOutput.enabled=false;openOutput.onClick=function(){if(lastOutput)lastOutput.execute();};
        function message(e){return String(e)+(e.line?'（行 '+e.line+'）':'');}
        function showError(e){var text=message(e);status.text=text.substring(0,76);status.helpTip=text;}
        function enablePanels(value){for(var i=0;i<panels.length;i++)panels[i].enabled=value;}
        function closePreview(){if(preview){try{preview.close(SaveOptions.DONOTSAVECHANGES);}catch(e){}preview=null;}app.activeDocument=template;}
        function readIndex(){
            anchors=null;var f=new File(input.text+'/face_anchors.json');
            if(!f.exists){aiStatus.text=files.length?('共 '+files.length+' 张 · AI 模式请先扫描'):'请选择包含素材的目录。';return;}
            f.encoding='UTF8';if(!f.open('r'))throw new Error('无法读取索引');
            var text=f.read();f.close();var data=YoukaiCore.parseJSON(text);
            if(data.schema_version!==2||!data.files){aiStatus.text='索引版本过旧，请重新扫描。';return;}
            anchors=data.files;var good=0;
            for(var i=0;i<files.length;i++){var a=anchors[YoukaiPS.decoded(files[i])];if(a&&a.detected&&(a.quality==='landmarks'||a.quality==='manual'))good++;}
            aiStatus.text='可用锚点 '+good+' / '+files.length+'；请点击“校对锚点”检查。';
        }
        function loadFolder(){
            closePreview();files=[];fileSelect.removeAll();anchors=null;var folder=new Folder(input.text);
            if(folder.exists)files=folder.getFiles(function(f){return f instanceof File && /\.(psd|png|tiff?|jpe?g)$/i.test(f.name)&&f.name.indexOf('._')!==0;});
            files.sort(function(a,b){var x=YoukaiPS.decoded(a).toLowerCase(),y=YoukaiPS.decoded(b).toLowerCase();if(x<y)return -1;if(x>y)return 1;return 0;});
            for(var i=0;i<files.length;i++)fileSelect.add('item',YoukaiPS.decoded(files[i]));
            if(files.length)fileSelect.selection=0;readIndex();
        }
        function number(field,label){var t=field.text.replace(/^\s+|\s+$/g,'');if(!t||!isFinite(Number(t)))throw new Error('请填写有效的'+label);return Number(t);}
        function settings(){
            var t={top:number(topInput,'发顶 Y'),chin:number(chinInput,'下巴 Y'),center:number(centerInput,'中轴 X'),offsetX:offsetX,offsetY:offsetY};
            if(t.top<0||t.chin<=t.top||t.chin>template.height.as('px')||t.center<0||t.center>template.width.as('px'))throw new Error('请检查三根目标参考线坐标');
            if(!layerSelect.selection)throw new Error('请选择替换人物层');
            if(strategy.selection.index===0&&!anchors)throw new Error('请先扫描本素材目录，生成新版锚点');
            return {strategy:strategy.selection.index,target:t,scale:scale,hideReference:hideOld.value};
        }
        function previewCurrent(){
            if(busy)return;busy=true;
            try{
                closePreview();readIndex();var s=settings();if(!fileSelect.selection)throw new Error('请选择素材');
                var f=files[fileSelect.selection.index];status.text='正在试铺 '+YoukaiPS.decoded(f);win.update();
                var result=YoukaiPS.render(template,paths[layerSelect.selection.index],f,anchors?anchors[YoukaiPS.decoded(f)]:null,s);
                preview=result.doc;app.activeDocument=preview;app.refresh();status.text='预览已更新；请核对人物大小、下巴与鼻梁。';
            }catch(e){showError(e);}finally{busy=false;}
        }
        function changed(){tuner.text='X '+offsetX+' px  |  Y '+offsetY+' px  |  缩放 '+scale+'%';if(preview)previewCurrent();}
        function move(x,y){try{var n=number(step,'步长');if(n<=0)throw new Error('步长必须大于零');offsetX+=x*n;offsetY+=y*n;changed();}catch(e){showError(e);}}
        left.onClick=function(){move(-1,0);};right.onClick=function(){move(1,0);};up.onClick=function(){move(0,-1);};down.onClick=function(){move(0,1);};
        smaller.onClick=function(){scale=Math.max(10,scale-2);changed();};larger.onClick=function(){scale=Math.min(300,scale+2);changed();};reset.onClick=function(){scale=100;offsetX=offsetY=0;changed();};
        topInput.onChange=chinInput.onChange=centerInput.onChange=layerSelect.onChange=strategy.onChange=hideOld.onClick=changed;
        fileSelect.onChange=function(){if(preview)previewCurrent();};
        browseInput.onClick=function(){var f=Folder.selectDialog('选择选手素材目录');if(f){input.text=f.fsName;input.helpTip=f.fsName;try{loadFolder();}catch(e){showError(e);}}};
        input.onChange=function(){input.helpTip=input.text;try{loadFolder();}catch(e){showError(e);}};
        browseOutput.onClick=function(){var f=Folder.selectDialog('选择成品输出目录');if(f)output.text=f.fsName;};
        refresh.onClick=function(){try{readIndex();if(preview)previewCurrent();}catch(e){showError(e);}};
        review.onClick=function(){var f=new File(input.text+'/face_anchor_review/校对锚点.html');if(!f.exists)showError('请先扫描本目录。');else f.execute();};
        scan.onClick=function(){
            try{
                var folder=new Folder(input.text);if(!folder.exists)throw new Error('请先选择有效素材目录');
                var launcher=new File(scriptFolder.fsName+'/YOUKAI_Scan.exe');
                var request;
                if(launcher.exists){
                    var dataFolder=new Folder(Folder.userData.fsName+'/YOUKAI');
                    if(!dataFolder.exists&&!dataFolder.create())throw new Error('无法创建用户扫描目录');
                    request=new File(dataFolder.fsName+'/scan_request.json');
                }else{
                    launcher=new File(scriptFolder.fsName+'/从PS扫描.bat');
                    request=new File(scriptFolder.fsName+'/.youkai_scan_request.json');
                }
                request.encoding='UTF8';if(!request.open('w'))throw new Error('无法写入扫描请求');
                request.write('{"folder":"'+folder.fsName.replace(/\\/g,'\\\\').replace(/"/g,'\\"')+'"}');request.close();
                if(!launcher.exists||!launcher.execute())throw new Error('扫描启动器不存在或无法启动，请从 YOUKAI 桌面入口扫描');
                status.text='扫描已启动；完成后点击“刷新索引”。';
            }catch(e){showError(e);}
        };
        previewButton.onClick=previewCurrent;
        run.onClick=function(){
            if(busy)return;var report=[],folder=null,success=0,failed=0,log=null;
            function appendReport(text){
                log.encoding='UTF8';if(!log.open('a'))throw new Error('无法写入处理报告');log.writeln(text);log.close();
            }
            try{
                closePreview();readIndex();var s=settings();if(!files.length)throw new Error('素材目录为空');
                if(!psd.value&&!png.value&&!jpg.value)throw new Error('至少选择一种输出格式');if(!output.text)throw new Error('请选择输出目录');
                var parent=new Folder(output.text);if(!parent.exists&&!parent.create())throw new Error('无法创建输出目录');
                folder=new Folder(parent.fsName+'/YOUKAI_'+new Date().getTime());if(!folder.create())throw new Error('无法创建批次目录');
                log=new File(folder.fsName+'/处理报告.txt');
                appendReport('YOUKAI 1.1\n目标：发顶 '+s.target.top+'，下巴 '+s.target.chin+'，中轴 '+s.target.center+'\n偏移：'+offsetX+', '+offsetY+'；缩放：'+scale+'%');
                s.trace=appendReport;
                busy=true;progress.value=0;enablePanels(false);run.enabled=previewButton.enabled=close.enabled=openOutput.enabled=false;
                for(var i=0;i<files.length;i++){
                    var work=null,f=files[i],name=YoukaiPS.decoded(f),base=name.replace(/\.[^.]+$/,''),written=[];
                    status.text='正在处理 '+(i+1)+' / '+files.length+'：'+name;win.update();
                    appendReport('开始\t'+name);
                    try{
                        var result=YoukaiPS.render(template,paths[layerSelect.selection.index],f,anchors?anchors[name]:null,s);work=result.doc;
                        if(psd.value){YoukaiPS.save(work,folder,base,'PSD');written.push('PSD');}
                        if(png.value){YoukaiPS.save(work,folder,base,'PNG');written.push('PNG');}
                        if(jpg.value){YoukaiPS.save(work,folder,base,'JPG');written.push('JPG');}
                        if(result.residual)appendReport('变换残差 px\tX='+result.residual.x+'\tY='+result.residual.y);
                        success++;report.push('成功\t'+name+'\t'+written.join(', '));
                    }catch(e){failed++;report.push('失败\t'+name+'\t'+message(e)+'\t已写出：'+written.join(', '));}
                    finally{if(work){try{work.close(SaveOptions.DONOTSAVECHANGES);}catch(ignore){}}app.activeDocument=template;}
                    appendReport(report[report.length-1]);
                    progress.value=(i+1)*100/files.length;
                }
                appendReport('完成：成功 '+success+'，失败 '+failed);
                lastOutput=folder;status.text='完成 · 成功 '+success+' / 失败 '+failed;status.helpTip=folder.fsName+'\n详细结果见处理报告.txt';
            }catch(e){showError(e);}
            finally{busy=false;enablePanels(true);run.enabled=previewButton.enabled=close.enabled=true;openOutput.enabled=lastOutput!==null;app.activeDocument=template;}
        };
        close.onClick=function(){win.close();};win.onClose=function(){closePreview();};win.center();win.show();
    }catch(e){alert('YOUKAI：'+String(e)+(e.line?'\n行号 '+e.line:''));}
    finally{
        if(preview){try{preview.close(SaveOptions.DONOTSAVECHANGES);}catch(ignore){}}
        if(template){try{app.activeDocument=template;}catch(ignore2){}}
        app.preferences.rulerUnits=oldUnits;app.preferences.typeUnits=oldType;app.displayDialogs=oldDialogs;
    }
})();
