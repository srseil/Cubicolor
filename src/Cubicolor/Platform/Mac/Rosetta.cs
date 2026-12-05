using System;
using System.Runtime.InteropServices;

namespace Cubicolor.Platform.Mac;

// Steam on an Apple silicon Mac starts the game's universal executable as Intel code, under Rosetta, whatever the app
// declares. Before anything else the game then executes itself again as Apple silicon code: in place (exec), so it
// keeps its process, which Steam watches, and its environment, which carries Steam's overlay (a universal library).
internal static unsafe partial class Rosetta
{
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";
    private const short PosixSpawnSetExec = 0x40;
    private const int CpuTypeArm64 = 0x0100000C;

    // Returns only when the process runs natively already, or couldn't be made to: then with why not, for the log.
    public static string? LeaveIfTranslated(string[] args)
    {
        if (!OperatingSystem.IsMacOS() || !Translated()) return null;
        string? path = Environment.ProcessPath;
        if (path == null) return "Running under Rosetta; the executable's path is unknown, so it stays";

        var argv = new IntPtr[args.Length + 2];
        argv[0] = Marshal.StringToCoTaskMemUTF8(path);
        for (int i = 0; i < args.Length; i++) argv[i + 1] = Marshal.StringToCoTaskMemUTF8(args[i]);
        IntPtr attributes = IntPtr.Zero;
        try
        {
            posix_spawnattr_init(&attributes);
            posix_spawnattr_setflags(&attributes, PosixSpawnSetExec);
            int cpu = CpuTypeArm64;
            nuint set = 0;
            posix_spawnattr_setbinpref_np(&attributes, 1, &cpu, &set);
            int pid;
            fixed (IntPtr* arguments = argv)
            {
                int error = posix_spawn(&pid, argv[0], IntPtr.Zero, &attributes, arguments, *_NSGetEnviron());
                return $"Running under Rosetta; executing as Apple silicon code failed (error {error}), so it stays";
            }
        }
        finally
        {
            if (attributes != IntPtr.Zero) posix_spawnattr_destroy(&attributes);
            foreach (IntPtr argument in argv) Marshal.FreeCoTaskMem(argument);
        }
    }

    private static bool Translated()
    {
        int translated = 0;
        nuint size = sizeof(int);
        return sysctlbyname("sysctl.proc_translated", &translated, &size, null, 0) == 0 && translated == 1;
    }

    [LibraryImport(LibSystem, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int sysctlbyname(string name, void* value, nuint* size, void* newValue, nuint newSize);

    [LibraryImport(LibSystem)] private static partial int posix_spawnattr_init(IntPtr* attributes);
    [LibraryImport(LibSystem)] private static partial int posix_spawnattr_destroy(IntPtr* attributes);
    [LibraryImport(LibSystem)] private static partial int posix_spawnattr_setflags(IntPtr* attributes, short flags);
    [LibraryImport(LibSystem)] private static partial int posix_spawnattr_setbinpref_np(IntPtr* attributes, nuint count, int* cpuTypes, nuint* set);
    [LibraryImport(LibSystem)] private static partial int posix_spawn(int* pid, IntPtr path, IntPtr fileActions, IntPtr* attributes, IntPtr* argv, IntPtr envp);
    [LibraryImport(LibSystem)] private static partial IntPtr* _NSGetEnviron();
}
