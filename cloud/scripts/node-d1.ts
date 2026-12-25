/**
 * D1 فوق SQLite المدمجة في Node (node:sqlite) — للاختبارات وللتشغيل المحلي.
 *
 * الوركر بيتكلم مع Cloudflare D1 بـprepare/bind/first/all/run. الكلاس ده بيعمل نفس
 * الواجهة فوق node:sqlite، فالاختبارات بتشغّل **نفس كود الوركر** ونفس SQL الحقيقي
 * من غير أي حساب Cloudflare.
 */
import { createRequire } from 'node:module'
import { readFileSync, readdirSync } from 'node:fs'
import { join } from 'node:path'
import type { D1Database } from '../src/db'

const require_ = createRequire(import.meta.url)
const { DatabaseSync } = require_('node:sqlite') as {
  DatabaseSync: new (path: string) => NodeDatabase
}

interface NodeStatement {
  get(...params: unknown[]): unknown
  all(...params: unknown[]): unknown[]
  run(...params: unknown[]): unknown
}

export interface NodeDatabase {
  prepare(sql: string): NodeStatement
  exec(sql: string): void
  close(): void
}

class Statement {
  constructor(
    private readonly db: NodeDatabase,
    private readonly sql: string,
    private readonly values: unknown[] = []
  ) {}

  bind(...values: unknown[]) {
    return new Statement(this.db, this.sql, values)
  }

  async first<T = Record<string, unknown>>(column?: string): Promise<T | null> {
    const row = this.db.prepare(this.sql).get(...this.values) as Record<string, unknown> | undefined
    if (!row) return null
    if (!column) return row as T
    return (row[column] ?? null) as T | null
  }

  async all<T = Record<string, unknown>>(): Promise<{ success: boolean; results: T[] }> {
    return { success: true, results: this.db.prepare(this.sql).all(...this.values) as T[] }
  }

  async run(): Promise<{ success: boolean }> {
    this.db.prepare(this.sql).run(...this.values)
    return { success: true }
  }
}

export interface NodeD1 {
  db: NodeDatabase
  d1: D1Database
  close(): void
}

export function createNodeD1(file: string): NodeD1 {
  const db = new DatabaseSync(file)
  const d1 = {
    prepare: (query: string) => new Statement(db, query),
    batch: async (statements: Array<{ run(): Promise<unknown> }>) => {
      const results = []
      for (const statement of statements) results.push(await statement.run())
      return results
    },
    exec: async (query: string) => {
      db.exec(query)
      return {}
    }
  } as unknown as D1Database

  return { db, d1, close: () => db.close() }
}

/**
 * تطبيق كل ملفات migrations بالترتيب مرة واحدة (جدول __migrations بيمنع التكرار).
 * نفس الملفات اللي بتتنفّذ على D1 في الإنتاج — فالفرق بين المحلي والحقيقي صفر.
 */
export function applyMigrations(db: NodeDatabase, migrationsDir: string): string[] {
  db.exec('CREATE TABLE IF NOT EXISTS __migrations (name TEXT PRIMARY KEY, applied_at TEXT NOT NULL)')
  const applied = new Set(
    (db.prepare('SELECT name FROM __migrations').all() as Array<{ name: string }>).map((row) => row.name)
  )
  const done: string[] = []
  const files = readdirSync(migrationsDir)
    .filter((name) => name.endsWith('.sql'))
    .sort()

  for (const file of files) {
    if (applied.has(file)) continue
    db.exec(readFileSync(join(migrationsDir, file), 'utf8'))
    db.prepare('INSERT INTO __migrations (name, applied_at) VALUES (?, ?)').run(
      file,
      new Date().toISOString()
    )
    done.push(file)
  }

  return done
}
