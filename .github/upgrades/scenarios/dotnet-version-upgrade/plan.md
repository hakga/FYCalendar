# .NET Version Upgrade Plan

## Overview

**Target**: Upgrade the FYCalendar solution from .NET 8 (`net8.0`) to .NET 10 (`net10.0`)

**Scope**: 3 SDK-style projects; 1 ASP.NET Core application and 2 test projects

**Selected Strategy**: All-At-Once — All projects are upgraded simultaneously in a single operation.

**Rationale**: All projects already target modern .NET, use SDK-style project files, and have a small dependency structure. The assessment identifies no binary or source-incompatible APIs, and the work is primarily a TFM bump plus package alignment.

## Upgrade Options

| Option | Selected | Why |
|--------|----------|-----|
| Upgrade Strategy | All-at-Once | Three modern SDK-style projects and a small dependency graph fit a single atomic upgrade. |
| Test Coverage | Skip | No generated baseline is requested; the existing test suites provide the available validation coverage. |

## Tasks

### 01-dotnet-prerequisites: Verify the .NET 10 toolchain

Scope the SDK and repository prerequisites for the .NET 10 upgrade. Verify that the installed SDK and any `global.json` selection are compatible with `net10.0`, and confirm that all 3 projects are SDK-style and currently target `net8.0`. No project conversion is needed.

**Done when**: The repository has a compatible .NET 10 SDK configuration, `global.json` is compatible if present, and the SDK-style/`net8.0` starting state is confirmed.

---

### 02-net10-solution-upgrade: Upgrade the solution and validate it

Upgrade `App\App.csproj`, `App.Tests\App.Tests.csproj`, and `App.E2ETests\App.E2ETests.csproj` to `net10.0` together. Align the packages reported by the assessment, including the EF Core 10.0.16 family, ASP.NET Core QuickGrid and diagnostics packages, SQLite provider packages, the scaffolding design package, and the deprecated `xunit` package handling. The aggregate assessment lists 9 package upgrade/deprecation items; research compatible replacements or versions before changes where the package is deprecated or an incompatible resolution is found.

Review the 3 behavioral API notices in `AddConsole` and `UseExceptionHandler` as runtime-compatibility review items rather than automatic API replacements. Apply code fixes only where the .NET 10 build or existing behavior requires them. Restore dependencies, build the whole solution, and run the applicable existing unit and end-to-end test suites. Add or update test project references only as required by the atomic upgrade.

**Done when**: All 3 projects target `net10.0`, no dependency conflicts remain, package recommendations and deprecated-package concerns are resolved or explicitly documented, the whole solution builds with 0 errors, and the applicable existing test suites pass.
