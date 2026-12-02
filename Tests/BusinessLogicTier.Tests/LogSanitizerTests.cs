using System;
using System.Collections.Generic;
using System.Text;
using FluentAssertions;
using HEAppE.DomainObjects.JobManagement;
using HEAppE.Utils;
using Xunit;

namespace HEAppE.BusinessLogicTier.Tests;

[Trait("Category", "Unit")]
public class LogSanitizerTests
{
    [Fact]
    public void SanitizeCommand_ReplacesBase64Payload()
    {
        var script = Convert.ToBase64String(Encoding.UTF8.GetBytes("sbatch --export API_TOKEN=\"secret-value-123\" job.sh"));
        var command = $"bash ~/.key_scripts/run_command.sh {script}";

        var result = LogSanitizer.SanitizeCommand(command);

        result.Should().Be($"bash ~/.key_scripts/run_command.sh [base64:{script.Length} chars]");
    }

    [Fact]
    public void SanitizeCommand_KeepsShortCommandAndRemovesNewLines()
    {
        LogSanitizer.SanitizeCommand("squeue -j 123\nfake").Should().Be("squeue -j 123fake");
    }

    [Fact]
    public void SanitizeCommand_OmitsCurlPayloadAndUrlCredentials()
    {
        var command = "curl -s -X POST -H \"Content-Type: application/json\" -d '{\"token\":\"abc\",\"q\":\"it'\\''s\"}' \"http://host:8080/api\" && git clone https://user:ghp_secret@github.com/org/repo.git";

        var result = LogSanitizer.SanitizeCommand(command);

        result.Should().Contain("-d '[payload omitted]'").And.Contain("https://***:***@github.com/org/repo.git")
            .And.NotContain("abc").And.NotContain("ghp_secret");
    }

    [Fact]
    public void SanitizeCommand_KeepsLongPlainPaths()
    {
        const string command = "ls /scratch/project/heappe/executions/instance/subexecutions/jobs/12345/tasks/67890";
        LogSanitizer.SanitizeCommand(command).Should().Be(command);
    }

    [Theory]
    [InlineData("short-secret")]
    [InlineData("0123456789abcdef0123456789abcde")]
    public void MaskToken_DoesNotRevealShortSecrets(string secret)
    {
        StringUtils.MaskToken(secret).Should().Be($"*** ({secret.Length} chars)");
    }

    [Fact]
    public void MaskValues_MasksRawAndShellEscapedValues()
    {
        var command = "sbatch --export API_TOKEN=\"to\\\"ken-1234\",PLAIN=\"abcd1234\" job.sh";

        var result = LogSanitizer.MaskValues(command, new[] { "to\"ken-1234", "abcd1234" });

        result.Should().Be("sbatch --export API_TOKEN=\"***\",PLAIN=\"***\" job.sh");
    }

    [Fact]
    public void MaskValues_IgnoresShortAndEmptyValues()
    {
        LogSanitizer.MaskValues("srun -n 8 --gpu job.sh", new[] { "8", "gpu", "", null })
            .Should().Be("srun -n 8 --gpu job.sh");
    }

    [Fact]
    public void JobSpecification_GetLogSensitiveValues_ReturnsEnvironmentAndParameterValues()
    {
        var job = new JobSpecification
        {
            EnvironmentVariables = new List<EnvironmentVariable> { new() { Name = "JOB_SECRET", Value = "job-secret" } },
            Tasks = new List<TaskSpecification>
            {
                new()
                {
                    EnvironmentVariables = new List<EnvironmentVariable> { new() { Name = "TASK_SECRET", Value = "task-secret" } },
                    CommandParameterValues = new List<CommandTemplateParameterValue> { new() { Value = "param-value" } }
                }
            }
        };

        job.GetLogSensitiveValues().Should().BeEquivalentTo("job-secret", "task-secret", "param-value");
    }
}
