# .NET Version Upgrade

## Preferences
- **Flow Mode**: Automatic
- **Target Framework**: .NET 10 (`net10.0`)

## Source Control
- **Source Branch**: feature/add-ef-core-model
- **Working Branch**: upgrade/dotnet-10
- **Commit Strategy**: After Each Task
- **Branch Sync**: Manual

## Upgrade Options

### Strategy
- Upgrade Strategy: All-at-Once

### Reliability
- Test Coverage: Skip

## Strategy
**Selected**: All-At-Once
**Rationale**: Three modern SDK-style net8.0 projects, a small dependency graph, no binary/source-incompatible APIs, and a primarily mechanical net10.0 TFM/package upgrade fit a single atomic operation.

### Execution Constraints
- Upgrade all project TFMs and package references together in one atomic pass.
- Update project files and packages, restore dependencies, build the solution, and fix compilation errors in a bounded pass.
- Run the applicable existing test suites after the solution builds.
- Commit each completed task separately.
