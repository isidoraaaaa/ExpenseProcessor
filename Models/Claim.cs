namespace ExpenseProcessor.Models;

public class Claim
{
    public int Id { get; set; }
    public string Employee { get; set; } = "";
    public string SubmittedDate { get; set; } = "";
    public decimal AmountEur { get; set; }
    public string Description { get; set; } = "";
    public string Document { get; set; } = "";
}