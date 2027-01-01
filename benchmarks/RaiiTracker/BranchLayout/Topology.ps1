param([string]$Results)
$ErrorActionPreference='Stop'
if(!('CpuSets' -as [type])){
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class CpuSets
{
    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool GetSystemCpuSetInformation(byte[] data,int length,out int returned,IntPtr process,int flags);
    public static byte[] Read()
    {
        GetSystemCpuSetInformation(null,0,out int length,IntPtr.Zero,0);
        var bytes = new byte[length];
        if (length == 0 || !GetSystemCpuSetInformation(bytes,length,out length,IntPtr.Zero,0))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return bytes;
    }
}
'@
}
$bytes=[CpuSets]::Read()
$cores=for($i=0;$i -lt $bytes.Length;){
    $size=[BitConverter]::ToInt32($bytes,$i)
    if($size -lt 20){throw 'Unexpected CPU record'}
    if([BitConverter]::ToInt32($bytes,$i+4) -eq 0){
        [pscustomobject]@{group=[BitConverter]::ToUInt16($bytes,$i+12);cpu=$bytes[$i+14];core=$bytes[$i+15];llc=$bytes[$i+16];numa=$bytes[$i+17];efficiencyClass=$bytes[$i+18]}
    }
    $i+=$size
}
if($Results){
    $null=New-Item -Type Directory -Force $Results
    $cores|Export-Csv "$Results/Topology.csv" -UseQuotes AsNeeded
}
$cores
