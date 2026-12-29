# App.Tests\App.Tests.csproj

[← Back to the assessment index](../../assessment.md)

## Project Info

- **Current Target Framework:** net8.0
- **Proposed Target Framework:** net10.0
- **SDK-style**: True
- **Project Kind:** DotNetCoreApp
- **Dependencies**: 1
- **Dependants**: 0
- **Number of Files**: 25
- **Number of Files with Incidents**: 2
- **Lines of Code**: 3099
- **Estimated LOC to modify**: 1+ (at least 0.0% of the project)

## Related Projects

**Depends on (1)** — projects this one references:

- [C:\Users\hs.SONE\source\repos\hakga\FYCalendar\App\App.csproj](../projects/App.md)

## Dependency Graph

Legend:
📦 SDK-style project
⚙️ Classic project

```mermaid
flowchart TB
    subgraph current["App.Tests.csproj"]
        MAIN["<b>📦&nbsp;App.Tests.csproj</b><br/><small>net8.0</small>"]
        click MAIN "../projects/App.Tests.md"
    end
    subgraph downstream["Dependencies (1)"]
        P1["<b>📦&nbsp;App.csproj</b><br/><small>net8.0</small>"]
        click P1 "../projects/App.md"
    end
    MAIN --> P1

```

## API Compatibility

| Category | Count | Impact |
| :--- | :---: | :--- |
| 🔴 Binary Incompatible | 0 | High - Require code changes |
| 🟡 Source Incompatible | 0 | Medium - Needs re-compilation and potential conflicting API error fixing |
| 🔵 Behavioral change | 1 | Low - Behavioral changes that may require testing at runtime |
| ✅ Compatible | 7634 |  |
| ***Total APIs Analyzed*** | ***7635*** |  |

## NuGet Package Issues

| Package | Current Version | Suggested Version | Severity | Issue |
| :--- | :---: | :---: | :---: | :--- |
| Microsoft.EntityFrameworkCore.InMemory | 8.0.11 | 10.0.16 | 🟡 Potential | NuGet パッケージのアップグレードをおすすめします |
| Microsoft.EntityFrameworkCore.Sqlite | 8.0.11 | 10.0.16 | 🟡 Potential | NuGet パッケージのアップグレードをおすすめします |
| xunit | 2.9.2 | — | 🔵 Optional | NuGet パッケージは非推奨です |

Every project affected by these packages, and the versions the repository settles on: [aggregate NuGet packages](../nuget/aggregate-packages.md).

