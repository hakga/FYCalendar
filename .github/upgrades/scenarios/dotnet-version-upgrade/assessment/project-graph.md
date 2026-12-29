# Projects Relationship Graph

[← Back to the assessment index](../assessment.md)

Legend:
📦 SDK-style project
⚙️ Classic project

```mermaid
flowchart LR
    P1["<b>📦&nbsp;App.csproj</b><br/><small>net8.0</small>"]
    P2["<b>📦&nbsp;App.Tests.csproj</b><br/><small>net8.0</small>"]
    P3["<b>📦&nbsp;App.E2ETests.csproj</b><br/><small>net8.0</small>"]
    P2 --> P1
    P3 --> P1
    click P1 "projects/App.md"
    click P2 "projects/App.Tests.md"
    click P3 "projects/App.E2ETests.md"

```

