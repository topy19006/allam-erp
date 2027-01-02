# اختبارات SQL Server

اختبارات التكامل بتشتغل على قاعدة SQLite افتراضيًا. اللي بيشتغل على **SQL Server حقيقي**
معلَّم بـ`[Trait("db", "sqlserver")]`، وده اللي بيحكم على المسار اللي بيعتمد على
ميزات SQL Server (المعاملات، التزامن، أنواع الأعمدة، الـmigrations).

## الحالة قبل ٢ يناير ٢٠٢٧

- `SqlServerFixture` كان بيجرّب LocalDB وبعده `Server=.`، ولو مش موجود بيسجّل سبب و**يتخطى**.
- `ci.yml` كان فيه خطوة `sqllocaldb info` بتنتهي بـ`exit 0` دايمًا.
- النتيجة: **٢٩ تست** في ٧ كلاسات (JournalPosting · Sales · Payroll · Accounting ·
  CrossScreenReconciliation · CostGapFlag · Profitability) عمرها ما اشتغلت على SQL Server في CI،
  ومسار SQL Server كله (ترقية + معاملات + تزامن) من غير دليل واحد.

## دلوقتي

1. **جوب `integration-sqlserver`** في `ci.yml` بيشغّل SQL Server 2022 في container على
   `ubuntu-latest`، وبيشغّل مشروع التكامل كله عليه.
2. **`ALLAM_ERP_SQLSERVER`** — connection string للسيرفر (أي `Initial Catalog` بيتشال،
   والـfixture بيعمل قاعدة باسم عشوائي لكل ران). لو مش متظبط بيرجع لـLocalDB ثم `Server=.`.
3. **`ALLAM_ERP_REQUIRE_SQLSERVER=1`** — لو السيرفر مش موجود، الـfixture **بيرمي استثناء**
   وكل تستات المجموعة بتفشل. مفيش تخطي صامت.
4. **`scripts/sqlserver-gate.py`** — بوابة على ملفات `trx`: بتفشل لو مفيش trx، أو فيه تست
   اتخطى، أو عدد اللي اتنفذ أقل من الحد الأدنى. يعني حتى لو المتغير ميوصلش للـtest host،
   الران مايعدّيش أخضر.
5. جوب `build-test` على ويندوز بيستثني الاختبارات دي بالفلتر `db!=sqlserver` — مش بتتخطى
   هناك، هي مش جزء من نطاقه، وملك الجوب التاني.

## تشغيله محليًا

```bash
# سيرفر SQL Server على 1433 (Docker)
docker run -e "ACCEPT_EULA=Y" -e "MSSQL_SA_PASSWORD=AllamErp!SqlTest2027" -p 1433:1433 -d mcr.microsoft.com/mssql/server:2022-latest

export ALLAM_ERP_SQLSERVER="Server=localhost,1433;User Id=sa;Password=AllamErp!SqlTest2027;TrustServerCertificate=True;Encrypt=False"
export ALLAM_ERP_REQUIRE_SQLSERVER=1

dotnet test tests/AllamErp.Integration.Tests/AllamErp.Integration.Tests.csproj -c Release --logger "trx;LogFileName=sqlserver.trx"
python3 scripts/sqlserver-gate.py
```

من غير `ALLAM_ERP_REQUIRE_SQLSERVER=1` الاختبارات بتتخطى بسبب مكتوب — وده مقبول على جهاز
مفيهوش سيرفر، ومرفوض في CI.
