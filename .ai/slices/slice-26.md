# Slice 26: Fix PostgreSQL Startup Schema Guard `FormatException` & Eliminate Empty `__EFMigrationsHistory` Error Log

- **Status**: `Done`
- **Risk**: `High` *(Modifies startup SQL execution in `DatabaseInitializer.cs` -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Fix the unhandled `System.FormatException` thrown at startup on PostgreSQL in `DatabaseInitializer.InitializeAsync`:
  - EF Core's `ExecuteSqlRawAsync(sql, cancellationToken)` delegates to `RawSqlCommandBuilder.Build(sql, parameters, model)`, which runs `string.Format` on the SQL string. Unescaped `'{}'` in `DEFAULT '{}'::jsonb` caused `FormatException: Input string was not in a correct format. Failure to parse near offset 93. Expected an ASCII digit.`
  - Escape literal JSON braces as `'{{}}'::jsonb` and execute each `ALTER TABLE ... ADD COLUMN IF NOT EXISTS` DDL statement individually from a `public static readonly IReadOnlyList<string> NpgsqlPresentationColumnStatements` constant list.
- Eliminate the noisy startup `fail: Microsoft.EntityFrameworkCore.Database.Command[20102] ... SELECT "MigrationId", "ProductVersion" FROM "__EFMigrationsHistory"` error when the assembly defines no EF Core migrations:
  - Check `dbContext.Database.GetMigrations().Any()` before calling `dbContext.Database.GetPendingMigrationsAsync(cancellationToken)`. If no migrations exist in the assembly, call `dbContext.Database.EnsureCreatedAsync(cancellationToken)` directly.
- Add automated unit/integration tests verifying:
  - Every SQL statement in `DatabaseInitializer.NpgsqlPresentationColumnStatements` compiles cleanly through EF Core's `IRawSqlCommandBuilder.Build(sql, [], model)` without throwing `FormatException`, and emits valid PostgreSQL DDL containing `DEFAULT '{}'::jsonb`.
  - `DatabaseInitializer.InitializeAsync` succeeds cleanly on a file-backed SQLite database with zero EF migrations (no `__EFMigrationsHistory` failure) and runs idempotently on repeated startup.

### Out of Scope
- Adding EF Core code-first migrations.
- Modifying `VenueSpace`, `EventPackage`, or `OasisGrandHallSeeder`.

### Target Files
- **Create**:
  - `tests/ZeroCoolVenue.Tests/Infrastructure/Persistence/DatabaseInitializerTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- `Microsoft.EntityFrameworkCore`, `Microsoft.EntityFrameworkCore.Infrastructure`, `Microsoft.EntityFrameworkCore.Storage`
- `FluentAssertions`, `Xunit`

### Exposed Constant & Startup Behavior (`DatabaseInitializer.cs`)
```csharp
public static readonly IReadOnlyList<string> NpgsqlPresentationColumnStatements =
[
    "ALTER TABLE venue_spaces ADD COLUMN IF NOT EXISTS presentation_json jsonb NOT NULL DEFAULT '{{}}'::jsonb;",
    "ALTER TABLE event_packages ADD COLUMN IF NOT EXISTS presentation_json jsonb NOT NULL DEFAULT '{{}}'::jsonb;"
];
```
- Migration / creation branch in `InitializeAsync`:
  ```csharp
  if (dbContext.Database.GetMigrations().Any())
  {
      var pendingMigrations = await dbContext.Database.GetPendingMigrationsAsync(cancellationToken);
      if (pendingMigrations.Any())
      {
          LogApplyingMigrations(logger);
          await dbContext.Database.MigrateAsync(cancellationToken);
      }
  }
  else
  {
      await dbContext.Database.EnsureCreatedAsync(cancellationToken);
  }
  ```
- PostgreSQL column guard loop:
  ```csharp
  if (dbContext.Database.IsNpgsql())
  {
      foreach (var statement in NpgsqlPresentationColumnStatements)
      {
          await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
      }
  }
  ```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Startup Database Initialization Without FormatException or Empty-History Errors

  Scenario: PostgreSQL schema guard SQL formats cleanly through EF Core RawSqlCommandBuilder
    Given DatabaseInitializer.NpgsqlPresentationColumnStatements defines the presentation_json ALTER TABLE statements
    When each statement is built via EF Core's IRawSqlCommandBuilder.Build(sql, Array.Empty<object>(), model)
    Then no FormatException is thrown
    And each formatted CommandText contains "ADD COLUMN IF NOT EXISTS presentation_json jsonb NOT NULL DEFAULT '{}'::jsonb;"

  Scenario: Startup initialization with no EF migrations creates schema without querying __EFMigrationsHistory
    Given a file-backed relational database and AutoMigrateOnStartup = true
    When DatabaseInitializer.InitializeAsync runs twice
    Then both invocations succeed without throwing
    And the database schema and seeded roles are present with no duplicate errors

  Scenario: Startup initialization respects AutoMigrateOnStartup = false
    Given AutoMigrateOnStartup = false
    When DatabaseInitializer.InitializeAsync runs
    Then it returns immediately without modifying the database
```

---

## 4. Implementation Subtasks

- [x] **Red**: Create failing xUnit tests in `DatabaseInitializerTests.cs` covering `RawSqlCommandBuilder` formatting, file-backed startup initialization, and `AutoMigrateOnStartup = false` (`qwen2.5-coder:7b`)
- [x] **Green**: Update `DatabaseInitializer.cs` with escaped `'{{}}'::jsonb` statements and `GetMigrations().Any()` guard (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` (local fixes via `qwen3.5:9b`, max 2 retries)
- [x] **Pass-1 Review**: Escalated after `qwen3.5:9b` exceeded 120s timeout directly to Pass-2 Gemini High-Risk Audit
- [x] **Pass-2 Audit**: PASS (Gemini High) — verified static DDL safety, EF Core `IRawSqlCommandBuilder` formatting to `'{}'::jsonb`, zero `__EFMigrationsHistory` queries when no migrations exist, and `CancellationToken` propagation
