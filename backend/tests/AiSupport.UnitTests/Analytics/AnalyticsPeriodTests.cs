using AiSupport.Api.Features.Analytics;

namespace AiSupport.UnitTests.Analytics;

public sealed class AnalyticsPeriodTests
{
    [Fact]
    public void Last_7_days_means_today_and_the_6_days_before_from_local_midnight()
    {
        var now = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

        var period = AnalyticsPeriod.For(now, 7, 0);

        Assert.Equal((new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 13)), (period.From, period.To));
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero), period.StartUtc);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero), period.PreviousStartUtc);
    }

    [Fact]
    public void Today_is_the_callers_today()
    {
        // 21:00 UTC on the 13th is already 02:00 on the 14th in Karachi (UTC+5) and still the 13th in New York (UTC-5).
        var now = new DateTimeOffset(2026, 12, 13, 21, 0, 0, TimeSpan.Zero);

        var karachi = AnalyticsPeriod.For(now, 30, 300);
        var newYork = AnalyticsPeriod.For(now, 30, -300);

        Assert.Equal(new DateOnly(2026, 12, 14), karachi.To);
        Assert.Equal(new DateTimeOffset(2026, 11, 14, 19, 0, 0, TimeSpan.Zero), karachi.StartUtc);   // Karachi midnight in UTC
        Assert.Equal(new DateOnly(2026, 12, 13), newYork.To);
        Assert.Equal(new DateTimeOffset(2026, 11, 14, 5, 0, 0, TimeSpan.Zero), newYork.StartUtc);
    }
}
