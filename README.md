# WhynotOptimizer

Portable Windows 11 optimization utility focused on stability, reversibility and game / anti-cheat compatibility.

## Status

**Early foundation.** The NVIDIA Telemetry section includes explicit, reversible configuration-file and narrowly scoped registry logging controls. All other optimization categories remain read-only.

## Design principles

- Read current state before offering a change.
- Every tweak must have a documented rationale, exact scope, preconditions and rollback.
- No injection, kernel drivers, game-process manipulation or persistent background service.
- Never disable Windows Security, Windows Update, Defender, storage drivers or essential services.
- Avoid timer / HPET, scheduler, memory, NVMe and speculative TCP tweaks.
- Prefer supported Windows settings and per-user changes where possible.
- Require explicit confirmation and administrator elevation only for operations that need it.
- Keep an audit log and create a restorable backup before changing settings.

## NVIDIA telemetry controls

The dedicated NVIDIA Telemetry page can scan NVIDIA Corporation folders under Program Files, ProgramData and the current user's AppData locations. The first implementation is intentionally limited to:

- Existing `LogLevel` / `logLevel` values from 1–6 in supported `.CONF` and `.JSON` files are changed to `0`.
- The documented `prod.otel.kaizen.nvidia.com` host is replaced with `0.0.0.0` only in `NvTelemetry.json`.
- A versioned backup of original file bytes is written before any target file is changed.
- Restore verifies the current file SHA-256 against the version applied by WhynotOptimizer and skips files that have changed since then.
- Existing HKLM values are changed only when their keys, names and types match: `NvcDispCorePlugin\\LogLevel` and `Watchdog\\LogLevel` (DWORD 1–6 to 0), plus `Watchdog\\Session\\Parameters` (only the exact `-r -l 1–6 -p` argument pattern). Missing keys/values are never created.
- Registry backups preserve the original value and registry type. Restore verifies a hash of the current value and skips externally changed values.
- The UI requires administrator rights, explicit confirmation, and NVIDIA App / NVIDIA Control Panel to be closed before applying. Registry and file changes are separate manual actions.

Not included: DriverStore, INF/NVI installer patching, `arguments.txt`, driver services, optional telemetry plugins, AI/MCP components, or any Windows security / anti-cheat component. Missing `LogLevel` values are not inserted. Invalid JSON files are skipped.

Reducing log levels may reduce diagnostic detail. The endpoint change affects only that exact hostname in that exact file; it does not disable all NVIDIA telemetry. NVIDIA App or driver updates may overwrite these changes. No FPS improvement or SSD-write reduction is guaranteed; verify actual disk activity on the target system.

## Build

Requirements: Windows 10/11 x64 and .NET 8 SDK.

```powershell
dotnet build .\WhynotOptimizer.sln
dotnet run --project .\src\WhynotOptimizer.App\WhynotOptimizer.App.csproj
```

Publish a self-contained portable folder:

```powershell
dotnet publish .\src\WhynotOptimizer.App\WhynotOptimizer.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

The first release will be a portable EXE. The application will not install a service or scheduled task.

## Project layout

- `src/WhynotOptimizer.App` — WPF user interface.
- `src/WhynotOptimizer.Core` — domain models and contracts.
- `tests/WhynotOptimizer.Tests` — future automated safety tests.

## Safety status

The general Windows, Gaming, Background, Services and Privacy sections remain read-only. NVIDIA telemetry file and registry changes are the only currently implemented system modifications, each protected by a backup and hash-checked rollback.
