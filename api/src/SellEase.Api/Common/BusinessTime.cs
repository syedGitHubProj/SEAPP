namespace SellEase.Api.Common;

/// <summary>
/// The business runs on Pakistan time (Asia/Karachi, UTC+5, no daylight saving). A fixed offset is
/// used so the result doesn't depend on the server having time-zone data installed.
/// </summary>
public static class BusinessTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(5);

    public static DateTimeOffset Now => DateTimeOffset.UtcNow.ToOffset(Offset);

    public static DateOnly Today => DateOnly.FromDateTime(Now.DateTime);
}
