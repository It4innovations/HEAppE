using System;
using FluentAssertions;
using HEAppE.RestApi.Logging;
using log4net.Core;
using log4net.Layout;
using log4net.Util;
using Xunit;

namespace HEAppE.RestApi.IntegrationTests.Common;

public class UserContextPropertyConverterTests
{
    [Theory]
    [InlineData(5L, "userorg", null, "5 userorg -")]
    [InlineData(7L, "jdoe", "a1b2-c3", "7 jdoe a1b2-c3")]
    [InlineData(7L, null, "a1b2-c3", "7 - a1b2-c3")]
    public void Convert_AuthenticatedUser_WritesMissingValuesAsDash(long userId, string? userName, string? userSub, string expected)
    {
        var properties = new PropertiesDictionary
        {
            ["userId"] = userId,
            ["userName"] = userName,
            ["userSub"] = userSub,
            ["userEmail"] = "j@doe.cz"
        };

        Render(properties).Should().Be(expected);
    }

    [Fact]
    public void Convert_UnauthenticatedUserAction_WritesAnonymous()
    {
        Render(new PropertiesDictionary { ["isUserAction"] = "true" }).Should().Be("0 ANONYMOUS ANONYMOUS");
    }

    [Fact]
    public void Convert_SystemEvent_WritesSystem()
    {
        Render(new PropertiesDictionary()).Should().Be("SYSTEM");
    }

    private static string Render(PropertiesDictionary properties)
    {
        var layout = new PatternLayout { ConversionPattern = "%userContext" };
        layout.AddConverter("userContext", typeof(UserContextPropertyConverter));
        layout.ActivateOptions();

        var data = new LoggingEventData { Message = "m", TimeStampUtc = DateTime.UtcNow, Properties = properties };
        return layout.Format(new LoggingEvent(data));
    }
}
