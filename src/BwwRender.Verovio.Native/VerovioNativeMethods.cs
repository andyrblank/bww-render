using System.Runtime.InteropServices;

namespace BwwRender.Verovio.Native;

/// <summary>
/// The part of Verovio's C wrapper (<c>tools/c_wrapper.h</c>, Verovio 6.4.1) that engraving needs. The library is
/// loaded by the name <see cref="LibraryName"/>; <see cref="NativeVerovioEngraver"/> can point it at an exact file.
/// Strings returned by Verovio belong to the toolkit and are copied before the next call.
/// </summary>
internal static partial class VerovioNativeMethods
{
    public const string LibraryName = "verovio";

    [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint vrvToolkit_constructorResourcePath(string resourcePath);

    [LibraryImport(LibraryName)]
    public static partial void vrvToolkit_destructor(nint toolkit);

    [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool vrvToolkit_setOptions(nint toolkit, string options);

    [LibraryImport(LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool vrvToolkit_loadData(nint toolkit, string data);

    [LibraryImport(LibraryName)]
    public static partial int vrvToolkit_getPageCount(nint toolkit);

    [LibraryImport(LibraryName)]
    public static partial nint vrvToolkit_renderToSVG(nint toolkit, int pageNumber, [MarshalAs(UnmanagedType.U1)] bool xmlDeclaration);

    [LibraryImport(LibraryName)]
    public static partial nint vrvToolkit_getLog(nint toolkit);

    [LibraryImport(LibraryName)]
    public static partial nint vrvToolkit_getVersion(nint toolkit);

    [LibraryImport(LibraryName)]
    public static partial void enableLogToBuffer([MarshalAs(UnmanagedType.U1)] bool value);

    public static string Text(nint utf8) => utf8 == 0 ? "" : Marshal.PtrToStringUTF8(utf8) ?? "";
}
