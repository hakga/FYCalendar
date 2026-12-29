# App\App.csproj

[← Back to the assessment index](../../assessment.md)

## Project Info

- **Current Target Framework:** net8.0
- **Proposed Target Framework:** net10.0
- **SDK-style**: True
- **Project Kind:** AspNetCore
- **Dependencies**: 0
- **Dependants**: 2
- **Number of Files**: 99
- **Number of Files with Incidents**: 2
- **Lines of Code**: 11128
- **Estimated LOC to modify**: 1+ (at least 0.0% of the project)

## Related Projects

**Depended on by (2)** — projects that reference this one:

- [C:\Users\hs.SONE\source\repos\hakga\FYCalendar\App.E2ETests\App.E2ETests.csproj](../projects/App.E2ETests.md)
- [C:\Users\hs.SONE\source\repos\hakga\FYCalendar\App.Tests\App.Tests.csproj](../projects/App.Tests.md)

## Dependency Graph

Legend:
📦 SDK-style project
⚙️ Classic project

```mermaid
flowchart TB
    subgraph upstream["Dependants (2)"]
        P2["<b>📦&nbsp;App.Tests.csproj</b><br/><small>net8.0</small>"]
        P3["<b>📦&nbsp;App.E2ETests.csproj</b><br/><small>net8.0</small>"]
        click P2 "../projects/App.Tests.md"
        click P3 "../projects/App.E2ETests.md"
    end
    subgraph current["App.csproj"]
        MAIN["<b>📦&nbsp;App.csproj</b><br/><small>net8.0</small>"]
        click MAIN "../projects/App.md"
    end
    P2 --> MAIN
    P3 --> MAIN

```

## API Compatibility

| Category | Count | Impact |
| :--- | :---: | :--- |
| 🔴 Binary Incompatible | 0 | High - Require code changes |
| 🟡 Source Incompatible | 0 | Medium - Needs re-compilation and potential conflicting API error fixing |
| 🔵 Behavioral change | 1 | Low - Behavioral changes that may require testing at runtime |
| ✅ Compatible | 18295 |  |
| ***Total APIs Analyzed*** | ***18296*** |  |

## NuGet Package Issues

| Package | Current Version | Suggested Version | Severity | Issue |
| :--- | :---: | :---: | :---: | :--- |
| Microsoft.AspNetCore.Components.QuickGrid.EntityFrameworkAdapter | 8.0.11 | 10.0.16 | 🟡 Potential | NuGet パッケージのアップグレードをおすすめします |
| Microsoft.AspNetCore.Diagnostics.EntityFrameworkCore | 8.0.11 | 10.0.16 | 🟡 Potential | NuGet パッケージのアップグレードをおすすめします |
| Microsoft.EntityFrameworkCore | 8.0.11 | 10.0.16 | 🟡 Potential | NuGet パッケージのアップグレードをおすすめします |
| Microsoft.EntityFrameworkCore.Design | 8.0.11 | 10.0.16 | 🟡 Potential | NuGet パッケージのアップグレードをおすすめします |
| Microsoft.EntityFrameworkCore.SqlServer | 8.0.11 | 10.0.16 | 🟡 Potential | NuGet パッケージのアップグレードをおすすめします |
| Microsoft.VisualStudio.Web.CodeGeneration.Design | 8.0.7 | 10.0.3 | 🟡 Potential | NuGet パッケージのアップグレードをおすすめします |

Every project affected by these packages, and the versions the repository settles on: [aggregate NuGet packages](../nuget/aggregate-packages.md).

