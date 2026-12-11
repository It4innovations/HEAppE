using HEAppE.DomainObjects.UserAndLimitationManagement.Enums;
using HEAppE.DomainObjects.UserAndLimitationManagement;
using HEAppE.DomainObjects.UserAndLimitationManagement.Extensions;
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
    [InlineData(5L, "userorg", null, null, "5 userorg sub:- sid:-")]
    [InlineData(7L, "jdoe", "a1b2-c3", "s9-x1", "7 jdoe sub:a1b2-c3 sid:s9-x1")]
    [InlineData(7L, "jdoe", "a1b2-c3", null, "7 jdoe sub:a1b2-c3 sid:-")]
    [InlineData(7L, null, "a1b2-c3", "s9-x1", "7 - sub:a1b2-c3 sid:s9-x1")]
    public void Convert_AuthenticatedUser_WritesMissingValuesAsDash(long userId, string? userName, string? userSub, string? userSid, string expected)
    {
        var properties = new PropertiesDictionary
        {
            ["userId"] = userId,
            ["userName"] = userName,
            ["userSub"] = userSub,
            ["userSid"] = userSid,
            ["userEmail"] = "j@doe.cz"
        };

        Render(properties).Should().Be(expected);
    }

    [Fact]
    public void Convert_UnauthenticatedUserAction_WritesAnonymous()
    {
        Render(new PropertiesDictionary { ["isUserAction"] = "true" }).Should().Be("0 ANONYMOUS sub:- sid:-");
    }

    [Fact]
    public void Convert_SystemEvent_WritesSystem()
    {
        Render(new PropertiesDictionary()).Should().Be("SYSTEM sub:- sid:-");
    }

    [Fact]
    public void Convert_ClaimWithLineBreak_CannotStartNewLogLine()
    {
        var properties = new PropertiesDictionary { ["userSub"] = "a1\r\nINFO forged", ["userSid"] = "s9" };

        Render(properties).Should().Be("0 - sub:a1INFO forged sid:s9");
    }

    [Fact]
    public void AddUserProperties_KeepsEmailOutOfTheLogContext()
    {
        try
        {
            HEAppE.Utils.LoggingUtils.AddUserPropertiesToLogThreadContext(7, "jdoe", "jdoe@example.com", "a1b2-c3", "s9-x1");

            log4net.LogicalThreadContext.Properties["userId"].Should().Be(7L);
            log4net.LogicalThreadContext.Properties["userSub"].Should().Be("a1b2-c3");
            log4net.LogicalThreadContext.Properties["userName"].Should().Be("jdoe");
            log4net.LogicalThreadContext.Properties["userEmail"].Should().BeNull();
        }
        finally
        {
            HEAppE.Utils.LoggingUtils.RemoveUserPropertiesFromLogThreadContext();
        }
    }

    [Theory]
    [InlineData(AdaptorUserType.Default, "jdoe", "7 (jdoe)")]
    [InlineData(AdaptorUserType.OpenId, null, "7")]
    [InlineData(AdaptorUserType.Lexis, null, "7")]
    public void UserName_IsWrittenOnlyForLocalAccounts(AdaptorUserType userType, string expectedName, string expectedLabel)
    {
        var user = new AdaptorUser { Id = 7, Username = "jdoe", UserType = userType };

        user.LogName().Should().Be(expectedName);
        user.LogLabel().Should().Be(expectedLabel);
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
