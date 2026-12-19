using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace KubuniusXmpEditor;

public sealed class PawnIoException : Exception
{
    public int HResult32 { get; }
    public bool AccessDenied => HResult32 == unchecked((int)0x80070005);

    public PawnIoException(string message, int hr = 0) : base(message) { HResult32 = hr; }
}

/// <summary>
/// Minimal wrapper around PawnIOLib.dll (https://pawnio.eu). One instance = one loaded module.
/// Module blobs (e.g. IntelMCHBAR.bin, AMDFamily17.bin) are taken from the exe's embedded
/// resources or from a "PawnIO" folder / the folder next to the exe.
/// </summary>
public sealed class PawnIo : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int OpenFn(out IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int LoadFn(IntPtr handle, byte[] blob, UIntPtr size);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    private delegate int ExecuteFn(IntPtr handle, [MarshalAs(UnmanagedType.LPStr)] string name,
        ulong[] input, UIntPtr inSize, [Out] ulong[] output, UIntPtr outSize, out UIntPtr returned);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CloseFn(IntPtr handle);

    private static OpenFn? _open;
    private static LoadFn? _load;
    private static ExecuteFn? _execute;
    private static CloseFn? _close;

    private IntPtr _handle;

    private PawnIo(IntPtr handle) { _handle = handle; }

    public static PawnIo Open(string module)
    {
        EnsureLibrary();
        byte[] blob = FindModule(module)
            ?? throw new PawnIoException(
                $"PawnIO module \"{module}.bin\" was not found.\n\n" +
                "Download PawnIO.Modules from https://github.com/namazso/PawnIO.Modules/releases " +
                $"and put {module}.bin in a \"PawnIO\" folder next to the program " +
                "(or in the project's PawnIO folder before building – it is then built into the .exe).");

        int hr = _open!(out var h);
        if (hr < 0)
        {
            if (hr == unchecked((int)0x80070005))
                throw new PawnIoException("Access denied – the program must be run as administrator.", hr);
            throw new PawnIoException($"Cannot open the PawnIO driver (0x{hr:X8}). Is PawnIO installed and running?", hr);
        }

        hr = _load!(h, blob, (UIntPtr)blob.Length);
        if (hr < 0)
        {
            _close!(h);
            throw new PawnIoException(
                $"PawnIO refused to load {module}.bin (0x{hr:X8}).\nThe module does not support this CPU / platform, " +
                "or the file is not a signed PawnIO module.", hr);
        }
        return new PawnIo(h);
    }

    public ulong Execute(string function, params ulong[] input)
    {
        if (_handle == IntPtr.Zero) throw new ObjectDisposedException(nameof(PawnIo));
        var output = new ulong[1];
        int hr = _execute!(_handle, function, input, (UIntPtr)input.Length, output, (UIntPtr)output.Length, out _);
        if (hr < 0) throw new PawnIoException($"{function}(0x{(input.Length > 0 ? input[0] : 0):X}) failed (0x{hr:X8}).", hr);
        return output[0];
    }

    /// <summary>Calls a module function that returns <paramref name="outCount"/> cells.</summary>
    public ulong[] ExecuteMulti(string function, int outCount, params ulong[] input)
    {
        if (_handle == IntPtr.Zero) throw new ObjectDisposedException(nameof(PawnIo));
        var output = new ulong[Math.Max(1, outCount)];
        int hr = _execute!(_handle, function, input, (UIntPtr)input.Length, output, (UIntPtr)output.Length, out _);
        if (hr < 0) throw new PawnIoException($"{function} failed (0x{hr:X8}).", hr);
        return output;
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            _close!(_handle);
            _handle = IntPtr.Zero;
        }
    }

    // ---- status ------------------------------------------------------------------
    /// <summary>True when PawnIOLib.dll (installed with PawnIO) can be loaded.</summary>
    public static bool IsInstalled()
    {
        try { EnsureLibrary(); return true; }
        catch (PawnIoException) { return false; }
    }

    public static bool HasModule(string module) => FindModule(module) is not null;

    /// <summary>Forget a failed lookup so the library is searched again (e.g. after installing PawnIO).</summary>
    public static void ResetLibrary()
    {
        if (_open is not null) return;
        _load = null; _execute = null; _close = null;
    }

    // ---- loading ----------------------------------------------------------------
    private static void EnsureLibrary()
    {
        if (_open is not null) return;

        IntPtr lib = IntPtr.Zero;
        foreach (var path in LibraryCandidates())
        {
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out lib)) break;
            lib = IntPtr.Zero;
        }
        if (lib == IntPtr.Zero && !NativeLibrary.TryLoad("PawnIOLib.dll", out lib))
            throw new PawnIoException("PawnIO is not installed (PawnIOLib.dll not found).\n\nInstall it from https://pawnio.eu and try again.");

        _open = Get<OpenFn>(lib, "pawnio_open");
        _load = Get<LoadFn>(lib, "pawnio_load");
        _execute = Get<ExecuteFn>(lib, "pawnio_execute");
        _close = Get<CloseFn>(lib, "pawnio_close");
    }

    private static T Get<T>(IntPtr lib, string name) where T : Delegate
        => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(lib, name));

    private static IEnumerable<string> LibraryCandidates()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "PawnIOLib.dll");
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        yield return Path.Combine(pf, "PawnIO", "PawnIOLib.dll");

        string? installDir = null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
            installDir = key?.GetValue("InstallLocation") as string;
        }
        catch { /* ignore */ }
        if (!string.IsNullOrEmpty(installDir))
            yield return Path.Combine(installDir, "PawnIOLib.dll");
    }

    private static byte[]? FindModule(string module)
    {
        string file = module + ".bin";

        var asm = Assembly.GetExecutingAssembly();
        string? res = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(file, StringComparison.OrdinalIgnoreCase));
        if (res is not null)
        {
            using var s = asm.GetManifestResourceStream(res)!;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }

        foreach (var dir in new[] { Path.Combine(AppContext.BaseDirectory, "PawnIO"), AppContext.BaseDirectory, PawnIoSetup.ModulesDir })
        {
            string p = Path.Combine(dir, file);
            if (File.Exists(p)) return File.ReadAllBytes(p);
        }
        return null;
    }
}
