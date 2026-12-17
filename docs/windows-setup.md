# Install csf on Windows

csf ships as one prebuilt `csf.exe` per release: self-contained, so it runs
without a .NET install, an SDK or the MSVC toolchain. Installing is a download;
only working on csf itself needs the build tools listed under
[Build from source](#build-from-source).

## Install

From a clone of the csf repository, or with
[`scripts/install.ps1`](../scripts/install.ps1) saved on its own:

```powershell
.\scripts\install.ps1
```

If PowerShell blocks the script:
`powershell -ExecutionPolicy Bypass -File scripts\install.ps1`.

The script downloads `csf-win-x64.exe` and `SHA256SUMS` from the latest
[release](https://github.com/AzaleaHarper/csharp-formatter/releases), verifies
the checksum, installs the binary as `%LOCALAPPDATA%\csf\bin\csf.exe` and runs
`csf --version`. It warns when that directory is not on your `Path` and prints
the command that adds it (new shells only).

Options, all optional:

| Option                 | Meaning                                                                  |
| ---------------------- | ------------------------------------------------------------------------ |
| `-Version v1.2.3`      | that tag instead of the latest non-prerelease release                    |
| `-DryRun`              | print the URLs it would use and download nothing                         |
| `CSF_RELEASE_URL`      | environment: a base URL to download the assets from instead (a mirror)   |
| `CSF_INSTALL_DIR`      | environment: where `csf.exe` goes (default `%LOCALAPPDATA%\csf\bin`)     |
| `CSF_RELEASE_TOKEN`    | environment: an access token for a host that needs one; sent as a header, never printed |

## Update

Run the install script again. It is safe at any time: the daemon's
build-identity version guard restarts a stale warm server on the next csf
invocation, so an updated binary never talks to an old daemon.

## Install the pre-commit hook in your repository

Same hook file as Linux: Git for Windows runs hooks under its bundled bash, and
the hook resolves `csf` via `Path`:

```powershell
Copy-Item <path-to-csharp-formatter>\scripts\csf-pre-commit.sh <your-repo>\.git\hooks\pre-commit
```

(The destination file is named `pre-commit`, no extension.) Re-copy after any
edit to `scripts/csf-pre-commit.sh`: the csf repository's copy is the source of
truth.

## Build from source

Only for working on csf itself. Prerequisites:

- **.NET SDK 11**: `winget install Microsoft.DotNet.SDK.11` or
  <https://dotnet.microsoft.com/download>. `global.json` pins 11.0.100 and rolls
  forward within 11.0; with an older SDK alone, `dotnet` fails inside the repo.
- **Visual Studio Build Tools** with the **"Desktop development with C++"**
  workload: NativeAOT hard-requires the MSVC linker on Windows.
  <https://visualstudio.microsoft.com/downloads/> → Tools for Visual Studio →
  Build Tools for Visual Studio.
- **Git for Windows**: <https://git-scm.com/download/win>.

Clone and install:

```powershell
git clone https://github.com/AzaleaHarper/csharp-formatter.git
cd csharp-formatter
.\scripts\install-local.ps1
```

The script checks the SDK and the MSVC toolchain up front and says exactly what
is missing before it starts a publish. It AOT-publishes `src/Csf.Cli` for
`win-x64`, installs it to `%LOCALAPPDATA%\csf\bin\csf.exe`, appends that
directory to your **user** `Path` if absent (open a new shell to pick it up),
and smoke-runs `csf --version`. To update a from-source install: `git pull`,
then run the script again.
