using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Moq;
using Moq.Protected;
using HEAppE.ConnectionPool;
using HEAppE.DomainObjects.ClusterInformation;
using HEAppE.DomainObjects.JobManagement;
using HEAppE.DomainObjects.JobManagement.JobInformation;
using HEAppE.HpcConnectionFramework.SchedulerAdapters.QScheduler.Generic;
using HEAppE.HpcConnectionFramework.SchedulerAdapters.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;

namespace SshCaAPITests;

public class QSchedulerSchedulerAdapterTests
{
    private readonly Mock<IHttpClientFactory> _mockHttpClientFactory;
    private readonly Mock<HttpMessageHandler> _mockHttpMessageHandler;
    private readonly QSchedulerSchedulerAdapter _adapter;

    public QSchedulerSchedulerAdapterTests()
    {
        _mockHttpClientFactory = new Mock<IHttpClientFactory>();
        _mockHttpMessageHandler = new Mock<HttpMessageHandler>();
        
        var mockConvertor = new Mock<ISchedulerDataConvertor>();
        
        _adapter = new QSchedulerSchedulerAdapter(
            mockConvertor.Object,
            _mockHttpClientFactory.Object,
            NullLogger.Instance
        );
    }

    private JobSpecification CreateMockJobSpecification(Cluster cluster, Project project, string machineQueue, int walltimeLimit = 3600)
    {
        var nodeType = new ClusterNodeType
        {
            Queue = machineQueue,
            Cluster = cluster
        };

        var clusterUser = new ClusterAuthenticationCredentials
        {
            Username = "testuser"
        };

        // Use temp directory for scratch storage path in tests
        var tempScratch = Path.GetTempPath().Replace('\\', '/').TrimEnd('/');

        var clusterProject = new ClusterProject
        {
            ProjectId = project.Id,
            ClusterId = cluster.Id,
            ScratchStoragePath = tempScratch,
            ProjectStoragePath = tempScratch,
            Cluster = cluster
        };
        cluster.ClusterProjects = new List<ClusterProject> { clusterProject };

        var jobSpec = new JobSpecification
        {
            Id = 50,
            Cluster = cluster,
            Project = project,
            ProjectId = project.Id,
            ClusterUser = clusterUser,
            Tasks = new List<TaskSpecification>()
        };

        var taskSpec = new TaskSpecification
        {
            Id = 100,
            ClusterNodeType = nodeType,
            WalltimeLimit = walltimeLimit,
            JobSpecification = jobSpec
        };
        jobSpec.Tasks.Add(taskSpec);

        return jobSpec;
    }

    [Fact]
    public async Task SubmitJobAsync_QPUSecondsConfigured_RegistersProjectAndSubmitsTask()
    {
        // Arrange
        var cluster = new Cluster
        {
            Id = 1,
            MasterNodeName = "localhost",
            Port = 3000,
            ConnectionProtocol = ClusterConnectionProtocol.Http,
            CustomConfiguration = new Dictionary<string, string>
            {
                { "QSchedulerPort", "3000" }
            }
        };

        var project = new Project
        {
            Id = 10,
            Name = "MyProject",
            AccountingString = "MyProjectAcc",
            UsageType = HEAppE.DomainObjects.JobReporting.Enums.UsageType.QPUSeconds,
            ProjectClusterNodeTypeAggregations = new List<ProjectClusterNodeTypeAggregation>
            {
                new ProjectClusterNodeTypeAggregation
                {
                    AllocationAmount = 5000, // 5000 QPUSeconds
                    ClusterNodeTypeAggregation = new ClusterNodeTypeAggregation
                    {
                        Name = "QPUSeconds"
                    }
                }
            }
        };

        var jobSpec = CreateMockJobSpecification(cluster, project, "MachineSimulator", 3600);
        var directConn = new HttpConnection("http://localhost:3000");

        // Staging the payload file locally
        var taskDir = HEAppE.Utils.FileSystemUtils.GetTaskClusterDirectoryPath(jobSpec.Tasks.First(), "Identifier", "HEAppE/Executions").Replace('\\', '/');
        var payloadPath = $"{taskDir}/payload.json";
        Directory.CreateDirectory(Path.GetDirectoryName(payloadPath));
        System.IO.File.WriteAllText(payloadPath, "{}");

        try
        {
            // Mock HTTP calls:
            // 1. POST /projects -> 201 Created
            // 2. POST /tasks?machine_id=MachineSimulator -> 201 (Returns "123" as taskId)
            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/projects")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.Created,
                    Content = new StringContent("Created")
                });

            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/tasks")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.Created,
                    Content = new StringContent("123")
                });

            _mockHttpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
                .Returns(() => new HttpClient(_mockHttpMessageHandler.Object, disposeHandler: false));

            // Act
            var results = await _adapter.SubmitJobAsync(directConn, jobSpec, null);

            // Assert
            Assert.Single(results);
            var submittedTask = results.First();
            Assert.Equal("task:123", submittedTask.ScheduledJobId);
            Assert.Equal(TaskState.Submitted, submittedTask.State);
        }
        finally
        {
            if (System.IO.File.Exists(payloadPath))
            {
                System.IO.File.Delete(payloadPath);
            }
        }
    }

    [Fact]
    public async Task SubmitJobAsync_MissingQPUSeconds_ThrowsArgumentException()
    {
        // Arrange
        var cluster = new Cluster
        {
            Id = 1,
            MasterNodeName = "localhost",
            ConnectionProtocol = ClusterConnectionProtocol.Http
        };

        var project = new Project
        {
            Id = 10,
            Name = "MyProject",
            AccountingString = "MyProjectAcc",
            UsageType = HEAppE.DomainObjects.JobReporting.Enums.UsageType.QPUSeconds,
            ProjectClusterNodeTypeAggregations = new List<ProjectClusterNodeTypeAggregation>() // empty limit
        };

        var jobSpec = CreateMockJobSpecification(cluster, project, "MachineSimulator", 3600);
        var directConn = new HttpConnection("http://localhost:3000");

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => _adapter.SubmitJobAsync(directConn, jobSpec, null));
    }

    [Fact]
    public async Task SubmitJobAsync_WrongUsageType_ThrowsArgumentException()
    {
        // Arrange
        var cluster = new Cluster
        {
            Id = 1,
            MasterNodeName = "localhost",
            ConnectionProtocol = ClusterConnectionProtocol.Http
        };

        var project = new Project
        {
            Id = 10,
            Name = "MyProject",
            AccountingString = "MyProjectAcc",
            UsageType = HEAppE.DomainObjects.JobReporting.Enums.UsageType.NodeHours,
            ProjectClusterNodeTypeAggregations = new List<ProjectClusterNodeTypeAggregation>
            {
                new ProjectClusterNodeTypeAggregation
                {
                    AllocationAmount = 5000,
                    ClusterNodeTypeAggregation = new ClusterNodeTypeAggregation
                    {
                        Name = "QPUSeconds"
                    }
                }
            }
        };

        var jobSpec = CreateMockJobSpecification(cluster, project, "MachineSimulator", 3600);
        var directConn = new HttpConnection("http://localhost:3000");

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => _adapter.SubmitJobAsync(directConn, jobSpec, null));
    }

    [Fact]
    public async Task SubmitJobAsync_ProjectAlreadyExists_HandlesConflictGracefully()
    {
        // Arrange
        var cluster = new Cluster
        {
            Id = 1,
            MasterNodeName = "localhost",
            ConnectionProtocol = ClusterConnectionProtocol.Http
        };

        var project = new Project
        {
            Id = 10,
            Name = "MyProject",
            AccountingString = "MyProjectAcc",
            UsageType = HEAppE.DomainObjects.JobReporting.Enums.UsageType.QPUSeconds,
            ProjectClusterNodeTypeAggregations = new List<ProjectClusterNodeTypeAggregation>
            {
                new ProjectClusterNodeTypeAggregation
                {
                    AllocationAmount = 5000,
                    ClusterNodeTypeAggregation = new ClusterNodeTypeAggregation
                    {
                        Name = "QPUSeconds"
                    }
                }
            }
        };

        var jobSpec = CreateMockJobSpecification(cluster, project, "MachineSimulator", 3600);
        var directConn = new HttpConnection("http://localhost:3000");

        // Staging the payload file locally
        var taskDir = HEAppE.Utils.FileSystemUtils.GetTaskClusterDirectoryPath(jobSpec.Tasks.First(), "Identifier", "HEAppE/Executions").Replace('\\', '/');
        var payloadPath = $"{taskDir}/payload.json";
        Directory.CreateDirectory(Path.GetDirectoryName(payloadPath));
        System.IO.File.WriteAllText(payloadPath, "{}");

        try
        {
            // Mock POST /projects to return 409 Conflict
            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/projects")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.Conflict,
                    Content = new StringContent("Project already exists")
                });

            // Mock PATCH /projects to succeed
            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Patch && req.RequestUri.AbsolutePath.Contains("/projects")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.OK,
                    Content = new StringContent("{}")
                });

            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/tasks")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.Created,
                    Content = new StringContent("123")
                });

            _mockHttpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
                .Returns(() => new HttpClient(_mockHttpMessageHandler.Object, disposeHandler: false));

            // Act
            var results = await _adapter.SubmitJobAsync(directConn, jobSpec, null);

            // Assert
            Assert.Single(results);
            Assert.Equal("task:123", results.First().ScheduledJobId);
        }
        finally
        {
            if (System.IO.File.Exists(payloadPath))
            {
                System.IO.File.Delete(payloadPath);
            }
        }
    }

    [Fact]
    public async Task SubmitJobAsync_MultipleQPUSecondsConfigured_SumsAggregationsAndRegistersProject()
    {
        // Arrange
        var cluster = new Cluster
        {
            Id = 1,
            MasterNodeName = "localhost",
            Port = 3000,
            ConnectionProtocol = ClusterConnectionProtocol.Http,
            CustomConfiguration = new Dictionary<string, string>
            {
                { "QSchedulerPort", "3000" }
            }
        };

        var project = new Project
        {
            Id = 10,
            Name = "MyProject_MultipleAggregations",
            AccountingString = "MyProjectAcc_MultipleAggregations",
            UsageType = HEAppE.DomainObjects.JobReporting.Enums.UsageType.QPUSeconds,
            ProjectClusterNodeTypeAggregations = new List<ProjectClusterNodeTypeAggregation>
            {
                new ProjectClusterNodeTypeAggregation
                {
                    AllocationAmount = 3000,
                    ClusterNodeTypeAggregation = new ClusterNodeTypeAggregation
                    {
                        Name = "QPUSeconds"
                    }
                },
                new ProjectClusterNodeTypeAggregation
                {
                    AllocationAmount = 2000,
                    ClusterNodeTypeAggregation = new ClusterNodeTypeAggregation
                    {
                        Name = "QPUSeconds"
                    }
                }
            }
        };

        var jobSpec = CreateMockJobSpecification(cluster, project, "MachineSimulator", 3600);
        var directConn = new HttpConnection("http://localhost:3000");

        // Staging the payload file locally
        var taskDir = HEAppE.Utils.FileSystemUtils.GetTaskClusterDirectoryPath(jobSpec.Tasks.First(), "Identifier", "HEAppE/Executions").Replace('\\', '/');
        var payloadPath = $"{taskDir}/payload.json";
        Directory.CreateDirectory(Path.GetDirectoryName(payloadPath));
        System.IO.File.WriteAllText(payloadPath, "{}");

        try
        {
            // Verify that the limit payload registers 5000000 ms (converted from 3000 + 2000 = 5000 QPUSeconds)
            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => 
                        req.Method == HttpMethod.Post && 
                        req.RequestUri.AbsolutePath.Contains("/projects") && 
                        req.Content.ReadAsStringAsync().Result.Contains("\"limit_ms\":5000000")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.Created,
                    Content = new StringContent("Created")
                })
                .Verifiable();

            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/tasks")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.Created,
                    Content = new StringContent("123")
                });

            _mockHttpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
                .Returns(() => new HttpClient(_mockHttpMessageHandler.Object, disposeHandler: false));

            // Act
            var results = await _adapter.SubmitJobAsync(directConn, jobSpec, null);

            // Assert
            Assert.Single(results);
            Assert.Equal("task:123", results.First().ScheduledJobId);
            _mockHttpMessageHandler.Verify();
        }
        finally
        {
            if (System.IO.File.Exists(payloadPath))
            {
                System.IO.File.Delete(payloadPath);
            }
        }
    }

    [Fact]
    public async Task SubmitJobAsync_WithEnableCallbackAndLongInstanceId_SendsFullInstanceIdentifierPath()
    {
        // Arrange
        var longInstanceId = "heappe-instance-identifier-longer-than-12-chars";
        var cluster = new Cluster
        {
            Id = 1,
            MasterNodeName = "localhost",
            Port = 3000,
            ConnectionProtocol = ClusterConnectionProtocol.Http,
            CustomConfiguration = new Dictionary<string, string>
            {
                { "QSchedulerPort", "3000" },
                { "EnableCallback", "true" },
                { "InstanceIdentifierPath", longInstanceId }
            }
        };

        var project = new Project
        {
            Id = 10,
            Name = "MyProject",
            AccountingString = "MyProjectAcc",
            UsageType = HEAppE.DomainObjects.JobReporting.Enums.UsageType.QPUSeconds,
            ProjectClusterNodeTypeAggregations = new List<ProjectClusterNodeTypeAggregation>
            {
                new ProjectClusterNodeTypeAggregation
                {
                    AllocationAmount = 5000,
                    ClusterNodeTypeAggregation = new ClusterNodeTypeAggregation { Name = "QPUSeconds" }
                }
            }
        };

        var jobSpec = CreateMockJobSpecification(cluster, project, "MachineSimulator", 3600);
        var directConn = new HttpConnection("http://localhost:3000");
        var taskDir = HEAppE.Utils.FileSystemUtils.GetTaskClusterDirectoryPath(jobSpec.Tasks.First(), longInstanceId, "HEAppE/Executions").Replace('\\', '/');
        var payloadPath = $"{taskDir}/payload.json";
        Directory.CreateDirectory(Path.GetDirectoryName(payloadPath)!);
        System.IO.File.WriteAllText(payloadPath, "{}");

        try
        {
            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/projects")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.Created, Content = new StringContent("Created") });

            HttpRequestMessage? capturedTaskRequest = null;
            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/tasks")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .Callback<HttpRequestMessage, CancellationToken>((req, _) => capturedTaskRequest = req)
                .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.Created, Content = new StringContent("123") });

            _mockHttpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
                .Returns(() => new HttpClient(_mockHttpMessageHandler.Object, disposeHandler: false));

            // Act
            var results = await _adapter.SubmitJobAsync(directConn, jobSpec, null);

            // Assert
            Assert.NotNull(capturedTaskRequest);
            var query = capturedTaskRequest!.RequestUri!.Query;
            Assert.Contains($"notify={longInstanceId}", query);
            Assert.Contains("time_limit_ms=3600000", query);
        }
        finally
        {
            if (System.IO.File.Exists(payloadPath))
            {
                System.IO.File.Delete(payloadPath);
            }
        }
    }

    [Fact]
    public async Task SubmitJobAsync_WithEnableCallbackAndClusterNotifier_SendsClusterNotifier()
    {
        // Arrange
        var cluster = new Cluster
        {
            Id = 1,
            MasterNodeName = "localhost",
            Port = 3000,
            ConnectionProtocol = ClusterConnectionProtocol.Http,
            CustomConfiguration = new Dictionary<string, string>
            {
                { "QSchedulerPort", "3000" },
                { "EnableCallback", "true" },
                { "QSchedulerNotifier", "cluster_notif" }
            }
        };

        var project = new Project
        {
            Id = 10,
            Name = "MyProject",
            AccountingString = "MyProjectAcc",
            UsageType = HEAppE.DomainObjects.JobReporting.Enums.UsageType.QPUSeconds,
            ProjectClusterNodeTypeAggregations = new List<ProjectClusterNodeTypeAggregation>
            {
                new ProjectClusterNodeTypeAggregation
                {
                    AllocationAmount = 5000,
                    ClusterNodeTypeAggregation = new ClusterNodeTypeAggregation { Name = "QPUSeconds" }
                }
            }
        };

        var jobSpec = CreateMockJobSpecification(cluster, project, "MachineSimulator", 1800);
        var directConn = new HttpConnection("http://localhost:3000");
        var taskDir = HEAppE.Utils.FileSystemUtils.GetTaskClusterDirectoryPath(jobSpec.Tasks.First(), "Identifier", "HEAppE/Executions").Replace('\\', '/');
        var payloadPath = $"{taskDir}/payload.json";
        Directory.CreateDirectory(Path.GetDirectoryName(payloadPath)!);
        System.IO.File.WriteAllText(payloadPath, "{}");

        try
        {
            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/projects")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.Created, Content = new StringContent("Created") });

            HttpRequestMessage? capturedTaskRequest = null;
            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/tasks")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .Callback<HttpRequestMessage, CancellationToken>((req, _) => capturedTaskRequest = req)
                .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.Created, Content = new StringContent("123") });

            _mockHttpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
                .Returns(() => new HttpClient(_mockHttpMessageHandler.Object, disposeHandler: false));

            // Act
            var results = await _adapter.SubmitJobAsync(directConn, jobSpec, null);

            // Assert
            Assert.NotNull(capturedTaskRequest);
            var query = capturedTaskRequest!.RequestUri!.Query;
            Assert.Contains("notify=cluster_notif", query);
            Assert.Contains("time_limit_ms=1800000", query);
        }
        finally
        {
            if (System.IO.File.Exists(payloadPath))
            {
                System.IO.File.Delete(payloadPath);
            }
        }
    }

    [Fact]
    public async Task SubmitJobAsync_WithEnableCallbackAndInstanceId_SendsInstanceIdentifierPath()
    {
        // Arrange
        var cluster = new Cluster
        {
            Id = 1,
            MasterNodeName = "localhost",
            Port = 3000,
            ConnectionProtocol = ClusterConnectionProtocol.Http,
            CustomConfiguration = new Dictionary<string, string>
            {
                { "QSchedulerPort", "3000" },
                { "EnableCallback", "true" },
                { "InstanceIdentifierPath", "heappe-dev" }
            }
        };

        var project = new Project
        {
            Id = 10,
            Name = "MyProject",
            AccountingString = "MyProjectAcc",
            UsageType = HEAppE.DomainObjects.JobReporting.Enums.UsageType.QPUSeconds,
            ProjectClusterNodeTypeAggregations = new List<ProjectClusterNodeTypeAggregation>
            {
                new ProjectClusterNodeTypeAggregation
                {
                    AllocationAmount = 5000,
                    ClusterNodeTypeAggregation = new ClusterNodeTypeAggregation { Name = "QPUSeconds" }
                }
            }
        };

        var jobSpec = CreateMockJobSpecification(cluster, project, "MachineSimulator", 3600);
        var directConn = new HttpConnection("http://localhost:3000");
        var taskDir = HEAppE.Utils.FileSystemUtils.GetTaskClusterDirectoryPath(jobSpec.Tasks.First(), "heappe-dev", "HEAppE/Executions").Replace('\\', '/');
        var payloadPath = $"{taskDir}/payload.json";
        Directory.CreateDirectory(Path.GetDirectoryName(payloadPath)!);
        System.IO.File.WriteAllText(payloadPath, "{}");

        try
        {
            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/projects")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.Created, Content = new StringContent("Created") });

            HttpRequestMessage? capturedTaskRequest = null;
            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/tasks")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .Callback<HttpRequestMessage, CancellationToken>((req, _) => capturedTaskRequest = req)
                .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.Created, Content = new StringContent("123") });

            _mockHttpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
                .Returns(() => new HttpClient(_mockHttpMessageHandler.Object, disposeHandler: false));

            // Act
            var results = await _adapter.SubmitJobAsync(directConn, jobSpec, null);

            // Assert
            Assert.NotNull(capturedTaskRequest);
            var query = capturedTaskRequest!.RequestUri!.Query;
            Assert.Contains("notify=heappe-dev", query);
        }
        finally
        {
            if (System.IO.File.Exists(payloadPath))
            {
                System.IO.File.Delete(payloadPath);
            }
        }
    }

    [Fact]
    public async Task SubmitJobAsync_WithoutEnableCallback_DoesNotSendNotify()
    {
        // Arrange
        var cluster = new Cluster
        {
            Id = 1,
            MasterNodeName = "localhost",
            Port = 3000,
            ConnectionProtocol = ClusterConnectionProtocol.Http,
            CustomConfiguration = new Dictionary<string, string>
            {
                { "QSchedulerPort", "3000" },
                { "EnableCallback", "false" },
                { "InstanceIdentifierPath", "heappe-dev" },
                { "QSchedulerNotifier", "cluster_notif" }
            }
        };

        var project = new Project
        {
            Id = 10,
            Name = "MyProject",
            AccountingString = "MyProjectAcc",
            UsageType = HEAppE.DomainObjects.JobReporting.Enums.UsageType.QPUSeconds,
            ProjectClusterNodeTypeAggregations = new List<ProjectClusterNodeTypeAggregation>
            {
                new ProjectClusterNodeTypeAggregation
                {
                    AllocationAmount = 5000,
                    ClusterNodeTypeAggregation = new ClusterNodeTypeAggregation { Name = "QPUSeconds" }
                }
            }
        };

        var jobSpec = CreateMockJobSpecification(cluster, project, "MachineSimulator", 3600);
        var directConn = new HttpConnection("http://localhost:3000");
        var taskDir = HEAppE.Utils.FileSystemUtils.GetTaskClusterDirectoryPath(jobSpec.Tasks.First(), "heappe-dev", "HEAppE/Executions").Replace('\\', '/');
        var payloadPath = $"{taskDir}/payload.json";
        Directory.CreateDirectory(Path.GetDirectoryName(payloadPath)!);
        System.IO.File.WriteAllText(payloadPath, "{}");

        try
        {
            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/projects")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.Created, Content = new StringContent("Created") });

            HttpRequestMessage? capturedTaskRequest = null;
            _mockHttpMessageHandler.Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/tasks")),
                    ItExpr.IsAny<CancellationToken>()
                )
                .Callback<HttpRequestMessage, CancellationToken>((req, _) => capturedTaskRequest = req)
                .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.Created, Content = new StringContent("123") });

            _mockHttpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
                .Returns(() => new HttpClient(_mockHttpMessageHandler.Object, disposeHandler: false));

            // Act
            var results = await _adapter.SubmitJobAsync(directConn, jobSpec, null);

            // Assert
            Assert.NotNull(capturedTaskRequest);
            var query = capturedTaskRequest!.RequestUri!.Query;
            Assert.DoesNotContain("notify=", query);
        }
        finally
        {
            if (System.IO.File.Exists(payloadPath))
            {
                System.IO.File.Delete(payloadPath);
            }
        }
    }

    [Fact]
    public async Task OpenSessionAsync_WithEnableCallback_SendsInstanceIdentifierPathInSessionUrl()
    {
        // Arrange
        var cluster = new Cluster
        {
            Id = 1,
            MasterNodeName = "localhost",
            Port = 3000,
            ConnectionProtocol = ClusterConnectionProtocol.Http,
            CustomConfiguration = new Dictionary<string, string>
            {
                { "QSchedulerPort", "3000" },
                { "EnableCallback", "true" },
                { "InstanceIdentifierPath", "heappe-instance-session" }
            }
        };

        var project = new Project
        {
            Id = 10,
            Name = "MyProject",
            AccountingString = "MyProjectAcc",
            UsageType = HEAppE.DomainObjects.JobReporting.Enums.UsageType.QPUSeconds,
            ProjectClusterNodeTypeAggregations = new List<ProjectClusterNodeTypeAggregation>
            {
                new ProjectClusterNodeTypeAggregation
                {
                    AllocationAmount = 5000,
                    ClusterNodeTypeAggregation = new ClusterNodeTypeAggregation { Name = "QPUSeconds" }
                }
            }
        };

        var directConn = new HttpConnection("http://localhost:3000");
        HttpRequestMessage? capturedSessionRequest = null;

        _mockHttpMessageHandler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/projects")),
                ItExpr.IsAny<CancellationToken>()
            )
            .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.Created, Content = new StringContent("Created") });

        _mockHttpMessageHandler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/sessions")),
                ItExpr.IsAny<CancellationToken>()
            )
            .Callback<HttpRequestMessage, CancellationToken>((req, _) => capturedSessionRequest = req)
            .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.Created, Content = new StringContent("777") });

        _mockHttpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(_mockHttpMessageHandler.Object, disposeHandler: false));

        // Act
        var sessionId = await _adapter.OpenSessionAsync(directConn, cluster, "TestMachine", project, 3600);

        // Assert
        Assert.Equal(777, sessionId);
        Assert.NotNull(capturedSessionRequest);
        var query = capturedSessionRequest!.RequestUri!.Query;
        Assert.Contains("notify=heappe-instance-session", query);
        Assert.Contains("time_limit_ms=3600000", query);
        Assert.Contains("machine=TestMachine", query);
        Assert.Contains("project=MyProjectAcc", query);
    }

    [Fact]
    public async Task GetActualTasksInfoAsync_DeferredSessionOpens_SubmitsTaskUsingInMemoryPayloadWithoutDisk()
    {
        // Arrange
        var cluster = new Cluster
        {
            Id = 1,
            MasterNodeName = "localhost",
            Port = 3000,
            ConnectionProtocol = ClusterConnectionProtocol.Http,
            CustomConfiguration = new Dictionary<string, string>
            {
                { "QSchedulerPort", "3000" },
                { "EnableCallback", "true" },
                { "InstanceIdentifierPath", "heappe-dev" }
            }
        };

        var project = new Project
        {
            Id = 10,
            Name = "MyProject",
            AccountingString = "MyProjectAcc",
            UsageType = HEAppE.DomainObjects.JobReporting.Enums.UsageType.QPUSeconds
        };

        var jobSpec = CreateMockJobSpecification(cluster, project, "MachineSimulator", 3600);
        var directConn = new HttpConnection("http://localhost:3000");

        const long testTaskId = 940;
        const long sessionId = 94;
        const long qSchedulerTaskId = 555;
        var payloadBytes = Encoding.UTF8.GetBytes("{\"quantum_circuit\": \"superposition_test\"}");

        // Store payload purely in-memory (no files created on disk!)
        HEAppE.Utils.QSchedulerPayloadContext.StoreBySpecificationId(testTaskId, payloadBytes);

        var taskSpec = jobSpec.Tasks.First();
        taskSpec.Id = testTaskId;
        taskSpec.ClusterNodeType = new ClusterNodeType { Queue = "VLQ" };

        var taskInfo = new SubmittedTaskInfo
        {
            Id = testTaskId,
            Name = testTaskId.ToString(),
            ScheduledJobId = $"session:{sessionId}",
            State = TaskState.Submitted,
            Specification = taskSpec,
            NodeType = taskSpec.ClusterNodeType,
            ForceSessionSubmit = true
        };

        string? capturedContent = null;
        HttpRequestMessage? capturedTaskSubmitRequest = null;

        // Mock GET sessions/94 -> "open"
        _mockHttpMessageHandler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Get && req.RequestUri.AbsolutePath.Contains($"/sessions/{sessionId}")),
                ItExpr.IsAny<CancellationToken>()
            )
            .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.OK, Content = new StringContent("{\"state\": \"open\"}") });

        // Mock POST tasks?session_id=94 -> 555
        _mockHttpMessageHandler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath.Contains("/tasks")),
                ItExpr.IsAny<CancellationToken>()
            )
            .Callback<HttpRequestMessage, CancellationToken>((req, _) =>
            {
                capturedTaskSubmitRequest = req;
                if (req.Content != null)
                {
                    capturedContent = req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                }
            })
            .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.Created, Content = new StringContent(qSchedulerTaskId.ToString()) });

        _mockHttpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(_mockHttpMessageHandler.Object, disposeHandler: false));

        // Act
        var results = (await _adapter.GetActualTasksInfoAsync(directConn, cluster, new[] { taskInfo }, null)).ToList();

        // Assert
        Assert.Single(results);
        var updatedTask = results.First();
        Assert.Equal($"session:{sessionId}:task:{qSchedulerTaskId}", updatedTask.ScheduledJobId);
        Assert.Equal(TaskState.Submitted, updatedTask.State);

        // Verify request payload was sent from memory without needing disk
        Assert.NotNull(capturedTaskSubmitRequest);
        Assert.Equal("{\"quantum_circuit\": \"superposition_test\"}", capturedContent);

        // Verify payload was evicted from memory after successful submit
        Assert.False(HEAppE.Utils.QSchedulerPayloadContext.TryGetBySpecificationId(testTaskId, out _));
    }

    [Fact]
    public void QSchedulerPayloadContext_StoreRetrieveAndCleanup_WorksCorrectly()
    {
        // Arrange
        HEAppE.Utils.QSchedulerPayloadContext.Clear();
        const long taskId = 12345;
        var data = new byte[] { 1, 2, 3, 4, 5 };

        // Act & Assert Store and Retrieve
        HEAppE.Utils.QSchedulerPayloadContext.StoreByTaskId(taskId, data);

        Assert.True(HEAppE.Utils.QSchedulerPayloadContext.TryGetByTaskId(taskId, out var retrievedById));
        Assert.Equal(data, retrievedById);

        // Act & Assert Explicit Remove
        HEAppE.Utils.QSchedulerPayloadContext.RemoveByTaskId(taskId);
        Assert.False(HEAppE.Utils.QSchedulerPayloadContext.TryGetByTaskId(taskId, out _));

        // Act & Assert CleanupExpired
        HEAppE.Utils.QSchedulerPayloadContext.StoreByTaskId(taskId, data);
        HEAppE.Utils.QSchedulerPayloadContext.CleanupExpired(TimeSpan.FromSeconds(0)); // immediate expiry
        Assert.False(HEAppE.Utils.QSchedulerPayloadContext.TryGetByTaskId(taskId, out _));
    }

    [Fact]
    public void QSchedulerPayloadContext_TaskAndSpecificationIds_DoNotCollide()
    {
        HEAppE.Utils.QSchedulerPayloadContext.Clear();
        const long sharedNumber = 777;
        var payloadOfTask = new byte[] { 1, 1, 1 };
        var payloadOfSpecification = new byte[] { 2, 2, 2 };

        // A submitted task of one job and a task specification of another job with the same number
        HEAppE.Utils.QSchedulerPayloadContext.StoreByTaskId(sharedNumber, payloadOfTask);
        HEAppE.Utils.QSchedulerPayloadContext.StoreBySpecificationId(sharedNumber, payloadOfSpecification);

        Assert.True(HEAppE.Utils.QSchedulerPayloadContext.TryGetByTaskId(sharedNumber, out var byTask));
        Assert.Same(payloadOfTask, byTask);
        Assert.True(HEAppE.Utils.QSchedulerPayloadContext.TryGetBySpecificationId(sharedNumber, out var bySpecification));
        Assert.Same(payloadOfSpecification, bySpecification);

        // Removing one of them leaves the other in place
        HEAppE.Utils.QSchedulerPayloadContext.RemoveBySpecificationId(sharedNumber);
        Assert.True(HEAppE.Utils.QSchedulerPayloadContext.TryGetByTaskId(sharedNumber, out _));
        Assert.False(HEAppE.Utils.QSchedulerPayloadContext.TryGetBySpecificationId(sharedNumber, out _));

        HEAppE.Utils.QSchedulerPayloadContext.Clear();
    }

    [Fact]
    public void QSchedulerPayloadContext_BufferStoredUnderBothKeys_CountsOnce()
    {
        HEAppE.Utils.QSchedulerPayloadContext.Clear();

        // Four buffers of the largest size fill the 1 GiB limit exactly. Counted once for each of
        // their two keys they would be 2 GiB and the third one would already be refused.
        var buffers = new List<byte[]>();
        for (var i = 0; i < 4; i++)
        {
            var buffer = new byte[HEAppE.Utils.QSchedulerPayloadContext.MaxPayloadBytes];
            buffers.Add(buffer);
            HEAppE.Utils.QSchedulerPayloadContext.StoreByTaskId(i, buffer);
            HEAppE.Utils.QSchedulerPayloadContext.StoreBySpecificationId(i + 100, buffer);
        }

        Assert.Throws<InvalidOperationException>(() =>
            HEAppE.Utils.QSchedulerPayloadContext.StoreByTaskId(50, new byte[1]));

        // The memory is free again only after both keys of a buffer are removed
        HEAppE.Utils.QSchedulerPayloadContext.RemoveByTaskId(0);
        Assert.Throws<InvalidOperationException>(() =>
            HEAppE.Utils.QSchedulerPayloadContext.StoreByTaskId(50, new byte[1]));
        HEAppE.Utils.QSchedulerPayloadContext.RemoveBySpecificationId(100);
        HEAppE.Utils.QSchedulerPayloadContext.StoreByTaskId(50, new byte[1]);

        HEAppE.Utils.QSchedulerPayloadContext.Clear();
    }

    [Fact]
    public async Task CancelJobAsync_SessionTask_CancelsSpecificTaskEndpoint()
    {
        // Arrange
        var cluster = new Cluster
        {
            Id = 1,
            MasterNodeName = "localhost",
            Port = 3000,
            ConnectionProtocol = ClusterConnectionProtocol.Http,
            CustomConfiguration = new Dictionary<string, string> { { "QSchedulerPort", "3000" } }
        };
        var directConn = new HttpConnection("http://localhost:3000");
        var taskInfo = new SubmittedTaskInfo
        {
            Id = 100,
            ScheduledJobId = "session:448:task:389",
            NodeType = new ClusterNodeType { Cluster = cluster }
        };

        HttpRequestMessage? capturedDeleteRequest = null;
        _mockHttpMessageHandler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Delete),
                ItExpr.IsAny<CancellationToken>()
            )
            .Callback<HttpRequestMessage, CancellationToken>((req, _) => capturedDeleteRequest = req)
            .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.OK, Content = new StringContent("") });

        _mockHttpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(_mockHttpMessageHandler.Object, disposeHandler: false));

        // Act
        await _adapter.CancelJobAsync(directConn, new[] { taskInfo }, "Job cancelled manually");

        // Assert
        Assert.NotNull(capturedDeleteRequest);
        Assert.Equal("/tasks/389", capturedDeleteRequest.RequestUri?.AbsolutePath);
    }

    [Fact]
    public async Task CancelJobAsync_WaitingSessionTask_CancelsSessionEndpoint()
    {
        // Arrange
        var cluster = new Cluster
        {
            Id = 1,
            MasterNodeName = "localhost",
            Port = 3000,
            ConnectionProtocol = ClusterConnectionProtocol.Http,
            CustomConfiguration = new Dictionary<string, string> { { "QSchedulerPort", "3000" } }
        };
        var directConn = new HttpConnection("http://localhost:3000");
        var taskInfo = new SubmittedTaskInfo
        {
            Id = 101,
            ScheduledJobId = "session:448",
            NodeType = new ClusterNodeType { Cluster = cluster }
        };

        HttpRequestMessage? capturedDeleteRequest = null;
        _mockHttpMessageHandler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Delete),
                ItExpr.IsAny<CancellationToken>()
            )
            .Callback<HttpRequestMessage, CancellationToken>((req, _) => capturedDeleteRequest = req)
            .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.OK, Content = new StringContent("") });

        _mockHttpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(_mockHttpMessageHandler.Object, disposeHandler: false));

        // Act
        await _adapter.CancelJobAsync(directConn, new[] { taskInfo }, "Job cancelled manually");

        // Assert
        Assert.NotNull(capturedDeleteRequest);
        Assert.Equal("/sessions/448", capturedDeleteRequest.RequestUri?.AbsolutePath);
    }

    [Theory]
    [InlineData("task:389", "/tasks/389")]
    [InlineData("389", "/tasks/389")]
    public async Task CancelJobAsync_DirectTask_CancelsTaskEndpoint(string scheduledJobId, string expectedPath)
    {
        // Arrange
        var cluster = new Cluster
        {
            Id = 1,
            MasterNodeName = "localhost",
            Port = 3000,
            ConnectionProtocol = ClusterConnectionProtocol.Http,
            CustomConfiguration = new Dictionary<string, string> { { "QSchedulerPort", "3000" } }
        };
        var directConn = new HttpConnection("http://localhost:3000");
        var taskInfo = new SubmittedTaskInfo
        {
            Id = 102,
            ScheduledJobId = scheduledJobId,
            NodeType = new ClusterNodeType { Cluster = cluster }
        };

        HttpRequestMessage? capturedDeleteRequest = null;
        _mockHttpMessageHandler.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(req => req.Method == HttpMethod.Delete),
                ItExpr.IsAny<CancellationToken>()
            )
            .Callback<HttpRequestMessage, CancellationToken>((req, _) => capturedDeleteRequest = req)
            .ReturnsAsync(new HttpResponseMessage { StatusCode = HttpStatusCode.OK, Content = new StringContent("") });

        _mockHttpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(_mockHttpMessageHandler.Object, disposeHandler: false));

        // Act
        await _adapter.CancelJobAsync(directConn, new[] { taskInfo }, "Job cancelled manually");

        // Assert
        Assert.NotNull(capturedDeleteRequest);
        Assert.Equal(expectedPath, capturedDeleteRequest.RequestUri?.AbsolutePath);
    }
}
