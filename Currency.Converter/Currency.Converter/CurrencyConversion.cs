using Microsoft.Extensions.Configuration;
using System.Collections.Concurrent;

namespace Currency.Converter;

public static class CurrencyConversion
{
    public static async Task<IResult> Handle(
        string currencyCode,
        decimal amount,
        CurrencyApiClient currencyClient)
    {
        // Validate currency code format (3 uppercase letters)
        if (string.IsNullOrWhiteSpace(currencyCode) ||
            currencyCode.Length != 3 ||
            !currencyCode.All(char.IsLetter))
        {
            return Results.BadRequest(
                new { error = "Currency code must be a 3-letter uppercase code (e.g., EUR, GBP)" });
        }

        // Validate amount (must be positive)
        if (amount < 0)
        {
            return Results.BadRequest(new { error = "Amount must be a positive number" });
        }

        decimal? rate = await GetExchangeRates(currencyCode, currencyClient);

        if (rate == null)
        {
            return Results.NotFound(
                new { error = $"Exchange rate for {currencyCode} not found or API error occurred" });
        }


        var convertedAmount = amount * rate.Value;

        return Results.Ok(new ExchangeRateResponse(
            Currency: currencyCode,
            BaseCurrency: "USD",
            Rate: rate.Value,
            Amount: amount,
            ConvertedAmount: convertedAmount
        ));
    }

    private static ConcurrentDictionary<string, ExchangeRate> _rateCache = new(); // Use distributed/hybrid cache
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);//TODO: get from configurations
    private record ExchangeRate(decimal Rate, DateTime Timestamp);
    private static ConcurrentDictionary<string, SemaphoreSlim> _semCache = new();
    //private static readonly SemaphoreSlim semaphore = new SemaphoreSlim(1, 1);

    private static async Task<decimal?> GetExchangeRates(string currencyCode, CurrencyApiClient currencyClient)
    {
        if (_rateCache.TryGetValue(currencyCode, out var cachedRate)
            && DateTime.UtcNow - cachedRate.Timestamp < CacheDuration)
        {
            return cachedRate.Rate;
        }

        var semaphore = _semCache.GetOrAdd(currencyCode, _ => new SemaphoreSlim(1, 1));

        var acquired = await semaphore.WaitAsync(TimeSpan.FromSeconds(5));// TODO: get from configurations

        if (!acquired)
        {
            //Couldn't acquired the lock during the given time, so return rates not timeout exception
            throw new TimeoutException("Rates could not retrive, please try again");
        }

        try
        {
            if (_rateCache.TryGetValue(currencyCode, out cachedRate)
            && DateTime.UtcNow - cachedRate.Timestamp < CacheDuration)
            {
                return cachedRate.Rate;
            }

            var rate = await currencyClient.GetExchangeRateAsync(currencyCode);

            if (rate != null)
            {
                _rateCache.AddOrUpdate(currencyCode, new ExchangeRate(rate.Value, DateTime.UtcNow),
                    (_, _) => new ExchangeRate(rate.Value, DateTime.UtcNow));
            }
        }
        finally
        {
            semaphore.Release();
        }


        

        return await currencyClient.GetExchangeRateAsync(currencyCode);
    }
}
