using System;
using System.IO;
using System.Runtime.InteropServices;

// Windows SDK dbgeng.h IDebugClient / IDebugControl base interfaces. Drive only
// the diagnostic child we launch, never attach to a running process. All symbol
// resolution uses the local Native AOT PDB. Keep breakpoints out of timing runs.
public sealed unsafe class SoloDebugger : IDisposable
{
    [DllImport("dbgeng.dll")] private static extern int DebugCreate(ref Guid id, out nint p);
    private nint client, control;
    private nint* c;
    private nint* a;
    private bool opened;
    private static void Check(int hr) { if(hr<0)Marshal.ThrowExceptionForHR(hr); }
    public SoloDebugger()
    {
        var id=Guid.Parse("27fe5639-8407-4f47-8364-ee118fb08ac8");
        var ctl=Guid.Parse("5182e668-105e-416e-ad92-24ef800424ba");
        Check(DebugCreate(ref id,out client));
        Check(Marshal.QueryInterface(client,in ctl,out control));
        c=*(nint**)client;
        a=*(nint**)control;
        Check(((delegate* unmanaged<nint,uint,int>)a[54])(control,0x20)); // initial break
    }
    private void Wait()
    {
        if(((delegate* unmanaged<nint,uint,uint,int>)a[93])(control,0,60000)!=0)
            throw new TimeoutException("Missing diagnostic marker");
    }
    public void Launch(string command)
    {
        nint s=Marshal.StringToCoTaskMemAnsi(command);
        try { Check(((delegate* unmanaged<nint,ulong,nint,uint,int>)c[13])(client,0,s,2)); }
        finally { Marshal.FreeCoTaskMem(s); }
        Wait();
    }
    public void Open(string name)
    {
        nint s=Marshal.StringToCoTaskMemAnsi(name);
        try { Check(((delegate* unmanaged<nint,nint,uint,int>)a[8])(control,s,0));opened=true; }
        finally { Marshal.FreeCoTaskMem(s); }
    }
    public void Close()
    {
        if(opened) Check(((delegate* unmanaged<nint,int>)a[9])(control));
        opened=false;
    }
    public void Command(string text)
    {
        nint s=Marshal.StringToCoTaskMemAnsi(text);
        try { Check(((delegate* unmanaged<nint,uint,nint,uint,int>)a[66])(control,0,s,0)); }
        finally { Marshal.FreeCoTaskMem(s); }
    }
    public bool Next()
    {
        Check(((delegate* unmanaged<nint,uint,int>)a[50])(control,1));
        int hr=((delegate* unmanaged<nint,uint,uint,int>)a[93])(control,0,60000);
        // WaitForEvent returns E_UNEXPECTED after the last debuggee has exited.
        if(hr==unchecked((int)0x8000FFFF))return false;
        if(hr!=0)throw new TimeoutException($"WaitForEvent {hr:X8}");
        uint state=0;
        Check(((delegate* unmanaged<nint,uint*,int>)a[49])(control,&state));
        return state!=7; // DEBUG_STATUS_NO_DEBUGGEE
    }
    public void Dispose()
    {
        Close();
        if(client!=0)((delegate* unmanaged<nint,uint,int>)c[26])(client,1);
        if(control!=0)Marshal.Release(control);
        if(client!=0)Marshal.Release(client);
        control=client=0;
    }
}
