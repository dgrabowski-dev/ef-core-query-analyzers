![EF Core query analyzers icon](https://raw.githubusercontent.com/dgrabowski-dev/ef-core-query-analyzers/main/icon.png)

# EF Core query analyzers

[![CI](https://github.com/dgrabowski-dev/ef-core-query-analyzers/actions/workflows/ci.yml/badge.svg)](https://github.com/dgrabowski-dev/ef-core-query-analyzers/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/EfCoreQueryAnalyzers.svg)](https://www.nuget.org/packages/EfCoreQueryAnalyzers)

I wrote these Roslyn analyzers to catch three EF Core performance mistakes **at compile time**, with code fixes for two of them:

| Rule | Catches | Code fix |
|---|---|---|
| [EFQ001](docs/rules/EFQ001.md) | A query inside a loop or a per-element `Select`: N+1 round trips | No |
| [EFQ002](docs/rules/EFQ002.md) | `Where`, `Skip`, `Count`… after `ToList()`, which loads every row first | Moves the operator into the query |
| [EFQ003](docs/rules/EFQ003.md) | `ToList()`, `SaveChanges()`, `Find()` in an async method | `await …Async(cancellationToken)` |

> **EFQ002's fix can make a query throw at runtime.** It moves your lambda from memory into SQL. If EF Core cannot translate it (`o => IsVip(o)`, most of your own methods), the query fails with `InvalidOperationException` when it runs, not at compile time. The light bulb says so whenever a lambda moves, and the fix is only ever offered, never applied for you. Run the query once after accepting it.

These mistakes get through code review because the code reads fine and runs fast on a laptop with ten rows. They show up in production as slow pages and thread-pool starvation. I wanted the compiler to point them out before a reviewer has to.

```
$ dotnet build samples/Shop
ReportService.cs(14,87): warning EFQ001: 'Sum' runs a database query on every iteration of this foreach loop; load the data once, before the loop
ReportService.cs(21,88): warning EFQ001: 'Find' runs a database query on every iteration of this Select call; load the data once, before the loop
ReportService.cs(24,53): warning EFQ002: 'Count' runs in memory after 'ToList' loaded every row; call 'Count' on the query, before 'ToList'
ReportService.cs(27,80): warning EFQ002: 'Skip' runs in memory after 'ToList' loaded every row; call 'Skip' on the query, before 'ToList'
ReportService.cs(33,49): warning EFQ003: 'ToList' blocks a thread while the database works; use 'ToListAsync' in this async method
ReportService.cs(41,12): warning EFQ003: 'SaveChanges' blocks a thread while the database works; use 'SaveChangesAsync' in this async method
```

That output is from my [samples/Shop](samples/Shop/ReportService.cs), compiled against the real EF Core package. Its correct method, which does the same work in one async query, gets no warnings. CI builds the sample and fails if any of these warnings disappears or a new one appears.

## Install

```xml
<PackageReference Include="EfCoreQueryAnalyzers" Version="1.0.2" PrivateAssets="all" />
```

The rules run only in projects that reference EF Core. Adjust severity per rule in `.editorconfig`:

```ini
[*.cs]
dotnet_diagnostic.EFQ003.severity = error
```

## Avoiding false positives

An analyzer people turn off is worse than none, so I made each rule leave alone the cases that only look like the mistake:

- **Sub-queries inside a query** (`db.Customers.Select(c => db.Orders.Count(…))`) are one SQL statement. Lambdas converted to expression trees are recognised and skipped.
- **In-memory data**, including `list.AsQueryable()`, is not a database query.
- **`AsEnumerable()`** is an explicit "switch to memory" and is respected.
- **A query in a `foreach` header or `for` initialiser** runs once.
- **A sync lambda inside an async method** (`Task.Run(() => …)`) is not async itself.
- **Projects without EF Core** get no rules at all; they are not even registered.

Each of these has a test.

## Edge cases I test

| Case | What happens |
|---|---|
| `async void` methods (event handlers) | Treated as async: EFQ003 reports and fixes them like any async method. |
| `FirstOrDefault` / `SingleOrDefault` | EFQ003 turns them into `FirstOrDefaultAsync` / `SingleOrDefaultAsync`, predicate and token kept. After `ToList()`, EFQ002 drops the `ToList()`, as it does for `Count` or `Any`. In a loop, EFQ001 reports them. |
| `AsNoTracking()` and `Include()` | Still database queries: all three rules see through them. |
| `ToList()` result kept in a variable | Not reported: a second pass over loaded data is often deliberate. |
| Awaited `ToListAsync()` then an operator | EFQ002 reports it but offers no fix, because the right async rewrite differs per operator. |

## How I built it

![The analyzers and code fixes ship in the NuGet package; the tests and the sample check them](https://raw.githubusercontent.com/dgrabowski-dev/ef-core-query-analyzers/main/docs/architecture.png)

- **netstandard2.0 on Roslyn 4.8.** Analyzers load into the compiler, which runs on .NET Framework inside Visual Studio. I target Roslyn 4.8 as the oldest compiler I support (the .NET 8 SDK, VS 2022 17.8), so the package works there and everywhere newer.
- **Analyzers and code fixes in separate assemblies.** Code fixes need Workspaces, which the command-line compiler does not load (RS1038).
- **I used the IOperation API**, not syntax matching: `db.Orders.ToList()` and `Enumerable.ToList(db.Orders)` are the same operation. Symbols are resolved once per compilation.
- **Release tracking** (`AnalyzerReleases.Shipped.md`/`Unshipped.md`) and Roslyn's own analyzer-authoring rules are enforced as errors.
- **My tests** compile code against small stand-ins for EF Core's types (same names and namespaces) and check the exact span of every diagnostic and the exact text of every fix. The stand-ins keep the tests fast and offline, and the sample above proves the rules against the real package, so a stand-in that drifts from real EF Core fails the build.

## Run

```bash
dotnet test                       # 33 analyzer and code-fix tests
dotnet build samples/Shop         # the rules against real EF Core
dotnet pack src/EfCoreQueryAnalyzers.Package -o artifacts
```

## Known limitations

- **Per method, not across methods.** A loop calling `GetOrder(id)`, whose body queries, is not reported. That needs interprocedural analysis, which analyzers avoid for IDE speed.
- **EFQ001 has no code fix.** The right batching (Contains, Include, join or GroupBy) depends on what the loop does, so I didn't want to guess.
- **EFQ002's fix can change behaviour** if the moved lambda cannot be translated to SQL: it then throws at runtime instead of running in memory (see the warning at the top).
- **Only C#.**

## Release notes

[CHANGELOG.md](https://github.com/dgrabowski-dev/ef-core-query-analyzers/blob/main/CHANGELOG.md)

## Support

I maintain this in my spare time.

- **False positives, missed warnings and rule ideas:** [open an issue](https://github.com/dgrabowski-dev/ef-core-query-analyzers/issues/new/choose) with a short code snippet. False positives get priority: an analyzer people switch off helps nobody. I usually reply within a week.
- **Security problems:** report them privately, as [SECURITY.md](https://github.com/dgrabowski-dev/ef-core-query-analyzers/blob/main/SECURITY.md) explains.
- **Fixes go into the latest 1.x release.**

## Licence

MIT
