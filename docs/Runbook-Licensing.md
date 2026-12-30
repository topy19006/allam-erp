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

## النشر على Cloudflare (Worker الترخيص)

الفصل ده يتضاف في آخر `docs/Runbook-Licensing.md` تحت قسم «الترخيص السحابي».

### مرة واحدة: التوكن

توكين Cloudflare بصلاحية **Account → Workers Scripts: Edit** (ولو هتشغّل migration من السطر: **D1: Edit** كمان).
يتحفظ في متغير بيئة، مش في الملفات ولا في الشات:

```bash
export CLOUDFLARE_API_TOKEN=...   # صلاحية Workers Scripts: Edit
```

### خطوات النشر

1. تأكد إنك على `main` محدث: `git checkout main && git pull`.
2. تجربة جافة (بتتأكد إن الـbindings والمتغيرات موجودة قبل أي تغيير حقيقي):

   ```bash
   cd cloud
   npx wrangler deploy --dry-run --outdir dist
   ```

   لازم تشوف في المخرجات: D1 binding `DB`، و`ENVIRONMENT`، و`LICENSE_PUBLIC_KEY_ECDSA`.
   لو أي واحد ناقص، **متكملش** — ده معناه إن `wrangler.toml` اتغيّر أو السر مش مضبوط.

3. انشر:

   ```bash
   npx wrangler deploy
   ```

   سجّل الـ**Version ID** اللي بيطبعه في آخر السطور.

4. تأكد إن الحي بقى هو اللي نشرته:

   ```bash
   npx wrangler deployments list
   curl -sS -o /dev/null -w '%{http_code}\n' https://allam-license.allamtextile.workers.dev/
   ```

   أول سطر في القائمة لازم يكون نفس الـVersion ID، والـcurl يرجّع `200`.

5. الـmigrations (لو الكوميت فيه migration جديد):

   ```bash
   npx wrangler d1 execute allam-license --remote --file migrations/0008_api_log_serial.sql
   npx wrangler d1 execute allam-license --remote --command "SELECT id, name FROM d1_migrations ORDER BY id DESC LIMIT 3;"
   ```

6. شغّل الـsmoke (تحت) — لازم يطلع **PASS** قبل ما تقول لأي عميل إن النشر خلص.

7. رجوع لنسخة قديمة لو حصل عطل: `npx wrangler rollback` (بيرجّع آخر نسخة قبل الحالية) أو
   `npx wrangler deploy` من الكوميت القديم. الـD1 مالوش rollback — أي migration بتتكتب بحيث تشتغل مع النسختين.

### سكربت الـsmoke الإنتاجي

`cloud/scripts/smoke-licensing.ps1` (PowerShell 7) بيتشغّل من أي جهاز بعد النشر:

```powershell
$env:ALLAM_API_KEY  = '<API_KEY اللي في إعدادات التطبيق>'
$env:ALLAM_ADMIN_PW = '<كلمة سر /admin>'
pwsh ./cloud/scripts/smoke-licensing.ps1 -Serial ALLAM-SMOKE-0001
```

بيعمل ٨ خطوات: رد الـWorker، دخول اللوحة، وجود السيريال التجريبي، تنشيط جهاز اختبار
والتحقق من توقيع المظروف بالمفتاح اللي جوه البرنامج، تنشيط نفس الجهاز تاني (والعدّاد بيزيد)،
رفض جهاز تاني برسالة `device_limit` فيها رقم السيريال، تسجيل `api_log.serial`، وفكّ ربط
أجهزة الاختبار في الآخر. بيكتب تقرير `smoke-<timestamp>.txt` و`.json` في `smoke-out/`،
وبيرجّع exit code = 1 لو فيه أي FAIL.

### إيه اللي يتأكد منه بعد النشر

- [ ] الـVersion الحي في `wrangler deployments list` = آخر كوميت على `main`.
- [ ] `GET /v1/admin/signing` بيرجّع `ok: true` (المفتاح موجود ومطابق للمفتاح اللي جوه البرنامج).
- [ ] تنشيط سيريال تجريبي ناجح، والمظروف بيتحقق بالمفتاح العام المدمج في البرنامج.
- [ ] محاولة جهاز تاني بترجّع `device_limit` والرسالة فيها **رقم السيريال** وعدد الأجهزة المسموح والمستخدم.
- [ ] `api_log` بيسجّل عمود `serial` في الطلبات الجديدة (`/v1/admin/log` أو D1 console).
- [ ] `/admin` بتفتح، وبينعرض فيها الأجهزة والسجل.

### لو التفعيل فشل عند عميل

| اللي العميل شايفه | المعنى | أول حاجة تعملها |
|---|---|---|
| `401` «مفتاح غير صالح» | `API_KEY` على الـWorker مش زي اللي في إصدار العميل | اتأكد من السر على الـWorker. متغيّرش المفتاح من غير إصدار جديد، وإلا كل العملاء القدام هيقفوا |
| `404` «السيريال غير موجود» | السيريال متكتبش صح أو مش موجود | دوّر عليه في اللوحة بالكود/الاسم؛ لو مش موجود أعد إصداره |
| `403 device_limit` | الأجهزة استهلكت `max_devices` | اللوحة → السيريال → فكّ ربط الجهاز القديم، أو زوّد عدد الأجهزة |
| `403 fingerprint_mismatch` | السيريال مقفول على بصمة جهاز معيّنة | اللوحة → السيريال → `fingerprint` → امسح القفل (أو حطّ بصمة الجهاز الجديد) |
| `403 expired` / `suspended` / `revoked` | حالة السيريال | اللوحة → `extend` للتمديد، أو `status` للتفعيل |
| `503` «الخدمة مش جاهزة» | الـsecret `LICENSE_PRIVATE_KEY_ECDSA` ناقص أو غلط | `npx wrangler secret put LICENSE_PRIVATE_KEY_ECDSA` وبعدها أعد النشر |
| `429` «طلبات كثيرة» | rate limit | استنى دقيقة وجرّب تاني |
| مفيش شبكة خالص | البرنامج شغال أوفلاين بالمهلة الموقّعة (١٠ أيام افتراضي) | مش عطل. لو استمر، شوف DNS/بروكسي عند العميل |
| البرنامج فاتح والكتابة مقفولة والعميل مستعجل | وضع القراءة | `ALLAM_LICENSE_NO_BLOCK=1` في بيئة الجهاز (البانرات بتفضل)، وبعدها صلّح الترخيص وامسح المتغير |

قبل أي رد للعميل: خد `serial` + `fingerprint` من شاشة التفعيل، ودوّر بيهم في `/v1/admin/log`
— كل محاولة فاشلة بتتسجل بسببها (`invalid_code`، `device_limit:1/1`، `fingerprint_mismatch`…)،
فمش محتاج تخمّن.
