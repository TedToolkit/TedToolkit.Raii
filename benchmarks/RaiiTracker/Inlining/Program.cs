using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TedToolkit.Raii;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 4) throw new ArgumentException("stage mode profile output");
var (stage, mode, profile, dir) = (args[0],args[1],args[2],args[3]);
bool native = !RuntimeFeature.IsDynamicCodeSupported;
if (native != (profile == "native") || GCSettings.IsServerGC != (mode == "server")) throw new Exception("Bad execution mode");
var cfg = GC.GetConfigurationVariables();
var heaps = cfg.TryGetValue("HeapCount", out var count) ? Convert.ToInt32(count) : 0;
if (!native && heaps != (mode == "server" ? 4 : 1)) throw new Exception("Unexpected heap count");
if (!native && (Environment.GetEnvironmentVariable("DOTNET_TieredPGO") != (profile == "on" ? "1" : "0") ||
    Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != (profile == "flat" ? "0" : "1"))) throw new Exception("Wrong JIT flags");
var info = $"{Environment.Version} {RuntimeInformation.ProcessArchitecture} {mode} heaps={heaps} {profile} native={native}";
Console.WriteLine(info);
File.WriteAllText(Path.Combine(dir,stage+".env"),info);
switch(stage)
{
    case "Shift": Shift.Run(dir,Environment.GetEnvironmentVariable("RAII_TRAIN")!,Environment.GetEnvironmentVariable("RAII_REVERSE")=="1"); break;
    case "Pairs": Study.Run(dir,Environment.GetEnvironmentVariable("RAII_TRAIN") ?? "blend"); break;
    case "Check": Checks.Run(); Boundaries.Run(); MatrixChecks.Run(); break;
    case "Resident": Diagnostics.Measure(dir); break;


    case "Code": Diagnostics.Exercise(); break;
    default: throw new ArgumentException(stage);
}
