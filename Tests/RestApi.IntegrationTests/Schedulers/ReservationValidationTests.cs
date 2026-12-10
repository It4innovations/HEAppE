using HEAppE.Utils.Validation;
using Xunit;
using FluentAssertions;

namespace HEAppE.RestApi.IntegrationTests.Schedulers;

[Trait("Category", "Unit")]
public class ReservationValidationTests
{
    [Theory]
    [InlineData("maint")]
    [InlineData("dd-2026_12.prod")]
    [InlineData("resv1,resv2")]
    public void IsSafeSchedulerReservation_AcceptsReservationNames(string reservation)
    {
        RemotePathGuard.IsSafeSchedulerReservation(reservation).Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("x;touch /tmp/c1;")]
    [InlineData("x$(id)")]
    [InlineData("x`id`")]
    [InlineData("x|id")]
    [InlineData("x&&id")]
    [InlineData("a b")]
    [InlineData("x\nid")]
    [InlineData("-x")]
    [InlineData("--partition=evil")]
    [InlineData("a,")]
    [InlineData(",a")]
    [InlineData("a,,b")]
    [InlineData("x'y")]
    [InlineData("x\"y")]
    public void IsSafeSchedulerReservation_RejectsUnsafeValues(string reservation)
    {
        RemotePathGuard.IsSafeSchedulerReservation(reservation).Should().BeFalse();
    }
}
