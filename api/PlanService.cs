using System.Text;

namespace DemandPlanner;

/// <summary>Turns forecasts into orders, and takes a plan from draft to approval.</summary>
public class PlanService(Database db)
{
    public static readonly double[] Levels = [0.8, 0.9, 0.95];
    private const int MaxQuantity = 1_000_000;

    public async Task<long> CreateAsync(string username, double level)
    {
        if (!Levels.Contains(level)) throw new UserException("Choose a stock level of 80%, 90% or 95%.");

        // The scheduled job already made the forecast, so this only reads it.
        var forecast = await db.LatestForecastAsync()
            ?? throw new UserException("The first forecast isn't ready yet. Try again in a minute.", 503);
        if (await db.HasApprovedPlanAsync(forecast.Week))
            throw new UserException("Orders for this week were already approved.", 409);

        var needed = await db.NeededAsync(forecast.Week, level);
        var lines = (await db.ProductsAsync()).Where(p => needed.ContainsKey(p.Code)).Select(p =>
        {
            var order = OrderQuantity(needed[p.Code], p.OnHand);
            return new PlanLine(p.Code, p.Name, needed[p.Code], p.OnHand, order, order);
        });
        return await db.AddPlanAsync(forecast, level, username, lines);
    }

    /// <summary>Order only what is missing. Never a negative amount.</summary>
    public static int OrderQuantity(int needed, int onHand) => Math.Max(0, needed - onHand);

    public async Task SetQuantityAsync(long planId, string code, int quantity)
    {
        if (quantity is < 0 or > MaxQuantity) throw new UserException("Enter a whole number, 0 or more.");
        if (!await db.SetQuantityAsync(planId, code, quantity))
            throw new UserException("Only a draft can be changed.", 409);
    }

    public async Task SubmitAsync(Plan plan)
    {
        if (plan.Units == 0) throw new UserException("This plan orders nothing.");
        if (!await db.SetStatusAsync(plan.Id, "Draft", "Pending"))
            throw new UserException("This plan was already sent.", 409);
    }

    public async Task DecideAsync(Plan plan, string username, bool approve, string? comment)
    {
        comment = comment?.Trim() ?? "";
        if (comment.Length > 500) throw new UserException("Keep the comment under 500 characters.");
        if (!approve && comment == "") throw new UserException("Say why you are rejecting it.");
        if (!await db.SetStatusAsync(plan.Id, "Pending", approve ? "Approved" : "Rejected", username, comment))
            throw new UserException("This plan is not waiting for a decision.", 409);
    }

    public static string ToCsv(IEnumerable<PlanLine> lines)
    {
        var csv = new StringBuilder("Code,Product,Quantity\r\n");
        foreach (var l in lines.Where(l => l.Quantity > 0))
            csv.Append($"{Cell(l.Code)},{Cell(l.Name)},{l.Quantity}\r\n");
        return csv.ToString();
    }

    private static string Cell(string text)
    {
        // Excel would run text starting with one of these as a formula.
        if (text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
