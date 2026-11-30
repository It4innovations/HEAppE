using System;
using NodaTime;

namespace HEAppE.Utils;

public static class DateTimeZoneExtension
{
    private static string NormalizeZone(string zone)
    {
        if (string.IsNullOrEmpty(zone)) return zone;
        var z = zone.Trim();
        if (string.Equals(z, "CEST", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(z, "CET", StringComparison.OrdinalIgnoreCase))
        {
            return "Europe/Prague";
        }
        if (string.Equals(z, "EEST", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(z, "EET", StringComparison.OrdinalIgnoreCase))
        {
            return "Europe/Helsinki";
        }
        if (string.Equals(z, "WEST", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(z, "WET", StringComparison.OrdinalIgnoreCase))
        {
            return "Europe/London";
        }
        return z;
    }

    /// <summary>
    ///     DateTime.MinValue / MaxValue mean "not set" and cannot be shifted by a time zone offset
    ///     without falling outside the DateTime range, so they are returned unchanged.
    /// </summary>
    private static bool IsUnconvertible(DateTime value) => value == DateTime.MinValue || value == DateTime.MaxValue;

    /// <summary>
    ///     Convert date with specific zone to UTC
    ///     Available zones https://nodatime.org/TimeZones
    /// </summary>
    /// <param name="dateInZone">Date in zone</param>
    /// <param name="zone">Zone</param>
    /// <returns></returns>
    public static DateTime Convert(this DateTime dateInZone, string zone)
    {
        if (IsUnconvertible(dateInZone)) return dateInZone;
        zone = NormalizeZone(zone);
        var timeZone = string.IsNullOrEmpty(zone)
            ? DateTimeZoneProviders.Bcl.GetSystemDefault()
            : (DateTimeZoneProviders.Tzdb.GetZoneOrNull(zone) ?? DateTimeZoneProviders.Bcl.GetZoneOrNull(zone));

        if (timeZone == null)
        {
            timeZone = DateTimeZoneProviders.Bcl.GetSystemDefault();
        }

        var utcTime = LocalDateTime.FromDateTime(dateInZone).InZoneLeniently(timeZone).ToDateTimeUtc();
        return utcTime;
    }

    /// <summary>
    ///     Convert UTC date to local date in specific timezone
    /// </summary>
    public static DateTime? ConvertUtcToLocal(this DateTime? utcTime, string zone)
    {
        if (!utcTime.HasValue) return null;
        if (IsUnconvertible(utcTime.Value)) return utcTime.Value;
        zone = NormalizeZone(zone);
        var timeZone = string.IsNullOrEmpty(zone)
            ? DateTimeZoneProviders.Bcl.GetSystemDefault()
            : (DateTimeZoneProviders.Tzdb.GetZoneOrNull(zone) ?? DateTimeZoneProviders.Bcl.GetZoneOrNull(zone));

        if (timeZone == null)
        {
            timeZone = DateTimeZoneProviders.Bcl.GetSystemDefault();
        }

        var instant = Instant.FromDateTimeUtc(DateTime.SpecifyKind(utcTime.Value, DateTimeKind.Utc));
        return instant.InZone(timeZone).ToDateTimeUnspecified();
    }

    /// <summary>
    ///     Convert UTC date to local date in specific timezone
    /// </summary>
    public static DateTime ConvertUtcToLocal(this DateTime utcTime, string zone)
    {
        if (IsUnconvertible(utcTime)) return utcTime;
        zone = NormalizeZone(zone);
        var timeZone = string.IsNullOrEmpty(zone)
            ? DateTimeZoneProviders.Bcl.GetSystemDefault()
            : (DateTimeZoneProviders.Tzdb.GetZoneOrNull(zone) ?? DateTimeZoneProviders.Bcl.GetZoneOrNull(zone));

        if (timeZone == null)
        {
            timeZone = DateTimeZoneProviders.Bcl.GetSystemDefault();
        }

        var instant = Instant.FromDateTimeUtc(DateTime.SpecifyKind(utcTime, DateTimeKind.Utc));
        return instant.InZone(timeZone).ToDateTimeUnspecified();
    }

    /// <summary>
    ///     Convert date with local time to UTC
    /// </summary>
    /// <param name="dateInZone">Date in zone</param>
    /// <returns></returns>
    public static DateTime Convert(this DateTime dateInZone)
    {
        if (IsUnconvertible(dateInZone)) return dateInZone;
        var timeZone = DateTimeZoneProviders.Bcl.GetSystemDefault();
        var utcTime = LocalDateTime.FromDateTime(dateInZone).InZoneLeniently(timeZone).ToDateTimeUtc();
        return utcTime;
    }

    /// <summary>
    ///     Get actual date in UTC
    /// </summary>
    /// <returns></returns>
    public static DateTime GetActualTimeInUtc()
    {
        return SystemClock.Instance.GetCurrentInstant().ToDateTimeUtc();
    }
}