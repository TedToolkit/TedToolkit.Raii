using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.CompilerServices;
using TedToolkit.Raii;
using static System.Diagnostics.Stopwatch;

internal record Subject(string Id, Func<AsyncRaiiGuard> Create, Action<AsyncRaiiGuard,RaiiGuard[],int,int> Add);
internal static partial class Program
{
    static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string dir = args[0], gc = args[1], mode = args[2];
        if (GCSettings.IsServerGC != (gc == "server") || RuntimeFeature.IsDynamicCodeSupported != (mode != "native") ||
            (mode != "native" && Environment.GetEnvironmentVariable("DOTNET_TieredPGO") != (mode == "on" ? "1" : "0")))
            throw new Exception("Wrong runtime configuration");
        Console.WriteLine($"{Environment.Version} {gc} {mode}");
        var subjects = Calls.All.Where(s => args.Length == 4 || args[4].Split(',').Contains(s.Id)).ToArray();
#if BRANCH_ROTATE
        if (args.Length > 4)
            subjects = args[4].Split(',').Select(id => subjects.Single(s => s.Id == id)).ToArray();
#endif
        if (subjects.Length == 0) throw new ArgumentException("No subjects");
        foreach (var step in args[3].Split(','))
        {
            Console.WriteLine($"{DateTime.Now:HH:mm:ss} {step}");
            switch (step)
            {
#if BRANCH_LAYOUT
                case "pulse": Pulse(dir,subjects,12,false); break;
                case "periods": Pulse(dir,subjects,24,true); break;
#endif
#if SPILL
                case "sift": MeasureSpill(dir,subjects,8); break;
                case "study": MeasureSpill(dir,subjects,16); break;
                case "ship": MeasureSpill(dir,subjects,24); break;
                case "lanes": LaneSweep(dir,subjects); break;
#endif
#if HOT_RANGE
                case "hot": Hot(dir,subjects,12); break;
                case "matched": Hot(dir,subjects,24); break;
#endif
#if FIRST_ITEM
                case "split": Split(dir, subjects, 12); break;
                case "sizes": Split(dir, subjects, 32); break;
                case "solo": Solo(dir, subjects.Single()); break;
#endif
#if HINT_LAYOUT
                case "matrix": Matrix(dir, subjects, 12); break;
                case "final": Matrix(dir, subjects, 32); break;
                case "trace": Train(subjects); Train(subjects); break;
#endif
                case "check": Check(); break;
                case "writers": Writers.Run(dir); break;
#if !FIRST_ITEM
                case "warm": Warm(dir); break;
#endif
                case "memory": Memory(dir,subjects.Single()); break;
                case "cycle": Cycle(dir, subjects, 12); break;
                case "grid": Grid(dir, subjects, 12); break;
                case "stress": Stress(dir, subjects, 3, 131072); break;
                case "confirm": Cycle(dir, subjects, 32); break;
                case "repeat": Grid(dir, subjects, 48); break;
                case "soak": Stress(dir, subjects, 7, 1048576); break;
                default: throw new ArgumentException(step);
            }
        }
    }
}
