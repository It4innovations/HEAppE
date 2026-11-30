using System;
using HEAppE.Utils;
using FluentAssertions;
using Xunit;

namespace HEAppE.BusinessLogicTier.Tests;

[Trait("Category", "Unit")]
public class DateTimeZoneExtensionTests
{
    // Zones west of UTC (and zones with negative LMT offset for year 1, e.g. Europe/Dublin)
    // used to push DateTime.MinValue out of the DateTime range; zones east of UTC did the same for MaxValue.
    public static TheoryData<string> Zones => new()
    {
        "UTC", "Europe/Prague", "Europe/Dublin", "America/New_York", "Pacific/Auckland"
    };

    [Theory]
    [MemberData(nameof(Zones))]
    public void ConvertUtcToLocal_UnsetDates_AreReturnedUnchanged(string zone)
    {
        DateTime.MinValue.ConvertUtcToLocal(zone).Should().Be(DateTime.MinValue);
        DateTime.MaxValue.ConvertUtcToLocal(zone).Should().Be(DateTime.MaxValue);
        ((DateTime?)DateTime.MinValue).ConvertUtcToLocal(zone).Should().Be(DateTime.MinValue);
        ((DateTime?)null).ConvertUtcToLocal(zone).Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(Zones))]
    public void Convert_UnsetDates_AreReturnedUnchanged(string zone)
    {
        DateTime.MinValue.Convert(zone).Should().Be(DateTime.MinValue);
        DateTime.MaxValue.Convert(zone).Should().Be(DateTime.MaxValue);
    }

    [Fact]
    public void ConvertUtcToLocal_RegularDate_IsShiftedByZoneOffset()
    {
        var utc = new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);

        utc.ConvertUtcToLocal("Europe/Prague").Should().Be(new DateTime(2026, 1, 15, 13, 0, 0));
        utc.ConvertUtcToLocal("America/New_York").Should().Be(new DateTime(2026, 1, 15, 7, 0, 0));
    }
}
