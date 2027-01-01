using TedToolkit.Raii;

internal static partial class Program
{
    private static void FillChanges(string shape, IRaiiGuard[] items)
    {
        int n = items.Length;
        for(int i=0; i<n; i++)
        {
            bool custom = shape switch
            {
                "First" => i==0,
                "FirstTwo" => i<2,
                "Last" => i==n-1,
                "Recover" or "Recover4096" => i<n/2,
                "Burst" => i>=n/2,
                "Every8" => i%8==1,
                _ => false
            };
            items[i] = custom || shape=="State"
                ? RaiiGuard.Defer(i,static _=>{})
                : shape is "Async" or "Async8192" || (shape=="Alternate" && i%2!=0)
                    ? AsyncRaiiGuard.Defer(static()=>default)
                    : RaiiGuard.Defer(static()=>{});
        }
    }
}
