using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Iced.Intel;

internal static class HotReport
{
    static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    static double Median(IEnumerable<double> values)
    {
        var a = values.Order().ToArray();
        return (a[a.Length/2] + a[(a.Length-1)/2]) / 2;
    }
    static double Geo(IEnumerable<double> values) => Math.Exp(values.Average(x => Math.Log(x)));
    static string Percent(double x) => (100*x-100).ToString("F2");
    static readonly bool Spill = Environment.GetEnvironmentVariable("RAII_SPILL")=="1";
    static readonly bool Footprint = Environment.GetEnvironmentVariable("RAII_FOOTPRINT")=="1";
    static readonly bool Dispatch = Environment.GetEnvironmentVariable("RAII_RANGE")=="1";
    static string Name(string id) => id switch { "Before" when Environment.GetEnvironmentVariable("RAII_SUFFIX")=="1" => "FirstSync", "Before" when Environment.GetEnvironmentVariable("RAII_BULK")=="1" => "C6Parent", "Tail"=>"FuseTailInline", "Before" => Environment.GetEnvironmentVariable("RAII_BRANCH")=="1" ? "FuseTailInline" : Dispatch ? "Mix52" : Footprint ? "Mix48" : Spill ? "SplitLocal" : "M4", "Legacy" => "Mix1", _ => id };
    static readonly string[] References = Footprint
        ? Environment.GetEnvironmentVariable("RAII_FOCUS")=="1" ? ["Before","SplitLocal"]
          : Dispatch ? ["Before","Mix48","SplitLocal","M4","L2","G5","Legacy"] : ["Before","SplitLocal","M4","L2","G5","Legacy"]
        : Spill ? ["Before","M4","L2","G5","Legacy"] : ["Before","L2","G5","Legacy"];

    static void Inspect(string root, string dest, string winner)
    {
        using var code = File.CreateText(Path.Combine(dest,"Linked.csv"));
        using var asm = File.CreateText(Path.Combine(dest,"Native.asm.txt"));
        using var layout = Footprint ? File.CreateText(Path.Combine(dest,"Layout.csv")) : null;
        layout?.WriteLine("gc,id,copy,rangeRva,directTargets,compactBytes,overflowBytes,addBytes,scanPartBytes,trackerMethods");
        code.WriteLine("gc,id,copy,rangeBytes,trackerBytes,textBytes,rva,instructions,regMoves,branches,rangeSHA256,textSHA256,imageSHA256");
        var hashes = new Dictionary<(string,string),string>();
        foreach (var dir in Directory.GetDirectories(Path.Combine(root,"single")).Order())
        foreach (var gc in new[]{"server","workstation"})
        {
            var id = Path.GetFileName(dir);
            var copy = id.StartsWith("Copy_");
            var name = copy ? id[5..] : id;
            string FileAt(string file) => Path.Combine(dir,"net11.0",gc,"native",file);
            var image = File.ReadAllBytes(FileAt("Native.exe"));
            if (Sha(image)!=File.ReadAllText(FileAt("native.hash")).Trim() ||
                !File.ReadAllText(FileAt("check.log")).Contains("Package ok")) throw new InvalidDataException(dir);
            var methods = File.ReadLines(FileAt("tracker.txt")).ToArray();
            int Length(string line) => int.Parse(Regex.Match(line,"Length=\"(\\d+)\"").Groups[1].Value);
            int size = Length(methods.Single(line => line.Contains("__GenericRange\"")));
            using var pe = new PEReader(new MemoryStream(image));
            int rva = pe.PEHeaders.SectionHeaders[0].VirtualAddress+int.Parse(File.ReadAllText(FileAt("offset.txt")));
            var bytes = pe.GetSectionData(rva).GetContent(0,size).ToArray();
            var text = pe.GetSectionData(".text").GetContent().ToArray();
            var decoder = Iced.Intel.Decoder.Create(64,bytes);
            decoder.IP = (ulong)rva;
            var ops = new List<Instruction>();
            while (decoder.IP<(ulong)(rva+size)) ops.Add(decoder.Decode());
            if (ops.Any(o=>o.IsInvalid) || decoder.IP!=(ulong)(rva+size)) throw new InvalidDataException(dir);
            if (hashes.TryGetValue((gc,name),out var hash) && hash!=Sha(bytes)) throw new InvalidDataException("Replica "+dir);
            hashes[(gc,name)] = Sha(bytes);
            int moves = ops.Count(o=>o.Mnemonic==Mnemonic.Mov && o.Op0Kind==OpKind.Register && o.Op1Kind==OpKind.Register);
            int branches = ops.Count(o=>o.FlowControl is FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch);
            int Method(string suffix) => methods.Where(m=>m.Contains("__"+suffix+"\"")).Sum(Length);
            var calls = string.Join(" ",ops.Where(o=>o.FlowControl==FlowControl.Call).Select(o=>$"{o.IP-(ulong)rva:X}:{o.NearBranchTarget:X}"));
            layout?.WriteLine($"{gc},{Name(name)},{(copy?2:1)},{rva:X},{calls},{Method("CompactLocked")},{Method("AddOverflow")},{Method("Add")},{Method("ScanPart")},{methods.Length}");
            code.WriteLine($"{gc},{Name(name)},{(copy?2:1)},{size},{methods.Sum(Length)},{text.Length},{rva},{ops.Count},{moves},{branches},{Sha(bytes)},{Sha(text)},{Sha(image)}");
            if (copy) continue;
            asm.WriteLine($"; {gc} {Name(name)} RVA {rva:X} length {size}");
            foreach (var o in ops) asm.WriteLine($"+{o.IP-(ulong)rva:X3}  {o}");
        }
        if (winner!="")
            foreach (var gc in new[]{"server","workstation"})
                if (hashes[(gc,winner)]!=hashes[(gc,"Package")]) throw new InvalidDataException("Production mismatch "+gc);
    }

    record Sample(int Trial,string GC,string Id,string Test,string Input,double Ns,double Bytes);
    record Pair(int Trial,string GC,string Id,string Ref,string Test,string Input,double Ns,double Control,double AA,double BB)
    {
        public double Ratio => Ns/Control;
    }

    public static void Run(string root,string stage,string dest,string winner)
    {
        if (stage=="Inspect") { Inspect(root,dest,winner); return; }
        StreamWriter Csv(string suffix,string header)
        {
            var file = File.CreateText(Path.Combine(dest,stage+suffix+".csv"));
            file.WriteLine(header);
            return file;
        }
        using var images = Csv("Images","block,gc,id,position,affinity,mainThreadMask,address,sha256,ownerBytes,heap,workingSet,privateBytes");
        using var raw = Csv("Cells","block,gc,id,test,input,ns,bytes");
        using var teams = Spill && stage!="Direct" ? Csv("Team","block,gc,id,shape,group,round,ns,overlapFraction") : null;
        using var latency = Spill && stage=="Production" ? Csv("Latency","block,gc,id,shape,group,observations,p50Ns,p95Ns,p99Ns") : null;
        var cells = new List<Sample>();
        var launches = new List<(string GC,string Id,int Position)>();
        foreach (var path in Directory.GetFiles(Path.Combine(root,stage),"image.csv",SearchOption.AllDirectories).Order())
        {
            var dir = Path.GetDirectoryName(path)!;
            var image = File.ReadAllText(path).Trim();
            var a = image.Split(',');
            var (trial,gc,id) = (int.Parse(a[0]),a[1],a[2]);
            launches.Add((gc,id,int.Parse(a[3])));
            if (a[7]!=File.ReadAllText(Path.Combine(root,"single",id,"net11.0",gc,"native","native.hash")).Trim())
                throw new InvalidDataException("Image "+path);
            var mem = File.ReadAllText(Path.Combine(dir,"memory.csv")).Trim().Split(',');
            if (mem[1]!="72") throw new InvalidDataException("Owner size "+path);
            images.WriteLine($"{image},{string.Join(',',mem[1..])}");
            void Read(string file,int rounds,int count)
            {
                var groups = File.ReadLines(Path.Combine(dir,file+".csv")).Skip(1).Select(x=>x.Split(','))
                    .GroupBy(x=>file=="split"?("split",string.Join('/',x[..3])):(x[1],x[0])).ToArray();
                if (groups.Length!=count) throw new InvalidDataException(path);
                foreach (var g in groups)
                {
                    if (!g.Select(x=>int.Parse(x[^3])).Order().SequenceEqual(Enumerable.Range(0,rounds)))
                        throw new InvalidDataException("Round "+path);
                    var ns = Median(g.Select(x=>double.Parse(x[^2])));
                    bool concurrent = file is "team" or "lanes";
                    var bytes = concurrent ? double.NaN : Median(g.Select(x=>double.Parse(x[^1])));
                    var (test,input) = g.Key;
                    if (concurrent)
                    {
                        if (file=="team") test="four";
                        foreach (var x in g)
                            teams!.WriteLine($"{trial},{gc},{id},{input},{test},{x[^3]},{x[^2]},{x[^1]}");
                    }
                    if (ns<=0 || ((file=="hot" || test=="warm") && bytes!=0)) throw new InvalidDataException(path);
                    cells.Add(new(trial,gc,id,test,input,ns,bytes));
                    raw.WriteLine($"{trial},{gc},{id},{test},{input},{ns:F4},{(concurrent?"":bytes.ToString("F4"))}");
                }
            }
            Read("hot",stage=="Screen"?12:24,33);
            if (stage=="Direct") continue;
            if (Spill)
            {
                int rounds = stage switch {"Screen"=>8,"Confirm"=>16,_=>24};
                Read("spill",rounds,stage=="Production"?20:13);
                Read("team",rounds,3);
                if (stage=="Production")
                {
                    Read("lanes",12,24);
                    var distributions=File.ReadLines(Path.Combine(dir,"latency.csv")).Skip(1)
                        .Select(x=>x.Split(',')).GroupBy(x=>(x[0],x[1])).ToArray();
                    if(distributions.Length!=24)throw new InvalidDataException(dir);
                    foreach(var sample in distributions)
                    {
                        var times=sample.Select(x=>double.Parse(x[^1])).Order().ToArray();
                        if(times.Length!=12*128)throw new InvalidDataException(dir);
                        double P(double q)=>times[(int)Math.Ceiling(times.Length*q)-1];
                        latency!.WriteLine($"{trial},{gc},{id},{sample.Key.Item1},{sample.Key.Item2},{times.Length},{P(.5)},{P(.95)},{P(.99)}");
                    }
                }
            }
            else if (stage is not ("Screen" or "Confirm" or "Layout")) { Read("solo",32,32); Read("split",32,22); }
        }
        var ids = cells.Select(c=>c.Id).Distinct().Order().ToArray();
        int blocks = cells.Max(c=>c.Trial)+1;
        if (launches.Count!=blocks*2*ids.Length || ids.Length%2!=0) throw new InvalidDataException("Launch count");
        if (stage is not ("Screen" or "Confirm" or "Layout") &&
            (blocks%ids.Length!=0 || launches.GroupBy(x=>x).Any(g=>g.Count()!=blocks/ids.Length)))
            throw new InvalidDataException("Unbalanced order");
        var candidates = ids.Where(id=>!id.StartsWith("Copy_") && !References.Contains(id)).ToArray();
        var pairs = new List<Pair>();
        foreach (var g in cells.GroupBy(c=>(c.Trial,c.GC,c.Test,c.Input)))
        {
            var d = g.ToDictionary(x=>x.Id,x=>x.Ns);
            if (d.Count!=ids.Length) throw new InvalidDataException("Pair count");
            double Mean(string key) => Math.Sqrt(d[key]*d["Copy_"+key]);
            double AA(string key) => d["Copy_"+key]/d[key];
            foreach (var id in candidates)
            foreach (var baseline in References)
                pairs.Add(new(g.Key.Trial,g.Key.GC,id,baseline,g.Key.Test,g.Key.Input,Mean(id),Mean(baseline),AA(baseline),AA(id)));
        }
        using var detail = Csv("Comparison","gc,id,reference,test,input,blocks,referenceNs,ns,deltaPct,minPct,maxPct,wins,aaPct,bbPct");
        foreach (var g in pairs.GroupBy(p=>(p.GC,p.Id,p.Ref,p.Test,p.Input)).OrderBy(g=>g.Key))
        {
            var k = g.Key;
            detail.WriteLine($"{k.GC},{k.Id},{Name(k.Ref)},{k.Test},{k.Input},{g.Count()},{Median(g.Select(p=>p.Control)):F3},{Median(g.Select(p=>p.Ns)):F3},{Percent(Median(g.Select(p=>p.Ratio)))},{Percent(g.Min(p=>p.Ratio))},{Percent(g.Max(p=>p.Ratio))},{g.Count(p=>p.Ratio<1)},{Percent(Median(g.Select(p=>p.AA)))},{Percent(Median(g.Select(p=>p.BB)))}");
        }
        if (Spill)
        {
            using var scores=Csv("Rank","gc,id,reference,plain,first,poly,other"+(stage=="Direct"?"":",spill,scan,size,four,score"));
            foreach(var group in pairs.GroupBy(x=>(x.Id,x.Ref)).OrderBy(g=>g.Key))
            {
                var blocksByGC=group.GroupBy(p=>(p.GC,p.Trial)).Select(t=>
                {
                    double Metric(Func<Pair,bool> keep)=>Geo(t.Where(keep).Select(p=>p.Ratio));
                    bool Hot(Pair p)=>p.Test is "Track" or "Count" or "Discard";
                    double plain=Metric(p=>Hot(p)&&p.Input=="Plain");
                    double first=Metric(p=>Hot(p)&&p.Input.StartsWith("First"));
                    double poly=Metric(p=>Hot(p)&&p.Input=="P16x32");
                    double other=Metric(p=>Hot(p)&&p.Input is "Sync" or "Async" or "Tail31" or "Reverse" or "Random" or "Period3" or "ABThenPair");
                    if (stage=="Direct") return (t.Key.GC,Values:new[]{plain,first,poly,other});
                    double spill=Metric(p=>p.Test=="spill"),scan=Metric(p=>p.Test=="scan");
                    double size=Metric(p=>p.Test=="size"&&p.Input is "33" or "129" or "4096");
                    double four=Metric(p=>p.Test=="four");
                    double score=Footprint
                        ? Geo([plain,plain,plain,first,poly,other,spill,scan,size,four,four])
                        : Geo([plain,first,poly,poly,other,spill,scan,size,four,four]);
                    return (t.Key.GC,Values:new[]{plain,first,poly,other,spill,scan,size,four,score});
                }).ToArray();
                foreach(var gc in new[]{"server","workstation","both"})
                {
                    var metrics=Enumerable.Range(0,blocksByGC[0].Values.Length).Select(i=>
                    {
                        double M(string mode)=>Median(blocksByGC.Where(x=>x.GC==mode).Select(x=>x.Values[i]));
                        return Percent(gc=="both"?Math.Sqrt(M("server")*M("workstation")):M(gc));
                    });
                    scores.WriteLine($"{gc},{group.Key.Id},{Name(group.Key.Ref)},{string.Join(',',metrics)}");
                }
            }
            return;
        }
        using var rank = Csv("Rank","gc,id,reference,track,discard,count,plain,first,poly,tail31,other,score");
        var hot = pairs.Where(x=>x.Test is "Track" or "Count" or "Discard");
        foreach (var g in hot.GroupBy(p=>(p.Id,p.Ref)).OrderBy(g=>g.Key))
        {
            var scores = g.GroupBy(p=>(p.GC,p.Trial)).Select(t=>
            {
                double Group(Func<Pair,bool> include) => Geo(t.Where(include).Select(p=>p.Ratio));
                double Plain(string api) => Group(p=>p.Test==api && p.Input=="Plain");
                double track=Plain("Track"), plain=Group(p=>p.Input=="Plain"), first=Group(p=>p.Input.StartsWith("First"));
                double poly=Group(p=>p.Input=="P16x32"), tail=Group(p=>p.Input=="Tail31");
                double other=Group(p=>p.Input is "Sync" or "Async" or "Reverse" or "Random" or "Period3" or "ABThenPair");
                double score=Geo([track,track,plain,first,poly,tail,other]);
                return (t.Key.GC, Values:new[]{track,Plain("Discard"),Plain("Count"),plain,first,poly,tail,other,score});
            }).ToArray();
            foreach (var gc in new[]{"server","workstation","both"})
            {
                var metrics = Enumerable.Range(0,9).Select(i=>
                {
                    double M(string mode) => Median(scores.Where(s=>s.GC==mode).Select(s=>s.Values[i]));
                    return Percent(gc=="both"?Geo([M("server"),M("server"),M("workstation")]):M(gc));
                });
                rank.WriteLine($"{gc},{g.Key.Id},{Name(g.Key.Ref)},{string.Join(',',metrics)}");
            }
        }
    }
}
