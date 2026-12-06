# WhynotOptimizer

Portable Windows 11 optimization utility focused on stability, reversibility and game / anti-cheat compatibility.

## Status

**Early foundation — diagnostic UI only.** No optimization tweaks are enabled or applied yet.

## Design principles

- Read current state before offering a change.
- Every tweak must have a documented rationale, exact scope, preconditions and rollback.
- No injection, kernel drivers, game-process manipulation or persistent background service.
- Never disable Windows Security, Windows Update, Defender, storage drivers or essential services.
- Avoid timer / HPET, scheduler, memory, NVMe and speculative TCP tweaks.
- Prefer supported Windows settings and per-user changes where possible.
- Require explicit confirmation and administrator elevation only for operations that need it.
- Keep an audit log and create a restorable backup before changing settings.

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

The current build is read-only. The tweak catalog is intentionally empty until each proposed setting has been validated, documented and given a reliable rollback path.
