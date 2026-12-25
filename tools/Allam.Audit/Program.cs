using System.Text.Json;
using AllamErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

var mode = args.Length > 0 ? args[0] : "dump";
var target = args.Length > 1 ? args[1] : "/tmp/model.json";

if (mode == "create")
{
    var file = Path.GetFullPath(target);
    if (File.Exists(file)) File.Delete(file);
    using var created = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
        .UseSqlite($"Data Source={file}").Options);
    created.Database.EnsureCreated();
    Console.WriteLine($"created {file}");
    return;
}

var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=:memory:").Options;
using var db = new AppDbContext(opts);
var model = db.Model;

var tables = new List<object>();
foreach (var et in model.GetEntityTypes())
{
    if (et.IsOwned()) continue;
    var table = et.GetTableName();
    if (table is null) continue;
    var props = new List<object>();
    foreach (var p in et.GetProperties())
    {
        var fkProps = et.GetForeignKeys().Where(f => f.Properties.Contains(p)).ToList();
        props.Add(new
        {
            name = p.Name,
            column = p.GetColumnName(),
            clr = p.ClrType.Name,
            precision = p.GetPrecision(),
            scale = p.GetScale(),
            maxLength = p.GetMaxLength(),
            columnType = p.GetColumnType(),
            isKey = p.IsPrimaryKey(),
            isFk = fkProps.Count > 0,
            isIndexed = et.GetIndexes().Any(i => i.Properties.Count > 0 && i.Properties[0] == p),
            inAnyIndex = et.GetIndexes().Any(i => i.Properties.Contains(p)),
            isConcurrency = p.IsConcurrencyToken,
        });
    }
    var indexes = et.GetIndexes().Select(i => new
    {
        name = i.GetDatabaseName(),
        columns = i.Properties.Select(p => p.Name).ToArray(),
        unique = i.IsUnique,
        filter = i.GetFilter(),
        origin = i.GetDatabaseName() is null ? "unnamed" : "named",
    }).ToList();
    var fks = et.GetForeignKeys().Select(f => new
    {
        principal = f.PrincipalEntityType.GetTableName(),
        columns = f.Properties.Select(p => p.Name).ToArray(),
        principalColumns = f.PrincipalKey.Properties.Select(p => p.Name).ToArray(),
        delete = f.DeleteBehavior.ToString(),
        required = f.IsRequired,
    }).ToList();
    tables.Add(new { entity = et.ClrType.Name, table, props, indexes, fks });
}
var json = JsonSerializer.Serialize(new { tables }, new JsonSerializerOptions { WriteIndented = true });
File.WriteAllText(target, json);
Console.WriteLine($"entities={tables.Count} props={model.GetEntityTypes().Sum(e => e.GetProperties().Count())} indexes={model.GetEntityTypes().Sum(e => e.GetIndexes().Count())} fks={model.GetEntityTypes().Sum(e => e.GetForeignKeys().Count())}");
