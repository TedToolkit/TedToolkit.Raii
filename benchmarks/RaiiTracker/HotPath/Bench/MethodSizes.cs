using System.Diagnostics.Tracing;
using System.Collections.Concurrent;

// Capture method bodies directly. Concurrent tier promotion can interleave
// disassembly text, so never infer totals by filling in missing text fragments.
internal sealed class MethodSizes : EventListener
{
    private readonly ConcurrentQueue<string> rows=new();
    protected override void OnEventSourceCreated(EventSource source)
    {
        if(source.Name=="Microsoft-Windows-DotNETRuntime")
            EnableEvents(source,EventLevel.Verbose,(EventKeywords)0x10);
    }
    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        if(e.EventId!=143 || e.Payload==null || e.PayloadNames==null) return;
        object? Field(string field) => e.Payload[e.PayloadNames.IndexOf(field)];
        var type=Field("MethodNamespace")?.ToString() ?? "";
        if(!type.StartsWith("TedToolkit.Raii.") || !type.Contains("Tracker")) return;
        rows.Enqueue($"{type},{Field("MethodName")},{Field("MethodID")},{Field("MethodStartAddress")},{Field("MethodSize")},{Field("MethodFlags")}");
    }
    internal void Save(string dir)
    {
        if(rows.IsEmpty) throw new Exception("No runtime JIT method events");
        File.WriteAllLines(Path.Combine(dir,"Events.csv"),
            rows.Prepend("type,method,id,address,size,flags"));
    }
}
