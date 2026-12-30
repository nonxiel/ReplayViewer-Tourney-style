using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace OsuReplayTourney;

internal static class LazerBootstrap
{
    public static string LazerDir { get; private set; } = string.Empty;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string lpPathName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);

    [ModuleInitializer]
    internal static void Init()
    {
        string candidate = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "osulazer",
            "current");

        if (!Directory.Exists(candidate))
        {
            // Fallback: check env override OSU_LAZER_DIR
            string? env = Environment.GetEnvironmentVariable("OSU_LAZER_DIR");
            if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env))
                candidate = env;
        }

        LazerDir = candidate;

        if (!Directory.Exists(LazerDir))
            return;

        // Ensure native DLLs (SDL3, bass, bass_fx, realm-wrappers, e_sqlite3, Veldrid) resolve cleanly from osulazer/current
        if (OperatingSystem.IsWindows())
        {
            SetDllDirectory(LazerDir);
            string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            Environment.SetEnvironmentVariable("PATH", LazerDir + Path.PathSeparator + path);
        }

        AssemblyLoadContext.Default.Resolving += (ctx, asmName) =>
        {
            if (string.IsNullOrEmpty(asmName.Name))
                return null;

            string dllPath = Path.Combine(LazerDir, asmName.Name + ".dll");
            return File.Exists(dllPath) ? ctx.LoadFromAssemblyPath(dllPath) : null;
        };

        AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, libName) =>
        {
            string file = libName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? libName : libName + ".dll";
            string full = Path.Combine(LazerDir, file);
            if (File.Exists(full) && NativeLibrary.TryLoad(full, out IntPtr handle))
                return handle;
            return IntPtr.Zero;
        };
    }

    public static void ShowError(string msg)
    {
        if (OperatingSystem.IsWindows())
            MessageBox(IntPtr.Zero, msg, "ReplayViewer (tourney style)", 0x10);
        else
            Console.Error.WriteLine(msg);
    }
}

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (!Directory.Exists(LazerBootstrap.LazerDir) || !File.Exists(Path.Combine(LazerBootstrap.LazerDir, "osu.Game.dll")))
        {
            LazerBootstrap.ShowError(
                $"Could not find osu!(lazer) installation at:\n{LazerBootstrap.LazerDir}\n\n" +
                "Please install osu!(lazer) or set OSU_LAZER_DIR to your osulazer\\current directory.");
            return;
        }

        try
        {
            bool selfTest = args.Any(a => a.Equals("--self-test", StringComparison.OrdinalIgnoreCase));
            bool captureReadme = args.Any(a => a.Equals("--capture-readme", StringComparison.OrdinalIgnoreCase));
            RunGame(selfTest, captureReadme);
        }
        catch (Exception ex)
        {
            string logPath = Path.Combine(AppContext.BaseDirectory, "crash.log");
            try { File.WriteAllText(logPath, ex.ToString()); } catch { }
            LazerBootstrap.ShowError($"Startup error:\n{ex.Message}\n\nFull details saved to:\n{logPath}");
        }
    }

    // Separate method so osu.Framework / osu.Game types are JIT-loaded AFTER LazerBootstrap.Init() runs
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunGame(bool selfTest, bool captureReadme)
    {
        using var host = osu.Framework.Host.GetSuitableDesktopHost("osu-replay-tourney");
        using var game = new ReplayTourneyGame(selfTest, captureReadme);
        host.Run(game);
    }
}
