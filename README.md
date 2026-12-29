# AttendAI

AI-assisted attendance management backend, built with Clean Architecture on .NET 10.

## Solution layout

```
AttendAI.sln
src/
  AttendAI.Api              HTTP API and dependency-injection composition
  AttendAI.Domain           Entities, enums and core business rules
  AttendAI.Application      Use cases, DTOs and interfaces
  AttendAI.Infrastructure   Dapper, Npgsql, PostgreSQL and external implementations
  AttendAI.AI               Agents, prompts, tools and AI orchestration
  AttendAI.MCP              MCP server and exposed attendance capabilities
  AttendAI.Worker           Background jobs
tests/
  AttendAI.UnitTests        Domain and application unit tests
  AttendAI.IntegrationTests API, database and infrastructure tests
  AttendAI.AgentTests       Tool selection and agent behavior tests
```

## Dependency rules

- Domain has no project references.
- Application references Domain only.
- Infrastructure, AI and MCP reference Application and Domain.
- Api and Worker compose the other projects.
- Application never depends on Infrastructure.

## Build

```powershell
dotnet build AttendAI.sln
```
