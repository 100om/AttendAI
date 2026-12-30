# AttendAI

AI-assisted attendance management backend, built with Clean Architecture on .NET 11.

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
- Infrastructure and AI reference Application and Domain; MCP references Application.
- Api and Worker compose the other projects.
- Application never depends on Infrastructure.

## Build

```powershell
dotnet build AttendAI.sln
```

## Set up the database

You need the .NET 11 SDK and PostgreSQL. Create a login and a database as a PostgreSQL administrator:

```powershell
& "C:\Program Files\PostgreSQL\18\bin\createuser.exe" -U postgres --pwprompt --createdb attendai
& "C:\Program Files\PostgreSQL\18\bin\createdb.exe" -U postgres --owner attendai attendai
```

Copy `src/AttendAI.Api/appsettings.Local.example.json` to `appsettings.Local.json` beside it and fill in the
values. Git ignores that file. Then create the tables and load the demo data:

```powershell
dotnet run --project src/AttendAI.Api -- migrate
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" -h localhost -U attendai -d attendai -v ON_ERROR_STOP=1 -q -f database/seed_data.sql
```

`database/seed_data.sql` holds 500 fictional employees with attendance from 30 June to 29 December 2026. It loads
completely or not at all, and refuses a database that already has data. To start again, drop the database, create
it and repeat both commands. Skip the second command for an empty system. Never load the file in production: the
password of its accounts is public.

To share your own current data instead, make a full backup. Restore it into an empty database with `psql -f`:

```powershell
& "C:\Program Files\PostgreSQL\18\bin\pg_dump.exe" -h localhost -U attendai -d attendai --no-owner -f attendai_backup.sql
```

## Run

```powershell
dotnet run --project src/AttendAI.Api
```

Swagger is at http://localhost:5235/swagger. Log in with a demo email and the password `AttendAI-Demo-2026`, then paste
the token into **Authorize**. Employee E00001 is the admin and E00002 to E00011 each manage one department:

```sql
SELECT employee_code, email FROM employees ORDER BY employee_code LIMIT 12;
```

## Test

```powershell
dotnet test tests/AttendAI.UnitTests
$env:ATTENDAI_TEST_CONNECTION = "Host=localhost;Username=attendai;Password=<password>;Database=postgres"
dotnet test tests/AttendAI.IntegrationTests
```

Integration tests create their own temporary database and drop it afterwards.

## Design decisions

- **Time:** instants are stored in UTC. Work dates, holidays and leave use the organization's time zone.
- **Work date:** the local date on which the shift starts, so an overnight shift counts as one day.
- **Late and half day:** late means after the shift's grace period. Fewer worked minutes than the shift's half-day
  limit makes a half day, which takes precedence over late.
- **Missing check-out:** a check-in left open for 20 hours reads as a missing check-out.
- **Access:** admins see their organization, managers their department and employees themselves. Registration
  always creates an ordinary employee, and nobody can approve their own leave.
- **SQL scripts:** they are in `src/AttendAI.Infrastructure/Persistence/Scripts` and run in name order. Never edit
  an applied script; add a new one.
