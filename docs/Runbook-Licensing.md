# Runbook — licensing keys

## Current key

| Item | Value |
|---|---|
| Algorithm | ECDSA P-256 (SHA-256, IEEE P1363) |
| Public key file in repo | `src/AllamErp.Infrastructure/Licensing/license-public-key.pem` (embedded resource) |
| Public key SHA-256 fingerprint (DER) | `8ba5814323f3442c8c93fabbaf78347ba7fba95097fb9966d67a59ef0f259c87` |
| Private key | **not in the repository, not in any build artifact** — held by the issuer |
| Created | 2026-12-20, fresh pair generated for this project |

The fingerprint above is checked by a test (`LicenseKeyTrustTests`), so this table cannot drift
from the key that is actually embedded: if the key is rotated, the test fails until this line is
updated. Run `AllamErp.LicenseWeb.exe --print-keys` on the issuer machine to confirm the private
key there matches the embedded public key before issuing any code.

The Electron-era key pair that was distributed through public links is retired and is not used
anywhere in this project.

## Issuing a license

1. The customer sends the machine id shown in the activation screen.
2. On the protected machine that holds the private key. Put it once at
   `%LOCALAPPDATA%\AllamErp\license-private-key.pem` (or point `ALLAM_LICENSE_PRIVATE_KEY` at it);
   the panel reads it from there every time and never asks again:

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


## الترخيص السحابي (السيريال) — النسخة الجديدة

| Item | Value |
|---|---|
| Server | Cloudflare Worker `allam-license` — `https://allam-license.allamtextile.workers.dev` |
| Panel | `/admin` (same password as before) |
| Signing key | **the same ECDSA P-256 key the app already trusts** (`license-public-key.pem`, fingerprint `8ba58143…259c87`) |
| Where the private key lives | on the owner's machine (panel folder) **and** as the Worker secret `LICENSE_PRIVATE_KEY_ECDSA` (PKCS#8 PEM) |
| Public key on the Worker | `LICENSE_PUBLIC_KEY_ECDSA` var in `cloud/wrangler.toml` — used by the panel's self-test only |

Why the same key: the app verifies the server's envelope offline with the key it already
ships, so no second key, no key rotation and no rebuild are needed. The server signs the
exact `LicenseEnvelope` shape the app already parses (`LicenseService.VerifyEnvelope`).

Exporting the PKCS#8 key for the Worker (the panel's key file is SEC1, WebCrypto needs PKCS#8):

```
AllamErp.LicenseWeb.exe --export-server-key C:\AllamKeys\server-key.pem
AllamErp.LicenseWeb.exe --print-keys      # compare panel vs embedded fingerprint
npx wrangler secret put LICENSE_PRIVATE_KEY_ECDSA < C:\AllamKeys\server-key.pem
```

The panel shows a red banner when the Worker's key is missing or does not match the app, so
a mismatch is caught before the first sale. Never put this key in a download link, the repo,
or a chat message.

### Behaviour numbers

- Offline grace: per licence, **default 10 days** (owner's decision), max 90 (`licenses.grace_days`).
  The grace is signed inside the licence payload, so a local edit cannot change it.
- Check interval: 6 hours (app), first check 20 s after start.
- Anti-replay: every signed payload carries a monotonic `counter` (`licenses.sign_counter`);
  the app rejects any envelope whose counter is not greater than the last accepted one.
- Local record: `license.dat` next to the SQLite database, encrypted + integrity-protected
  with DPAPI machine scope (AES-GCM fallback off Windows). Tampering or moving the file to
  another machine fails verification and puts the app in read-only mode.
- Activation marker: registry `HKLM\SOFTWARE\ALLAM\ERP` (falls back to HKCU). Deleting the
  record does not give a fresh trial; the app asks for online re-activation instead.
- Suspension grace after the server says "suspended": 3 days.
- Revocation: blocks writes at the next successful check; data stays readable and exportable.
- Network failure never changes local licence state.
- Offline `.lic`/code licences are untouched: messages only, no write block.

### Emergency escape hatch

`ALLAM_LICENSE_NO_BLOCK=1` in the machine's environment disables the write block entirely
(banners stay). Use it for support when a customer is stuck, then remove it.
