using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using HEAppE.ExtModels.ClusterInformation.Models;
using HEAppE.RestApi.IntegrationTests.Infrastructure;
using Xunit;
using FluentAssertions;

namespace HEAppE.RestApi.IntegrationTests.ClusterInformation;

[Trait("Category", "Integration")]
public class ClusterInformationTests : IntegrationTestBase
{
    public ClusterInformationTests(HEAppEWebApplicationFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task ListAvailableClusters_ReturnsClustersWithNavigationProperties()
    {
        //var sessionCode = await GetAdminSessionCodeAsync();
        var response = await _client.GetAsync($"/heappe/ClusterInformation/ListAvailableClusters");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var clusters = await _client.GetJsonAsync<List<ClusterExt>>($"/heappe/ClusterInformation/ListAvailableClusters");
        clusters.Should().NotBeNullOrEmpty();

        foreach (var cluster in clusters)
        {
            cluster.ShouldHaveLoadedNodeTypes();
            cluster.ShouldHaveLoadedFileTransferMethods();
        }
    }

    [Fact]
    public async Task ListClusterNodeTypes_ReturnsNodeTypes()
    {
        //var sessionCode = await GetAdminSessionCodeAsync();
        var response = await _client.GetAsync($"/heappe/Management/ClusterNodeTypes");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var nodeTypes = await _client.GetJsonAsync<List<ClusterNodeTypeExt>>($"/heappe/Management/ClusterNodeTypes");
        nodeTypes.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task ListAvailableClusters_WithoutAuth_ReturnsUnauthorized()
    {
        //TODO: remove sessionCode below
        _client.ClearAuth();
        var response = await _client.GetAsync("/heappe/ClusterInformation/ListAvailableClusters?sessionCode=invalid-session");
        response.StatusCode.Should().Match(sc => sc == HttpStatusCode.Unauthorized || sc == HttpStatusCode.Forbidden || sc == HttpStatusCode.BadRequest);
    }
}
