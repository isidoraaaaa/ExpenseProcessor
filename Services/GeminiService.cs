
using System.Net.Http.Json;
using System.Text.Json;
using ExpenseProcessor.Models;

namespace ExpenseProcessor.Services;

public class GeminiService
{
    private readonly HttpClient _httpClient;
    private readonly string _apiKey;

    private const string Model = "gemini-flash-lite-latest";

    public GeminiService(HttpClient httpClient)
    {
        _httpClient = httpClient;

        _apiKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY")
            ?? throw new Exception("GEMINI_API_KEY environment variable is missing.");
    }

    public async Task<ExpenseAnalysis> AnalyzeDocumentAsync(
        string pdfPath, Claim claim)
    {
        byte[] pdfBytes = await File.ReadAllBytesAsync(pdfPath);
        string base64Pdf = Convert.ToBase64String(pdfBytes);

        string prompt = $"""
        You are an AI expense document analyzer.

        Analyze the attached PDF invoice or receipt.

        Employee: {claim.Employee}
        Claim description: {claim.Description}
        Claimed amount EUR: {claim.AmountEur}

        Expense policy:
        Categories: meal, transport, accommodation, equipment,
        software, services, other.

        Identify:
        - The category with the largest total amount if multiple
          categories are present.
        - Total document amount converted to EUR.
        - Whether the document has a clear business purpose.
        - Whether alcohol is included.
        - Whether the expense is personal.
        - Whether it is a meal with a client and the client's name.
        - Whether transport is public transport or taxi.
        - Whether taxi is for business.
        - Number of accommodation nights.
        - Whether the document is a credit note.
        - Whether the document is a valid receipt or invoice.

        Do not invent missing information.
        Set NeedsReview to true if important information is uncertain.
        If currency conversion cannot be reliably established,
        set AmountEur to null and NeedsReview to true.

        Return ONLY valid JSON with these exact properties:
        category, amountEur, businessPurpose, containsAlcohol,
        personalExpense, isClientMeal, clientName, transportType,
        isBusinessTaxi, accommodationNights, isCreditNote,
        isValidDocument, needsReview, reviewReason.

        IMPORTANT JSON FORMATTING RULES:
        - All boolean properties MUST be JSON booleans:
          true or false, WITHOUT quotation marks.
        - Never use "Yes", "No", "true", or "false" as strings.
        - Boolean properties are:
          businessPurpose, containsAlcohol, personalExpense,
          isClientMeal, isBusinessTaxi, isCreditNote,
          isValidDocument, needsReview.
        - If a boolean value cannot be determined, use false
          and set needsReview to true.
        - amountEur must be a JSON number or null.
        - accommodationNights must be a JSON number or null.
        - clientName and reviewReason must be strings or null.
        - Return all properties, even when their values are null.
        - Do not include Markdown, code blocks, or explanations.
        """;

        var request = new
        {
            contents = new[]
            {
                new
                {
                    parts = new object[]
                    {
                        new { text = prompt },
                        new
                        {
                            inline_data = new
                            {
                                mime_type = "application/pdf",
                                data = base64Pdf
                            }
                        }
                    }
                }
            },
            generationConfig = new
            {
                responseMimeType = "application/json"
            }
        };

        string url =
            $"https://generativelanguage.googleapis.com/v1beta/models/{Model}:generateContent?key={_apiKey}";

        var response = await _httpClient.PostAsJsonAsync(url, request);

        response.EnsureSuccessStatusCode();

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        string result = json.RootElement
            .GetProperty("candidates")[0]
            .GetProperty("content")
            .GetProperty("parts")[0]
            .GetProperty("text")
            .GetString()!;

        return JsonSerializer.Deserialize<ExpenseAnalysis>(
            result,
            new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? throw new Exception("Invalid Gemini response.");
    }
}
