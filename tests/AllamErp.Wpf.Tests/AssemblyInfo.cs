using Xunit;

// اختبارات الشاشات بتفتح نوافذ WPF حقيقية على ثريد STA واحد — تشغيلها متوازي بيخلط الـDispatcher.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
