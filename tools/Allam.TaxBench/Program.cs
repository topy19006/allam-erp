using System.Text.Encodings.Web;
using System.Text.Json;

namespace Allam.TaxBench;

public static class Program
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static int Main(string[] args)
    {
        var data = new Dictionary<string, object?>
        {
            ["invoice"] = InvoiceScenarios.Run(),
            ["vat"] = VatScenarios.Run(),
            ["credit"] = CreditNoteScenarios.Run(),
            ["eta"] = EtaScenarios.Run(),
            ["perf"] = Perf.Run()
        };

        Console.WriteLine(JsonSerializer.Serialize(data, Json));
        return 0;
    }
}

/// <summary>غلاف موحّد: بيسجّل نجاح المحرك أو نوع الاستثناء اللي رماه (مش بيخفيه).</summary>
public static class Bench
{
    public static Dictionary<string, object?> Run(string name, Func<Dictionary<string, object?>> scenario)
    {
        try
        {
            var result = scenario();
            result["name"] = name;
            result["ok"] = true;
            return result;
        }
        catch (Exception ex)
        {
            return new Dictionary<string, object?>
            {
                ["name"] = name,
                ["ok"] = false,
                ["error"] = ex.GetType().Name,
                ["message"] = ex.Message
            };
        }
    }
}
