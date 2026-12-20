# Architecture

## Layers (dependencies flow one way)

```
Shared  <- Domain <- Application <- Infrastructure <- Wpf
                                   \-> LicenseTool (console)
```

- `AllamErp.Shared`: `Result`, `Error`, `IClock`, module keys and permission actions, setting keys.
- `AllamErp.Domain`: entities, value objects (`Money`, `Quantity`, `VatRate`), `RoundingPolicy`, calculators
  (`InvoiceCalculator`, `WacCalculator`, `PrintingCostingService`, `WageCalculator`), `JournalRules`, `DocumentNumber`.
  No EF, no WPF, no I/O.
- `AllamErp.Application`: use cases and services (`AuthService`, `JournalPostingService`, `SettingsService`,
  `AuditWriter`), abstractions (`IAppDbContext`, `IPasswordHasher`, `ICurrentUser`, `IDocumentSequenceService`,
  `ILicenseService`, `IAuditWriter`).
- `AllamErp.Infrastructure`: `AppDbContext` + conventions, migrations, Dapper document numbering,
  PBKDF2 hashing, RSA license validation, backup service, QuestPDF and ClosedXML exporters.
- `AllamErp.Wpf`: views, view models, navigation, DI. No SQL and no financial arithmetic.

## Data rules

- Money `DECIMAL(18,4)`, quantities `DECIMAL(18,3)`, enforced by `ModelConventions` for every decimal property.
- `RowVersion` on every editable table; `DeleteBehavior.Restrict` everywhere.
- Check constraints in the database for journal lines, invoice totals, stock movement quantity and cost layers.
- Soft delete (`IsDeleted`/`DeletedAt`) on master data.

## Posting

All journal entries are created by `JournalPostingService`. It validates balance through `JournalRules`,
resolves the fiscal period, refuses closed/locked periods, allocates the number through `DocSequences`
and updates account balances in the same transaction as the caller's document.
