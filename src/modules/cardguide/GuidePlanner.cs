using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CardAssets;

namespace CardGuide
{
    public class Card
    {
        public int Row, Number;
        public string Category, Code, Name, FileName, Folder;
        public bool Single, InnerRequired, Include = true;
        public string Front, Back, Inner, FrontNote, BackNote, InnerNote;
        public bool MultipleFronts;
        public string FrontRole { get { return MultipleFronts ? "正面1" : "正面"; } }
        public string InnerRole { get { return MultipleFronts ? "正面2" : "正面内层"; } }
        public string OrderIssue;
        public readonly List<string> Candidates = new List<string>();
        public string Status
        {
            get {
                if (!Include) return "已跳过";
                if (String.IsNullOrEmpty(Front)) return OrderIssue ?? ("缺少"+FrontRole);
                if (InnerRequired && String.IsNullOrEmpty(Inner)) return "缺少"+InnerRole;
                if (!Single && String.IsNullOrEmpty(Back)) return "缺少反面";
                if (String.Equals(Front, Back, StringComparison.OrdinalIgnoreCase) || (InnerRequired && (String.Equals(Inner,Front,StringComparison.OrdinalIgnoreCase)||String.Equals(Inner,Back,StringComparison.OrdinalIgnoreCase)))) return "素材重复";
                return "已配对";
            }
        }
        public bool Ready { get { return Status == "已配对"; } }
    }

    public static class GuidePlanner
    {
        static readonly string[] imageExt = { ".png", ".jpg", ".jpeg", ".webp", ".tif", ".tiff", ".bmp" };
        static readonly StringComparer ignoreCase = StringComparer.OrdinalIgnoreCase;
        static string Clean(string value) { return (value ?? "").Trim().Normalize(NormalizationForm.FormC); }
        static string Compact(string value) { return Regex.Replace(Clean(value), @"\s+", "").Replace('楓','枫').Replace('燼','烬'); }
        static int Number(string text) { int n; return Int32.TryParse(text,out n) ? n : 0; }
        static int Header(List<string> row, params string[] alternatives) { return row.FindIndex(v => alternatives.Contains(Compact(v),ignoreCase)); }

        public static List<Card> ReadCards(Sheet sheet, bool includeSingle)
        {
            var cards = new List<Card>();
            int header = -1, category = -1, code = -1, name = -1, rule = -1;
            for (int r=0; r<Math.Min(40,sheet.Rows.Count); r++) {
                var row=sheet.Rows[r];
                category=Header(row,"卡种","卡类","卡片类型","类别","系列");
                code=Header(row,"卡号","卡片编号","卡牌编号","编号");
                name=Header(row,"卡名","名称","卡片名称","角色","姓名");
                rule=Header(row,"命名规则","目标文件名","新文件名","输出文件名");
                if(category>=0 && (code>=0 || rule>=0)) { header=r; break; }
            }
            if(header<0) throw new IOException("没有找到卡种和卡号或命名规则列。请检查表头或切换工作表。");
            string lastCategory="";
            for(int r=header+1;r<sheet.Rows.Count;r++) {
                var row=sheet.Rows[r];
                string type=Clean(Tables.Cell(row,category)), id=Clean(Tables.Cell(row,code)), title=Clean(Tables.Cell(row,name)), target=Clean(Tables.Cell(row,rule));
                if(type.Length>0) lastCategory=type;
                if(id.Length==0 && target.Length==0) continue;
                if(type.Length==0) type=lastCategory;
                if(type.Length==0) throw new IOException("表格第 "+(r+1)+" 行没有卡种。");
                bool single=id.Length==0 || new[]{"色纸","流沙麻将","九宫格卡册"}.Contains(type);
                if(single&&!includeSingle) continue;
                if(target.Length==0) target=id+".png";
                if(Path.GetExtension(target).Length==0) target+=".png";
                if(Planner.ValidCard(target)!=null || Planner.ValidCard(type)!=null || !imageExt.Contains(Path.GetExtension(target),ignoreCase))
                    throw new IOException("第 "+(r+1)+" 行的命名规则或卡种无效："+target);
                var ending=Regex.Match(id,@"(\d+)$");
                cards.Add(new Card { Row=r+1,Category=type,Code=id,Name=title,FileName=target,Folder=type,Single=single,InnerRequired=type.Contains("撕拉"),Number=ending.Success?Number(ending.Value):cards.Count(c=>c.Category==type)+1 });
            }
            if(cards.Count==0) throw new IOException("工作表没有可处理的卡鉴记录。");
            return cards;
        }

        static string DetectCategory(string text, IEnumerable<string> categories)
        {
            string value=Compact(text);
            foreach(string category in categories) {
                string key=Compact(category);
                if(value.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0) return category;
                if(key.EndsWith("卡") && key.Length>3 && value.IndexOf(key.Substring(0,key.Length-1),StringComparison.OrdinalIgnoreCase)>=0) return category;
            }
            return null;
        }

        static IEnumerable<string> Scan(string root,string output)
        {
            var pending=new Stack<string>(); pending.Push(root);
            while(pending.Count>0) {
                string dir=pending.Pop();
                foreach(string path in Directory.GetFiles(dir)) if(imageExt.Contains(Path.GetExtension(path),ignoreCase)) yield return path;
                foreach(string sub in Directory.GetDirectories(dir)) {
                    string name=Path.GetFileName(sub);
                    if(ignoreCase.Equals(sub,output)||name=="卡鉴工具开发"||name.StartsWith("卡鉴_改名结果",StringComparison.OrdinalIgnoreCase)||name.StartsWith(".cardguide-",StringComparison.OrdinalIgnoreCase)) continue;
                    if((File.GetAttributes(sub)&FileAttributes.ReparsePoint)==0) pending.Push(sub);
                }
            }
        }

        static string ArtboardRole(string stem, string parent)
        {
            if(parent=="背面"||parent=="反面") return "反面";
            if(parent=="正面内层"||stem.Contains("正面内层")) return "正面内层";
            if(parent=="正面"||stem.Contains("正面撕拉层")) return "正面";
            if(stem.Contains("背面")||stem.Contains("反面")) return "反面";
            if(stem.Contains("正面")) return "正面";
            if(stem.EndsWith("副本")) return "附加";
            if(Regex.IsMatch(stem,@"(?:_画板\s*1|-01)$")) return "正面";
            if(Regex.IsMatch(stem,@"-(?:02|03|04)$")) return "反面";
            return "";
        }

        static int SeriesNumber(string stem, string category)
        {
            string value=Compact(stem), type=Compact(category);
            int at=value.IndexOf(type,StringComparison.OrdinalIgnoreCase);
            if(at<0) return 0;
            string suffix=value.Substring(at+type.Length);
            var m=Regex.Match(suffix,@"^[-_ ]?(\d+)(?!\d)");
            return m.Success?Number(m.Groups[1].Value):0;
        }

        // Adobe artboard numbers are interpreted per card series. Unknown layouts are left for manual selection.
        static string Role(Card card,string stem,string parent)
        {
            string type=card.Category;
            if(card.Single) return "正面";
            if(parent=="背面"||parent=="反面") return "反面";
            if(parent=="正面"||parent=="正面内层") return parent;
            if(type=="聊天频道卡") {
                int n=SeriesNumber(stem,type);
                return n==0?"":n%3==1?"附加":n%3==2?"正面":"反面";
            }
            if(type=="异时同途拼图卡"||type=="神明遗物异形卡") {
                int n=SeriesNumber(stem,type);
                return n==0?"":n%2==1?"正面":"反面";
            }
            if(type=="神明游戏ID卡") {
                if(Regex.IsMatch(stem,@"_画板\s*1$")) return "正面";
                if(stem.EndsWith("-04")) return "反面";
                return "附加";
            }
            if(type=="终局执笔签字卡" && Regex.IsMatch(stem,@"签字卡-\d+$")) return "正面";
            if(type=="玩家高光小书卡" && stem.EndsWith("_画板")) return "反面";
            if(type=="命运留白镂空卡" && stem.EndsWith("_15-01")) return "正面";
            if(type=="命运留白镂空卡" && stem.EndsWith("_15-02")) return "反面";
            return ArtboardRole(stem,parent);
        }

        static int Match(Card card,string stem,List<Card> series)
        {
            string value=Compact(stem), name=Compact(card.Name);
            if(ignoreCase.Equals(Path.GetFileNameWithoutExtension(card.FileName),value)) return 110;
            if(card.Code.Length>0 && Regex.IsMatch(value,@"(?<![A-Z0-9])"+Regex.Escape(card.Code)+@"(?![A-Z0-9])",RegexOptions.IgnoreCase)) return 120;
            int n=SeriesNumber(stem,card.Category);
            if(card.Category=="聊天频道卡") n=(n+2)/3;
            else if(card.Category=="异时同途拼图卡"||card.Category=="神明遗物异形卡") n=(n+1)/2;
            else if(card.Category=="命运留白镂空卡") {
                var match=Regex.Match(value,@"^15\.(\d+)");
                if(match.Success) n=Number(match.Groups[1].Value);
            }
            // The numbered groups use their printed card number; repeated names may belong to several cards.
            if(n>0 && card.Code.Length>0) {
                if(n==card.Number) return 90;
                return 0;
            }
            if(name.Length>0 && series.Count(c=>Compact(c.Name)==name)==1 && value.IndexOf(name,StringComparison.OrdinalIgnoreCase)>=0) return 80;
            // This artwork is named “调整” in the supplied 游戏入侵 project; its printed code was checked visually.
            if(card.Code=="01SXSPA012" && value.Contains("游戏照进现实卡调整")) return 100;
            return 0;
        }

        static string CategoryKey(string label)
        {
            return Regex.Replace(Compact(label), @"[\-_.·•—]+", "");
        }

        // Only use a complete, contiguous export in one category directory.
        // Sort the numeric suffix, then consume images in spreadsheet row order.
        static bool PairExports(List<string> paths, Dictionary<string,List<Card>> groups)
        {
            int covered=0;
            foreach(var directory in paths.GroupBy(p=>Path.GetDirectoryName(p),ignoreCase)) {
                string folder=Path.GetFileName(directory.Key);
                string label=Regex.Replace(folder, @"^\s*\d+\s*[.．、_-]\s*|\s*[-_ ]*卡鉴\s*$", "");
                var matching=groups.Where(g=>ignoreCase.Equals(CategoryKey(g.Key),CategoryKey(label))).ToList();
                if(matching.Count!=1) continue;
                var series=matching[0].Value;
                if(series.Any(c=>c.Single || c.InnerRequired || c.Candidates.Count>0)) continue;
                var images=new SortedDictionary<int,string>();
                string prefix=null;
                bool valid=true;
                foreach(string path in directory) {
                    var suffix=Regex.Match(Path.GetFileNameWithoutExtension(path), @"^(.*?)([0-9]+)$");
                    if(!suffix.Success) { valid=false; break; }
                    string start=suffix.Groups[1].Value;
                    int index=Number(suffix.Groups[2].Value);
                    if((prefix!=null && !ignoreCase.Equals(prefix,start)) || index<1 || images.ContainsKey(index)) {
                        valid=false;
                        break;
                    }
                    prefix=start;
                    images.Add(index,path);
                }
                if(prefix==null) continue;
                covered+=directory.Count();
                bool twoFronts=series[0].Category.Contains("启扉");
                int stride=twoFronts?3:2;
                if(!valid || images.Count!=series.Count*stride || images.Keys.Last()!=images.Count) {
                    string reason=String.Format("需连续编号 1–{0}，实有 {1} 图",series.Count*stride,directory.Count());
                    foreach(Card c in series) c.OrderIssue=reason;
                    continue;
                }
                for(int i=0;i<series.Count;i++) {
                    Card c=series[i];
                    int first=i*stride+1;
                    c.Folder=folder;
                    c.MultipleFronts=c.InnerRequired=twoFronts;
                    c.Front=images[first];
                    c.Back=images[first+stride-1];
                    c.FrontNote=c.BackNote="按导出顺序";
                    c.Candidates.Add(c.Front);
                    if(twoFronts) {
                        c.Inner=images[first+1];
                        c.InnerNote=c.FrontNote;
                        c.Candidates.Add(c.Inner);
                    }
                    c.Candidates.Add(c.Back);
                }
            }
            return covered>0 && covered==paths.Count;
        }

        public static List<Card> Build(Sheet sheet,string root,string output,bool includeSingle)
        {
            root=Path.GetFullPath(root); output=Path.GetFullPath(output);
            if(!Directory.Exists(root)) throw new DirectoryNotFoundException("素材目录不存在。");
            if(ignoreCase.Equals(root,output)) throw new IOException("请选择单独的输出目录。");
            var cards=ReadCards(sheet,includeSingle);
            var groups=cards.GroupBy(c=>c.Category).ToDictionary(g=>g.Key,g=>g.ToList());
            var categories=groups.Keys.OrderByDescending(k=>k.Length).ToList();
            var assignments=new Dictionary<Card,List<Tuple<string,string,int>>>();
            foreach(Card c in cards) assignments[c]=new List<Tuple<string,string,int>>();
            var paths=Scan(root,output).ToList();
            foreach(string path in paths) {
                string relative=path.Substring(root.TrimEnd(Path.DirectorySeparatorChar).Length+1);
                string[] pieces=relative.Split(Path.DirectorySeparatorChar);
                string stem=Path.GetFileNameWithoutExtension(path), parent=Path.GetFileName(Path.GetDirectoryName(path));
                string category=DetectCategory(stem,categories)??DetectCategory(relative,categories);
                if(category==null) {
                    var byCode=cards.Where(c=>c.Code.Length>0 && Regex.IsMatch(stem,@"(?<![A-Z0-9])"+Regex.Escape(c.Code)+@"(?![A-Z0-9])",RegexOptions.IgnoreCase)).Select(c=>c.Category).Distinct().ToList();
                    if(byCode.Count==1) category=byCode[0];
                }
                if(category==null) continue;
                var series=groups[category];
                var matches=series.Select(c=>new {Card=c,Score=Match(c,stem,series)}).Where(m=>m.Score>0).OrderByDescending(m=>m.Score).ToList();
                if(matches.Count==0 || (matches.Count>1 && matches[0].Score==matches[1].Score)) continue;
                var best=matches[0]; string role=Role(best.Card,stem,parent);
                best.Card.Candidates.Add(path);
                if(pieces.Length>1 && !new[]{"正面","反面","背面","正面内层"}.Contains(pieces[0])) best.Card.Folder=pieces[0];
                if(role!="正面"&&role!="反面"&&role!="正面内层") continue;
                if(role=="正面内层") best.Card.InnerRequired=true;
                int score=best.Score;
                if((best.Card.Code=="01SXSSL004"||best.Card.Code=="01SXSSL007")&&stem.EndsWith("-02-02")) score+=30;
                assignments[best.Card].Add(Tuple.Create(path,role,score));
            }
            foreach(Card c in cards) {
                foreach(string role in new[]{"正面","正面内层","反面"}) {
                    var options=assignments[c].Where(a=>a.Item2==role).OrderByDescending(a=>a.Item3).ToList();
                    if(options.Count==0) continue;
                    if(options.Count>1 && options[0].Item3==options[1].Item3) {
                        if(role=="正面") c.FrontNote="多个候选，请手动确认"; else if(role=="正面内层") c.InnerNote="多个候选，请手动确认"; else c.BackNote="多个候选，请手动确认";
                        continue;
                    }
                    string note=options.Count>1?"依据已核对的修正版选择":"文件名 / 卡号匹配";
                    if(role=="正面") { c.Front=options[0].Item1;c.FrontNote=note; }
                    else if(role=="正面内层") { c.Inner=options[0].Item1;c.InnerNote=note; }
                    else { c.Back=options[0].Item1;c.BackNote=note; }
                }
            }
            // A full catalogue can accompany a delivery of just a few numbered series.
            if(PairExports(paths,groups))
                return cards.Where(c=>c.Candidates.Count>0 || c.OrderIssue!=null).ToList();
            return cards;
        }

        public static string Target(Card c,string root,string role)
        {
            return Path.Combine(root,c.Folder,role,c.FileName);
        }

        public static void WriteReport(List<Card> cards,string report)
        {
            using(var writer=new StreamWriter(report,false,new UTF8Encoding(true))) {
                writer.WriteLine("表格行,卡种,卡号,卡名,目标文件名,正面/正面1来源,正面内层/正面2来源,反面来源,正面/正面1说明,正面内层/正面2说明,反面说明,状态");
                foreach(Card c in cards) writer.WriteLine(String.Join(",",new[]{c.Row.ToString(),c.Category,c.Code,c.Name,c.FileName,c.Front,c.Inner,c.Back,c.FrontNote,c.InnerNote,c.BackNote,c.Status}.Select(Tables.Csv)));
            }
        }

        public static int Export(List<Card> cards,string output,Action<int,int> progress)
        {
            output=Path.GetFullPath(output);
            var chosen=cards.Where(c=>c.Ready).ToList();
            var files=new List<Tuple<string,string>>();
            foreach(Card c in chosen) {
                files.Add(Tuple.Create(c.Front,Target(c,output,c.FrontRole)));
                if(c.InnerRequired) files.Add(Tuple.Create(c.Inner,Target(c,output,c.InnerRole)));
                if(!c.Single) files.Add(Tuple.Create(c.Back,Target(c,output,"反面")));
            }
            if(files.Count==0) throw new IOException("没有可以输出的已配对卡片。");
            if(files.Select(f=>f.Item1).Distinct(ignoreCase).Count()!=files.Count) throw new IOException("预览中有重复使用的源图，请检查配对。");
            if(files.Select(f=>f.Item2).Distinct(ignoreCase).Count()!=files.Count) throw new IOException("存在重复输出文件名，请检查表格。");
            if(File.Exists(output)||Directory.Exists(output)) throw new IOException("输出目录已存在。请指定一个新的目录，避免覆盖已有结果。");
            foreach(var file in files) {
                if(!File.Exists(file.Item1)) throw new FileNotFoundException("源图已不存在："+file.Item1);
                if(!ignoreCase.Equals(Path.GetExtension(file.Item1),Path.GetExtension(file.Item2))) throw new IOException("源文件格式与表格命名规则不一致："+file.Item1);
            }
            string parent=Path.GetDirectoryName(output);Directory.CreateDirectory(parent);
            string staging=Path.Combine(parent,".cardguide-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try {
                int count=0;
                foreach(var file in files) {
                    string dest=Path.Combine(staging,file.Item2.Substring(output.Length+1));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.Copy(file.Item1,dest,false);
                    if(progress!=null) progress(++count,files.Count);
                }
                WriteReport(cards,Path.Combine(staging,"卡鉴改名清单.csv"));
                Directory.Move(staging,output);
                return files.Count;
            } catch {
                if(Directory.Exists(staging)) Directory.Delete(staging,true);
                throw;
            }
        }
    }
}
