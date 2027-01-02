/**
 * تفعيل نسخة سطح المكتب الجديدة (AllamErp — C#/.NET/WPF) بسيريال سحابي.
 *
 * الفكرة:
 *  - المالك بيولّد سيريال من اللوحة (ALLAM-XXXX-XXXX-XXXX) بخطة واسم عميل وتاريخ انتهاء.
 *  - البرنامج بيبعت السيريال + بصمة الجهاز، والسيرفر بيرد بمظروف موقّع (ECDSA P-256)
 *    بنفس صيغة LicenseEnvelope اللي التطبيق بيتحقق منها أوفلاين.
 *  - بعد كده البرنامج شغال أوفلاين لمهلة السماح (grace_days)، وبيبعت نبضة كل ٦ ساعات
 *    لما النت يبقى موجود. النبضة بتجيب مظروف جديد (تمديد) أو بتقول «ملغي/موقوف/منتهي».
 *  - السيرفر مش موجود ≠ السيرفر رفض: أي فشل شبكة مش بيأثر على الترخيص المحلي.
 *
 * التوقيع لازم يطابق بالحرف اللي التطبيق بيقراه:
 *   LicenseService.VerifyEnvelope → LicenseEnvelope { payload, signature, algorithm }
 *   payload = base64(UTF-8 JSON) بحقول LicensePayload (camelCase) بالترتيب تحت
 *   signature = base64(raw r||s — IEEE P1363) وهو اللي WebCrypto بيرجّعه
 */

import {
  countActiveDevices,
  findDevice,
  getLicenseByCode,
  getLicenseById,
  insertDevice,
  licenseFeatures,
  logRequest,
  touchDevice,
  type LicenseRow
} from './db'
import {
  normalizeActivationCode,
  normalizeFingerprint,
  type ApiResult,
  type Env,
  type RequestMeta
} from './handlers'

/** نفس القيمة اللي في LicenseEnvelope.Algorithm على جانب التطبيق. */
export const WPF_ALGORITHM = 'ECDSA-P256-SHA256'

/** مهلة الأوفلاين الافتراضية لسيريال جديد — قرار المالك: ١٠ أيام. */
export const WPF_DEFAULT_GRACE_DAYS = 10
export const WPF_MAX_GRACE_DAYS = 90

/** الترخيص الدائم: نفس التاريخ البعيد اللي البرنامج بيعتبره «سريان مفتوح». */
export const WPF_PERPETUAL_EXPIRES_AT = '2099-12-31T23:59:59Z'

/**
 * بصمة المفتاح العام المدمج في البرنامج (SHA-256 لـSubjectPublicKeyInfo DER).
 * اللوحة بتقارنها بمفتاح السيرفر عشان تعرف إن التوقيع هيتقبل عند العميل قبل أي بيعة.
 */
export const APP_PUBLIC_KEY_FINGERPRINT =
  '8ba5814323f3442c8c93fabbaf78347ba7fba95097fb9966d67a59ef0f259c87'

/**
 * البصمات اللي البرنامج بيثق فيها فعلاً. البرنامج بيقرا مفتاحين (LicenseKeys.TrustedPublicKeys):
 * مفتاح اللوحة الأوفلاين المدمج في البرنامج، ومفتاح السيرفر اللي في wrangler.toml
 * (ServerPublicKeyPem). أي واحد فيهم مقبول عند العميل، فمقارنة اللوحة بمفتاح واحد
 * كانت بتطلع إنذار أحمر كاذب كل مرة السيرفر بيوقّع بمفتاحه.
 */
export const SERVER_PUBLIC_KEY_FINGERPRINT =
  'bc1ae159d2f40397dd7f76d6c3aa24f6337910cf62fce6267356316478512f2b'

export const TRUSTED_APP_FINGERPRINTS: string[] = [
  APP_PUBLIC_KEY_FINGERPRINT,
  SERVER_PUBLIC_KEY_FINGERPRINT
]

export interface WpfPayload {
  licenseKey: string
  customerName: string
  machineId: string
  issuedAt: string
  expiresAt: string
  features: string | null
  edition: string
  /** عدّاد توقيع متزايد لكل ترخيص — البرنامج بيرفض أي مظروف رقمه مش أكبر من اللي قبله. */
  counter: number
  /** مهلة الأوفلاين الموقّعة — البرنامج بياخدها من هنا مش من إعدادات محلية. */
  graceDays: number
  /**
   * وقت السيرفر **جوّه الحمولة الموقّعة**. البرنامج بياخده كمرجع الوقت (AnchorUtc)
   * بدل حقل serverTime اللي في الرد، لأن الرد نفسه مش موقّع: قبل كده أي حد بيكسر
   * الاتصال ويغيّر serverTime كان بيحرّك مرجع الوقت من غير ما يلمس التوقيع.
   * اختياري لأن المظاريف القديمة (قبل الإضافة) مفيهاش الحقل، والتطبيق بيرجع
   * لحقل الرد في الحالة دي بس.
   */
  serverTime?: string
}

export interface WpfEnvelope {
  payload: string
  signature: string
  algorithm: string
}

function pemBody(pem: string): Uint8Array {
  const body = pem
    .replace(/-----BEGIN [^-]+-----/g, '')
    .replace(/-----END [^-]+-----/g, '')
    .replace(/\s+/g, '')
  const binary = atob(body)
  const bytes = new Uint8Array(binary.length)
  for (let i = 0; i < binary.length; i += 1) bytes[i] = binary.charCodeAt(i)
  return bytes
}

function bytesToBase64(bytes: Uint8Array): string {
  let binary = ''
  for (let i = 0; i < bytes.length; i += 1) binary += String.fromCharCode(bytes[i] as number)
  return btoa(binary)
}

function base64ToBytes(value: string): Uint8Array {
  const binary = atob(value.replace(/\s+/g, ''))
  const bytes = new Uint8Array(binary.length)
  for (let i = 0; i < binary.length; i += 1) bytes[i] = binary.charCodeAt(i)
  return bytes
}

/**
 * السلسلة اللي بتتوقّع — ترتيب الحقول ثابت عن قصد.
 * التطبيق مش بيعيد بناء السلسلة (بيتحقق على نفس البايتات اللي وصلته)،
 * بس الثبات بيمنع أي اختلاف بين السيرفر والاختبارات.
 */
export function canonicalWpfPayload(payload: WpfPayload): string {
  return JSON.stringify({
    licenseKey: payload.licenseKey,
    customerName: payload.customerName,
    machineId: payload.machineId,
    issuedAt: payload.issuedAt,
    expiresAt: payload.expiresAt,
    features: payload.features ?? null,
    edition: payload.edition ?? 'standard',
    counter: payload.counter,
    graceDays: payload.graceDays,
    // وقت السيرفر لازم يكون **جوّه** البايتات الموقّعة: التطبيق بياخده كمرجع للمهلة،
    // ولو فضل حقل في الرد بس، أي حد بيكسر الاتصال يغيّره من غير ما يكسر التوقيع.
    serverTime: payload.serverTime ?? null
  })
}

/** توقيع المظروف بالمفتاح الخاص (PKCS#8 PEM) — المفتاح ده سر في الوركر. */
export async function signWpfEnvelope(
  privateKeyPem: string,
  payload: WpfPayload
): Promise<WpfEnvelope> {
  const der = pemBody(privateKeyPem).buffer as ArrayBuffer
  const key = await crypto.subtle.importKey(
    'pkcs8',
    der,
    { name: 'ECDSA', namedCurve: 'P-256' },
    false,
    ['sign']
  )
  const json = canonicalWpfPayload(payload)
  const data = new TextEncoder().encode(json)
  const signature = await crypto.subtle.sign({ name: 'ECDSA', hash: 'SHA-256' }, key, data)
  return {
    payload: bytesToBase64(new TextEncoder().encode(json)),
    signature: bytesToBase64(new Uint8Array(signature)),
    algorithm: WPF_ALGORITHM
  }
}

/** فحص المظروف — مستخدم في الاختبارات وفي فحص «مفتاح السيرفر صح؟» جوه اللوحة. */
export async function verifyWpfEnvelope(
  envelope: WpfEnvelope,
  publicKeyPem: string
): Promise<boolean> {
  try {
    const der = pemBody(publicKeyPem).buffer as ArrayBuffer
    const key = await crypto.subtle.importKey(
      'spki',
      der,
      { name: 'ECDSA', namedCurve: 'P-256' },
      false,
      ['verify']
    )
    const signature = base64ToBytes(envelope.signature)
    const data = base64ToBytes(envelope.payload)
    return await crypto.subtle.verify(
      { name: 'ECDSA', hash: 'SHA-256' },
      key,
      signature.buffer as ArrayBuffer,
      data.buffer as ArrayBuffer
    )
  } catch {
    return false
  }
}

/** SHA-256 لمفتاح عام PEM (SPKI DER) — نفس اللي اللوحة بتعرضه واللي في التطبيق. */
export async function publicKeyFingerprint(publicKeyPem: string): Promise<string> {
  const digest = await crypto.subtle.digest('SHA-256', pemBody(publicKeyPem).buffer as ArrayBuffer)
  return Array.from(new Uint8Array(digest))
    .map((byte) => byte.toString(16).padStart(2, '0'))
    .join('')
}

/** مهلة الأوفلاين للسيريال: ١..٩٠ يوم، والافتراضي ٣٠. */
export function wpfGraceDays(license: LicenseRow): number {
  const raw = Number(license.grace_days ?? 0)
  if (!Number.isFinite(raw) || raw <= 0) return WPF_DEFAULT_GRACE_DAYS
  return Math.min(Math.floor(raw), WPF_MAX_GRACE_DAYS)
}

/** تاريخ الانتهاء بصيغة المظروف: آخر لحظة في اليوم، عشان العميل ياخد يومه كامل. */
export function wpfExpiresAt(license: LicenseRow): string {
  if (license.kind === 'perpetual' || !license.expires_at) return WPF_PERPETUAL_EXPIRES_AT
  const day = license.expires_at.slice(0, 10)
  return `${day}T23:59:59Z`
}

function wpfPayloadFor(
  license: LicenseRow,
  fingerprint: string,
  now: Date,
  counter: number
): WpfPayload {
  return {
    licenseKey: license.code,
    customerName: license.customer_name,
    machineId: fingerprint,
    issuedAt: now.toISOString(),
    expiresAt: wpfExpiresAt(license),
    features: licenseFeatures(license).join(',') || null,
    edition: license.edition || 'standard',
    counter,
    graceDays: wpfGraceDays(license),
    serverTime: now.toISOString()
  }
}

/**
 * بيزوّد عدّاد التوقيع ويقراه — أي مظروف جديد بياخد رقم أكبر من كل اللي قبله،
 * فالردود القديمة المحفوظة عند العميل (replay) بتبقى بلا قيمة.
 */
async function nextSignCounter(env: Env, licenseId: string): Promise<number> {
  await env.DB.prepare('UPDATE licenses SET sign_counter = sign_counter + 1 WHERE id = ?')
    .bind(licenseId)
    .run()
  const row = await env.DB.prepare('SELECT sign_counter FROM licenses WHERE id = ?')
    .bind(licenseId)
    .first<{ sign_counter: number }>()
  return Number(row?.sign_counter ?? 1)
}

function todayIso(now: Date): string {
  return now.toISOString().slice(0, 10)
}

function isExpired(license: LicenseRow, now: Date): boolean {
  if (license.kind === 'perpetual') return false
  if (!license.expires_at) return false
  return license.expires_at < todayIso(now)
}

function signingKey(env: Env): string | null {
  const key = env.LICENSE_PRIVATE_KEY_ECDSA
  return key && key.includes('BEGIN PRIVATE KEY') ? key : null
}

function signingUnavailable(): { status: number; body: ApiResult } {
  return {
    status: 503,
    body: {
      ok: false,
      error: 'signing_unavailable',
      message: 'مفتاح توقيع السيرفر مش متظبّط — المالك لازم يضيف المفتاح في الوركر الأول'
    }
  }
}

async function envelopeFor(
  env: Env,
  license: LicenseRow,
  fingerprint: string,
  now: Date
): Promise<WpfEnvelope | null> {
  const key = signingKey(env)
  if (!key) return null
  const counter = await nextSignCounter(env, license.id)
  return signWpfEnvelope(key, wpfPayloadFor(license, fingerprint, now, counter))
}

function licenseState(license: LicenseRow, now: Date): 'active' | 'revoked' | 'suspended' | 'expired' {
  if (license.status === 'revoked') return 'revoked'
  if (license.status === 'suspended') return 'suspended'
  if (isExpired(license, now)) return 'expired'
  return 'active'
}

const STATE_MESSAGES: Record<string, string> = {
  revoked: 'السيريال ده ملغي — كلّم المالك',
  suspended: 'السيريال موقوف مؤقتًا — كلّم المالك',
  expired: 'السيريال انتهت صلاحيته — جدّده من المالك'
}

export interface WpfActivateInput {
  code?: unknown
  fingerprint?: unknown
  machineName?: unknown
  appVersion?: unknown
}

/**
 * أول تفعيل: السيريال + بصمة الجهاز → مظروف موقّع مربوط بالجهاز.
 * نفس قواعد activate بتاعة النسخة القديمة (قفل البصمة، عدد الأجهزة، الحالة).
 */
export async function wpfActivate(
  env: Env,
  input: WpfActivateInput,
  meta: RequestMeta
): Promise<{ status: number; body: ApiResult }> {
  const code = typeof input.code === 'string' ? normalizeActivationCode(input.code) : null
  const fingerprint =
    typeof input.fingerprint === 'string' ? normalizeFingerprint(input.fingerprint) : null
  if (!code || !fingerprint) {
    return {
      status: 400,
      body: { ok: false, error: 'bad_request', message: 'السيريال أو بصمة الجهاز غير صحيحة' }
    }
  }

  if (!signingKey(env)) {
    await logRequest(env.DB, {
      ts: meta.now.toISOString(),
      endpoint: 'wpf/activate',
      fingerprint,
      ip: meta.ip,
      status: 503,
      reason: 'signing_key_missing'
    })
    return signingUnavailable()
  }

  const license = await getLicenseByCode(env.DB, code)
  if (!license) {
    await logRequest(env.DB, {
      ts: meta.now.toISOString(),
      endpoint: 'wpf/activate',
      fingerprint,
      ip: meta.ip,
      status: 404,
      reason: 'invalid_code'
    })
    return { status: 404, body: { ok: false, error: 'invalid_code', message: 'السيريال غير موجود' } }
  }

  const state = licenseState(license, meta.now)
  if (state !== 'active') {
    await logRequest(env.DB, {
      ts: meta.now.toISOString(),
      endpoint: 'wpf/activate',
      license_id: license.id,
      serial: license.code,
      fingerprint,
      ip: meta.ip,
      status: 403,
      reason: state
    })
    return {
      status: 403,
      body: { ok: false, error: state, message: STATE_MESSAGES[state] as string }
    }
  }

  const expected = license.expected_fingerprint ?? null
  if (expected && expected !== fingerprint) {
    await logRequest(env.DB, {
      ts: meta.now.toISOString(),
      endpoint: 'wpf/activate',
      license_id: license.id,
      serial: license.code,
      fingerprint,
      ip: meta.ip,
      status: 403,
      reason: 'fingerprint_mismatch'
    })
    return {
      status: 403,
      body: {
        ok: false,
        error: 'fingerprint_mismatch',
        message: 'السيريال مقفول على جهاز تاني — كلّم المالك يفكّ القفل'
      }
    }
  }

  const machineName = typeof input.machineName === 'string' ? input.machineName.slice(0, 120) : null
  const appVersion = typeof input.appVersion === 'string' ? input.appVersion.slice(0, 40) : null
  const nowIso = meta.now.toISOString()

  const existing = await findDevice(env.DB, license.id, fingerprint)
  if (existing) {
    await touchDevice(env.DB, existing.id, nowIso, appVersion, machineName)
  } else {
    const active = await countActiveDevices(env.DB, license.id)
    if (active >= license.max_devices) {
      // الرسالة لازم تقول للمالك/العميل كل الأرقام: المسموح، المستخدم، ورقم السيريال للتواصل.
      const message =
        `السيريال ${license.code} مسموح له بـ${license.max_devices} جهاز، ` +
        `والمستخدم حاليًا ${active}. البرنامج مش هيتفعّل على الجهاز ده لحد ما المالك ` +
        `يفكّ ربط جهاز قديم من اللوحة، أو يزوّد عدد الأجهزة في السيريال.`
      await logRequest(env.DB, {
        ts: nowIso,
        endpoint: 'wpf/activate',
        license_id: license.id,
      serial: license.code,
        fingerprint,
        ip: meta.ip,
        status: 403,
        reason: `device_limit:${active}/${license.max_devices}`
      })
      return {
        status: 403,
        body: {
          ok: false,
          error: 'device_limit',
          message,
          maxDevices: license.max_devices,
          devicesUsed: active,
          serial: license.code
        }
      }
    }

    await insertDevice(env.DB, {
      id: crypto.randomUUID(),
      license_id: license.id,
      serial: license.code,
      fingerprint,
      machine_name: machineName,
      app_version: appVersion,
      activated_at: nowIso,
      last_seen_at: nowIso,
      platform: 'wpf',
      last_ip: meta.ip
    })
  }

  const envelope = await envelopeFor(env, license, fingerprint, meta.now)
  if (!envelope) return signingUnavailable()

  await logRequest(env.DB, {
    ts: nowIso,
    endpoint: 'wpf/activate',
    license_id: license.id,
    fingerprint,
    ip: meta.ip,
    status: 200,
    reason: 'activated'
  })

  return {
    status: 200,
    body: {
      ok: true,
      license: envelope,
      licenseId: license.id,
      serial: license.code,
      customerName: license.customer_name,
      plan: license.plan ?? null,
      kind: license.kind,
      expiresAt: license.kind === 'perpetual' ? null : license.expires_at,
      graceDays: wpfGraceDays(license),
      features: licenseFeatures(license),
      // عدد الأجهزة اللي المالك حدده للسيريال ده — الشاشة بتعرضه للعميل بدل رقم مخترع.
      maxDevices: license.max_devices,
      serverTime: nowIso
    }
  }
}

export interface WpfCheckInput {
  code?: unknown
  fingerprint?: unknown
  appVersion?: unknown
}

/**
 * النبضة الدورية: بترجّع الحالة الحقيقية من السيرفر + مظروف جديد لو الترخيص ساري
 * (عشان التمديد يوصل والانتهاء يتحدّث). «ملغي» هنا هو اللي بيقفل البرنامج عند العميل.
 */
export async function wpfCheck(
  env: Env,
  input: WpfCheckInput,
  meta: RequestMeta
): Promise<{ status: number; body: ApiResult }> {
  const code = typeof input.code === 'string' ? normalizeActivationCode(input.code) : null
  const fingerprint =
    typeof input.fingerprint === 'string' ? normalizeFingerprint(input.fingerprint) : null
  if (!code || !fingerprint) {
    return {
      status: 400,
      body: { ok: false, error: 'bad_request', message: 'السيريال أو بصمة الجهاز غير صحيحة' }
    }
  }

  const license = await getLicenseByCode(env.DB, code)
  if (!license) {
    await logRequest(env.DB, {
      ts: meta.now.toISOString(),
      endpoint: 'wpf/check',
      fingerprint,
      ip: meta.ip,
      status: 404,
      reason: 'invalid_code'
    })
    return { status: 404, body: { ok: false, error: 'invalid_code', message: 'السيريال غير موجود' } }
  }

  const device = await findDevice(env.DB, license.id, fingerprint)
  const nowIso = meta.now.toISOString()
  if (!device || device.deactivated_at) {
    await logRequest(env.DB, {
      ts: nowIso,
      endpoint: 'wpf/check',
      license_id: license.id,
      serial: license.code,
      fingerprint,
      ip: meta.ip,
      status: 409,
      reason: 'device_deactivated'
    })
    return {
      status: 409,
      body: {
        ok: false,
        error: 'device_deactivated',
        message: 'الجهاز ده اتفكّ ربطه من السيريال — كلّم المالك'
      }
    }
  }

  await touchDevice(
    env.DB,
    device.id,
    nowIso,
    typeof input.appVersion === 'string' ? input.appVersion.slice(0, 40) : null,
    null
  )

  const state = licenseState(license, meta.now)
  let envelope: WpfEnvelope | null = null
  if (state === 'active') {
    envelope = await envelopeFor(env, license, fingerprint, meta.now)
    if (!envelope) return signingUnavailable()
  }

  await logRequest(env.DB, {
    ts: nowIso,
    endpoint: 'wpf/check',
    license_id: license.id,
    fingerprint,
    ip: meta.ip,
    status: 200,
    reason: state
  })

  return {
    status: 200,
    body: {
      ok: true,
      status: state,
      message: state === 'active' ? null : STATE_MESSAGES[state],
      license: envelope,
      licenseId: license.id,
      serial: license.code,
      customerName: license.customer_name,
      plan: license.plan ?? null,
      kind: license.kind,
      expiresAt: license.kind === 'perpetual' ? null : license.expires_at,
      graceDays: wpfGraceDays(license),
      features: licenseFeatures(license),
      // عدد الأجهزة اللي المالك حدده للسيريال ده — الشاشة بتعرضه للعميل بدل رقم مخترع.
      maxDevices: license.max_devices,
      serverTime: nowIso
    }
  }
}

/**
 * فحص المفتاح من اللوحة: متظبّط؟ بيوقّع صح؟ والمفتاح العام بيطابق اللي في البرنامج؟
 * من غير الفحص ده، أي سيريال هيتولّد هيرفض عند العميل برسالة «توقيع غير صحيح».
 */
export async function signingStatus(env: Env): Promise<{
  configured: boolean
  selfTest: 'ok' | 'mismatch' | 'unknown'
  fingerprint: string | null
  appFingerprint: string
  trustedFingerprints: string[]
}> {
  const privateKey = signingKey(env)
  const publicKey = env.LICENSE_PUBLIC_KEY_ECDSA
  if (!privateKey) {
    return {
      configured: false,
      selfTest: 'unknown',
      fingerprint: null,
      appFingerprint: APP_PUBLIC_KEY_FINGERPRINT,
      trustedFingerprints: TRUSTED_APP_FINGERPRINTS
    }
  }

  if (!publicKey || !publicKey.includes('BEGIN PUBLIC KEY')) {
    return {
      configured: true,
      selfTest: 'unknown',
      fingerprint: null,
      appFingerprint: APP_PUBLIC_KEY_FINGERPRINT,
      trustedFingerprints: TRUSTED_APP_FINGERPRINTS
    }
  }

  const fingerprint = await publicKeyFingerprint(publicKey)
  const probe = await signWpfEnvelope(privateKey, {
    licenseKey: 'ALLAM-SELFTEST-0000',
    customerName: 'selftest',
    machineId: 'SELFTEST',
    issuedAt: '2026-01-01T00:00:00.000Z',
    expiresAt: '2099-12-31T23:59:59Z',
    features: null,
    edition: 'standard',
    counter: 1,
    graceDays: WPF_DEFAULT_GRACE_DAYS,
    serverTime: '2026-01-01T00:00:00.000Z'
  })
  const ok = await verifyWpfEnvelope(probe, publicKey)
  return {
    configured: true,
    selfTest: ok ? 'ok' : 'mismatch',
    fingerprint,
    appFingerprint: APP_PUBLIC_KEY_FINGERPRINT,
    trustedFingerprints: TRUSTED_APP_FINGERPRINTS
  }
}
