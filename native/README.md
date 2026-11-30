# Native Verovio for BwwRender.Verovio

`NativeWorkerEngraver` engraves by running `BwwRender.Verovio.Worker`, a small program that calls Verovio's C API
(`tools/c_wrapper.h`, through `BwwRender.Verovio.Native`) and exits. It needs two things from the **same Verovio
release** (6.4.1, the version `EngraverVersion.Verovio` names):

| What | Where it goes | Option |
|---|---|---|
| The shared library: `verovio.dll` (Windows), `libverovio.so` (Linux), `libverovio.dylib` (macOS) | Anywhere | `NativeWorkerOptions.VerovioLibrary` (empty: the usual search for `verovio`); CLI: `--verovio-library` or `BWW_VEROVIO_LIBRARY` |
| Verovio's `data` folder (fonts and text metrics, 6.4 MB) | Anywhere | `NativeWorkerOptions.VerovioData` (required); CLI: `--verovio-data` or `BWW_VEROVIO_DATA` |

## Building it

```
native/build-verovio.sh                       # fetches the release tarball from GitHub and checks its SHA-256
native/build-verovio.sh --source <tarball>    # or builds from a tarball you already have
```

The output lands in `native/out/` (ignored by git): `<rid>/<library>`, `data/`, and Verovio's licence texts. It needs
CMake, a C++17 compiler and Ninja or Make. On Linux it takes a few minutes; on Windows run it from a shell with the MSVC
tools (after `vcvars64.bat`). The flags are `BUILD_AS_LIBRARY=ON`, `NO_HUMDRUM_SUPPORT=ON` and, so MSVC exports the
C functions, `CMAKE_WINDOWS_EXPORT_ALL_SYMBOLS=ON` (`docs/spike.md` has the measurements).

The tests (`NativeEngraverTests`, `NativeWorkerTests`, `CliVerovioTests`, ...) look for the library in
`native/out/<rid>/` (or in the folder `BWW_VEROVIO_NATIVE` names, which holds `<rid>/` and `data/`) and skip with a
reason when it is missing. The command-line tool looks in the same places when it runs from a clone.

## Why the worker is a process of its own

Calling Verovio inside your own process is the fastest way, but it has two costs. A crash inside Verovio (it is C++
and reads whatever MEI it is given) ends the whole application, and a call that never finishes cannot be stopped part
way. Verovio's log is also process-wide, so only one engraving can run at a time in a process. The worker takes those
risks into a process that lives for one call: a crash is reported as a transient `EngravingException`, a call past
`TimeoutSeconds` is killed, and several calls run side by side (`MaxConcurrentEngravings`). That is why
`NativeVerovioEngraver` is internal: it is the worker's own engine, and nothing else should run it.

| | `NativeWorkerEngraver` | `NativeVerovioEngraver` (inside the worker) |
|---|---|---|
| Runs Verovio | in a worker process per call (`BwwRender.Verovio.Worker`) | inside the calling process |
| Needs | the worker, the library and `data/` | the library and `data/` |
| A Verovio crash | ends the worker; an error | **ends the application** |
| A call that never finishes | killed at `TimeoutSeconds` | **cannot be stopped** |
| Four layouts of a 2/4 march / Scotland the Brave | 44 / 102 ms (Native AOT worker) | 23 / 73 ms |

Measured on Windows 11 (8 cores) on 2026-11-26, median of ten after a warm-up. Both give the same SVG; only Verovio's
random element ids differ from run to run (`NativeWorkerTests` compares them for every fixture in every layout).

For a server, publish the worker with Native AOT (`dotnet publish src/BwwRender.Verovio.Worker -c Release -r <rid>
-p:PublishAot=true`; on Linux this needs `clang` and `zlib1g-dev`, on Windows the MSVC tools). Without AOT it still
works (`NativeWorkerOptions.Worker` can be the `.dll`, run with `dotnet`, which is what the command-line tool does), but
.NET's start-up adds about 60 ms a call.

## Licence

Verovio is LGPL-3.0. BwwRender.Verovio.Native (inside the worker) loads it at run time as a separate shared library,
which anyone can replace with their own build of the same API. When you ship it, ship the library as its own file
together with `VEROVIO-COPYING.txt`, `VEROVIO-COPYING.LESSER.txt` and a pointer to the source (the tarball URL in
`build-verovio.sh`).
