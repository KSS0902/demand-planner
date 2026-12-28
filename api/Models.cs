namespace DemandPlanner;

public record User(long Id, string Username, string PasswordHash, string Role, string? SessionId);
public record Product(string Code, string Name, int OnHand);

public record Plan(
    long Id, string Week, double Level, string Status, string CreatedBy, string CreatedAt,
    string? DecidedBy, string? Comment, string ModelVersion, int Products, int Units);

/// <summary>Suggested is what the model worked out. Quantity is what will be ordered, after any change.</summary>
public record PlanLine(string Code, string Name, int Needed, int OnHand, int Suggested, int Quantity);

/// <summary>Status is Done, Skipped (nothing new), Rejected (the new model was worse) or Failed.</summary>
public record JobRun(string Job, string StartedBy, string StartedAt, string FinishedAt, string Status, string Message);

public record StoredForecast(string Week, string ModelVersion, string CreatedAt);

/// <summary>A message that is safe to show to the user.</summary>
public class UserException(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}
