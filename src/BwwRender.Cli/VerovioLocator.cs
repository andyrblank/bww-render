using System.Runtime.InteropServices;

namespace BwwRender.Cli;

/// <summary>Where native Verovio is: its <c>data</c> folder and, when known, the library file.</summary>
/// <param name="Data">Verovio's <c>data</c> folder.</param>
/// <param name="Library">The Verovio shared library file, or null for the operating system's usual search for <c>verovio</c>.</param>
public sealed record VerovioLocation(string Data, string? Library);

/// <summary>Native Verovio (or the engraving worker) could not be found. The message says how to fix that.</summary>
public sealed class VerovioNotFoundException(string message) : Exception(message);

/// <summary>
/// Finds what <c>render</c> needs to engrave: the worker (<c>BwwRender.Verovio.Worker.dll</c>, copied next to the CLI)
/// and native Verovio. Verovio comes from, in order: <c>--verovio-data</c> and <c>--verovio-library</c>; the variables
/// <c>BWW_VEROVIO_DATA</c> and <c>BWW_VEROVIO_LIBRARY</c>; a folder laid out like <c>native/out</c> named by
/// <c>BWW_VEROVIO_NATIVE</c>; and <c>native/out</c> in the repository the CLI was built from (found by walking up from
/// the CLI's folder to <c>BwwRender.slnx</c>). <c>native/build-verovio.sh</c> makes <c>native/out</c>.
/// </summary>
public static class VerovioLocator
{
    public const string DataVariable = "BWW_VEROVIO_DATA";
    public const string LibraryVariable = "BWW_VEROVIO_LIBRARY";
    public const string NativeVariable = "BWW_VEROVIO_NATIVE";
    public const string WorkerFile = "BwwRender.Verovio.Worker.dll";

    /// <summary>The worker, next to the CLI's own assembly (after a build and after <c>dotnet tool install</c>).</summary>
    public static string WorkerPath => Path.Combine(AppContext.BaseDirectory, WorkerFile);

    /// <summary>The folder name <c>native/build-verovio.sh</c> gives this platform under <c>native/out</c>: <c>win-x64</c>, <c>linux-x64</c>, <c>osx-arm64</c>.</summary>
    public static string Rid =>
        (OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux") + "-" +
        (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64");

    public static string LibraryFile =>
        OperatingSystem.IsWindows() ? "verovio.dll" : OperatingSystem.IsMacOS() ? "libverovio.dylib" : "libverovio.so";

    public static VerovioLocation Resolve(string? dataOption, string? libraryOption, Func<string, string?> environment, string baseDirectory, string currentDirectory)
    {
        var data = Explicit(dataOption) ?? Explicit(environment(DataVariable));
        var library = Explicit(libraryOption) ?? Explicit(environment(LibraryVariable));
        if (data is not null && !Directory.Exists(Path.GetFullPath(data, currentDirectory)))
            throw new VerovioNotFoundException($"Verovio's data folder '{Path.GetFullPath(data, currentDirectory)}' does not exist. {Instructions}");
        if (library is not null && !File.Exists(Path.GetFullPath(library, currentDirectory)))
            throw new VerovioNotFoundException($"The Verovio library '{Path.GetFullPath(library, currentDirectory)}' does not exist. {Instructions}");
        if (data is not null)
        {
            return new VerovioLocation(Path.GetFullPath(data, currentDirectory),
                library is null ? FromNative(NativeRoots(environment, baseDirectory, currentDirectory))?.Library : Path.GetFullPath(library, currentDirectory));
        }

        var native = FromNative(NativeRoots(environment, baseDirectory, currentDirectory));
        if (native is null) throw new VerovioNotFoundException($"Verovio was not found. {Instructions}");
        return library is null ? native : native with { Library = Path.GetFullPath(library, currentDirectory) };
    }

    public static string Instructions =>
        "Build it with native/build-verovio.sh (it makes native/out in the bww-render repository), or pass --verovio-data <folder> " +
        $"and --verovio-library <file>, or set {DataVariable} and {LibraryVariable} (or {NativeVariable} to a native/out folder). " +
        "'mei' and 'timeline' need no Verovio.";

    private static string? Explicit(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static IEnumerable<string> NativeRoots(Func<string, string?> environment, string baseDirectory, string currentDirectory)
    {
        if (Explicit(environment(NativeVariable)) is { } folder) yield return Path.GetFullPath(folder, currentDirectory);
        for (var dir = new DirectoryInfo(baseDirectory); dir is not null; dir = dir.Parent)
        {
            if (!File.Exists(Path.Combine(dir.FullName, "BwwRender.slnx"))) continue;
            yield return Path.Combine(dir.FullName, "native", "out");
            yield break;
        }
    }

    /// <summary>The first folder laid out like <c>native/out</c> (<c>data/</c> and <c>&lt;rid&gt;/&lt;library&gt;</c>).</summary>
    private static VerovioLocation? FromNative(IEnumerable<string> roots)
    {
        foreach (var root in roots)
        {
            var library = Path.Combine(root, Rid, LibraryFile);
            var data = Path.Combine(root, "data");
            if (File.Exists(library) && Directory.Exists(data)) return new VerovioLocation(data, library);
        }

        return null;
    }
}
