namespace ExpenseProcessor.Models;

public class ProcessingResult
{
    public int Id { get; set; }
    public string Category { get; set; } = "other";
    public decimal AmountEur { get; set; }

    public string Decision { get; set; } = "MANUAL_REVIEW";
    public string Reasoning { get; set; } = "";
}