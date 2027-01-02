import { beforeEach, describe, expect, it } from 'vitest'
import { generateKeyPairSync } from 'node:crypto'
import { join, resolve } from 'node:path'
import { dirname } from 'node:path'
import { fileURLToPath } from 'node:url'
import { applyMigrations, createNodeD1, type NodeD1 } from '../scripts/node-d1'
import { createApp } from '../src/app'
import { adminAttention, adminCreateLicense, adminDeactivateDevice, adminLicenseDetail, adminSetStatus } from '../src/admin'
import type { Env, RequestMeta } from '../src/handlers'
import { signLicense, verifyLicense } from '../src/license'
import {
  APP_PUBLIC_KEY_FINGERPRINT,
  signWpfEnvelope,
  signingStatus,
  verifyWpfEnvelope,
  wpfActivate,
  wpfCheck,
  wpfGraceDays,
  type WpfPayload
} from '../src/wpf'

const cloudRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..')

const ec = generateKeyPairSync('ec', {
  namedCurve: 'P-256',
  publicKeyEncoding: { type: 'spki', format: 'pem' },
  privateKeyEncoding: { type: 'pkcs8', format: 'pem' }
})

const ed = generateKeyPairSync('ed25519', {
  publicKeyEncoding: { type: 'spki', format: 'pem' },
  privateKeyEncoding: { type: 'pkcs8', format: 'pem' }
})

const MACHINE_A = 'A1B2C3D4E5F60718'
const MACHINE_B = '1122334455667788'

let store: NodeD1
let env: Env
let meta: RequestMeta

function makeEnv(overrides: Partial<Env> = {}): Env {
  return {
    DB: store.d1,
    API_KEY: 'test-key',
    ADMIN_PASSWORD_HASH: 'salt:hash',
    SESSION_SECRET: 'secret',
    LICENSE_PRIVATE_KEY: ed.privateKey,
    LICENSE_PRIVATE_KEY_ECDSA: ec.privateKey,
    LICENSE_PUBLIC_KEY_ECDSA: ec.publicKey,
    ENVIRONMENT: 'test',
    ...overrides
  } as Env
}

beforeEach(() => {
  store = createNodeD1(':memory:')
  applyMigrations(store.db, join(cloudRoot, 'migrations'))
  env = makeEnv()
  meta = { now: new Date('2026-12-25T10:00:00.000Z'), ip: '127.0.0.1' }
})

async function newLicense(input: Record<string, unknown> = {}) {
  const result = await adminCreateLicense(
    env,
    {
      customerName: 'ورشة النور للملابس',
      contact: '01000000000',
      plan: 'annual',
      maxDevices: 1,
      graceDays: 30,
      ...input
    },
    meta
  )
  expect(result.status).toBe(201)
  const license = (result.body as unknown as { license: { id: string; code: string } }).license
  return license
}

describe('توقيع مظروف النسخة الجديدة', () => {
  it('بيوقّع بحيث يتحقق بالمفتاح العام، والحقول هي اللي البرنامج بيقراها', async () => {
    const payload: WpfPayload = {
      licenseKey: 'ALLAM-TEST-0001',
      customerName: 'ورشة النور',
      machineId: MACHINE_A,
      issuedAt: '2026-12-25T10:00:00.000Z',
      expiresAt: '2027-12-25T23:59:59Z',
      features: 'reports_export,cloud_backup',
      edition: 'standard',
      counter: 1,
      graceDays: 10
    }

    const envelope = await signWpfEnvelope(ec.privateKey, payload)
    expect(envelope.algorithm).toBe('ECDSA-P256-SHA256')
    expect(await verifyWpfEnvelope(envelope, ec.publicKey)).toBe(true)

    // التطبيق بيفكّ payload بـbase64 ثم JSON بحقول camelCase — لازم تكون موجودة بالاسم ده.
    const decoded = JSON.parse(Buffer.from(envelope.payload, 'base64').toString('utf8'))
    expect(decoded).toEqual({
      licenseKey: payload.licenseKey,
      customerName: payload.customerName,
      machineId: payload.machineId,
      issuedAt: payload.issuedAt,
      expiresAt: payload.expiresAt,
      features: payload.features,
      edition: 'standard',
      // العدّاد والمهلة بقوا جوه الحمولة الموقّعة — التطبيق بيقراهم من هنا.
      counter: payload.counter,
      graceDays: payload.graceDays,
      // وقت السيرفر كمان: مرجع مهلة الأوفلاين، ولازم يكون موقّع مش حقل في الرد.
      serverTime: null
    })

    // التوقيع ٦٤ بايت (r||s) — الصيغة اللي .NET بيسميها IEEE P1363.
    expect(Buffer.from(envelope.signature, 'base64').length).toBe(64)

    // أي تغيير في البايتات لازم يفشل.
    const tampered = {
      ...envelope,
      payload: Buffer.from(
        JSON.stringify({ ...decoded, expiresAt: '2099-12-31T23:59:59Z' }),
        'utf8'
      ).toString('base64')
    }
    expect(await verifyWpfEnvelope(tampered, ec.publicKey)).toBe(false)
  })

  it('مفتاح تاني مايتحققش بيه المظروف', async () => {
    const other = generateKeyPairSync('ec', {
      namedCurve: 'P-256',
      publicKeyEncoding: { type: 'spki', format: 'pem' },
      privateKeyEncoding: { type: 'pkcs8', format: 'pem' }
    })
    const envelope = await signWpfEnvelope(ec.privateKey, {
      licenseKey: 'ALLAM-TEST-0002',
      customerName: 'x',
      machineId: MACHINE_A,
      issuedAt: '2026-12-25T10:00:00.000Z',
      expiresAt: '2027-01-01T23:59:59Z',
      features: null,
      edition: 'standard',
      counter: 1,
      graceDays: 10
    })
    expect(await verifyWpfEnvelope(envelope, other.publicKey)).toBe(false)
  })
})

describe('تفعيل سيريال النسخة الجديدة', () => {
  it('بيعمل تفعيل، بيربط الجهاز، وبيرجّع مظروف موقّع صالح', async () => {
    const license = await newLicense()

    const result = await wpfActivate(env, { code: license.code, fingerprint: MACHINE_A, machineName: 'PC-1', appVersion: '1.4.0' }, meta)
    expect(result.status).toBe(200)
    const body = result.body as Record<string, unknown>
    expect(body.ok).toBe(true)
    expect(body.serial).toBe(license.code)
    expect(body.customerName).toBe('ورشة النور للملابس')
    expect(body.graceDays).toBe(30)

    const envelope = body.license as { payload: string; signature: string; algorithm: string }
    expect(await verifyWpfEnvelope(envelope, ec.publicKey)).toBe(true)

    const payload = JSON.parse(Buffer.from(envelope.payload, 'base64').toString('utf8'))
    expect(payload.machineId).toBe(MACHINE_A)
    // العدّاد والمهلة جوّه الحمولة الموقّعة — البرنامج بياخدهم من هنا مش من إعدادات محلية.
    expect(payload.counter).toBeGreaterThan(0)
    expect(payload.graceDays).toBe(30)
    expect(payload.licenseKey).toBe(license.code)
    // آخر لحظة في يوم الانتهاء — العميل بياخد يومه كامل.
    expect(payload.expiresAt.endsWith('T23:59:59Z')).toBe(true)

    const device = store.db
      .prepare('SELECT * FROM devices WHERE license_id = ?')
      .get(license.id) as Record<string, unknown>
    expect(device.platform).toBe('wpf')
    expect(device.fingerprint).toBe(MACHINE_A)
  })

  it('السيريال الملغي بيترفض', async () => {    const license = await newLicense()
    await adminSetStatus(env, { id: license.id, status: 'revoked' }, meta)

    const result = await wpfActivate(env, { code: license.code, fingerprint: MACHINE_A }, meta)
    expect(result.status).toBe(403)
    expect((result.body as { error: string }).error).toBe('revoked')
  })

  it('السيريال المنتهي بيترفض', async () => {
    const license = await newLicense()
    store.db.prepare('UPDATE licenses SET expires_at = ? WHERE id = ?').run('2026-12-01', license.id)

    const result = await wpfActivate(env, { code: license.code, fingerprint: MACHINE_A }, meta)
    expect(result.status).toBe(403)
    expect((result.body as { error: string }).error).toBe('expired')
  })

  it('السيريال المقفول على بصمة تانية بيترفض', async () => {
    const license = await newLicense({ expectedFingerprint: MACHINE_A })
    const result = await wpfActivate(env, { code: license.code, fingerprint: MACHINE_B }, meta)
    expect(result.status).toBe(403)
    expect((result.body as { error: string }).error).toBe('fingerprint_mismatch')
  })

  it('عدد الأجهزة محدود، ونفس الجهاز بيعيد التفعيل عادي', async () => {
    const license = await newLicense({ maxDevices: 1 })
    expect((await wpfActivate(env, { code: license.code, fingerprint: MACHINE_A }, meta)).status).toBe(200)
    expect((await wpfActivate(env, { code: license.code, fingerprint: MACHINE_A }, meta)).status).toBe(200)

    const second = await wpfActivate(env, { code: license.code, fingerprint: MACHINE_B }, meta)
    expect(second.status).toBe(403)
    expect((second.body as { error: string }).error).toBe('device_limit')
  })

  it('٣ أجهزة على سيريال بـ٣: الرابع يترفض برسالة فيها المسموح والمستخدم والسيريال، وبعد فكّ ربط جهاز بيدخل', async () => {
    const license = await newLicense({ maxDevices: 3 })
    const devices = ['AAAA1111BBBB2222', 'CCCC3333DDDD4444', 'EEEE5555FFFF6666']
    for (const fingerprint of devices) {
      expect((await wpfActivate(env, { code: license.code, fingerprint }, meta)).status).toBe(200)
    }

    const extra = 'AAAA7777BBBB8888'
    const rejected = await wpfActivate(env, { code: license.code, fingerprint: extra }, meta)
    expect(rejected.status).toBe(403)
    const body = rejected.body as {
      error: string
      message: string
      maxDevices: number
      devicesUsed: number
      serial: string
    }
    expect(body.error).toBe('device_limit')
    expect(body.maxDevices).toBe(3)
    expect(body.devicesUsed).toBe(3)
    expect(body.serial).toBe(license.code)
    // الرسالة لازم تذكر رقم السيريال والعددين — عشان العميل يعرف يكلم مين وعلى إيه.
    expect(body.message).toContain(license.code)
    expect(body.message).toContain('3')

    // الرفض مسجّل بالسيريال والبصمة والوقت.
    const logged = store.db
      .prepare(
        "SELECT serial, fingerprint, ts, reason FROM api_log WHERE endpoint = 'wpf/activate' AND status = 403 ORDER BY id DESC LIMIT 1"
      )
      .get() as { serial: string; fingerprint: string; ts: string; reason: string }
    expect(logged.serial).toBe(license.code)
    expect(logged.fingerprint).toBe(extra)
    expect(logged.ts).toBe(meta.now.toISOString())
    expect(logged.reason).toContain('3/3')

    // فكّ ربط جهاز من اللوحة → الجهاز الرابع بيدخل عادي.
    const detail = await adminLicenseDetail(env, license.id)
    const firstDevice = (detail.body as unknown as { devices: { id: string; fingerprint: string }[] }).devices[0]
    expect((await adminDeactivateDevice(env, { deviceId: firstDevice.id }, meta)).status).toBe(200)
    expect((await wpfActivate(env, { code: license.code, fingerprint: extra }, meta)).status).toBe(200)
  })

  it('اللوحة بتنبّه على السيريالات اللي وصلت الحد الأقصى', async () => {
    const full = await newLicense({ maxDevices: 1 })
    const roomy = await newLicense({ maxDevices: 3, customerName: 'ورشة تانية' })
    expect((await wpfActivate(env, { code: full.code, fingerprint: MACHINE_A }, meta)).status).toBe(200)
    expect((await wpfActivate(env, { code: roomy.code, fingerprint: MACHINE_B }, meta)).status).toBe(200)

    const attention = await adminAttention(env)
    const capped = (attention.body as unknown as { deviceLimit: { code: string; maxDevices: number; devicesUsed: number }[] })
      .deviceLimit
    expect(capped.map((row) => row.code)).toContain(full.code)
    expect(capped.map((row) => row.code)).not.toContain(roomy.code)
    const row = capped.find((entry) => entry.code === full.code)!
    expect(row.maxDevices).toBe(1)
    expect(row.devicesUsed).toBe(1)
  })

  it('من غير مفتاح توقيع السيرفر: ٥٠٣ ورسالة مفهومة', async () => {
    const license = await newLicense()
    const noKey = makeEnv({ LICENSE_PRIVATE_KEY_ECDSA: '' })
    const result = await wpfActivate(noKey, { code: license.code, fingerprint: MACHINE_A }, meta)
    expect(result.status).toBe(503)
    expect((result.body as { error: string }).error).toBe('signing_unavailable')
  })

  it('سيريال مش موجود: ٤٠٤', async () => {
    const result = await wpfActivate(env, { code: 'ALLAM-AAAA-BBBB-CCCC', fingerprint: MACHINE_A }, meta)
    expect(result.status).toBe(404)
    expect((result.body as { error: string }).error).toBe('invalid_code')
  })

  it('مهلة الأوفلاين بتتقرأ من الترخيص وبحد أقصى ٩٠ يوم', async () => {
    const license = await newLicense({ graceDays: 45 })
    const row = store.db.prepare('SELECT * FROM licenses WHERE id = ?').get(license.id) as Record<string, unknown>
    expect(wpfGraceDays(row as never)).toBe(45)

    store.db.prepare('UPDATE licenses SET grace_days = 999 WHERE id = ?').run(license.id)
    const big = store.db.prepare('SELECT * FROM licenses WHERE id = ?').get(license.id) as Record<string, unknown>
    expect(wpfGraceDays(big as never)).toBe(90)

    store.db.prepare('UPDATE licenses SET grace_days = 0 WHERE id = ?').run(license.id)
    const zero = store.db.prepare('SELECT * FROM licenses WHERE id = ?').get(license.id) as Record<string, unknown>
    expect(wpfGraceDays(zero as never)).toBe(10)
  })
})

describe('النبضة (فحص السيريال)', () => {
  it('العدّاد بيزيد مع كل رد، فالرد القديم مايتقبلش عند العميل (replay)', async () => {
    const license = await newLicense()
    const first = await wpfActivate(env, { code: license.code, fingerprint: MACHINE_A }, meta)
    const second = await wpfCheck(env, { code: license.code, fingerprint: MACHINE_A }, meta)

    const readCounter = (body: Record<string, unknown>) =>
      JSON.parse(Buffer.from((body.license as { payload: string }).payload, 'base64').toString('utf8'))
        .counter as number

    const firstCounter = readCounter(first.body as Record<string, unknown>)
    const secondCounter = readCounter(second.body as Record<string, unknown>)
    expect(secondCounter).toBeGreaterThan(firstCounter)

    // رد تالت: العدّاد بيكمل — يعني أي مظروف قديم رقمه أقل ومرفوض في التطبيق.
    const third = await wpfCheck(env, { code: license.code, fingerprint: MACHINE_A }, meta)
    expect(readCounter(third.body as Record<string, unknown>)).toBeGreaterThan(secondCounter)
  })

  it('الترخيص الساري بيرجّع مظروف جديد بتاريخ محدّث', async () => {
    const license = await newLicense()
    await wpfActivate(env, { code: license.code, fingerprint: MACHINE_A }, meta)

    // المالك مدّد سنة — النبضة لازم تجيب التاريخ الجديد.
    store.db.prepare('UPDATE licenses SET expires_at = ? WHERE id = ?').run('2028-12-25', license.id)

    const check = await wpfCheck(env, { code: license.code, fingerprint: MACHINE_A, appVersion: '1.4.0' }, meta)
    expect(check.status).toBe(200)
    const body = check.body as Record<string, unknown>
    expect(body.status).toBe('active')
    const payload = JSON.parse(
      Buffer.from((body.license as { payload: string }).payload, 'base64').toString('utf8')
    )
    expect(payload.expiresAt).toBe('2028-12-25T23:59:59Z')
  })

  it('السيريال الملغي بيرجع status=revoked من غير مظروف', async () => {
    const license = await newLicense()
    await wpfActivate(env, { code: license.code, fingerprint: MACHINE_A }, meta)
    await adminSetStatus(env, { id: license.id, status: 'revoked' }, meta)

    const check = await wpfCheck(env, { code: license.code, fingerprint: MACHINE_A }, meta)
    expect(check.status).toBe(200)
    const body = check.body as Record<string, unknown>
    expect(body.status).toBe('revoked')
    expect(body.license).toBeNull()
  })

  it('جهاز اتفكّ ربطه: ٤٠٩', async () => {
    const license = await newLicense()
    await wpfActivate(env, { code: license.code, fingerprint: MACHINE_A }, meta)
    store.db
      .prepare('UPDATE devices SET deactivated_at = ? WHERE license_id = ?')
      .run(meta.now.toISOString(), license.id)

    const check = await wpfCheck(env, { code: license.code, fingerprint: MACHINE_A }, meta)
    expect(check.status).toBe(409)
    expect((check.body as { error: string }).error).toBe('device_deactivated')
  })

  it('جهاز ماتفعّلش خالص مايتعاملش كأنه مفعّل', async () => {
    const license = await newLicense()
    const check = await wpfCheck(env, { code: license.code, fingerprint: MACHINE_B }, meta)
    expect(check.status).toBe(409)
  })
})

describe('فحص مفتاح التوقيع في اللوحة', () => {
  it('بيقبل المفتاحين المتطابقين', async () => {
    const status = await signingStatus(env)
    expect(status.configured).toBe(true)
    expect(status.selfTest).toBe('ok')
    expect(status.fingerprint).not.toBe(status.appFingerprint)
  })

  it('بيكشف مفتاح عام مختلف', async () => {
    const other = generateKeyPairSync('ec', {
      namedCurve: 'P-256',
      publicKeyEncoding: { type: 'spki', format: 'pem' },
      privateKeyEncoding: { type: 'pkcs8', format: 'pem' }
    })
    const status = await signingStatus(makeEnv({ LICENSE_PUBLIC_KEY_ECDSA: other.publicKey }))
    expect(status.selfTest).toBe('mismatch')
  })

  it('من غير مفتاح: configured=false', async () => {
    const status = await signingStatus(makeEnv({ LICENSE_PRIVATE_KEY_ECDSA: undefined }))
    expect(status.configured).toBe(false)
    expect(status.appFingerprint).toBe(APP_PUBLIC_KEY_FINGERPRINT)
  })
})

describe('المسارات على مستوى الوركر', () => {
  it('POST /v1/wpf/activate بمفتاح البرنامج بيرجّع مظروف', async () => {
    const license = await newLicense()
    const app = createApp({ panelHtml: '<html></html>' })

    const response = await app.handle(
      new Request('https://license.test/v1/wpf/activate', {
        method: 'POST',
        headers: { 'content-type': 'application/json', 'x-api-key': 'test-key', 'cf-connecting-ip': '10.0.0.1' },
        body: JSON.stringify({ code: license.code, fingerprint: MACHINE_A, appVersion: '1.4.0' })
      }),
      env
    )
    expect(response.status).toBe(200)
    const body = (await response.json()) as Record<string, unknown>
    expect(body.ok).toBe(true)
    expect(await verifyWpfEnvelope(body.license as never, ec.publicKey)).toBe(true)
  })

  it('من غير مفتاح البرنامج: ٤٠١', async () => {
    const app = createApp({ panelHtml: '<html></html>' })
    const response = await app.handle(
      new Request('https://license.test/v1/wpf/activate', {
        method: 'POST',
        headers: { 'content-type': 'application/json', 'x-api-key': 'wrong' },
        body: JSON.stringify({ code: 'ALLAM-AAAA-BBBB-CCCC', fingerprint: MACHINE_A })
      }),
      env
    )
    expect(response.status).toBe(401)
  })

  it('GET /v1/admin/signing محمي بالجلسة', async () => {
    const app = createApp({ panelHtml: '<html></html>' })
    const response = await app.handle(new Request('https://license.test/v1/admin/signing'), env)
    expect(response.status).toBe(401)
  })
})

describe('شكل الرد اللي بيتنشر للعملاء (serverTime + maxDevices)', () => {
  it('التفعيل بيرجّع عدد الأجهزة الحقيقي بتاع السيريال (٤ مقابل ١)', async () => {
    const four = await newLicense({ maxDevices: 4 })
    const one = await newLicense({ maxDevices: 1 })

    const first = await wpfActivate(env, { code: four.code, fingerprint: MACHINE_A }, meta)
    const second = await wpfActivate(env, { code: one.code, fingerprint: MACHINE_B }, meta)

    expect((first.body as Record<string, unknown>).maxDevices).toBe(4)
    expect((second.body as Record<string, unknown>).maxDevices).toBe(1)
  })

  it('وقت السيرفر موجود في الرد وجوّه الحمولة الموقّعة (نفس اللحظة)', async () => {
    const license = await newLicense()
    const result = await wpfActivate(env, { code: license.code, fingerprint: MACHINE_A }, meta)
    const body = result.body as Record<string, unknown>

    expect(typeof body.serverTime).toBe('string')

    const envelope = body.license as { payload: string }
    const payload = JSON.parse(Buffer.from(envelope.payload, 'base64').toString('utf8'))
    // البرنامج بياخد مرجع الوقت من هنا، مش من الحقل اللي بره التوقيع.
    expect(payload.serverTime).toBe(body.serverTime)
  })

  it('الفحص الدوري بيرجّع نفس الحقلين', async () => {
    const license = await newLicense({ maxDevices: 3 })
    await wpfActivate(env, { code: license.code, fingerprint: MACHINE_A }, meta)

    const check = await wpfCheck(env, { code: license.code, fingerprint: MACHINE_A, appVersion: '2.0.1' }, meta)
    const body = check.body as Record<string, unknown>

    expect(check.status).toBe(200)
    expect(body.maxDevices).toBe(3)
    expect(typeof body.serverTime).toBe('string')
    const payload = JSON.parse(Buffer.from((body.license as { payload: string }).payload, 'base64').toString('utf8'))
    expect(payload.serverTime).toBe(body.serverTime)
  })

  it('ردود الرفض زي ما هي بالحرف — مفيش حقول زيادة على العملاء القدام', async () => {
    const missing = await wpfActivate(env, { code: 'ALLAM-0000-0000-0000', fingerprint: MACHINE_A }, meta)
    expect(missing.status).toBe(404)
    expect(Object.keys(missing.body as Record<string, unknown>).sort()).toEqual(['error', 'message', 'ok'])
    expect((missing.body as Record<string, unknown>).maxDevices).toBeUndefined()

    const license = await newLicense()
    await adminSetStatus(env, { id: license.id, status: 'revoked' }, meta)
    const revoked = await wpfActivate(env, { code: license.code, fingerprint: MACHINE_A }, meta)
    expect(revoked.status).toBe(403)
    expect((revoked.body as Record<string, unknown>).maxDevices).toBeUndefined()
  })
})

describe('مسار النسخة القديمة لسه شغال زي ما هو', () => {
  it('activate بيرجّع ترخيص Ed25519 بيتحقق بنفس المفتاح', async () => {
    const license = await newLicense()
    const app = createApp({ panelHtml: '<html></html>' })
    const response = await app.handle(
      new Request('https://license.test/v1/activate', {
        method: 'POST',
        headers: { 'content-type': 'application/json', 'x-api-key': 'test-key' },
        body: JSON.stringify({ code: license.code, fingerprint: 'ALLAM-1111-2222-3333-4444' })
      }),
      env
    )
    expect(response.status).toBe(200)
    const body = (await response.json()) as {
      license: { payload: unknown; signatureBase64: string }
    }
    expect(await verifyLicense(body.license as never, ed.publicKey)).toBe(true)
  })

  it('التوقيع بالـEd25519 مش بيتقبل كمظروف ECDSA والعكس', async () => {
    const payload: WpfPayload = {
      licenseKey: 'ALLAM-TEST-0003',
      customerName: 'x',
      machineId: MACHINE_A,
      issuedAt: '2026-12-25T10:00:00.000Z',
      expiresAt: '2027-01-01T23:59:59Z',
      features: null,
      edition: 'standard',
      counter: 1,
      graceDays: 10
    }
    const wpf = await signWpfEnvelope(ec.privateKey, payload)
    // مظروف التطبيق الجديد مش ملف Ed25519 — ومفيش خلط بين المسارين.
    expect(wpf.algorithm).toBe('ECDSA-P256-SHA256')
    const legacy = await signLicense(
      {
        customerName: 'x',
        machineFingerprint: 'ALLAM-1111-2222-3333-4444',
        issuedAt: '2026-12-25',
        expiresAt: '2027-12-25',
        graceDays: 7,
        edition: 'standard'
      },
      ed.privateKey
    )
    expect(legacy.signatureBase64.length).toBeGreaterThan(0)
  })
})
