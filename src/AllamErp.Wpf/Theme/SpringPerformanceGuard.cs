// اتحوّل: مفيش أي نوع هنا.
//
// حارس الأداء العام بقى على main في Theme/PerformanceGuard.cs (القاعدة المعتمدة:
// أنوية ≤ ٢ أو وسيط إطار > ٢٤ms → مدد v6)، وسقف ال٤٠ عنصر متحرك في Theme/SpringBudget.cs
// (النوع MotionBudget). الملف ده فاضي عن قصد عشان الاسم القديم مايعرّفش PerformanceGuard
// مرتين في نفس الـnamespace؛ بيتشال في PR تنظيف.
