using System.Globalization;
using System.Text.Json;

namespace ClassBridge.Services;

// What one Egyptian pound is worth in other currencies, so someone outside Egypt
// can be shown about what a price is in their own money. Nothing is charged at
// these rates. They are read once a day from a free public file; the request
// names only the pound, nothing about the app or anyone using it.
public sealed class ExchangeRates(IHttpClientFactory clients, ILogger<ExchangeRates> log) : BackgroundService
{
    // One file (CC0, github.com/fawazahmed0/exchange-api) on two hosts.
    private static readonly string[] Sources =
    [
        "https://cdn.jsdelivr.net/npm/@fawazahmed0/currency-api@latest/v1/currencies/egp.min.json",
        "https://latest.currency-api.pages.dev/v1/currencies/egp.min.json"
    ];

    // The pound can move sharply: rates older than this are not shown at all.
    private const int MaxAgeDays = 7;

    private volatile Table? _table;

    private sealed record Table(DateOnly Date, IReadOnlyDictionary<string, decimal> Rates);

    // Null until the rates have been read, and for a currency they do not list.
    public (decimal Rate, DateOnly Date)? Find(string currency) =>
        _table is { } table
        && DateOnly.FromDateTime(DateTime.UtcNow).DayNumber - table.Date.DayNumber <= MaxAgeDays
        && table.Rates.TryGetValue(currency.ToLowerInvariant(), out var rate)
            ? (rate, table.Date)
            : null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var read = await RefreshAsync(stoppingToken);
            await Task.Delay(read ? TimeSpan.FromDays(1) : TimeSpan.FromMinutes(30), stoppingToken);
        }
    }

    private async Task<bool> RefreshAsync(CancellationToken stoppingToken)
    {
        foreach (var source in Sources)
        {
            try
            {
                using var http = clients.CreateClient(nameof(ExchangeRates));
                using var file = JsonDocument.Parse(await http.GetStringAsync(source, stoppingToken));

                var date = DateOnly.ParseExact(
                    file.RootElement.GetProperty("date").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                var rates = new Dictionary<string, decimal>();
                foreach (var entry in file.RootElement.GetProperty("egp").EnumerateObject())
                {
                    if (entry.Value.ValueKind == JsonValueKind.Number && entry.Value.TryGetDecimal(out var rate) && rate > 0)
                    {
                        rates[entry.Name] = rate;
                    }
                }

                _table = new Table(date, rates);
                return true;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // The app works without rates: prices simply show in pounds only.
                log.LogWarning("Exchange rates could not be read from {Host}: {Reason}",
                    new Uri(source).Host, exception.Message);
            }
        }

        return false;
    }
}
