using System.Net;
using System.Text.Json;

namespace DemandPlanner;

public class ForecastUnavailableException(Exception inner) : Exception("The forecasting service is not running.", inner);

public record TrainingResult(string Status, string Message);
public record LevelForecast(double Level, Dictionary<string, int> Needed);
public record Forecast(string Week, string ModelVersion, List<Product> Products, List<LevelForecast> Levels);

/// <summary>Talks to the Python service in ml/service.py.</summary>
public class Forecasts(IHttpClientFactory clients)
{
    private record Problem(string Detail);
    private record Model(string Version);

    public Task<TrainingResult> TrainAsync() => SendAsync<TrainingResult>(HttpMethod.Post, "/train");
    public Task<Forecast> ForecastAsync() => SendAsync<Forecast>(HttpMethod.Get, "/forecast");

    /// <summary>The model in use, or null if none has been trained yet.</summary>
    public async Task<string?> ModelVersionAsync()
    {
        try { return (await SendAsync<Model>(HttpMethod.Get, "/model")).Version; }
        catch (UserException x) when (x.Status == 503) { return null; }
    }

    // These two go to the browser unchanged, so there is no need to describe their shape here.
    public Task<JsonElement> ModelAsync() => SendAsync<JsonElement>(HttpMethod.Get, "/model");
    public Task<JsonElement> HistoryAsync(string code) =>
        SendAsync<JsonElement>(HttpMethod.Get, $"/products/{Uri.EscapeDataString(code)}/history");

    private async Task<T> SendAsync<T>(HttpMethod method, string path)
    {
        HttpResponseMessage response;
        try { response = await clients.CreateClient("forecasts").SendAsync(new HttpRequestMessage(method, path)); }
        catch (Exception x) when (x is HttpRequestException or TaskCanceledException)
        {
            throw new ForecastUnavailableException(x);
        }
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.ServiceUnavailable)
            throw new UserException((await response.Content.ReadFromJsonAsync<Problem>())!.Detail, (int)response.StatusCode);
        if (!response.IsSuccessStatusCode)
            throw new UserException("The forecasting service had an error. See the terminal running service.py.", 502);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
