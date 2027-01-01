using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using Iced.Intel;

internal static class BranchReport
{
    static readonly bool Bulk = Environment.GetEnvironmentVariable("RAII_BULK")=="1";
    static readonly bool Suffix = Environment.GetEnvironmentVariable("RAII_SUFFIX")=="1";
    static readonly string[] Controls = ["Before","C6Base","Tail","Mix52","Mix48","SplitLocal","M4","L2","G5","Legacy"];
    static string Label(string name) => name switch { "Before" when Suffix=>"FirstSync","Before" when Bulk=>"C6Parent","Before" or "Tail"=>"FuseTailInline","Legacy"=>"Mix1",_=>name };
    static double Median(IEnumerable<double> data)
    {
        var values=data.Order().ToArray();
        return (values[values.Length/2]+values[(values.Length-1)/2])/2;
    }
    static double Geo(IEnumerable<double> data) => Math.Exp(data.Average(x=>Math.Log(x)));
    static string Pct(double x) => (100*x-100).ToString("F3");
    static StreamWriter Table(string dest,string name,string header)
    {
        var file=File.CreateText(Path.Combine(dest,name+".csv"));
        file.WriteLine(header);
        return file;
    }

    static void Layout(string root,string dest)
    {
        using var branches=Table(dest,"Branches","gc,id,offset,rva,opcode,length,target,cross16,cross32,cross64,comparePairCross32");
        using var summary=Table(dest,"Alignment","gc,id,entry,mod16,mod32,mod64,methodLines64,cross16,cross32,cross64,shortBranches,longBranches,stackReferences");
        foreach(var row in File.ReadLines(Path.Combine(dest,"Linked.csv")).Skip(1))
        {
            var a=row.Split(',');
            if(a[2]!="1") continue;
            var id=a[1] switch { "FirstSync" when Suffix=>"Before","C6Parent"=>"Before","FuseTailInline"=>Bulk?"Tail":"Before","Mix1"=>"Legacy",_=>a[1] };
            int start=int.Parse(a[6]), size=int.Parse(a[3]);
            using var pe=new PEReader(File.OpenRead(Path.Combine(root,"single",id,"net11.0",a[0],"native","Native.exe")));
            var decoder=Iced.Intel.Decoder.Create(64,pe.GetSectionData(start).GetContent(0,size).ToArray());
            decoder.IP=(ulong)start;
            var ops=new List<Instruction>();
            while(decoder.IP<(ulong)(start+size)) ops.Add(decoder.Decode());
            static bool Cross(Instruction x,ulong n)=>x.IP/n!=(x.NextIP-1)/n;
            bool Branch(Instruction x)=>x.FlowControl is FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch;
            Instruction prev=default;
            foreach(var x in ops)
            {
                if(Branch(x)||Cross(x,16))
                {
                    bool split=Branch(x) && prev.Mnemonic is (Mnemonic.Cmp or Mnemonic.Test) && prev.IP/32!=(x.NextIP-1)/32;
                    string target=Branch(x)?x.NearBranchTarget.ToString("X"):"";
                    branches.WriteLine($"{a[0]},{a[1]},{x.IP-(ulong)start:X},{x.IP:X},{x.Mnemonic},{x.Length},{target},{Cross(x,16)},{Cross(x,32)},{Cross(x,64)},{split}");
                }
                prev=x;
            }
            int Count(ulong n)=>ops.Count(o=>Cross(o,n));
            var stack=ops.Count(x=>x.Mnemonic!=Mnemonic.Lea&&x.MemoryBase is (Register.RSP or Register.RBP));
            summary.WriteLine($"{a[0]},{a[1]},{start:X},{start%16},{start%32},{start%64},{(start+size-1)/64-start/64+1},{Count(16)},{Count(32)},{Count(64)},{ops.Count(x=>Branch(x)&&x.Length==2)},{ops.Count(x=>Branch(x)&&x.Length>2)},{stack}");
        }
    }

    static void Trace(string root,string dest)
    {
        using var sizes=Table(dest,"JitSizes","mode,id,bytes,optimizedMethods,rangeBytes,stackReferences");
        using var detail=Table(dest,"JitMethods","mode,id,method,bytes");
        foreach(var mode in new[]{"server-off","server-on","workstation-off","workstation-on"})
        {
            var text=File.ReadAllText(Path.Combine(root,"Trace",mode,"0","code.txt"));
            var methods=Regex.Matches(text,@"(?ms)^; Assembly listing for method TedToolkit\.Raii\.(\w+?)Tracker([^\r\n]*) \((Tier1|FullOpts)\)\r?\n((?:(?!; Assembly listing).)*?); Total bytes of code (\d+)");
            foreach(var g in methods.GroupBy(m=>m.Groups[1].Value).Where(x=>x.Key!="Development"))
            {
                var best=g.DistinctBy(m=>m.Groups[2].Value).ToArray();
                int Bytes(Match m)=>int.Parse(m.Groups[5].Value);
                var loop=best.SingleOrDefault(m=>m.Groups[2].Value.StartsWith(":OptimizedRange("));
                foreach(var m in best) detail.WriteLine($"{mode},{Label(g.Key)},{m.Groups[2].Value.Split('(')[0]},{Bytes(m)}");
                int refs=loop?.Groups[4].Value.Split('\n').Count(l=>!l.TrimStart().StartsWith("lea ")&&(l.Contains("[rbp")||l.Contains("[rsp")))??0;
                sizes.WriteLine($"{mode},{Label(g.Key)},{best.Sum(Bytes)},{best.Length},{(loop==null?0:Bytes(loop))},{refs}");
            }
        }
    }

    record Cell(string Core,string Mode,int Block,string Id,string Test,string Shape,double Ns,double Bytes);
    record Pair(string Core,string Mode,int Block,string Id,string Ref,string Test,string Shape,double Old,double Now,double AA,double BB)
    {
        public double Ratio=>Now/Old;
        public string Family=>Test switch {
            "pulse" when Shape.StartsWith("Tail")=>"tail",
            "pulse" when Shape is "A" or "B" or "Shuffle"=>"uniformOrShuffle",
            "pulse"=>"period",
            "Track" or "Discard" or "Count" => Shape switch {
                "Plain"=>"plain", "FirstSync" or "FirstAsync"=>"first", "P16x32"=>"poly", _=>"other" },
            _=>Test
        };
    }

    public static void Run(string root,string dest,string stage)
    {
        if(stage=="Alignment"){Layout(root,dest);return;}
        if(stage=="Trace"){Trace(root,dest);return;}
        bool jit=stage.StartsWith("Jit"), final=stage.EndsWith("Final"), screen=stage.EndsWith("Screen");
        var cells=new List<Cell>();
        using var images=Table(dest,stage+"Images","core,block,mode,id,position,affinity,thread,address,sha256,owner,heap,workingSet,privateBytes");
        using var raw=Table(dest,stage+"Cells","core,mode,block,id,test,shape,ns,bytes");
        using var writers=stage=="Layout"?null:Table(dest,stage+"Overlap","core,mode,block,id,shape,medianOverlap");
        var positions=new List<(string Core,string Mode,string Id,int Position)>();
        var stats=new Dictionary<(string Core,string Mode,string Id),List<double[]>>();
        foreach(string core in new[]{"P","E"})
        {
            bool layoutCpu=core=="E" && stage=="Layout";
            bool holdoutCpu=core=="E" && stage=="Final" && Environment.GetEnvironmentVariable("RAII_HOLDOUT")=="1";
            int thread=core=="P"?16:layoutCpu?0x100000:holdoutCpu?0x10000:0x1000000;
            int affinity=core=="P"?85:layoutCpu?0xF00000:holdoutCpu?0xF0000:0xF000000;
            var stagePath=Path.Combine(root,jit?core:core+"-"+stage+(layoutCpu||holdoutCpu?"-Repeat":""));
            var files=Directory.GetFiles(stagePath,jit?"run.log":"image.csv",SearchOption.AllDirectories);
            if(files.Length==0) throw new InvalidDataException(stagePath);
            foreach(var file in files.Order())
            {
                var path=Path.GetDirectoryName(file)!;
                int block;
                string mode, name="";
                if(jit)
                {
                    block=int.Parse(Path.GetFileName(path));
                    mode=Path.GetFileName(Path.GetDirectoryName(path)!);
                    var order=File.ReadLines(Path.Combine(path,"hot.csv")).Skip(1).Select(line=>line.Split(',')[2]).Distinct().ToArray();
                    for(int i=0;i<order.Length;i++)
                    {
                        positions.Add((core,mode,order[i],i));
                        images.WriteLine($"{core},{block},{mode},{order[i]},{i},,,,,,,,");
                    }
                }
                else
                {
                    var a=File.ReadAllText(file).Trim().Split(',');
                    block=int.Parse(a[0]);mode=a[1];name=a[2];
                    if(a[7]!=File.ReadAllText(Path.Combine(root,"single",name,"net11.0",mode,"native","native.hash")).Trim()) throw new InvalidDataException(path);
                    bool split=Suffix && core=="E" && mode=="server" && stage is "Select" or "Final";
                    if(int.Parse(a[5])!=(split?0x10000:thread) || int.Parse(a[4])!=(split?0xF0000:affinity))
                        throw new InvalidDataException("Mask");
                    positions.Add((core,mode,name,int.Parse(a[3])));
                    var mem=File.ReadAllText(Path.Combine(path,"memory.csv")).Trim().Split(',').Skip(1).Select(double.Parse).ToArray();
                    if(mem[0]!=72) throw new InvalidDataException("Owner size");
                    var key=(core,mode,name.Replace("Copy_",""));
                    if(!stats.ContainsKey(key))stats[key]=new();
                    stats[key].Add(mem);
                    images.WriteLine($"{core},{string.Join(',',a)},{string.Join(',',mem)}");
                }
                void Read(string table,int rounds,int shapes)
                {
                    var groups=File.ReadLines(Path.Combine(path,table+".csv")).Skip(1).Select(line=>line.Split(','))
                        .GroupBy(x=>(Id:jit?x[^4]:name,Test:table=="pulse"?"pulse":x[1],Shape:x[0])).ToArray();
                    int expected=Suffix?(screen?55:11):Bulk?(screen?53:10):(screen?48:9);
                    if(groups.Length!=shapes*(jit?expected:1)) throw new InvalidDataException(table+" "+path+" "+groups.Length);
                    foreach(var g in groups)
                    {
                        int samples=Suffix && g.Key.Test!="size" && g.Key.Shape is "1024" or "8192" or "Recover4096" or "Async8192" ? 6 : rounds;
                        if(!g.Select(x=>int.Parse(x[^3])).Order().SequenceEqual(Enumerable.Range(0,samples)))throw new InvalidDataException(path+" "+g.Key);
                        var ns=Median(g.Select(x=>double.Parse(x[^2])));
                        var bytes=table=="team"?0:Median(g.Select(x=>double.Parse(x[^1])));
                        if(ns<=0||(!jit&&table is ("hot" or "pulse")&&bytes!=0))throw new InvalidDataException(path+" "+table);
                        var k=g.Key;
                        if(table=="team")writers!.WriteLine($"{core},{mode},{block},{k.Id},{k.Shape},{Median(g.Select(x=>double.Parse(x[^1]))):F6}");
                        cells.Add(new(core,mode,block,k.Id,k.Test,k.Shape,ns,bytes));
                        raw.WriteLine($"{core},{mode},{block},{k.Id},{k.Test},{k.Shape},{ns:F4},{bytes:F4}");
                    }
                }
                Read("hot",screen?12:24,33);
                if(stage!="Check")Read("pulse",final?24:12,final?46:15);
                if(stage!="Layout")
                {
                    Read("spill",screen?8:final&&!jit?24:16,Suffix?(screen?34:45):Bulk?(screen?19:30):(final&&!jit?20:13));
                    Read("team",screen?8:final&&!jit?24:16,3);
                }
            }
        }
        if(!jit)
        {
            using var memory=Table(dest,stage+"Resident","core,mode,id,n,owner,heap,workingSet,privateBytes");
            foreach(var (k,v) in stats.OrderBy(x=>x.Key))
                memory.WriteLine($"{k.Core},{k.Mode},{Label(k.Id)},{v.Count},{string.Join(',',Enumerable.Range(0,4).Select(i=>Median(v.Select(a=>a[i]))))}");
        }
        var ids=cells.Select(c=>c.Id).Distinct().Order().ToArray();
        int blocks=cells.Max(c=>c.Block)+1;
        if(positions.Count!=blocks*ids.Length*(jit?8:4)) throw new InvalidDataException("Incomplete process matrix");
        if(!screen && stage!="Select" && (blocks%ids.Length!=0||positions.GroupBy(x=>x).Any(g=>g.Count()!=blocks/ids.Length))) throw new InvalidDataException("Incomplete rotation");
        var subjects=ids.Where(id=>!id.StartsWith("Copy_")&&!Controls.Contains(id)).ToArray();
        var refs=Controls.Intersect(ids).ToArray();
        var pairs=new List<Pair>();
        foreach(var g in cells.GroupBy(x=>(x.Core,x.Mode,x.Block,x.Test,x.Shape)))
        {
            var t=g.ToDictionary(c=>c.Id,c=>c.Ns);
            if(t.Count!=ids.Length)throw new InvalidDataException("Missing cell");
            double Time(string id)=>jit?t[id]:Math.Sqrt(t[id]*t["Copy_"+id]);
            double AA(string id)=>jit?1:t["Copy_"+id]/t[id];
            var k=g.Key;
            foreach(var id in subjects)
            foreach(var reference in refs)
                pairs.Add(new(k.Core,k.Mode,k.Block,id,reference,k.Test,k.Shape,Time(reference),Time(id),AA(reference),AA(id)));
        }
        using var detail=Table(dest,stage+"Comparison","core,mode,id,reference,test,input,referenceNs,ns,deltaPct,wins,blocks");
        foreach(var g in pairs.Where(x=>!screen||x.Ref=="Before").GroupBy(x=>(x.Core,x.Mode,x.Id,x.Ref,x.Test,x.Shape)).OrderBy(x=>x.Key))
        {
            var k=g.Key;
            detail.WriteLine($"{k.Core},{k.Mode},{Label(k.Id)},{Label(k.Ref)},{k.Test},{k.Shape},{Median(g.Select(x=>x.Old)):F3},{Median(g.Select(x=>x.Now)):F3},{Pct(Median(g.Select(x=>x.Ratio)))},{g.Count(x=>x.Ratio<1)},{blocks}");
        }
        string[] names=["plain","first","period","uniformOrShuffle","tail","poly","other","spill","scan","size","shared4","score"];
        if(Bulk) names=[..names[..^1],"multi","boundary","scale","allSizes","score"];
        if(Suffix) names=[..names[..^1],"deep","kind","change","score"];
        var columns=string.Join(',',names);
        using var rank=Table(dest,stage+"Rank","core,mode,id,reference,"+columns+",plainWins,blocks,absAA,absBB");
        using var pool=Table(dest,stage+"Pooled","id,reference,"+columns+",worstPlain");
        using var intervals=final?Table(dest,stage+"Intervals","core,mode,id,reference,metric,medianPct,lowPct,highPct,units"):null;
        foreach(var g in pairs.GroupBy(x=>(x.Id,x.Ref)).OrderBy(x=>x.Key))
        {
            var all=new List<double[]>();
            foreach(var mode in g.GroupBy(x=>(x.Core,x.Mode)).OrderBy(x=>x.Key))
            {
                var rows=mode.GroupBy(x=>x.Block).OrderBy(b=>b.Key).Select(b=>{
                    var family=b.Where(x=>x.Test!="size"||x.Shape is "33" or "129" or "4096").GroupBy(x=>x.Family).ToDictionary(x=>x.Key,x=>Geo(x.Select(c=>c.Ratio)));
                    if(Bulk)
                    {
                        var sizes=b.Where(x=>x.Test=="size").ToArray();
                        family["boundary"]=Geo(sizes.Where(x=>x.Shape is "33" or "65" or "129").Select(x=>x.Ratio));
                        family["scale"]=Geo(sizes.Where(x=>int.Parse(x.Shape)>=256).Select(x=>x.Ratio));
                        family["allSizes"]=Geo(sizes.Select(x=>x.Ratio));
                    }
                    var values=names.Select(n=>family.GetValueOrDefault(n,double.NaN)).ToArray();
                    string[] weights=Bulk
                        ? ["plain","plain","first","first","period","period","poly","spill","scan","scan","scan","size","size","size","multi","scale","scale","shared4"]
                        : ["plain","plain","plain","first","period","period","uniformOrShuffle","tail","poly","other","spill","scan","size","shared4","shared4"];
                    if(Suffix) weights=["plain","plain","first","first","first","period","spill","scan","scan","scan",
                        "size","size","scale","shared4","multi","multi","multi","deep","deep","kind","kind","change","change","change"];
                    values[^1]=Geo(weights.Where(family.ContainsKey).Select(n=>family[n]));
                    var plain=b.Where(x=>x.Family=="plain");
                    return (values,aa:Math.Abs(Geo(plain.Select(x=>x.AA))-1),bb:Math.Abs(Geo(plain.Select(x=>x.BB))-1));
                }).ToArray();
                var result=Enumerable.Range(0,names.Length).Select(i=>Median(rows.Select(x=>x.values[i]))).ToArray();
                if(intervals!=null && g.Key.Ref is "Before" or "Tail" or "Mix52" or "C6Base")
                {
                    // Keep an AOT order together with its reverse. Sample complete blocks,
                    // never treat individual timestamps or the two copies as independent.
                    int stride=jit?1:2;
                    int units=blocks/stride;
                    var random=new Random(8719);
                    var sample=new double[blocks];
                    var estimates=new double[4000];
                    for(int i=0;i<names.Length;i++)
                    {
                        for(int j=0;j<estimates.Length;j++)
                        {
                            for(int start=0;start<blocks;start+=stride)
                            {
                                int index=random.Next(units)*stride;
                                for(int k=0;k<stride;k++) sample[start+k]=rows[index+k].values[i];
                            }
                            Array.Sort(sample);
                            estimates[j]=(sample[blocks/2]+sample[(blocks-1)/2])/2;
                        }
                        Array.Sort(estimates);
                        intervals.WriteLine($"{mode.Key.Core},{mode.Key.Mode},{Label(g.Key.Id)},{Label(g.Key.Ref)},{names[i]},{Pct(result[i])},{Pct(estimates[99])},{Pct(estimates[3899])},{units}");
                    }
                }
                all.Add(result);
                var spreads=jit?",":$"{100*Median(rows.Select(x=>x.aa)):F2},{100*Median(rows.Select(x=>x.bb)):F2}";
                rank.WriteLine($"{mode.Key.Core},{mode.Key.Mode},{Label(g.Key.Id)},{Label(g.Key.Ref)},{string.Join(',',result.Select(x=>double.IsNaN(x)?"":Pct(x)))},{rows.Count(x=>x.values[0]<1)},{blocks},{spreads}");
            }
            var totals=Enumerable.Range(0,names.Length).Select(i=>Geo(all.Select(x=>x[i])));
            pool.WriteLine($"{Label(g.Key.Id)},{Label(g.Key.Ref)},{string.Join(',',totals.Select(x=>double.IsNaN(x)?"":Pct(x)))},{Pct(all.Max(x=>x[0]))}");
        }
    }
}
