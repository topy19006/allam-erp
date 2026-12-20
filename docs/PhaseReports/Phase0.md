# Phase 0 report — foundation

## Completed

- Solution with `AllamErp.Shared`, `AllamErp.Domain`, `AllamErp.Application`, `AllamErp.Infrastructure`,
  `AllamErp.Wpf`, `AllamErp.LicenseTool` and three test projects (`Domain.Tests`, `Application.Tests`,
  `Integration.Tests`) as defined in `03-architecture` §5.2.
- Domain value objects and calculators: `Money`, `Quantity`, `VatRate`, `RoundingPolicy`, `InvoiceCalculator`,
  `WacCalculator`, `PrintingCostingService`, `WageCalculator`, `JournalRules`, `DocumentNumber`.
- `AppDbContext` with the 71 tables, global decimal/date conventions, unique indexes, ERD check constraints.
- `AuthService` with PBKDF2 hashing, lockout after 5 failures, must-change-password.
- `JournalPostingService` with period state, balance validation, sequential numbering, reversal once only.
- RSA-2048 license validation and the `LicenseTool` issuer; the private key is not in the repository.
- Arabic RTL WPF shell: login, activation, forced password change, 14 screens, central theme dictionary.
- CI on `windows-latest`: restore, build, test, publish, artifacts.

## Test results

See the CI run. Domain and application tests cover rounding, invoice arithmetic, printing cost, wages, WAC and
journal rules; integration tests run against SQL Server LocalDB.

## Open items

- See `docs/OpenDecisions.md`.
