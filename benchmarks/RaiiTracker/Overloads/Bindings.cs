using System.Reflection;
using System.Reflection.Emit;
using TedToolkit.Raii;

// Inspect emitted call tokens instead of adding route counters or branches to the measured code.
internal static class Bindings
{
    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields()
        .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => c.Value);

    internal static void Verify(string folder)
    {
        using var file = File.CreateText(Path.Combine(folder,"Bindings.csv"));
        file.WriteLine("caller,target,route,conversions,ilBytes,newarr");
        int total = 0;
        foreach (var m in typeof(Direct).GetMethods(BindingFlags.Static|BindingFlags.NonPublic).Where(m=>m.Name.Contains('_')))
        {
            var bytes = m.GetMethodBody()!.GetILAsByteArray()!;
            using var reader = new BinaryReader(new MemoryStream(bytes));
            List<MethodBase> calls = [];
            int arrays = 0;
            while (reader.BaseStream.Position < bytes.Length)
            {
                short code = reader.ReadByte();
                if (code == 254) code = unchecked((short)(0xfe00 | reader.ReadByte()));
                var op = Codes[code];
                if (op == OpCodes.Newarr) arrays++;
                if (op.OperandType == OperandType.InlineMethod)
                {
                    calls.Add(m.Module.ResolveMethod(reader.ReadInt32())!);
                    continue;
                }
                int skip = op.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineI or OperandType.ShortInlineVar or OperandType.ShortInlineBrTarget => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => 4 * reader.ReadInt32(),
                    _ => 4
                };
                reader.BaseStream.Position += skip;
            }
            var (shape, policy) = (m.Name.Split('_')[0],m.Name.Split('_')[1]);
            int n = int.Parse(new string(shape.Where(char.IsDigit).ToArray()));
            var methods = calls.Where(c=>c.Name.StartsWith("Track") || c.Name.StartsWith("TryTrack")).ToArray();
            var method = methods.First();
            bool entry = method.GetParameters().Any(p=>p.ParameterType == typeof(ReadOnlySpan<RaiiGuardEntry>));
            string route = entry ? "C" : method.Name == "Track" ? "Single" : "B";
            string expected = policy == "Single" ? "Single" :
                policy == "B" || shape.StartsWith("Array") || shape.StartsWith("Span") || shape.StartsWith("Interface")
                    || (shape.StartsWith("Collection") && policy=="D3") ? "B" : "C";
            int conversions = calls.Count(c=>c.DeclaringType==typeof(RaiiGuardEntry) && c.Name=="op_Implicit");
            if (route!=expected || conversions!=(entry?n:0) || methods.Length!=(route=="Single"?n:1) || arrays!=0)
                throw new Exception($"Unexpected IL {m.Name} {route} conversions={conversions} newarr={arrays}");
            file.WriteLine($"{m.Name},{method.DeclaringType!.Name}.{method.Name},{route},{conversions},{bytes.Length},{arrays}");
            total++;
        }
        if (total!=133) throw new Exception($"Expected 133 callers, got {total}");
        Console.WriteLine($"IL verified {total} calls, no newarr");
    }
}
