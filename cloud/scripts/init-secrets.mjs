#!/usr/bin/env node
/**
 * توليد أسرار سيرفر التراخيص مرة واحدة.
 *
 *   node cloud/scripts/init-secrets.mjs --out-dir /workspace/allam-license-keys
 *
 * بيطلع:
 *   private.pem      مفتاح Ed25519 الخاص (النسخة القديمة) — سر، بره الريبو
 *   public.pem       المفتاح العام المقابل (بيتحط في البرنامج القديم)
 *   ecdsa-private.pem  مفتاح ECDSA P-256 الخاص (النسخة الجديدة) — سر، بره الريبو
 *   ecdsa-public.pem   المفتاح العام المقابل (نفس المفتاح المدمج في AllamErp)
 *   admin-password.txt  كلمة سر لوحة الإدارة (تتقرأ مرة وتتحفظ)
 *   cloud/.dev.vars  ملف الأسرار للتشغيل المحلي (مستثني في .gitignore)
 *
 * لو المالك عنده مفتاح ECDSA بالفعل (فولدر لوحة AllamErp.LicenseWeb فيه
 * license-private-key.pem)، بيدّيه للاسكربت عشان يتحوّل PKCS#8 ويتحط في الأسرار:
 *
 *   node cloud/scripts/init-secrets.mjs --ecdsa-private-key C:\AllamKeys\license-private-key.pem
 *
 * أو يطلعه من اللوحة نفسها:
 *   AllamErp.LicenseWeb.exe --export-server-key C:\AllamKeys\server-key.pem
 */
import { createPrivateKey, createPublicKey, generateKeyPairSync, randomBytes, createHash } from 'node:crypto'
import { existsSync, mkdirSync, readFileSync, writeFileSync, chmodSync } from 'node:fs'
import { resolve, join } from 'node:path'

function getArg(flag, fallback) {
  const index = process.argv.indexOf(flag)
  return index === -1 ? fallback : process.argv[index + 1]
}

const outDir = resolve(getArg('--out-dir', './license-keys'))
const devVarsPath = resolve(getArg('--dev-vars', join(process.cwd(), 'cloud', '.dev.vars')))
const ecdsaSource = getArg('--ecdsa-private-key', null)

mkdirSync(outDir, { recursive: true })

const { publicKey, privateKey } = generateKeyPairSync('ed25519', {
  publicKeyEncoding: { type: 'spki', format: 'pem' },
  privateKeyEncoding: { type: 'pkcs8', format: 'pem' }
})

writeFileSync(join(outDir, 'public.pem'), publicKey, 'utf8')
writeFileSync(join(outDir, 'private.pem'), privateKey, { encoding: 'utf8', mode: 0o600 })
chmodSync(join(outDir, 'private.pem'), 0o600)

// ---- مفتاح النسخة الجديدة (ECDSA P-256) ----
let ecdsaPrivatePem
if (ecdsaSource) {
  if (!existsSync(ecdsaSource)) {
    console.error(`مش لاقي المفتاح: ${ecdsaSource}`)
    process.exit(1)
  }
  // يقبل SEC1 (BEGIN EC PRIVATE KEY) أو PKCS#8 — وبيطلع PKCS#8 لأن WebCrypto بيطلب كده.
  const imported = createPrivateKey(readFileSync(ecdsaSource, 'utf8'))
  if (imported.asymmetricKeyType !== 'ec') {
    console.error('المفتاح ده مش ECDSA — لازم يكون مفتاح الترخيص بتاع AllamErp (P-256).')
    process.exit(1)
  }
  ecdsaPrivatePem = imported.export({ type: 'pkcs8', format: 'pem' })
} else {
  const pair = generateKeyPairSync('ec', {
    namedCurve: 'P-256',
    publicKeyEncoding: { type: 'spki', format: 'pem' },
    privateKeyEncoding: { type: 'pkcs8', format: 'pem' }
  })
  ecdsaPrivatePem = pair.privateKey
}

const ecdsaPublicPem = createPublicKey(ecdsaPrivatePem).export({ type: 'spki', format: 'pem' })
writeFileSync(join(outDir, 'ecdsa-private.pem'), ecdsaPrivatePem, { encoding: 'utf8', mode: 0o600 })
writeFileSync(join(outDir, 'ecdsa-public.pem'), ecdsaPublicPem, 'utf8')
chmodSync(join(outDir, 'ecdsa-private.pem'), 0o600)

const ecdsaFingerprint = createHash('sha256')
  .update(createPublicKey(ecdsaPrivatePem).export({ type: 'spki', format: 'der' }))
  .digest('hex')

const apiKey = randomBytes(24).toString('hex')
const sessionSecret = randomBytes(32).toString('hex')
const adminPassword = randomBytes(18).toString('base64url')
const salt = randomBytes(12).toString('hex')
const adminHash = `${salt}:${createHash('sha256').update(`${salt}:${adminPassword}`).digest('hex')}`

writeFileSync(join(outDir, 'admin-password.txt'), `${adminPassword}\n`, {
  encoding: 'utf8',
  mode: 0o600
})
writeFileSync(join(outDir, 'api-key.txt'), `${apiKey}\n`, { encoding: 'utf8', mode: 0o600 })

const oneLine = (pem) => pem.replace(/-----[^-]+-----/g, '').replace(/\s+/g, '')

const devVars = [
  `API_KEY="${apiKey}"`,
  `ADMIN_PASSWORD_HASH="${adminHash}"`,
  `SESSION_SECRET="${sessionSecret}"`,
  `LICENSE_PRIVATE_KEY="${oneLine(privateKey)}"`,
  `LICENSE_PRIVATE_KEY_ECDSA="${oneLine(ecdsaPrivatePem)}"`,
  `LICENSE_PUBLIC_KEY_ECDSA="${oneLine(ecdsaPublicPem)}"`,
  ''
].join('\n')
writeFileSync(devVarsPath, devVars, 'utf8')

console.log('تم توليد الأسرار.')
console.log('')
console.log('المفتاح العام للنسخة القديمة (Ed25519):')
console.log(publicKey.trim())
console.log('')
console.log('المفتاح العام للنسخة الجديدة (ECDSA P-256):')
console.log(ecdsaPublicPem.trim())
console.log('')
console.log(`بصمة مفتاح النسخة الجديدة: ${ecdsaFingerprint}`)
console.log('المفتاح المدمج في البرنامج بصمته: 8ba5814323f3442c8c93fabbaf78347ba7fba95097fb9966d67a59ef0f259c87')
console.log(
  ecdsaFingerprint === '8ba5814323f3442c8c93fabbaf78347ba7fba95097fb9966d67a59ef0f259c87'
    ? '✅ المفتاحين متطابقين — السيريالات هتتقبل عند العميل.'
    : '⚠️ المفتاح مختلف عن المفتاح المدمج في البرنامج — التفعيل هيرفض (license.signature). راجع cloud/README.md.'
)
console.log('')
console.log(`المفتاح الخاص (القديم): ${join(outDir, 'private.pem')}  (سر — ميتحطش في الريبو)`)
console.log(`المفتاح الخاص (الجديد): ${join(outDir, 'ecdsa-private.pem')}  (سر — ميتحطش في الريبو)`)
console.log(`كلمة سر اللوحة: ${join(outDir, 'admin-password.txt')}`)
console.log(`مفتاح البرنامج (API_KEY): ${join(outDir, 'api-key.txt')}`)
console.log(`ملف أسرار التطوير المحلي: ${devVarsPath}`)
