# Security policy

The analyzers run inside the C# compiler and your IDE, on your own source code. They read no files, make no network calls and
change code only when you accept a code fix.

## Supported versions

| Version | Security fixes |
|---|---|
| 1.0.x (latest) | Yes |

## Reporting a vulnerability

**Please don't open a public issue.** Report it privately through GitHub:
[Security → Report a vulnerability](https://github.com/dgrabowski-dev/ef-core-query-analyzers/security/advisories/new).

Include the package version, the SDK or Visual Studio version, and the smallest code that shows the problem. I'll acknowledge
the report within 7 days, publish a fix and a GitHub security advisory, and credit you unless you'd rather not be named. This is
a one-person, spare-time project, so there's no bug bounty.

## In scope

- Source code that makes an analyzer hang, use unbounded memory, or crash the compiler or IDE
- A code fix that changes code it wasn't offered for, or produces code that does something other than its title says
- The package doing anything at build time other than analysing code (reading files, network access)

## Not in scope

- EFQ002's documented behaviour: a moved lambda that EF Core can't translate throws at runtime. The code-fix title says so.
- Missed warnings or false positives: those are bugs, so please
  [open an issue](https://github.com/dgrabowski-dev/ef-core-query-analyzers/issues/new/choose).