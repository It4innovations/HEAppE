#See https://aka.ms/customizecontainer to learn how to customize your debug container and how Visual Studio uses this Dockerfile to build your images for faster debugging.

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS base
WORKDIR /app
RUN mkdir -p /sftp /opt/heappe/logs /opt/heappe/confs \
    && chmod -R 777 /sftp /opt/heappe

EXPOSE 8080
EXPOSE 8081

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY ["DataStagingAPI/DataStagingAPI.csproj", "DataStagingAPI/"]
COPY ["RestApi/RestApi.csproj", "RestApi/"]
COPY ["ExtModels/ExtModels.csproj", "ExtModels/"]
COPY ["BusinessLogicTier/BusinessLogicTier.csproj", "BusinessLogicTier/"]
COPY ["CertificateGenerator/CertificateGenerator.csproj", "CertificateGenerator/"]
COPY ["DomainObjects/DomainObjects.csproj", "DomainObjects/"]
COPY ["DataAccessTier/DataAccessTier.csproj", "DataAccessTier/"]
COPY ["Utils/Utils.csproj", "Utils/"]
COPY ["ExternalAuthentication/ExternalAuthentication.csproj", "ExternalAuthentication/"]
COPY ["RestUtils/RestUtils.csproj", "RestUtils/"]
COPY ["FileTransferFramework/FileTransferFramework.csproj", "FileTransferFramework/"]
COPY ["ConnectionPool/ConnectionPool.csproj", "ConnectionPool/"]
COPY ["HpcConnectionFramework/HpcConnectionFramework.csproj", "HpcConnectionFramework/"]
COPY ["OpenStackAPI/OpenStackAPI.csproj", "OpenStackAPI/"]
COPY ["RestApiModels/RestApiModels.csproj", "RestApiModels/"]
COPY ["ServiceTier/ServiceTier.csproj", "ServiceTier/"]
COPY ["Services/Services.csproj", "Services/"]
COPY ["BackgroundThread/BackgroundThread.csproj", "BackgroundThread/"]
COPY ["Authentication/Authentication.csproj", "Authentication/"]
COPY ["Exceptions/Exceptions.csproj", "Exceptions/"]
COPY ["SshCaAPI/SshCaAPI.csproj", "SshCaAPI/"]
COPY ["Kerberos.NET/Kerberos.NET.csproj", "Kerberos.NET/"]
COPY ["Tmds.Ssh/Directory.Build.props", "Tmds.Ssh/"]
COPY ["Tmds.Ssh/Directory.Packages.props", "Tmds.Ssh/"]
COPY ["Tmds.Ssh/src/Directory.Build.props", "Tmds.Ssh/src/"]
COPY ["Tmds.Ssh/src/Tmds.Ssh/Tmds.Ssh.csproj", "Tmds.Ssh/src/Tmds.Ssh/"]
COPY ["CHANGELOG.md", "CHANGELOG.md"]

RUN dotnet restore "DataStagingAPI/DataStagingAPI.csproj"
COPY . .
WORKDIR "/src/DataStagingAPI"
RUN dotnet build "DataStagingAPI.csproj" -c Release -o /app/build -p:CI=true

FROM build AS publish
RUN dotnet publish "DataStagingAPI.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .

RUN apt-get update && apt-get upgrade -y && apt-get install -y --no-install-recommends \
    curl \
    unzip \
    && rm -rf /var/lib/apt/lists/*

# install OpenTelemetry .NET Automatic Instrumentation
ARG OTEL_VERSION=1.14.1
# SHA-256 of otel-dotnet-auto-install.sh for OTEL_VERSION; update both together
ARG OTEL_INSTALL_SCRIPT_SHA256=7bd4ce533b6e3814467c931c00297f1b4ae233561d5bf06d13708383e984d710
ENV OTEL_DOTNET_AUTO_HOME=/otel-dotnet-auto
ADD --checksum=sha256:${OTEL_INSTALL_SCRIPT_SHA256} https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/download/v${OTEL_VERSION}/otel-dotnet-auto-install.sh otel-dotnet-auto-install.sh
RUN sh otel-dotnet-auto-install.sh && rm -f otel-dotnet-auto-install.sh
RUN chmod +x /otel-dotnet-auto/instrument.sh

# set OTEL variables
ENV OTEL_EXPORTER_OTLP_PROTOCOL=grpc
ENV OTEL_TRACES_EXPORTER=otlp
# enable Head Sampling on trace signals
#ENV OTEL_TRACES_SAMPLER=traceidratio
#ENV OTEL_TRACES_SAMPLER_ARG=0.5

# disable metrics
ENV OTEL_DOTNET_AUTO_METRICS_INSTRUMENTATION_ENABLED=false
# disable logs
ENV OTEL_DOTNET_AUTO_LOGS_INSTRUMENTATION_ENABLED=false

# nosemgrep: dockerfile.security.missing-user-entrypoint.missing-user-entrypoint
ENTRYPOINT ["/otel-dotnet-auto/instrument.sh", "dotnet", "DataStagingAPI.dll"]
