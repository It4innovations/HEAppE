using System.Collections.Generic;
using FluentAssertions;
using HEAppE.ExtModels.DataTransfer.Models;
using HEAppE.ExtModels.JobManagement.Models;
using HEAppE.RestApi.Logging;
using HEAppE.RestApiModels.DataTransfer;
using HEAppE.RestUtils;
using Xunit;

namespace HEAppE.RestApi.IntegrationTests.Common;

public class LogRequestModelFilterTests
{
    [Fact]
    public void SerializeArguments_MasksValuesOfNameValuePairs()
    {
        var arguments = new Dictionary<string, object?>
        {
            ["variables"] = new List<EnvironmentVariableExt> { new() { Name = "API_TOKEN", Value = "super-secret" } }
        };

        var json = LogRequestModelFilter.SerializeArgumentsFast(arguments, null);

        json.Should().Contain("API_TOKEN").And.NotContain("super-secret");
    }

    [Fact]
    public void SerializeArguments_MasksHttpHeaderValuesAndPayload()
    {
        var model = new HttpPostToJobNodeModel
        {
            SubmittedTaskInfoId = 42,
            HttpRequest = "/api/run",
            HttpHeaders = new List<HTTPHeaderExt> { new() { Name = "Authorization", Value = "Bearer abc.def.ghi" } },
            HttpPayload = "{\"password\":\"hunter2\",\"data\":\"private\"}"
        };

        var json = LogRequestModelFilter.SerializeArgumentsFast(new Dictionary<string, object?> { ["model"] = model }, null);

        json.Should().Contain("42").And.NotContain("abc.def.ghi").And.NotContain("hunter2").And.NotContain("private");
    }

    [Fact]
    public void SerializeArguments_HeadersOnly_StripsQueryString()
    {
        var model = new HttpPostToJobNodeModel { SubmittedTaskInfoId = 1, HttpRequest = "/api/run?token=secret123" };

        var json = LogRequestModelFilter.SerializeArgumentsFast(new Dictionary<string, object?> { ["model"] = model }, null, headersOnly: true);

        json.Should().Contain("/api/run?***").And.NotContain("secret123");
    }

    [Fact]
    public void RedactBody_MasksNameValuePairsAndPersonalData()
    {
        const string body = "{\"envs\":[{\"name\":\"API_TOKEN\",\"value\":\"s3cr3t\"}],\"user\":{\"username\":\"jdoe\",\"email\":\"j@doe.cz\"}}";

        var redacted = SensitiveDataRedactor.RedactBody(body);

        redacted.Should().Contain("API_TOKEN").And.Contain("jdoe").And.NotContain("s3cr3t").And.NotContain("j@doe.cz");
    }

    [Fact]
    public void SerializeArguments_HeadersOnly_KeepsOnlyScalarProperties()
    {
        var model = new HttpPostToJobNodeModel
        {
            SubmittedTaskInfoId = 42,
            HttpRequest = "/api/run",
            HttpHeaders = new List<HTTPHeaderExt> { new() { Name = "X-Custom", Value = "value" } }
        };

        var json = LogRequestModelFilter.SerializeArgumentsFast(
            new Dictionary<string, object?> { ["model"] = model, ["id"] = 7L }, null, headersOnly: true);

        json.Should().Contain("42").And.Contain("/api/run").And.Contain("\"id\":7")
            .And.NotContain("X-Custom");
    }
}
