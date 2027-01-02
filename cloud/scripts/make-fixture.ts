/**
 * بيولّد عيّنة مظروف حقيقية بمفتاح مؤقت — عشان اختبار الـ.NET يتأكد إن التطبيق
 * بيقرا بالظبط اللي الوركر بيوقّعه (نفس الـbase64 ونفس حقول LicensePayload).
 *
 *   npx tsx scripts/make-fixture.ts
 *
 * المفتاح الخاص المؤقت بيتولّد في الذاكرة ومش بيتحفظ في أي مكان — العيّنة فيها
 * المفتاح العام والتوقيع بس، ومفيش أي سر فيها.
 */
import { generateKeyPairSync } from 'node:crypto'
import { mkdirSync, writeFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { signWpfEnvelope, type WpfPayload } from '../src/wpf'

const here = dirname(fileURLToPath(import.meta.url))
const repoRoot = resolve(here, '..', '..')
const outDir = join(repoRoot, 'tests', 'AllamErp.Integration.Tests', 'Fixtures')

const ec = generateKeyPairSync('ec', {
  namedCurve: 'P-256',
  publicKeyEncoding: { type: 'spki', format: 'pem' },
  privateKeyEncoding: { type: 'pkcs8', format: 'pem' }
})

const payload: WpfPayload = {
  licenseKey: 'ALLAM-7K3M-9QRT-2WXZ',
  customerName: 'ورشة النور للملابس',
  machineId: 'A1B2C3D4E5F60718',
  issuedAt: '2026-12-25T10:00:00.000Z',
  expiresAt: '2027-12-25T23:59:59Z',
  features: 'reports_export,cloud_backup',
  edition: 'standard',
  counter: 1,
  graceDays: 10,
  // وقت السيرفر جوّه الحمولة الموقّعة زي الإنتاج بالظبط (مش null).
  serverTime: '2026-12-25T10:00:00.000Z'
}

const envelope = await signWpfEnvelope(ec.privateKey, payload)

const fixture = {
  note:
    'مولّد بـ cloud/scripts/make-fixture.ts من نفس كود توقيع الوركر (WebCrypto ECDSA P-256). ' +
    'مفيش أي مفتاح خاص هنا — المفتاح اللي وقّع اترمي بعد التوليد.',
  algorithm: envelope.algorithm,
  publicKeyPem: ec.publicKey,
  machineId: payload.machineId,
  licenseKey: payload.licenseKey,
  customerName: payload.customerName,
  expiresAt: payload.expiresAt,
  features: payload.features,
  envelope: {
    payload: envelope.payload,
    signature: envelope.signature,
    algorithm: envelope.algorithm
  }
}

mkdirSync(outDir, { recursive: true })
const outPath = join(outDir, 'cloud-license-envelope.json')
writeFileSync(outPath, `${JSON.stringify(fixture, null, 2)}\n`, 'utf8')
console.log(`اتكتبت العيّنة: ${outPath}`)
console.log(`بصمة المفتاح العام: ${envelope.algorithm}`)
