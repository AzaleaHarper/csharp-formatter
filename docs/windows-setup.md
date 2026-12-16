# Windows laptop setup — install csf from source

The laptop builds csf from source (NativeAOT cannot cross-compile Linux→Windows,
and there is no release hosting yet — that is Phase B). Update flow is
`git pull` + re-run the install script.

## Prerequisites

- **.NET SDK 11** — `winget install Microsoft.DotNet.SDK.11` or
  <https://dotnet.microsoft.com/download>. `global.json` pins 11.0.100 and rolls
  forward within 11.0; with an older SDK alone, `dotnet` fails inside the repo.
- **Visual Studio Build Tools** with the **"Desktop development with C++"**
  workload — NativeAOT hard-requires the MSVC linker on Windows.
  <https://visualstudio.microsoft.com/downloads/> → Tools for Visual Studio →
  Build Tools for Visual Studio.
- **Git for Windows** — <https://git-scm.com/download/win>.

The install script checks the first two up front and tells you exactly what is
missing before it starts a publish.

## Clone over the LAN

The csf repo lives on the gitea instance on the dev PC. `git.example.internal`
resolves only on that PC, and its reverse proxy routes by **hostname** (port
80), so cloning by raw IP does not work — map the name to the PC's LAN IP on
the laptop instead.

1. Find the dev PC's LAN IP (on the PC: `ip -4 addr show` — currently
   `192.168.0.10`, but it is DHCP-assigned, so verify).
2. On the laptop, edit `C:\Windows\System32\drivers\etc\hosts` as
   Administrator and add:

   ```text
   192.168.0.10  git.example.internal
   ```

3. Clone (git prompts for your gitea username + password/token):

   ```powershell
   git clone http://git.example.internal/azalea/csharp-formatter.git
   cd csharp-formatter
   ```

## Install

From the repo root:

```powershell
.\scripts\install-local.ps1
```

(If PowerShell blocks the script:
`powershell -ExecutionPolicy Bypass -File scripts\install-local.ps1`.)

The script AOT-publishes `src/Csf.Cli` for `win-x64`, installs it to
`%LOCALAPPDATA%\csf\bin\csf.exe`, appends that directory to your **user**
`Path` if absent (open a new shell to pick it up), and smoke-runs
`csf --version`.

## Update

```powershell
git pull
.\scripts\install-local.ps1
```

Safe to re-run any time: the daemon's build-identity version guard restarts a
stale warm server on the next csf invocation.

## Install the pre-commit hook in your repository

Same hook file as Linux — Git for Windows runs hooks under its bundled bash,
and the hook resolves `csf` via PATH:

```powershell
Copy-Item \path\to\csharp-formatter\scripts\csf-pre-commit.sh <your-repo>\.git\hooks\pre-commit
```

(The destination file is named `pre-commit`, no extension.) Re-copy after any
edit to `scripts/csf-pre-commit.sh` — the csf repo copy is the source of truth.
