using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Iced.Intel;

// Windows x64. Inspect the bytes that were actually linked, including both replicas.
// An explicit access to a stack slot may be a local or argument, not necessarily a spill.
internal static class RegisterReport
{
    static string Sha(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    static bool Stack(Instruction op)=>op.Mnemonic!=Mnemonic.Lea && op.MemoryBase is Register.RBP or Register.RSP;
    static bool Copy(Instruction op)=>op.Mnemonic==Mnemonic.Mov && op.Op0Kind==OpKind.Register && op.Op1Kind==OpKind.Register;
    static string FieldLoads(Instruction[] code,ulong offset)
        =>string.Join('|',code.Where(x=>x.Mnemonic==Mnemonic.Mov && x.Op1Kind==OpKind.Memory &&
            x.MemoryBase==Register.RBX && x.MemoryIndex==Register.None && x.MemoryDisplacement64==offset)
            .Select(x=>x.Op0Register));
    static string Policy(string name)=>name switch {
        "Twin"=>"Before","LegacyTwin"=>"Legacy","G5Twin"=>"G5","Replica"=>"Package",_=>Regex.Replace(name,"^Copy_","")};

    // Some builds rotate the item loop, placing the guard load after the increment.
    // Count instructions that are reachable from the load and can return to it,
    // cutting off the outer chunk loop at the item-index initialization.
    static Instruction[] ItemLoop(List<Instruction> body)
    {
        var init=body.Single(x=>x.Mnemonic==Mnemonic.Xor && x.Op0Register==Register.R13D && x.Op1Register==Register.R13D);
        var load=body.Single(x=>x.Mnemonic==Mnemonic.Mov && x.Op1Kind==OpKind.Memory &&
            x.MemoryIndex==Register.R13 && x.MemoryIndexScale==8 && x.MemoryDisplacement64==0);
        var edges=new List<(ulong From,ulong To)>();
        foreach(var op in body.Where(x=>x.IP>init.IP))
        {
            if(op.FlowControl is FlowControl.UnconditionalBranch or FlowControl.ConditionalBranch)
                edges.Add((op.IP,op.NearBranchTarget));
            if(op.FlowControl is FlowControl.Next or FlowControl.ConditionalBranch or FlowControl.Call or FlowControl.IndirectCall)
                edges.Add((op.IP,op.NextIP));
        }
        HashSet<ulong> Reach(ILookup<ulong,ulong> graph)
        {
            var seen=new HashSet<ulong>();
            var pending=new Stack<ulong>();
            pending.Push(load.IP);
            while(pending.TryPop(out var node))
                if(seen.Add(node)) foreach(var next in graph[node]) pending.Push(next);
            return seen;
        }
        var loop=Reach(edges.ToLookup(e=>e.From,e=>e.To));
        loop.IntersectWith(Reach(edges.ToLookup(e=>e.To,e=>e.From)));
        if(loop.Count<40)throw new InvalidDataException("Missing item loop");
        return body.Where(op=>loop.Contains(op.IP)).ToArray();
    }

    public static void Run(string screen,string final,string dest,string winner)
    {
        var phases=winner.Length==0?new[]{"Isolated"}:new[]{"Isolated","Confirm","Shipping"};
        var files=phases.SelectMany(s=>File.ReadLines(Path.Combine(dest,s+"Memory.csv")).Skip(1))
            .Select(l=>l.Split(',')).GroupBy(a=>(gc:a[1].Split('-')[0],id:a[2])).OrderBy(g=>g.Key).ToArray();
        var hashes=new Dictionary<(string,string),string>();
        using var report=File.CreateText(Path.Combine(dest,"Registers.csv"));
        using var asm=File.CreateText(Path.Combine(dest,"Native.asm.txt"));
        report.WriteLine("gc,policy,id,rangeBytes,trackerBytes,rangeRva,rangeOps,loopOps,loopStack,loopRegMoves,loopCalls,loopBranches,saved,countDest,holderDest,handleDest,rangeSHA256,textBytes,textSHA256");
        foreach(var file in files)
        {
            var (gc,id)=file.Key;
            string policy=Policy(id);
            string dir=Path.Combine(policy=="Package"?final:screen,"single",id,"net11.0",gc,"native");
            if(file.Select(t=>t[10]).Distinct().Single()!=Sha(File.ReadAllBytes(Path.Combine(dir,"Native.exe"))))
                throw new InvalidDataException("Changed executable "+dir);
            var pdb=File.ReadAllBytes(Path.Combine(dir,"Native.pdb"));
            // S_GPROC32 offset, code size and section, cross-checked against the map.
            int i=Encoding.Latin1.GetString(pdb).IndexOf("Native_TedToolkit_Raii_PackageTracker__GenericRange",StringComparison.Ordinal);
            int size=int.Parse(file.First()[7]);
            if(i<39 || BitConverter.ToInt32(pdb,i-23)!=size || BitConverter.ToUInt16(pdb,i-3)!=1)
                throw new InvalidDataException("PDB mismatch "+dir);
            using var stream=File.OpenRead(Path.Combine(dir,"Native.exe"));
            using var pe=new PEReader(stream);
            int rva=pe.PEHeaders.SectionHeaders[0].VirtualAddress+BitConverter.ToInt32(pdb,i-7);
            byte[] bytes=pe.GetSectionData(rva).GetContent(0,size).ToArray();
            byte[] text=pe.GetSectionData(".text").GetContent().ToArray();
            var decoder=Iced.Intel.Decoder.Create(64,bytes);
            decoder.IP=(ulong)rva;
            var body=new List<Instruction>();
            while(decoder.IP<(ulong)(rva+size))body.Add(decoder.Decode());
            if(body.Any(x=>x.IsInvalid))throw new InvalidDataException(dir);
            var back=body.First(x=>x.FlowControl==FlowControl.ConditionalBranch &&
                x.NearBranchTarget>=(ulong)rva && x.NearBranchTarget+80<x.IP);
            var loop=body.Where(x=>x.IP>=back.NearBranchTarget && x.IP<=back.IP).ToArray();
            if(Environment.GetEnvironmentVariable("RAII_REUSE")=="1")loop=ItemLoop(body);
            var frame=string.Join('|',body.TakeWhile(x=>x.Mnemonic==Mnemonic.Push).Select(x=>x.Op0Register));
            var targets=string.Join('|',loop.Where(x=>x.MemoryIndexScale==8 && x.MemoryIndex!=Register.None &&
                x.MemoryDisplacement64==16 && x.Op0Kind==OpKind.Register).Select(x=>x.Op0Register));
            // Guard the field labels against changes to the x64 owner register or layout.
            bool owner=body.Take(20).Any(x=>Copy(x) && x.Op0Register==Register.RBX && x.Op1Register==Register.RCX);
            string count=owner?FieldLoads(loop,24):"";
            string holder=owner?FieldLoads(loop,16):"";
            string hash=Sha(bytes);
            if(hashes.TryGetValue((gc,policy),out string? prev) && prev!=hash)
                throw new InvalidDataException("Replicas differ "+dir);
            hashes[(gc,policy)]=hash;
            int calls=loop.Count(x=>x.FlowControl is FlowControl.Call or FlowControl.IndirectCall);
            int jumps=loop.Count(x=>x.FlowControl is FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch);
            report.WriteLine($"{gc},{policy},{id},{size},{file.First()[8]},{rva},{body.Count},{loop.Length},{loop.Count(Stack)},"+
                $"{loop.Count(Copy)},{calls},{jumps},{frame},{count},{holder},{targets},{hash},{text.Length},{Sha(text)}");
            if(id==policy)
            {
                asm.WriteLine($"; {gc} {policy} RVA {rva:X} length {size} inner {loop[0].IP-(ulong)rva:X}..{loop[^1].IP-(ulong)rva:X}");
                foreach(var op in body)asm.WriteLine($"+{op.IP-(ulong)rva:X3}  {op}");
            }
        }
        foreach(string gc in new[]{"server","workstation"})
            if(winner.Length!=0 && hashes[(gc,winner)]!=hashes[(gc,"Package")])
                throw new InvalidDataException("Unexpected production code "+gc);
    }
}
