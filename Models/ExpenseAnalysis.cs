namespace ExpenseProcessor.Models;

public class ExpenseAnalysis
{
    public string Category { get; set; } = "other";
    public decimal AmountEur { get; set; }

    public bool BusinessPurpose { get; set; }
    public bool ContainsAlcohol { get; set; }
    public bool PersonalExpense { get; set; }

    public bool IsClientMeal { get; set; }
    public string? ClientName { get; set; }

    public bool IsPublicTransport { get; set; }
    public bool IsTaxi { get; set; }
    public bool IsBusinessTaxi { get; set; }

    public int? AccommodationNights { get; set; }

    public bool IsCreditNote { get; set; }
    public bool IsValidDocument { get; set; }
    public bool NeedsReview { get; set; }
    public string? ReviewReason { get; set; }
}