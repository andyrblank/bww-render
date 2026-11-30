using BwwRender.Cli;

namespace BwwRender.Tests;

/// <summary>How the CLI finds the engraving worker and native Verovio.</summary>
public sealed class CliVerovioTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bww-render-cli-verovio-" + Guid.NewGuid().ToString("N"));

    public CliVerovioTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private static Func<string, string?> Env(params (string Name, string Value)[] values) =>
        name => values.Where(v => v.Name == name).Select(v => v.Value).FirstOrDefault();

    private static string MakeNative(string root)
    {
        var library = Path.Combine(root, VerovioLocator.Rid, VerovioLocator.LibraryFile);
        Directory.CreateDirectory(Path.GetDirectoryName(library)!);
        File.WriteAllText(library, "");
        Directory.CreateDirectory(Path.Combine(root, "data"));
        return library;
    }

    private static async Task<(int Exit, string Out, string Err)> Run(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = await CliApp.RunAsync(args, output, error);
        return (exit, output.ToString(), error.ToString());
    }

    // The worker next to the CLI

    [Fact]
    public void The_worker_is_built_next_to_the_cli_so_a_dotnet_tool_carries_it()
    {
        // Tests reference the CLI project, so what it copies next to itself lands in this folder too.
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "BwwRender.Verovio.Worker.dll")));
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "BwwRender.Verovio.Worker.runtimeconfig.json")));
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "BwwRender.Verovio.Worker.dll"), VerovioLocator.WorkerPath);
    }

    // Options

    [Fact]
    public void Render_reads_the_verovio_options()
    {
        var options = RenderCommand.Parse(["x.bww", "-o", "out", "--verovio-data", "d", "--verovio-library", "l.dll"]);

        Assert.Equal("d", options.VerovioData);
        Assert.Equal("l.dll", options.VerovioLibrary);
    }

    [Fact]
    public async Task The_python_option_is_gone()
    {
        var (exit, _, err) = await Run("render", "x.bww", "-o", "out", "--python", "python3");

        Assert.Equal(CliApp.Usage, exit);
        Assert.Contains("Unknown option '--python'", err);
    }

    [Fact]
    public async Task The_help_names_the_verovio_options_and_variables_and_no_python()
    {
        var help = (await Run("--help")).Out;

        Assert.Contains("--verovio-data", help);
        Assert.Contains("--verovio-library", help);
        Assert.Contains("BWW_VEROVIO_DATA", help);
        Assert.Contains("BWW_VEROVIO_LIBRARY", help);
        Assert.DoesNotContain("python", help, StringComparison.OrdinalIgnoreCase);
    }

    // Finding Verovio

    [Fact]
    public void Options_come_first_then_the_variables_then_the_native_folder_then_native_out_next_to_the_repo()
    {
        var repo = Path.Combine(_dir, "repo");
        Directory.CreateDirectory(Path.Combine(repo, "src", "BwwRender.Cli", "bin"));
        File.WriteAllText(Path.Combine(repo, "BwwRender.slnx"), "");
        var repoLibrary = MakeNative(Path.Combine(repo, "native", "out"));
        var nativeFolder = Path.Combine(_dir, "native-folder");
        var nativeLibrary = MakeNative(nativeFolder);
        var baseDirectory = Path.Combine(repo, "src", "BwwRender.Cli", "bin");

        // 1. nothing set: the repository's native/out
        var found = VerovioLocator.Resolve(null, null, Env(), baseDirectory, _dir);
        Assert.Equal(Path.Combine(repo, "native", "out", "data"), found.Data);
        Assert.Equal(repoLibrary, found.Library);

        // 2. BWW_VEROVIO_NATIVE beats it
        found = VerovioLocator.Resolve(null, null, Env((VerovioLocator.NativeVariable, nativeFolder)), baseDirectory, _dir);
        Assert.Equal(Path.Combine(nativeFolder, "data"), found.Data);
        Assert.Equal(nativeLibrary, found.Library);

        // 3. BWW_VEROVIO_DATA and BWW_VEROVIO_LIBRARY beat that
        var envData = Directory.CreateDirectory(Path.Combine(_dir, "env-data")).FullName;
        var envLibrary = Path.Combine(_dir, "env-lib");
        File.WriteAllText(envLibrary, "");
        found = VerovioLocator.Resolve(null, null,
            Env((VerovioLocator.NativeVariable, nativeFolder), (VerovioLocator.DataVariable, envData), (VerovioLocator.LibraryVariable, envLibrary)), baseDirectory, _dir);
        Assert.Equal(envData, found.Data);
        Assert.Equal(envLibrary, found.Library);

        // 4. the options beat the variables, and relative ones are resolved against the current directory
        found = VerovioLocator.Resolve("env-data", "env-lib",
            Env((VerovioLocator.DataVariable, "somewhere-else"), (VerovioLocator.LibraryVariable, "somewhere-else")), baseDirectory, _dir);
        Assert.Equal(envData, found.Data);
        Assert.Equal(envLibrary, found.Library);
    }

    [Fact]
    public void Without_any_of_them_the_error_names_the_build_script_the_options_and_the_variables()
    {
        var ex = Assert.Throws<VerovioNotFoundException>(() => VerovioLocator.Resolve(null, null, Env(), _dir, _dir));

        Assert.Contains("native/build-verovio.sh", ex.Message);
        Assert.Contains("--verovio-data", ex.Message);
        Assert.Contains("--verovio-library", ex.Message);
        Assert.Contains("BWW_VEROVIO_DATA", ex.Message);
        Assert.Contains("BWW_VEROVIO_LIBRARY", ex.Message);
        Assert.DoesNotContain("python", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_data_folder_or_library_that_does_not_exist_is_named_in_the_error()
    {
        var missing = Path.Combine(_dir, "no-such-data");
        var ex = Assert.Throws<VerovioNotFoundException>(() => VerovioLocator.Resolve(missing, null, Env(), _dir, _dir));
        Assert.Contains(missing, ex.Message);

        var data = Directory.CreateDirectory(Path.Combine(_dir, "data")).FullName;
        var noLibrary = Path.Combine(_dir, "no-such-library.dll");
        ex = Assert.Throws<VerovioNotFoundException>(() => VerovioLocator.Resolve(data, noLibrary, Env(), _dir, _dir));
        Assert.Contains(noLibrary, ex.Message);
    }

    [Fact]
    public async Task Render_to_svg_without_verovio_fails_with_the_instructions_but_mei_needs_none()
    {
        var input = TestPaths.Fixture("spec", "march-2-4.bww");
        var bogus = Path.Combine(_dir, "no-such-data");

        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = await RenderCommand.RunAsync(RenderCommand.Parse([input, "-o", _dir, "--format", "svg", "--verovio-data", bogus]), output, error);
        Assert.Equal(CliApp.Failure, exit);
        Assert.Contains(bogus, error.ToString());
        Assert.Contains("native/build-verovio.sh", error.ToString());

        exit = await RenderCommand.RunAsync(RenderCommand.Parse([input, "-o", _dir, "--format", "mei,timeline", "--verovio-data", bogus]), TextWriter.Null, TextWriter.Null);
        Assert.Equal(CliApp.Success, exit);
        Assert.True(File.Exists(Path.Combine(_dir, "march-2-4.mei")));
    }

    // End to end

    [NativeFact]
    public async Task Render_engraves_svg_pdf_and_mei_through_the_worker()
    {
        var (exit, text, err) = await Run("render", TestPaths.Fixture("spec", "march-2-4.bww"), "-o", _dir, "--format", "svg,pdf,mei",
            "--verovio-data", NativeTestEnvironment.Options!.ResourcePath, "--verovio-library", NativeTestEnvironment.Options.LibraryPath!);

        Assert.True(exit == CliApp.Success, err);
        Assert.Contains("march-2-4.svg", text);
        var svg = File.ReadAllText(Path.Combine(_dir, "march-2-4.svg"));
        Assert.Contains("Engraved by Verovio 6.4.1", svg);
        Assert.Contains(">DT<", svg);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(File.ReadAllBytes(Path.Combine(_dir, "march-2-4.pdf")));
        Assert.Contains("Example", string.Join(" ", pdf.GetPage(1).GetWords().Select(w => w.Text)));
        Assert.True(File.Exists(Path.Combine(_dir, "march-2-4.mei")));
    }
}
