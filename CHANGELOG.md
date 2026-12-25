# Changelog

## [Unreleased]

## [1.0.1] - 2026-12-25

### Added

- A package icon, shown on nuget.org and in the README.

## [1.0.0] - 2026-12-25

First release.

### Added

- EFQ001: database query inside a loop or per-element lambda.
- EFQ002: query operator after `ToList`/`ToArray`, with a code fix that moves it into the query.
- EFQ003: synchronous EF Core call in an async method, with a code fix to the awaited async version that passes the CancellationToken.
