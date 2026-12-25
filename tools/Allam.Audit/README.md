# Allam.Audit — مراجعة موديل البيانات

أداة صغيرة بتطبع موديل EF كامل (كل جدول، كل عمود بدقته، كل فهرس، كل علاقة وسلوك الحذف)
وبتبني قاعدة SQLite من الموديل نفسه عشان تتقاس عليها الفهارس.

## التشغيل

```bash
# ١) تفريغ الموديل (كل الأعمدة والدقة والفهارس والعلاقات)
dotnet run --project tools/Allam.Audit -- dump /tmp/model.json

# ٢) بناء قاعدة من الموديل زي ما التطبيق بيعمل (EnsureCreated)
dotnet run --project tools/Allam.Audit -- create /tmp/bench.db

# ٣) حشو بيانات وقياس كل استعلام قبل/بعد الفهارس
python3 tools/Allam.Audit/bench.py /tmp/bench.db
```

`bench.py` بيشيل فهارس المراجعة، بيقيس، بيرجّعها، بيقيس تاني، وبيطبع خطة التنفيذ
(`EXPLAIN QUERY PLAN`) قبل وبعد عشان الفرق يبقى دليل مش رأي. نتائج ٢٥ ديسمبر ٢٠٢٦ في
`results-20261225.txt`.
