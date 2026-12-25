# Changelog

## [Unreleased]

## [1.0.2] - 2026-12-25

### Changed

- EFQ002's code fix says in its title when it moves a lambda into SQL: "throws at runtime if EF Core cannot translate the lambda to SQL". The rule description and docs say so up front.

### Added

- Tests for `async void` methods, `FirstOrDefault`/`SingleOrDefault` (in loops, after `ToList`, in async code) and `AsNoTracking()` queries; documented in the README's "Edge cases I test".
- The architecture diagram is an image, so it shows on nuget.org as well as GitHub.
- Release notes link in the package metadata.

## [1.0.1] - 2026-12-25

### Added

- A package icon, shown on nuget.org and in the README.

## [1.0.0] - 2026-12-25

First release.

### Added

- EFQ001: database query inside a loop or per-element lambda.
- EFQ002: query operator after `ToList`/`ToArray`, with a code fix that moves it into the query.
- EFQ003: synchronous EF Core call in an async method, with a code fix to the awaited async version that passes the CancellationToken.
