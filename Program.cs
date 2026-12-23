
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.VisualBasic.FileIO;
using ExpenseProcessor.Models;
using ExpenseProcessor.Services;

var projectDirectory = Path.GetFullPath(
    Path.Combine(AppContext.BaseDirectory, "../../.."));

var claimsPath = Path.Combine(projectDirectory, "Data", "claims.csv");
var documentsDirectory = Path.Combine(projectDirectory, "Documents");
var outputPath = Path.Combine(projectDirectory, "results.csv");

if (!File.Exists(claimsPath) || !Directory.Exists(documentsDirectory))
{
    Console.WriteLine("Nisu pronađeni claims.csv ili Documents folder.");
    return;
}

// 1. Ucitavanje CSV prijava
List<Claim> claims = new();

using (var parser = new TextFieldParser(claimsPath))
{
    parser.TextFieldType = FieldType.Delimited;
    parser.SetDelimiters(",");
    parser.HasFieldsEnclosedInQuotes = true;

    var headers = parser.ReadFields()!
        .Select(h => h.Trim().ToLowerInvariant())
        .ToArray();

    while (!parser.EndOfData)
    {
        var fields = parser.ReadFields()!;

        string Get(string name)
        {
            int index = Array.IndexOf(headers, name);
            return index >= 0 && index < fields.Length
                ? fields[index].Trim()
                : "";
        }

        claims.Add(new Claim
        {
            Id = int.Parse(Get("id")),
            Employee = Get("employee"),
            SubmittedDate = Get("submitted_date"),
            AmountEur = decimal.Parse(
                Get("amount_eur"),
                CultureInfo.InvariantCulture),
            Description = Get("description"),
            Document = Get("document")
        });
    }
}

Console.WriteLine($"Ucitano prijava: {claims.Count}");

// 2. Inicijalizacija Gemini servisa
using var httpClient = new HttpClient
{
    Timeout = TimeSpan.FromMinutes(3)
};

var gemini = new GeminiService(httpClient);

var results = new List<ProcessingResult>();
var analysisCache = new Dictionary<string, ExpenseAnalysis>();
var documentCounts = new Dictionary<string, int>();
var documentHashes = new Dictionary<int, string>();

// 3. Identifikacija dupliranih dokumenata
foreach (var claim in claims)
{
    string path = Path.Combine(
        documentsDirectory,
        Path.GetFileName(claim.Document));

    if (!File.Exists(path))
        continue;

    string hash = await GetHashAsync(path);

    documentHashes[claim.Id] = hash;

    documentCounts[hash] =
        documentCounts.GetValueOrDefault(hash) + 1;
}

// 4. Obrada prijava
for (int i = 0; i < claims.Count; i++)
{
    var claim = claims[i];

    Console.WriteLine(
        $"Obrada {i + 1}/{claims.Count}: prijava {claim.Id}");

    string pdfPath = Path.Combine(
        documentsDirectory,
        Path.GetFileName(claim.Document));

    if (!File.Exists(pdfPath))
    {
        results.Add(CreateManualReview(
            claim,
            claim.AmountEur,
            "PDF dokument nije pronadjen."));
        continue;
    }

    string hash = documentHashes[claim.Id];

    if (documentCounts[hash] > 1)
    {
        results.Add(CreateManualReview(
            claim,
            claim.AmountEur,
            "Isti dokument je podnet vise puta."));
        continue;
    }

    try
    {
        if (!analysisCache.ContainsKey(hash))
        {
            if (analysisCache.Count > 0)
                await Task.Delay(TimeSpan.FromSeconds(4.5));

            analysisCache[hash] =
                await gemini.AnalyzeDocumentAsync(pdfPath, claim);
        }

        var analysis = analysisCache[hash];

        results.Add(EvaluateClaim(claim, analysis));
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Greska: {ex.Message}");

        results.Add(CreateManualReview(
            claim,
            claim.AmountEur,
            "Automatska analiza nije uspela. Potrebna je rucna provera."));
    }
}

// 5. Izvoz rezultata u CSV
using (var writer = new StreamWriter(outputPath))
{
    writer.WriteLine(
        "id,category,amount_eur,decision,reasoning");

    foreach (var result in results)
    {
        writer.WriteLine(
            $"{result.Id}," +
            $"{EscapeCsv(result.Category)}," +
            $"{result.AmountEur.ToString("F2", CultureInfo.InvariantCulture)}," +
            $"{EscapeCsv(result.Decision)}," +
            $"{EscapeCsv(result.Reasoning)}");
    }
}

Console.WriteLine("--------------------------------");
Console.WriteLine("Obrada zavrsena!");
Console.WriteLine($"Ukupno prijava: {results.Count}");
Console.WriteLine($"Rezultati: {outputPath}");
Console.WriteLine("--------------------------------");

// Pomocne metode

static async Task<string> GetHashAsync(string path)
{
    await using var stream = File.OpenRead(path);
    byte[] hash = await SHA256.HashDataAsync(stream);
    return Convert.ToHexString(hash);
}

static string EscapeCsv(string value)
{
    return "\"" + value.Replace("\"", "\"\"") + "\"";
}

static ProcessingResult EvaluateClaim(
    Claim claim,
    ExpenseAnalysis analysis)
{
    decimal amount = analysis.AmountEur ?? claim.AmountEur;
    string category = analysis.Category.Trim().ToLowerInvariant();

    string[] validCategories =
    {
        "meal", "transport", "accommodation",
        "equipment", "software", "services", "other"
    };

    if (!validCategories.Contains(category))
        return CreateManualReview(claim, amount,
            "Nepoznata kategorija troska.");

    if (analysis.AmountEur == null ||
        !analysis.IsValidDocument ||
        analysis.NeedsReview)
    {
        return CreateManualReview(claim, amount,
            analysis.ReviewReason ??
            "Dokument ili iznos nije moguce pouzdano proveriti.");
    }

    if (analysis.IsCreditNote || amount < 0)
        return CreateManualReview(claim, amount,
            "Dokument je kreditna nota ili ima negativan iznos.");

    if (Math.Abs(claim.AmountEur - amount) > 0.01m)
        return CreateManualReview(claim, amount,
            "Iznos na dokumentu se ne poklapa sa prijavljenim iznosom.");

    if (analysis.ContainsAlcohol)
        return CreateResult(claim, category, amount, "REJECTED",
            "Trosak ukljucuje alkohol koji nije dozvoljen za refundaciju.");

    if (analysis.PersonalExpense)
        return CreateResult(claim, category, amount, "REJECTED",
            "Trosak je oznacen kao licni.");

    if (!analysis.BusinessPurpose)
        return CreateManualReview(claim, amount,
            "Nije utvrdjena jasna poslovna svrha troska.");

    switch (category)
    {
        case "meal":
            if (analysis.IsClientMeal &&
                !string.IsNullOrWhiteSpace(analysis.ClientName) &&
                amount <= 80)
            {
                return CreateResult(claim, category, amount,
                    "APPROVED",
                    "Poslovni obrok sa navedenim klijentom je u limitu.");
            }

            if (!analysis.IsClientMeal && amount <= 30)
            {
                return CreateResult(claim, category, amount,
                    "APPROVED",
                    "Obrok je u dozvoljenom limitu od 30 EUR.");
            }

            return CreateManualReview(claim, amount,
                "Obrok prelazi dozvoljeni limit ili nedostaju podaci o klijentu.");

        case "transport":
            string transport =
                analysis.TransportType.ToLowerInvariant();

            if (transport.Contains("taxi"))
            {
                if (analysis.IsBusinessTaxi)
                    return CreateResult(claim, category, amount,
                        "APPROVED",
                        "Taksi prevoz je poslovnog karaktera.");

                return CreateResult(claim, category, amount,
                    "REJECTED",
                    "Taksi prevoz nije potvrdjen kao poslovni.");
            }

            if (transport.Contains("public") ||
                transport.Contains("bus") ||
                transport.Contains("train") ||
                transport.Contains("metro"))
            {
                return CreateResult(claim, category, amount,
                    "APPROVED",
                    "Javni prevoz je dozvoljen prema pravilima.");
            }

            return CreateManualReview(claim, amount,
                "Vrsta prevoza nije dovoljno jasno utvrdjena.");

        case "accommodation":
            if (analysis.AccommodationNights == null ||
                analysis.AccommodationNights <= 0)
            {
                return CreateManualReview(claim, amount,
                    "Broj nocenja nije utvrdjen.");
            }

            if (amount / analysis.AccommodationNights.Value <= 120)
            {
                return CreateResult(claim, category, amount,
                    "APPROVED",
                    "Cena smestaja po nocenju ne prelazi 120 EUR.");
            }

            return CreateManualReview(claim, amount,
                "Cena smestaja po nocenju prelazi limit od 120 EUR.");

        case "equipment":
        case "software":
        case "services":
            if (amount <= 200)
            {
                return CreateResult(claim, category, amount,
                    "APPROVED",
                    "Trosak je u dozvoljenom limitu od 200 EUR.");
            }

            return CreateManualReview(claim, amount,
                "Trosak prelazi 200 EUR i zahteva rucnu proveru.");

        default:
            return CreateManualReview(claim, amount,
                "Kategorija zahteva rucnu proveru.");
    }
}

static ProcessingResult CreateResult(
    Claim claim,
    string category,
    decimal amount,
    string decision,
    string reasoning)
{
    return new ProcessingResult
    {
        Id = claim.Id,
        Category = category,
        AmountEur = amount,
        Decision = decision,
        Reasoning = reasoning
    };
}

static ProcessingResult CreateManualReview(
    Claim claim,
    decimal amount,
    string reasoning)
{
    return CreateResult(
        claim, "other", amount,
        "MANUAL_REVIEW", reasoning);
}
