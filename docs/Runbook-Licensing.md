# Runbook — licensing keys

## Current key

| Item | Value |
|---|---|
| Algorithm | RSA-2048, PKCS#1 v1.5 with SHA-256 |
| Public key file in repo | `src/AllamErp.Infrastructure/Licensing/license-public-key.pem` (embedded resource) |
| Public key SHA-256 fingerprint (DER) | `7ff0399d4e186c8df1881fe5485d5274877861da7fa47ba9ec8c828d9931b108` |
| Private key | **not in the repository, not in any build artifact** — held by the issuer |
| Created | 2026-12-20, fresh pair generated for this project |

The Electron-era key pair that was distributed through public links is retired and is not used
anywhere in this project.

## Issuing a license

1. The customer sends the machine id shown in the activation screen.
2. On the protected machine that holds `license-private-key.pem`:

```
AllamErp.LicenseTool --machine-id ABCD1234EFGH5678 --customer "اسم العميل" ^
    --months 12 --private-key C:\AllamKeys\license-private-key.pem --out customer.lic
```

3. Send the `.lic` file. The customer imports it from the activation screen.
   An expired license puts the app in read-only mode with export and backup still available.

## Rotating the key

1. Run `tools/New-LicenseKeypair.ps1` on the protected machine (never on a build agent).
2. Copy the new `license-public-key.pem` over the file in `src/AllamErp.Infrastructure/Licensing/`.
3. Push: CI rebuilds and every artifact now trusts only the new key.
4. Reissue licenses to existing customers (their old `.lic` files stop validating).

## Recovery

Keep two copies of the private key: one in a password manager, one offline (encrypted USB in a safe).
If both are lost, previously issued licenses keep working because the public key is inside the app,
but no new license can be issued until a new pair is generated and the app is rebuilt.
Never store the private key in the repository, a build artifact, cloud storage, or a chat message.

## Verification before every delivery

`ci.yml` runs a guard step that scans the published output for `-----BEGIN ... PRIVATE KEY-----`
in both ASCII and UTF-16, and fails the build if anything is found. The same scan is repeated
manually before the final handover.
