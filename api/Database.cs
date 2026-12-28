using System.Data.Common;
using System.Globalization;
using MySqlConnector;

namespace DemandPlanner;

/// <summary>All SQL lives here. Every value is a parameter, never joined into the query text.</summary>
public class Database
{
    private readonly string _connection;

    public Database(IConfiguration config)
    {
        var mysql = config.GetSection("MySql");
        var password = mysql["Password"];
        if (string.IsNullOrEmpty(password))
            throw new InvalidOperationException(
                "The MySQL password is not set. In the api folder, run: dotnet user-secrets set \"MySql:Password\" \"your password\"");
        _connection = new MySqlConnectionStringBuilder
        {
            Server = mysql["Server"],
            Port = mysql.GetValue<uint>("Port"),
            Database = mysql["Database"],
            UserID = mysql["User"],
            Password = password
        }.ConnectionString;
    }

    public static string Now => Iso(DateTime.UtcNow);

    public async Task CreateTablesAsync()
    {
        try { await ExecuteAsync(Tables); }
        catch (MySqlException x) when (x.ErrorCode is MySqlErrorCode.UnableToConnectToHost)
        {
            throw new InvalidOperationException("MySQL is not running. Start its service in Windows Services, then try again.", x);
        }
        catch (MySqlException x) when (x.ErrorCode is MySqlErrorCode.AccessDenied or MySqlErrorCode.DatabaseAccessDenied
            or MySqlErrorCode.UnknownDatabase)
        {
            throw new InvalidOperationException(
                "MySQL refused the sign-in. Run api/setup.sql in MySQL Workbench, and check that the password matches the saved one.", x);
        }
    }

    // Times are stored in UTC. Product codes use a "bin" collation, so they must match exactly.
    private const string Tables = """
        CREATE TABLE IF NOT EXISTS users (
            id BIGINT AUTO_INCREMENT PRIMARY KEY,
            username VARCHAR(64) NOT NULL UNIQUE,
            password_hash VARCHAR(255) NOT NULL,
            role VARCHAR(10) NOT NULL CHECK (role IN ('Planner', 'Manager')),
            session_id CHAR(32)
        );
        CREATE TABLE IF NOT EXISTS products (
            code VARCHAR(20) COLLATE utf8mb4_bin PRIMARY KEY,
            name VARCHAR(255) NOT NULL,
            on_hand INT NOT NULL CHECK (on_hand >= 0)
        );
        CREATE TABLE IF NOT EXISTS plans (
            id BIGINT AUTO_INCREMENT PRIMARY KEY,
            week DATE NOT NULL,
            level DECIMAL(3, 2) NOT NULL,
            status VARCHAR(10) NOT NULL CHECK (status IN ('Draft', 'Pending', 'Approved', 'Rejected')),
            created_by VARCHAR(64) NOT NULL,
            created_at DATETIME NOT NULL,
            decided_by VARCHAR(64),
            comment VARCHAR(500),
            model_version VARCHAR(20) NOT NULL,
            -- One approved plan a week, so the same stock can't be ordered twice. This column holds the
            -- week only once a plan is approved. Otherwise it is NULL, and a unique key allows many NULLs.
            approved_week DATE GENERATED ALWAYS AS (IF(status = 'Approved', week, NULL)) STORED,
            UNIQUE KEY ux_plans_approved (approved_week)
        );
        CREATE TABLE IF NOT EXISTS plan_lines (
            plan_id BIGINT NOT NULL,
            code VARCHAR(20) COLLATE utf8mb4_bin NOT NULL,
            needed INT NOT NULL,
            on_hand INT NOT NULL,
            suggested INT NOT NULL,
            quantity INT NOT NULL CHECK (quantity >= 0),
            PRIMARY KEY (plan_id, code),
            FOREIGN KEY (plan_id) REFERENCES plans (id) ON DELETE CASCADE,
            FOREIGN KEY (code) REFERENCES products (code)
        );
        CREATE TABLE IF NOT EXISTS forecasts (
            week DATE NOT NULL,
            level DECIMAL(3, 2) NOT NULL,
            code VARCHAR(20) COLLATE utf8mb4_bin NOT NULL,
            needed INT NOT NULL,
            model_version VARCHAR(20) NOT NULL,
            created_at DATETIME NOT NULL,
            PRIMARY KEY (week, level, code),
            FOREIGN KEY (code) REFERENCES products (code)
        );
        CREATE TABLE IF NOT EXISTS job_runs (
            id BIGINT AUTO_INCREMENT PRIMARY KEY,
            job VARCHAR(20) NOT NULL,
            started_by VARCHAR(64) NOT NULL,
            started_at DATETIME NOT NULL,
            finished_at DATETIME NOT NULL,
            status VARCHAR(10) NOT NULL,
            message VARCHAR(500) NOT NULL
        );
        """;

    // ---- Users ----

    public async Task<User?> FindUserAsync(string username) =>
        (await QueryAsync("SELECT id, username, password_hash, role, session_id FROM users WHERE username = @u",
            r => new User(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), Text(r, 4)),
            ("@u", username))).FirstOrDefault();

    public Task AddUserAsync(string username, string hash, string role) =>
        ExecuteAsync("INSERT INTO users (username, password_hash, role) VALUES (@u, @h, @r)",
            ("@u", username), ("@h", hash), ("@r", role));

    public Task SetSessionAsync(string username, string? sessionId) =>
        ExecuteAsync("UPDATE users SET session_id = @s WHERE username = @u", ("@s", sessionId), ("@u", username));

    // ---- Products ----

    public Task<List<Product>> ProductsAsync() =>
        QueryAsync("SELECT code, name, on_hand FROM products ORDER BY code",
            r => new Product(r.GetString(0), r.GetString(1), r.GetInt32(2)));

    // ---- Forecasts ----

    /// <summary>Replaces the forecast for that week. A product keeps its stock on hand if we already know it.</summary>
    public Task SaveForecastAsync(Forecast forecast) => InTransactionAsync(async run =>
    {
        foreach (var p in forecast.Products)
            await run("""
                INSERT INTO products (code, name, on_hand) VALUES (@c, @n, @h) AS new
                ON DUPLICATE KEY UPDATE name = new.name
                """, [("@c", p.Code), ("@n", p.Name), ("@h", p.OnHand)]);
        await run("DELETE FROM forecasts WHERE week = @w", [("@w", forecast.Week)]);
        foreach (var level in forecast.Levels)
            foreach (var (code, needed) in level.Needed)
                await run("""
                    INSERT INTO forecasts (week, level, code, needed, model_version, created_at)
                    VALUES (@w, @l, @c, @n, @v, @at)
                    """, [("@w", forecast.Week), ("@l", (decimal)level.Level), ("@c", code), ("@n", needed),
                          ("@v", forecast.ModelVersion), ("@at", DateTime.UtcNow)]);
        return 0L;
    });

    public async Task<StoredForecast?> LatestForecastAsync() =>
        (await QueryAsync("SELECT week, model_version, created_at FROM forecasts ORDER BY week DESC LIMIT 1",
            r => new StoredForecast(Day(r, 0), r.GetString(1), Time(r, 2)))).FirstOrDefault();

    public async Task<Dictionary<string, int>> NeededAsync(string week, double level) =>
        (await QueryAsync("SELECT code, needed FROM forecasts WHERE week = @w AND level = @l",
            r => (Code: r.GetString(0), Needed: r.GetInt32(1)), ("@w", week), ("@l", (decimal)level)))
        .ToDictionary(r => r.Code, r => r.Needed);

    // ---- Jobs ----

    public Task AddJobRunAsync(JobRun j) => ExecuteAsync("""
        INSERT INTO job_runs (job, started_by, started_at, finished_at, status, message)
        VALUES (@j, @by, @s, @f, @st, @m)
        """, ("@j", j.Job), ("@by", j.StartedBy), ("@s", ParseTime(j.StartedAt)), ("@f", ParseTime(j.FinishedAt)), ("@st", j.Status), ("@m", j.Message));

    public Task<List<JobRun>> JobRunsAsync(string? job = null, int limit = 20) =>
        QueryAsync("""
            SELECT job, started_by, started_at, finished_at, status, message FROM job_runs
            WHERE @j IS NULL OR job = @j ORDER BY id DESC LIMIT @n
            """, r => new JobRun(r.GetString(0), r.GetString(1), Time(r, 2), Time(r, 3), r.GetString(4), r.GetString(5)),
            ("@j", job), ("@n", limit));

    public async Task<JobRun?> LastJobRunAsync(string job) => (await JobRunsAsync(job, 1)).FirstOrDefault();

    // ---- Plans ----

    private const string PlanColumns = """
        SELECT p.id, p.week, p.level, p.status, p.created_by, p.created_at, p.decided_by, p.comment, p.model_version,
               (SELECT COUNT(*) FROM plan_lines WHERE plan_id = p.id AND quantity > 0),
               (SELECT CAST(COALESCE(SUM(quantity), 0) AS SIGNED) FROM plan_lines WHERE plan_id = p.id)
        FROM plans p
        """;

    private static Plan ReadPlan(DbDataReader r) => new(
        r.GetInt64(0), Day(r, 1), (double)r.GetDecimal(2), r.GetString(3), r.GetString(4), Time(r, 5),
        Text(r, 6), Text(r, 7), r.GetString(8), r.GetInt32(9), r.GetInt32(10));

    /// <summary>Managers don't see drafts, because those are still being worked on.</summary>
    public Task<List<Plan>> PlansAsync(bool includeDrafts) =>
        QueryAsync($"{PlanColumns} WHERE @drafts OR p.status <> 'Draft' ORDER BY p.id DESC LIMIT 100",
            ReadPlan, ("@drafts", includeDrafts));

    public async Task<Plan?> PlanAsync(long id) =>
        (await QueryAsync($"{PlanColumns} WHERE p.id = @id", ReadPlan, ("@id", id))).FirstOrDefault();

    public Task<List<PlanLine>> LinesAsync(long planId) =>
        QueryAsync("""
            SELECT l.code, p.name, l.needed, l.on_hand, l.suggested, l.quantity
            FROM plan_lines l JOIN products p ON p.code = l.code
            WHERE l.plan_id = @id ORDER BY l.suggested DESC, l.code
            """, r => new PlanLine(r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5)),
            ("@id", planId));

    public async Task<bool> HasApprovedPlanAsync(string week) =>
        (await QueryAsync("SELECT 1 FROM plans WHERE week = @w AND status = 'Approved'", r => 1, ("@w", week))).Count > 0;

    /// <summary>Saves the plan and all its lines, or nothing at all.</summary>
    public Task<long> AddPlanAsync(StoredForecast forecast, double level, string username, IEnumerable<PlanLine> lines) =>
        InTransactionAsync(async run =>
        {
            var id = await run("""
                INSERT INTO plans (week, level, status, created_by, created_at, model_version)
                VALUES (@w, @l, 'Draft', @u, @at, @v)
                """, [("@w", forecast.Week), ("@l", (decimal)level), ("@u", username), ("@at", DateTime.UtcNow), ("@v", forecast.ModelVersion)]);
            foreach (var l in lines)
                await run("""
                    INSERT INTO plan_lines (plan_id, code, needed, on_hand, suggested, quantity)
                    VALUES (@p, @c, @n, @h, @s, @q)
                    """, [("@p", id), ("@c", l.Code), ("@n", l.Needed), ("@h", l.OnHand), ("@s", l.Suggested), ("@q", l.Quantity)]);
            return id;
        });

    /// <summary>False if the plan is no longer a draft, or has no such product.</summary>
    public async Task<bool> SetQuantityAsync(long planId, string code, int quantity) =>
        await ExecuteAsync("""
            UPDATE plan_lines SET quantity = @q WHERE plan_id = @p AND code = @c
              AND EXISTS (SELECT 1 FROM plans WHERE id = @p AND status = 'Draft')
            """, ("@q", quantity), ("@p", planId), ("@c", code)) == 1;

    /// <summary>Moves a plan on. False if someone else moved it first.</summary>
    public async Task<bool> SetStatusAsync(long id, string from, string to, string? decidedBy = null, string? comment = null)
    {
        try
        {
            return await ExecuteAsync("""
                UPDATE plans SET status = @to, decided_by = @u, comment = @c WHERE id = @id AND status = @from
                """, ("@to", to), ("@u", decidedBy), ("@c", comment), ("@id", id), ("@from", from)) == 1;
        }
        catch (MySqlException x) when (x.ErrorCode == MySqlErrorCode.DuplicateKeyEntry) // the "one approved plan a week" rule
        {
            throw new UserException("Another plan for this week was already approved.", 409);
        }
    }

    public async Task<bool> DeleteDraftAsync(long id) =>
        await ExecuteAsync("DELETE FROM plans WHERE id = @id AND status = 'Draft'", ("@id", id)) == 1;

    // ---- Helpers ----

    private static string? Text(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static string Day(DbDataReader r, int i) => r.GetDateTime(i).ToString("yyyy-MM-dd");
    private static string Time(DbDataReader r, int i) => Iso(r.GetDateTime(i));
    private static string Iso(DateTime utc) => utc.ToString("yyyy-MM-ddTHH:mm:ssZ");
    private static DateTime ParseTime(string iso) => DateTime.Parse(iso, null, DateTimeStyles.RoundtripKind);

    private async Task<MySqlConnection> OpenAsync()
    {
        var connection = new MySqlConnection(_connection);
        await connection.OpenAsync();
        return connection;
    }

    private async Task<List<T>> QueryAsync<T>(
        string sql, Func<DbDataReader, T> read, params (string Name, object? Value)[] args)
    {
        await using var connection = await OpenAsync();
        await using var command = Command(connection, sql, args);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<T>();
        while (await reader.ReadAsync()) rows.Add(read(reader));
        return rows;
    }

    private async Task<int> ExecuteAsync(string sql, params (string Name, object? Value)[] args)
    {
        await using var connection = await OpenAsync();
        await using var command = Command(connection, sql, args);
        return await command.ExecuteNonQueryAsync();
    }

    /// <summary>"run" executes one statement and returns the id of the row it added, if that table numbers its rows.</summary>
    private async Task<long> InTransactionAsync(Func<Func<string, (string, object?)[], Task<long>>, Task<long>> work)
    {
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var result = await work(async (sql, args) =>
        {
            await using var command = Command(connection, sql, args);
            command.Transaction = transaction;
            await command.ExecuteNonQueryAsync();
            return command.LastInsertedId;
        });
        await transaction.CommitAsync();
        return result;
    }

    private static MySqlCommand Command(MySqlConnection c, string sql, (string Name, object? Value)[] args)
    {
        var command = c.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in args) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }
}
