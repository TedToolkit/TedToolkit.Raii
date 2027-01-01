using Iced.Intel;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;

static class Code
{
    public static void Report(string root,string[] modes,Func<string,string,StreamWriter> output,
        int expected=31, int minBytes=700, int maxBytes=1200, int minBodies=19)
    {
        using var file = output("Code","mode,id,rangeBytes,stackOps,trackerBytes,methodCount");
        foreach(var mode in modes)
        {
            if(mode.EndsWith("-native"))
            {
                var dir = Path.Combine(root,"net11.0",mode.Split('-')[0],"native");
                using var stream = File.OpenRead(Path.Combine(dir,"Native.exe"));
                using var pe = new PEReader(stream);
                var pdb = File.ReadAllBytes(Path.Combine(dir,"Native.pdb"));
                var symbols = Encoding.Latin1.GetString(pdb);
                var methods = File.ReadLines(Path.Combine(dir,"Native.map.xml"))
                    .Select(l=>Regex.Match(l,"<MethodCode Name=\"(Native_TedToolkit_Raii_(\\w+?)Tracker_\\w+)\" Length=\"(\\d+)\""))
                    .Where(m=>m.Success && m.Groups[2].Value!="Development").GroupBy(m=>m.Groups[2].Value);
                int seen = 0;
                foreach(var g in methods.OrderBy(x=>x.Key))
                {
                    int Size(Match m)=>int.Parse(m.Groups[3].Value);
                    var range = g.Where(m=>m.Groups[1].Value.EndsWith("__GenericRange")||m.Groups[1].Value.EndsWith("__TrackChunkLocked")).ToArray();
                    if(range.Length==0) continue;
                    seen++;
                    var loop = range.Single(m=>m.Groups[1].Value.EndsWith(range.Length==1?"__GenericRange":"__TrackChunkLocked"));
                    var name = loop.Groups[1].Value;
                    int length = Size(loop);
                    int i = symbols.IndexOf(name,StringComparison.Ordinal);
                    // S_GPROC32 procedure records. Verify length against the ILC map.
                    if(i<39 || BitConverter.ToInt32(pdb,i-23)!=length || BitConverter.ToUInt16(pdb,i-3)!=1)
                        throw new InvalidDataException(name);
                    int rva = pe.PEHeaders.SectionHeaders[0].VirtualAddress+BitConverter.ToInt32(pdb,i-7);
                    var decoder = Iced.Intel.Decoder.Create(64,pe.GetSectionData(rva).GetContent(0,length).ToArray());
                    decoder.IP = (ulong)rva;
                    var body = new List<Instruction>();
                    while(decoder.IP<(ulong)(rva+length)) body.Add(decoder.Decode());
                    var back = body.First(x=>x.FlowControl==FlowControl.ConditionalBranch && x.NearBranchTarget>=(ulong)rva && x.NearBranchTarget+80<x.IP);
                    int stack = body.Count(x=>x.IP>=back.NearBranchTarget && x.IP<=back.IP && x.Mnemonic!=Mnemonic.Lea && x.MemoryBase is Register.RBP or Register.RSP);
                    file.WriteLine($"{mode},{g.Key},{range.Sum(Size)},{stack},{g.Sum(Size)},{g.Count()}");
                }
                if(seen!=expected) throw new InvalidDataException(mode);
                continue;
            }
            var trace = File.ReadAllText(Path.Combine(root,"Trace",mode,"disasm.txt"));
            var jit = Regex.Matches(trace,@"(?ms); Assembly listing for method TedToolkit\.Raii\.(\w+?)Tracker([^\r\n]*) \(Tier1\)\r?\n((?:(?!; Assembly listing).)*?); Total bytes of code (\d+)")
                .GroupBy(m=>m.Groups[1].Value).Where(g=>g.Key!="Development").OrderBy(g=>g.Key);
            int count = 0;
            foreach(var g in jit)
            {
                var bodies = g.DistinctBy(m=>m.Groups[2].Value).ToArray();
                int Size(Match m)=>int.Parse(m.Groups[4].Value);
                var range = bodies.SingleOrDefault(m=>m.Groups[2].Value.StartsWith(":OptimizedRange("));
                if(range==null || Size(range)<minBytes || Size(range)>maxBytes || bodies.Length<minBodies)
                    throw new InvalidDataException($"Retry Trace for {mode}, incomplete Tier1 output for {g.Key}");
                count++;
                var lines = range.Groups[3].Value.Split('\n');
                int stack = lines.Count(l=>!l.TrimStart().StartsWith("lea ") && (l.Contains("[rbp")||l.Contains("[rsp")));
                file.WriteLine($"{mode},{g.Key},{Size(range)},{stack},{bodies.Sum(Size)},{bodies.Length}");
            }
            if(count!=expected) throw new InvalidDataException($"Retry Trace for {mode}");
        }
    }
}
