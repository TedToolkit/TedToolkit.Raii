using System.Reflection.PortableExecutable;
using Iced.Intel;

internal static class NativeCode
{
    public static void Inspect(string root, string dest)
    {
        var rows = File.ReadLines(Path.Combine(dest,"Linked.csv")).Skip(1).Select(x=>x.Split(',')).ToList();
        using var methods = File.CreateText(Path.Combine(dest,"Code.csv"));
        using var asm = File.CreateText(Path.Combine(dest,"Writes.asm.txt"));
        using var totals = File.CreateText(Path.Combine(dest,"Sizes.csv"));
        methods.WriteLine("gc,id,method,rva,mod64,bytes,instructions,pushes,stackReferences,calls,shortBranches,longBranches,cross64,ilcHash");
        totals.WriteLine("gc,id,trackerBytes,rangeBytes,missBytes,missPushes,afterScanBytes,primaryBytes,compactBytes,scanBytes,overflowBytes");
        foreach(var group in rows.GroupBy(r=>(GC:r[0],Id:r[1])).OrderBy(g=>g.Key))
        {
            var (gc,id)=group.Key;
            var key=id switch {"FirstSync" when Environment.GetEnvironmentVariable("RAII_SUFFIX")=="1"=>"Before","C6Parent"=>"Before","FuseTailInline"=>"Tail","Mix1"=>"Legacy",_=>id};
            string Dir(string name)=>Path.Combine(root,"single",name,"net11.0",gc,"native");
            if(group.Count()!=2 || group.Select(r=>r[11]).Distinct().Count()!=1 ||
                !File.ReadLines(Path.Combine(Dir(key),"tracker.txt")).SequenceEqual(File.ReadLines(Path.Combine(Dir("Copy_"+key),"tracker.txt"))))
                throw new InvalidDataException($"Replica {key} {gc}");
            using var pe = new PEReader(File.OpenRead(Path.Combine(Dir(key),"Native.exe")));
            int text=pe.PEHeaders.SectionHeaders[0].VirtualAddress;
            var sizes=new Dictionary<string,int>();
            int pushes=0;
            foreach(string line in File.ReadLines(Path.Combine(Dir(key),"locations.csv")).Skip(1))
            {
                var data=line.Split(',');
                string name=data[0];
                int start=text+int.Parse(data[1]), size=int.Parse(data[2]);
                sizes.Add(name,size);
                var decoder=Iced.Intel.Decoder.Create(64,pe.GetSectionData(start).GetContent(0,size).ToArray());
                decoder.IP=(ulong)start;
                var ops=new List<Instruction>();
                while(decoder.IP<(ulong)(start+size)) ops.Add(decoder.Decode());
                if(decoder.IP!=(ulong)(start+size) || ops.Any(o=>o.IsInvalid)) throw new InvalidDataException(name);
                int saves=ops.Count(o=>o.Mnemonic==Mnemonic.Push);
                if(name=="_AppendMiss")pushes=saves;
                int stack=ops.Count(o=>o.Mnemonic!=Mnemonic.Lea && o.MemoryBase is Register.RSP or Register.RBP);
                int Branches(bool shortForm)=>ops.Count(o=>o.FlowControl is (FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch) && (o.Length==2)==shortForm);
                int calls=ops.Count(o=>o.FlowControl is FlowControl.Call or FlowControl.IndirectCall);
                int cross=ops.Count(o=>o.IP/64!=(o.NextIP-1)/64);
                methods.WriteLine($"{gc},{id},{name},{start:X},{start%64},{size},{ops.Count},{saves},{stack},{calls},{Branches(true)},{Branches(false)},{cross},{data[3]}");
                if(gc=="workstation" && (name.StartsWith("_Append") || name.Contains("Scan") || name=="_CompactLocked"))
                {
                    asm.WriteLine($"; {id} {name} RVA {start:X} length {size}");
                    foreach(var op in ops) asm.WriteLine($"+{op.IP-(ulong)start:X3}  {op}");
                }
            }
            int Sum(params string[] names)=>names.Sum(n=>sizes.GetValueOrDefault(n));
            var r=group.First();
            if(sizes.Values.Sum()!=int.Parse(r[4]))throw new InvalidDataException("Missing symbols "+key);
            int scan=Sum("GuardEntries__ScanPart","GuardEntries__ScanOverflow","GuardEntries__ScanTail");
            int primary=Sum("GuardEntries__AddPrimary","GuardEntries__WritePrimary","GuardEntries__AllocatePrimary","GuardEntries__TryFirst","GuardEntries__AcquirePrimary","GuardEntries__InitializeCache");
            totals.WriteLine($"{gc},{id},{r[4]},{r[3]},{Sum("_AppendMiss")},{pushes},{Sum("_AppendAfterScan")},{primary},{Sum("_CompactLocked")},{scan},{Sum("GuardEntries__AddOverflow")}");
        }
    }
}
