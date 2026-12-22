# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## V6.7.9

### Security
- **Administrator Scope:** The `Administrator` role applies only to its own project once a system administrator is defined (`RoleAssignments:Administrators` or a system role); instance-wide administration then requires a system administrator. While none is defined, every `Administrator` administers the whole instance as before, and the log says so at startup.
- **Project Isolation:** Management, reporting and shared-task operations require a role in the project they work with; a deleted account can no longer sign in.
- **Error Responses:** Failed authentication returns a fixed text with a trace ID; upstream error texts are only logged.
- **Request Limits:** Finite request body size (REST API 2.2 GB, DataStaging API 2 GB, QScheduler payload 256 MB); the client-address header is used only from a proxy in `TrustedProxyNetworks`.
- **QScheduler Payloads:** In-memory payloads are keyed by server-assigned task and specification IDs kept apart, and are limited to 1 GiB in total.
- **Deployment:** Vault migration scripts take secrets from `VAULT_TOKEN` / `DB_PASSWORD` instead of arguments; the image build verifies the checksum of the OpenTelemetry install script (BuildKit required).
### Added
- **Deployment without Vault:** `VaultConnectorSettings:Enabled` (default `true`); `false` runs HEAppE without Vault and the Vault Agent (`vault.enabled` in the Helm chart, see `examples/values-no-vault.yaml`). Requires SSH CA authentication with ephemeral keys.
- **SSH CA:** `SshCaSettings:UseEphemeralKeys` (default `false`) generates an Ed25519 key pair for each user in memory, has it signed by the SSH CA and discards it when the connections of the user are closed; the key is never stored. Requires `SshCaSettings:UseCertificateAuthorityForAuthentication` and, in the REST API, `JwtTokenIntrospectionConfiguration:IsEnabled`; the start stops otherwise.

## V6.7.8

### Added
- **Helm Chart:** Kubernetes / OpenShift deployment in `deploy/helm/heappe` (REST API, DataStaging API, SQL Server, Vault, optional telemetry); see the chart `README.md`.
- **Vault Bootstrapper:** Operator that initialises, auto-unseals and configures Vault in Kubernetes (`HashiCorpVaultScripts/K8SVersion`); the unseal key is stored encrypted with a separate password and no root token is kept.
- **Release:** `vault-bootstrapper` image and the Helm chart (`oci://ghcr.io/it4innovations/charts/heappe`) are published with each release.
- **Tests:** Python REST API end-to-end tests (`Tests/RestApiTests`) with a CI compose stack.
- **Swagger:** `ApplicationAPISettings:SwaggerDocSettings:Enabled` (default `true`); `false` stops serving the Swagger UI and the OpenAPI documents.
- **Configuration:** `JwtTokenIntrospectionConfiguration:AllowedClientIds`, `UserRoleSource:OnBehalfOfClaim` and `BusinessLogicSettings:AllowUnverifiedTunnelTargets` (see `appsettings.example.json`).
- **Logging:** `Logging:JsonConsole` (default `false`, `true` in the Helm chart) writes the log of both APIs to the standard output as JSON, one entry per line, for the log collector of a container platform. The JSON log has a `jobId` field.

### Changed
- **Configuration Defaults:** Published ports in `docker-compose.yml` bind to `127.0.0.1` when `HOST_BIND_ADDRESS` is not set.
- **Identity Linking:** External (OIDC) accounts are linked by the token subject only (`sub`, or the claim named in `UserRoleSource:OnBehalfOfClaim`); username and e-mail are no longer used and `UserRoleSource:StrictIdentityLinking` is removed. An account without a stored subject has to get it set before its user can sign in.
- **Validation:** Stricter validation of job specification fields.
- **Container Port:** The REST API container listens on `8080` instead of `80` (override with `PORT`, `ASPNETCORE_HTTP_PORTS` or `ASPNETCORE_URLS`); `docker-compose.yml` is updated, custom compose files and reverse proxies must map to `8080`.
- **Images:** Can run under an arbitrary non-root UID (OpenShift); `/sftp` and `/opt/heappe` are world-writable inside the image.
- **Seed:** `seed.njson` is optional in Docker mode.
- **Instance Identifier:** Characters in `InstanceIdentifierPath` that are unsafe for file paths and shell commands (anything except letters, digits, `.`, `_`, `-`, with `/` as separator) are replaced with `_` in cluster paths, e.g. `core|dev` uses the directory `core_dev`; UserOrg, QScheduler, health check and `User-Agent` still get the configured value. Identifiers made of allowed characters are unaffected.
- **Logging:** the user name is written to the log only for local HEAppE accounts; an account that comes from an identity provider is identified by its ID and the token `sub`.

### Security
- **Hardening:** General security hardening of the REST API, DataStaging API and deployment files.

### Fixed
- **Docker Compose:** The health check of the REST API container uses port `8080`.
- **Validation:** Missing `UserScriptPath` or `TaskFileOffsets` no longer causes an unhandled error.
- **Database Seeding:** An unreachable Vault no longer aborts startup; a warning is logged instead.

## V6.7.7

### Security
- **Hardening:** Stricter input validation and access checks across job, file transfer, data staging and authentication.
- **Passwords:** PBKDF2 hashing (legacy hashes still accepted and upgraded).

### Changed
- **Configuration:** New optional settings, all off by default: `SshClientSettings:HostKeyFingerprints` / `RequireHostKeyPinning`, `UserRoleSource:StrictIdentityLinking`, DataStaging `AllowedClientNetworks`, compose `HOST_BIND_ADDRESS` (default `0.0.0.0`, `127.0.0.1` recommended).
- **Temp Copy:** Temp directory name is derived from the session code instead of containing it; API unchanged.
- **Tunnels:** Target must be a node allocated to the task (IP, node name or FQDN) where the scheduler reports allocated nodes.
- **Log Format:** Every log line (including system events, anonymous requests and the rate limit log) carries the token claims as `sub:<value> sid:<value>`, `-` when not known; JSON log has `userSid`. Replaces the unlabelled sub column and `ANONYMOUS` placeholder.
- **UserOrg Identity Linking:** When the token passed introspection, the account is matched by its `sub` first; the subject reported by UserOrg and e-mail remain as fallback, so existing accounts and flows without introspection are unaffected.
- **Identity:** `AdaptorUser.IdpSid` renamed to `IdpSub` in code (database column unchanged). `ListDetailedJobsForAdmin` returns `Submitter.IdpSub`; `Submitter.IdpSid` is deprecated and carries the same value.

### Fixed
- **Temp Copy:** Swapped arguments in QScheduler and HyperQueue adapters.

## V6.7.6

### Security
- **Log Forging:** User-controlled values in logs are sanitized (`LogSanitizer`).
- **PII in Logs:** Auth logs use user Id / IdP `sub` instead of username or e-mail.
- **Backup Restore:** Restore is limited to files inside the backup directories.
- **Connection String:** DB connection string is no longer logged.

### Fixed
- **Time Zones:** Unset dates no longer throw for zones west of UTC.
- **Health Checks:** Unhealthy Vault/SQL checks report a reason.

### Changed
- **CI:** Advanced CodeQL workflow; Trivy/Semgrep ignore unfixed OS CVEs and vendored false positives.
- **Logging:** Less verbose `INFO` logs; new `[Response]` line with status and duration.
- **Job Logging:** Slurm submit logs the scheduler job ID(s); task state changes include scheduler job ID and `Reason`.

## V6.7.5

### Fixed
- **Sensitive Data Redaction in Logs:** Redacted sensitive action parameters and dictionary keys in `LogRequestModelFilter`, enforced `HeadersOnly` under `Trace` logging, and removed password/hash/session leaks from auth, proxy, and cache warnings.
- **Docker & SAST Hardening:** Combined `apt-get` layers with `--no-install-recommends` and `apt-get upgrade` in `RestApi`/`DataStagingAPI` Dockerfiles, added regex timeout in `FireCrestDataConvertor`, and ignored CI mock SSH port in `.trivyignore`.

### Changed
- **Dependencies:** Updated patch and minor NuGet packages across projects (`log4net`, `RestSharp`, `System.IdentityModel.Tokens.Jwt`, `FluentValidation`, `BouncyCastle.Cryptography`, `Polly`, `NodaTime`, `SSH.NET`, `Newtonsoft.Json`, `Moq`, `xunit`).

## V6.7.4

### Fixed
- **Auth Log Context Propagation (`LexisAuthMiddleware`):** Synchronized `LoggingUtils.AddUserPropertiesToLogThreadContext` from `IHttpContextKeys` at the start of `LexisAuthMiddleware` when `HttpContext.User` is already authenticated, preventing `(offline)` from persisting in `log4net.LogicalThreadContext` across the `await AuthenticateAsync()` boundary.
- **Log Timestamp Precision (`log4net.config`, `log4netDocker.config`):** Added millisecond precision (`.fff`) to `%utcdate` in `RestApi` and `DataStagingAPI` `log4net` conversion patterns for accurate chronological ordering in log aggregators.

## V6.7.3

### Fixed
- **Token Introspection & Auth Logging (`JwtIntrospectionExtensions`, `TokenExchangeService`, `LexisAuthMiddleware`, `LocalAuthenticationHandler`):** Disabled token introspection caching so every incoming bearer token is validated on every request, reduced repetitive `INFO` log entries on anonymous endpoints and local API key authentication, and replaced email with `userSub` in the log user context output.
- **Auth Failure Audit Context (`LexisTokenExchangeMiddleware`, `JwtIntrospectionExtensions`, `LexisAuthMiddleware`, `LocalAuthenticationHandler`):** Logged client IP, HTTP method, and request path on authentication/authorization failures, pre-populated offline JWT `sub` (or a SHA-256 token fingerprint for non-JWT/malformed tokens) before introspection, and updated `userSub` with the verified `sub` immediately upon token validation.
- **Log Sanitization (`RequestResponseLoggingMiddleware`, `LogRequestModelFilter`):** Sanitized newline characters in logged request paths, payloads, and log entries.

### Changed
- **UserOrg & Credentials (`UserOrgV1Service`, `UserOrgV2Service`, `ManagementLogic`, `DataStagingEndpoint`):** Stopped sending `X-Api-Token` header to UserOrg API, aligned credential repository update lifecycle handling, and refined DataStaging project transfer route behavior and endpoint access constraints.

## V6.7.2

### Fixed
- **User Cache Eviction (`CacheUtils`, `ManagementLogic`):** Fixed intermittent `403 Forbidden` after project creation with `X-API-Key` auth by also evicting `UserByName_` cache after transaction commit.
- **Preserve `PreferredAuthType = Unknown` (`MiddlewareContext`, `ClusterInformationConverts`):** Fixed `POST /heappe/Management/ProjectAssignmentToCluster` overwriting `Unknown` (`0`) with `PrivateKey` (`4`) via EF Core sentinel `-1`, and added `PrivateKeyInVaultAndInSshAgent` conversion.
- **Vault Cache Poisoning (`VaultConnector`, `docker-compose.yml`):** Stopped caching empty/failed Vault responses for 30 minutes and added optional `vaultagent` health dependency in `docker-compose.yml`.
- **Expirio Error Propagation (`UsernameResolutionHelper`, `ExpirioService`, `ExceptionMiddleware`):** Stopped swallowing Expirio errors during Kerberos username resolution, wrapping upstream failures in `ExpirioUpstreamException` mapped to `502 Bad Gateway`.

## V6.7.1

### Fixed
- **Ignore Scoped Identities with `@` in Username Resolution (`UsernameResolutionHelper`):** Ignored identity provider tokens with scoped identities containing `@` in `preferred_username` (e.g. `guid@myaccessid.org`) during cluster username resolution, preventing them from being treated as valid POSIX cluster usernames when resolving identities from JWT tokens and ClaimsPrincipal.

## V6.7.0

### Added
- **OpenID Claims User Role Source Provider (`OpenIdClaimsUserRoleSourceProvider`):** Introduced pluggable user role source architecture (`IUserRoleSourceProvider`, `UserRoleSourceProviderResolver`) supporting `OpenIdClaims`, `Database`, and `UserOrg`. Enables dynamic extraction of user project memberships and roles directly from JWT token claims (e.g. `groups`, `preferred_username`, `email`), automatic user provisioning (`AutoCreateUser`), configurable default roles, and Slurm Trust mode (`AssignToAllActiveProjects`).
- **Configurable & Flexible Group Mapping Notation:** Added native support for prefixed group conventions (`/hpda/heappe-<project>-<role>`), standard project paths (`/projects/<project>/<role>`), custom regex patterns with named groups, and simplified notation patterns (`{root}/{project}-{role}`).
- **Personal 1:1 Cluster Credentials Management:** Added `POST /heappe/Credentials/GetOrCreatePersonalCredential` endpoint allowing authenticated users to retrieve or generate dedicated ED25519 SSH keypairs per cluster, with automatic and secure storage in HashiCorp Vault.
- **Database Role Management Mode (`DatabaseUserRoleSourceProvider`):** Added mode where user identity is authenticated via OpenID Connect token introspection, while project authorizations and roles remain managed locally in the HEAppE database.
- **OIDC Integration Testing Tool:** Added `scripts/test-oidc.sh` CLI script for end-to-end validation of Keycloak token acquisition, JWT claims inspection, user info retrieval, and credential creation.

## V6.6.4

### Security
- **OpenSSH Authentication Bypass Patch (SSHole / CVE-2026-123158):** Upgraded Alpine-based images (`ci/docker/pbs-mock`, `ci/docker/sshnode`, `SshAgent`) from `alpine:3.19` to `alpine:3.21`, added package upgrades (`apk upgrade`), and enforced `PermitRootLogin prohibit-password` to prevent remote password authentication bypass.

### Added
- **Security & Vulnerability Scanning Pipeline:** Added automated GitHub Actions workflow (`.github/workflows/security-scan.yml`) with Trivy container/filesystem CVE scanning, Semgrep SAST code analysis, Gitleaks secret detection, and scheduled weekly scans.
- **Vault Health Check & Management Tools:** Added authenticated AppRole health check probe (`v1/auth/token/lookup-self`), idempotent Vault initialization scripts (`initHVault.sh`), and instance renaming migration tool (`scripts/migrate-instance-name.sh`).

### Fixed
- **Expirio Token Propagation in Credential Provisioning, Cluster Logic & FirecREST Resolution:** Fixed HTTP 401 Unauthorized errors during Kerberos ticket and secret exchanges with Expirio on clusters like Zenith (MetaCentrum) and FirecREST. Resolved issue where `CredentialProvisioningLogic.InitializeClusterCredentials` passed the raw unexchanged `_httpContextKeys.Context.LEXISToken` to `scheduler.InitializeClusterScriptDirectoryAsync` and `UsernameResolutionHelper` passed raw `IdpToken`/`LEXISToken` to `expirioService.ExchangeFirecrestCredentialsAsync` instead of the exchanged token for the `expirio` target. Updated `_expirioToken` property to reference `_httpContextKeys.Context.ExpirioToken` across `CredentialProvisioningLogic`, `ClusterInformationLogic`, `DataTransferLogic`, and `UsernameResolutionHelper`, ensuring all scheduler and credential operations propagate the exchanged Expirio token correctly.
- **QScheduler Task Cancellation in Sessions:** Fixed cancellation failure (502) for jobs in a session by parsing `session:{sessionId}:task:{taskId}` to cancel only the specific task (`DELETE tasks/{taskId}`) instead of sending the compound ID to `DELETE sessions/{id}` and terminating shared sessions.
- **Unified Token Exchange In-Memory Caching & Concurrency Protection (`TokenExchangeService`):** Fixed redundant token exchanges hitting Keycloak on every incoming HTTP request and prevented cache stampedes during concurrent requests. Injected `IMemoryCache` into `TokenExchangeService`, integrated `AsyncKeyedLock<string>` with double-checked locking to serialize parallel token exchanges per target and token/user, and implemented adaptive TTL caching (`token_exchange:{target}:user:{sub}` / `token:{tokenHash}`) using `CacheUtils.CalculateAdaptiveTtl`. Added `CacheByUser` (defaults to `true` to allow multiple clients or refreshed tokens of the same user to share exchanged tokens), `EnableCaching`, and `CacheDurationSeconds` to `TokenExchangeTargetConfiguration`, `InvalidateCache` method to `ITokenExchangeService`, and `Clone()` to `TokenExchangeResult` to ensure isolated cache returns.
- **SSH CA API Memory Cache in DataStagingAPI:** Fixed missing `IMemoryCache` injection in `DataStagingAPI/Program.cs` for `SshCertificateAuthorityService`, ensuring certificate signing responses are cached across requests.
- **Job Cancellation State on Slurm & FirecREST:** Fixed cancelled jobs/tasks erroneously marked as `Failed`. Supported `CANCELLED` spelling and annotations in `SlurmJobInfo`/`FireCrestJobInfo`, added `sacct` fallback for purged jobs in `SlurmSchedulerAdapter`, and guaranteed `Canceled` state transition for active tasks in `JobManagementLogic`.
- **Vault Diagnostics & Detailed Logging:** Added HTTP status and response body logging in `VaultConnector` for credential and secret operations.
- **Kerberos Memory Leak & Ticket Cache Cleanup (`KrbLibSim`):** Resolved memory leak in `KrbLibSim` by properly disposing replaced or removed `Krb5TicketCache` instances to terminate internal background tasks, purging inactive sessions based on last accessed timestamp, fixing struct comparison and null checks for `KdcResponse`, applying expiration buffer logic, and allowing memory cache cleanup without requiring a local `krb5.conf`.

## V6.6.3

### Fixed
- **QScheduler In-Memory Payload Cache for Deferred/Queued Tasks:** Fixed task submission failure for queued sessions when session `open` callback is received in HTTP/HTTPS mode. Replaced transient `AsyncLocal` request stream with an in-memory `QSchedulerPayloadContext` preserving circuit payloads in RAM indexed by `taskId` until session callback submission.

## V6.6.2

### Security
- **Kerberos.NET Dependency Update:** Bumped `System.Security.Cryptography.Pkcs` from 8.0.1 to 8.0.2 to fix high-severity DoS vulnerability CVE-2026-84008 (#24).

## V6.6.1

### Fixed
- **QScheduler (HTTP) 1:1 Mapping & Audit User:** Supported 1:1 user mapping over HTTP/HTTPS by skipping cluster credential checks and sending the HEAppE submitter as the audit user (#22).
- **LEXIS Role Mapping Thread Safety:** Fixed `ArgumentException: An item with the same key has already been added` by ensuring thread-safe role initialization and supporting 1-to-many role mappings in `RoleMapping`.

## V6.6.0

### Added
- **Cluster Information Detail Level:** Added optional `detailLevel` query parameter to `GET /heappe/Management/Clusters` and `Cluster` endpoints with selective eager loading.
- **Task-level QoS:** Added `QualityOfService` attribute to `TaskSpecification` with fallback to cluster node type QoS.
- **Adaptive In-Memory Caching:** Introduced dynamic TTL caching for tokens (FIP/LEXIS, SSH CA OTT, Expirio, FirecREST) and signed OpenSSH user certificates.
- **QScheduler Integration:** Added `GET /heappe/ClusterInformation/MachineInfo` endpoint and standalone notifier callback support with walltime limit propagation.
- **SubProject Management:** Added repository methods and comprehensive lifecycle unit tests for SubProjects.
- **High-Concurrency & Performance Optimizations:** Added filtered index `IX_SubmittedJobInfo_State`, thread pool pre-allocation, connection string normalization, and persistent HTTP socket connection pooling (`ConfigureHighThroughputSocketsHandler`).
- **Integration Tests:** Added navigation property assertions and validation tests for eager loading across API endpoints.

### Changed
- **Server GC:** Enabled `<ServerGarbageCollection>` in `RestApi` and `DataStagingAPI` for high-throughput request processing.
- **Logging Appender:** Increased database log batching (`bufferSize=30`) in Docker configurations.

### Fixed
- **Scheduler Task Wrapping Argument Escaping (`--wrap` & `qsub`):**
  - Fixed `sbatch: error: Script arguments not permitted with --wrap option` occurring when job command lines, preparation scripts, or directory symlinks contain single quotes (`'`).
  - Escaped single quotes (`.Replace("'", "'\\''")`) in `SlurmTaskAdapter.SetPreparationAndCommand` when constructing `--wrap '...'` strings in non-callback mode and sbatch mode.
  - Applied single quote escaping in `PbsProTaskAdapter.SetPreparationAndCommand` when piping non-script commands into `echo '...' | qsub`.
  - Updated `FireCrestDataConvertor` regex to support unwrapping commands containing escaped single quotes.
  - Included `recursiveSymlinkCommand` in callback task script generation for Slurm non-sbatch mode.
- **`HEADER-AUTH-NEEDED` Session Isolation:** Filtered sentinel session code `"HEADER-AUTH-NEEDED"` to prevent memory caching and user context crosstalk when authenticating via Bearer tokens.
- **Cluster Storage Quota & Disk Full Handling:** Added `ClusterStorageQuotaExceededException`, detecting quota and disk-full errors during cluster operations and mapping them to HTTP 400 Bad Request ProblemDetails.
- **Database & Query Performance:** Added filtered indexes on `AdaptorUser`, eliminated redundant user updates during token auth, reused authenticated user context, trimmed deep eager loading, and enabled `READ_COMMITTED_SNAPSHOT` (RCSI).
- **SubProject Synchronization:** Automated date extension, clamping, cascading soft-delete, and auto-extension of expired subprojects during job creation.
- **SSH CA & Vault Resilience:** Derived public keys from private keys for SSH CA, guarded Vault writes against uninitialized reads, and improved Kerberos host resolution.
- **Credentials & Eager Loading:** Bypassed credential initialization for HTTP/HTTPS QScheduler operations, and fixed missing `.Include()` calls (CommandTemplates, SubProjects, user groups) across repositories.
- **Logging & Buffering Noise Reduction:** Restricted stream buffering to JSON payloads $\le 128\,\text{KB}$, preserved user context in unhandled exception logs, and suppressed spurious MVC filter warnings.

## V6.5.4

### Fixed
- **Scheduler Task Wrapping Argument Escaping (`--wrap` & `qsub`):**
  - Fixed `sbatch: error: Script arguments not permitted with --wrap option` occurring when job command lines, preparation scripts, or directory symlinks contain single quotes (`'`).
  - Escaped single quotes (`.Replace("'", "'\\''")`) in `SlurmTaskAdapter.SetPreparationAndCommand` when constructing `--wrap '...'` strings in non-callback mode and sbatch mode.
  - Applied single quote escaping in `PbsProTaskAdapter.SetPreparationAndCommand` when piping non-script commands into `echo '...' | qsub`.
  - Updated `FireCrestDataConvertor` regex to support unwrapping commands containing escaped single quotes.
  - Included `recursiveSymlinkCommand` in callback task script generation for Slurm non-sbatch mode.
- **Authentication & User Context Isolation (`HEADER-AUTH-NEEDED`):**
  - Fixed user context crosstalk and incorrect user information in logs caused by treating and caching the sentinel session code `"HEADER-AUTH-NEEDED"` as a local session code in `LogUserContextMiddleware`, `UserAndLimitationManagementLogic`, and `UserAndLimitationManagementService`.
  - Updated `LogUserContextMiddleware` to ignore `"HEADER-AUTH-NEEDED"` and check both `"SessionCode"` and `"sessionCode"` query/JSON parameters, ensuring requests authenticated via Bearer tokens properly resolve user context from HTTP context keys.
  - Prevented `"HEADER-AUTH-NEEDED"` from being accepted or cached in `UserAndLimitationManagementLogic.GetUserForSessionCode` and `AuthenticateLocalSession`.
  - Updated `ServiceTier.UserAndLimitationManagementService.GetCurrentUserInfo` and `GetValidatedUserForSessionCode` to delegate to `AuthenticateUser`, correctly handling header-authenticated requests with sentinel or empty session codes.
- **Auth Middleware Pipeline Order & Introspection Precedence:**
  - Fixed an issue where `LexisAuthMiddleware` executed before `LexisTokenExchangeMiddleware` and `UseAuthentication()` (`OAuth2Introspection`), causing raw unexchanged Bearer tokens to be sent prematurely to UserOrg and failing with HTTP 401 Unauthorized.
  - Reordered middleware pipeline in `Startup.cs` and `DataStagingAPI/Program.cs` so that token exchange and OAuth2 introspection run before `LexisAuthMiddleware`.

## V6.5.3

### Fixed
- **Connection Pool Lifecycle & File Transfer Manager Desynchronization (`ObjectDisposedException`):**
  - Added `IsDisposed` property to `IConnectionPool` and `ConnectionPool` to track pool disposal status reliably.
  - Fixed cache invalidation desynchronization in `FileSystemFactory` where `InvalidateAllConnectionPools()` disposed underlying connection pools while cached `IRexFileSystemManager` instances in `SftpFileSystemFactory` and `FirecRestFileSystemFactory` remained active and retained references to the disposed pool.
  - Made `InvalidateConnectionPool` and `InvalidateAllConnectionPools` virtual in `FileSystemFactory` and overrode them in `SftpFileSystemFactory` and `FirecRestFileSystemFactory` to clear cached manager singletons (`_managerSingletons`) and connector singletons (`_connectorSingletons`).
  - Added self-healing capability and dynamic connection pool provider in `SftpFileSystemManager` that automatically re-acquires a fresh, valid connection pool from `FileSystemFactory` if the previous pool was disposed, eliminating `System.ObjectDisposedException: Cannot acquire connection from a disposed ConnectionPool` during file uploads/downloads following cluster cache invalidations.
  - Updated `SchedulerFactory.GetSchedulerConnectionPool` to verify `!existingPool.IsDisposed` and evict disposed pools prior to acquiring connections.
- **Explicit Bash Interpreter Execution for Remote Scripts (`noexec` Compatibility):**
  - Fixed `bash: .../run_command.sh: /bin/bash: bad interpreter: Permission denied` occurring on HPC clusters where user home or scratch storage partitions are mounted with the `noexec` security flag.
  - Prepended explicit `bash` interpreter invocation across all scheduler adapters (`SlurmSchedulerAdapter`, `PbsProSchedulerAdapter`, `HyperQueueSchedulerAdapter`, `LinuxLocalSchedulerAdapter`) and file system commands in `LinuxCommands` (`create_job_directory.sh`, `copy_data_from_temp.sh`, `copy_data_to_temp.sh`, `add_key.sh`, `remove_key.sh`).
  - Updated `SchedulerDataConvertor.ResolveExecutableFile` to ensure `.sh` task scripts in `.key_scripts` are executed via `bash <script>`, bypassing kernel `noexec` restrictions on cluster nodes without requiring cluster-side configuration changes.

## V6.5.2

### Fixed
- **Job Submission Script Resolution & 1:1 Mapping Fixes:**
  - Fixed an issue where `ClusterRuntimeConfiguration` failed to copy nested `CommandScriptsPathSettings` and `LinuxLocalCommandScriptPathSettings` when cloning `ScriptsConfiguration`, causing `ExecuteCmdScriptName` to resolve to an empty string and resulting in `bash: .../.key_scripts/: Is a directory` (exit code 126) on SSH job submission.
  - Added sensible default script names in `CommandScriptPathConfiguration` (`run_command.sh`, `add_key.sh`, `remove_key.sh`, `create_job_directory.sh`, `copy_data_from_temp.sh`, `copy_data_to_temp.sh`) and `LinuxLocalCommandScriptPathConfiguration`.
  - Added deep copying via `ScriptsConfiguration.Clone()` to safely preserve nested script settings across cluster runtime configuration instances.
  - Added defensive fallback to `"run_command.sh"` in `ClusterRuntimeConfiguration.GetExecuteCmdScriptPath` when the configured script name is null or whitespace.
  - Fixed `NoOneToOneCredentials` exception during `SubmitJob` for projects with 1:1 user mapping (`IsOneToOneMapping = true`) by including `Project.ClusterProjects.ClusterProjectCredentials` in `SubmittedJobInfoRepository.GetByIdForSubmitAsync`.

## V6.5.1

### Fixed
- **Critical Memory Leak & Resource Retention Fixes:**
  - Fixed unbounded Gen 2 heap growth in `ClusterRuntimeConfiguration` caused by static reload-token subscriptions; added instance caching based on configuration fingerprints.
  - Eliminated high-frequency database query spikes and entity graph allocations during project imports by introducing a short-lived cache for `GetUserById` with immediate eviction on user, role, and project changes.
  - Disposed `JsonDocument` buffers in request logging middleware and reduced `ListAvailableClusters` cache TTL from 150m to 5m to prevent accumulation of stale cluster versions.
  - Resolved socket exhaustion and unmanaged handle leaks by hardening SSH tunnel, connection pool, and HTTP client disposal lifecycles.
  - Added `AsyncKeyedLock` to protect against concurrent cache stampedes during cluster and user resolution.

## V6.5.0

### Added
- Introduced **QScheduler** scheduler adapter (`SchedulerType.QScheduler = 32`) for dispatching quantum computing workloads to remote QScheduler backends (e.g. IQM) over SSH-tunnelled REST API (https://github.com/It4innovations/qscheduler).
  - Full adapter lifecycle: session creation, task submission, task state polling, and integration into the existing `SchedulerFactory` / `RexSchedulerWrapper` / connection-pool architecture.
  - `QSchedulerDataConvertor` parses JSON state responses (`waiting`, `running`, `finished`, `failed`, `error`, `cancelled`) into HEAppE `TaskState` values.
  - Unit tests for `QSchedulerDataConvertor` covering all state transitions, error field extraction, and malformed input handling.
  - Added support for asynchronous wait state-machine during QScheduler session activation, direct task submissions, and active SSH polling bypass when notify callbacks are active.
- New QScheduler session and job endpoints:
  - `POST /heappe/JobManagement/OpenQSchedulerSession` — creates a new remote QScheduler session.
  - `DELETE /heappe/JobManagement/CloseQSchedulerSession` — deletes an existing QScheduler session.
  - `GET /heappe/JobManagement/GetQSchedulerSessionInfo` — returns info about a specific session.
  - `GET /heappe/JobManagement/ListQSchedulerSessions` — lists all active QScheduler sessions for a job.
  - `POST /heappe/JobManagement/CreateAndSubmitQSchedulerJob` — creates and immediately submits a quantum job within an existing session.
  - `GET /heappe/JobManagement/GetQSchedulerTaskResult` — retrieves the result of a completed QScheduler task.
  - `GET /heappe/JobManagement/GetQSchedulerTaskArtifact` — retrieves an artifact produced by a QScheduler task.
- New QScheduler machine information endpoints:
  - `GET /heappe/ClusterInformation/MachineArchitecture` — returns hardware topology/architecture of a QScheduler machine.
  - `GET /heappe/ClusterInformation/MachineCalibration` — returns calibration data for a specified machine and calibration endpoint.
- Added input models `GetMachineArchitectureModel` and `GetMachineCalibrationModel` with full validation in `ClusterInformationValidator`.
- Added unified webhook status callback endpoint `POST /heappe/JobManagement/TaskCallback` to receive job/task status updates directly from cluster schedulers without polling.
- Added generic WebSocket push notification system at `GET /heappe/Events`. Clients can open persistent connections to receive real-time CloudEvents (v1.0) streaming of job, task, and session state changes (e.g. `org.heappe.job.state-changed`, `org.heappe.task.state-changed`, `org.heappe.session.state-changed`). Fully supports header-based `X-API-Key` and query/header-based `SessionCode` authentication.
- Added `GET /heappe/Dictionary/GetJobStateSources` endpoint exposing `JobStateSource` enum values.
- Added support for storing custom configuration secrets (like `QSchedulerNotifyToken`) in HashiCorp Vault, with dynamic API masking (`"********"`) for all vault-toggled custom configuration values in cluster information responses.
- Added migration and backup package support for exporting and restoring HashiCorp Vault-stored cluster secrets in `cluster_secrets.json` within encrypted ZIP packages.
- Added automatic QScheduler session closure upon final task completion in a job. Sessions are dynamically tracked and closed once all tasks reach their final state (Finished, Failed, Canceled, or Deleted).
- Added `IdpSid` property (length 250) to `AdaptorUser` table and implemented non-breaking identity federation matching for UserOrg login with automatic migration of existing accounts.
- Added sliding window TTL (15 minutes) for WebSocket event buffers in `HEAppEEventHub` using `IMemoryCache` to prevent memory growth for inactive users.
- Added structured, privacy-safe JSON serialization for `JobSpecification` logs on job creation, eliminating hard-to-read multiline output and protecting user e-mails from leakage.
- Added `QSchedulerHost` custom configuration property to allow configuring the target hostname for QScheduler REST API requests (defaults to `localhost`).
- Added support for file transfers (uploads/downloads) to QScheduler clusters when using SSH or SSHInteractive connection protocols, including dynamic override of HTTP/HTTPS file transfer methods to use SFTP directly to the master node filesystem.
- Added robust connection error handling for QScheduler REST API: catches connection refused errors and returns a clear `UnableToCreateConnectionException` (HTTP 400 Bad Request).
- Added `JobStateSource` / `StateSource` annotation (`Callback`, `UserVerified`, `BackgroundPoll`) and `StateUpdatedAt` timestamp tracking for jobs and tasks.
- Added `ForceDirectQuery` parameter to `GET /heappe/JobManagement/CurrentInfoForJob` for forcing physical scheduler queries with automatic terminal state locking.
- Added `EnableGracefulTimeout` and `GracefulTimeoutSeconds` for Slurm (`--signal=B:TERM@30`) and PBS Pro (`-W signal=SIGTERM@30`).
- Added domain-scoped cancellation tokens (`ClusterInfoResetToken`, `UserPermissionsResetToken`) in `CacheUtils` for granular cache invalidation.
- Added support for UserOrg API v2 endpoints (`/api/v2/...`) with configurable switching strategy (`ApiVersion` in `LexisAuthenticationConfiguration`, defaulting to `"v2"`, supporting `"v1"`, `"v2"`, and `"auto"` fallback). Introduced `UserOrgV1Service`, `UserOrgV2Service`, and RFC 9457 `ProblemDetails` error handling while maintaining backwards compatibility for legacy v1 endpoints.
- Added comprehensive non-blocking external services and database telemetry monitoring:
  - High-throughput asynchronous telemetry capture for all external interactions (HashiCorp Vault, Keycloak/UserOrg, Expirio, SSH Certificate Authority, Slurm/PBS Pro/FirecREST SSH & REST scheduler executions, and EF Core Database queries).
  - Ambient execution context (`JobExecutionContext`) using `AsyncLocal<JobContextData>` automatically correlates telemetry records with active `JobId`, `TaskId`, `ClusterId`, and `RequestId` (matching `log4net` trace ID for log searchability).
  - Background asynchronous batch writer (`ExternalServiceTelemetryWriterBackgroundService`) flushing records every 2s (or upon reaching 100 records) to minimize DB write overhead and prevent latency impact on main HEAppE operations.
  - Automatic scheduled purging of telemetry records older than retention threshold (default 30 days).
  - EF Core database telemetry interceptor (`DatabaseCommandTelemetryInterceptor`) recording SQL latency, error codes, and slow queries while avoiding self-logging recursion.
  - New REST API telemetry endpoints:
    - `POST /heappe/Management/GetJobExternalServiceLogs` — returns all external service, SSH, and DB telemetry entries linked to a specific job with user authorization check.
    - `POST /heappe/Management/GetExternalServicesStatistics` — returns aggregated statistics (total calls, failures, availability %, avg/min/max/P95 response times) over a configurable time window with optional service name and cluster filters.
    - `POST /heappe/Management/GetExternalServicesLiveStatus` — triggers live reachability and latency health probes across all configured services.

### Fixed
- Fixed `ModifyCommandTemplate` in `ManagementLogic` failing with `InputValidationException: NotPermitted` (HTTP 400) by adding eager loading of `Project` relation in `CommandTemplateRepository.GetById` and adding defensive repository lookup.
- Fixed `GetActiveUser` in `UserAndLimitationManagementLogic` failing authentication when EF Core query filter evaluated related entities to null during split queries by adding a fallback lookup ignoring query filters.
- Fixed database seed failure during test and startup initialization where `MiddlewareContextSettings` static collections accumulated duplicate entries across configuration bindings, causing EF Core tracking conflicts (`The instance of entity type ... cannot be tracked because another instance with the same key value for {'Id'} is already being tracked`). Added `Clear()` method to `MiddlewareContextSettings` and entity deduplication in `InsertOrUpdateSeedDataAsync`.
- Fixed Slurm GPU allocation and job submission failures on clusters such as Barbora (which do not support `--gres=gpu` GRES options):
  - Updated `SlurmTaskAdapter` to prioritize `GpuCores` over `MaxCores` when determining GPU allocation count.
  - Changed default Slurm GPU directive from sending both `--gres=gpu:X` and `--gpus=X` to defaulting to `--gpus=X` when `SlurmGpuRequestStyle` is unconfigured.
  - Added automatic zero-configuration GPU request style fallback (`ToggleGpuRequestStyle`) in `SlurmSchedulerAdapter` across `SubmitJobAsync`, `CheckClusterAuthenticationCredentialsStatus`, and `DryRunJobAsync` to automatically retry with toggled GPU directives (`--gpus=X` ↔ `--gres=gpu:X`) on failure while preserving original error tracebacks if retries also fail.
- Fixed cluster script directory initialization failures in `LinuxCommands`:
  - Added automatic SSH base64 upload fallback when SFTP script upload fails (e.g. `Permission denied (publickey)` due to single-session SSH CA restrictions).
  - Ensured remote `.key_scripts` files (such as `create_job_directory.sh`) and `.commit_hash` are always updated and permissions configured cleanly over the active SSH channel.
- Fixed memory leak in REST API (`Program.cs`): disabled `reloadOnChange: true` configuration file watcher for `appsettings.json`, preventing accumulation of hundreds of thousands of `ConfigurationReloadToken`, `CancellationTokenSource`, and `ChangeTokenRegistration` callback nodes under Linux/Docker environments.
- Updated `CreateJob` endpoint in `JobManagementController`: removed `[LogBehavior(LoggingBehavior.HeadersOnly)]` to enable full request payload logging (including `JobSpecification` models).
- Added EF Core transient fault resiliency in `MiddlewareContext`: configured `EnableRetryOnFailure()` on `UseSqlServer` to automatically retry database connections upon transient failures and SQL Server database restarts (Error 4060).
- Fixed path sanitization and whitespace trimming in `JobManagementLogic`, `ManagementLogic`, `LinuxCommands`, and `FileSystemUtils`: added `.Trim()` handling for scratch and project base paths, preventing execution errors caused by whitespace in remote cluster paths.
- Propagated root-cause SSH connection errors and added automatic re-obtaining/refreshing of expired SSH CA tokens on connection retries in `ConnectionPool`.

## V6.4.16

### Fixed
- Fixed internal server error (HTTP 500) during file uploads to job execution directories when job or task validation fails — the REST API now throws specialized exceptions translating to `400 Bad Request` or `403 Forbidden`.
- Added strict scheduler type validation to `FileSystemFactory`. Non-FirecRest clusters attempting to resolve HTTP/HTTPS file transfer protocols now throw a clean `NotSupportedException` immediately, preventing invalid Expirio token exchange calls before invoking the file manager.
- Fixed memory leak in `ClusterInformationService`: removed `CancellationChangeToken` registration on long-lived `CacheUtils.GlobalResetToken` during `SetCacheWithGlobalToken`, preventing accumulation of `CancellationTokenRegistration` and `CallbackNode` callback nodes under high API load.
- Updated `ListAvailableClustersClearCache` to clear `MemoryCache` directly via `memCache.Clear()`.
- Fixed error masking and retry strategy in `ConnectionPool`: preserved initial root-cause connection exceptions (e.g. SSH socket timeout), implemented exponential backoff (1s, 2s, 4s, 8s max) for connection retries, and added support for automatic SSH CA token re-obtaining/refreshing during retries if the token expires.
- Added JWT token expiration pre-validation in `SshCertificateAuthorityService.SignAsync` to catch expired OTT tokens prior to making HTTP requests to `signJSON`, preventing 500 errors, useless retries, and Polly circuit breaker trips.

## V6.4.15

### Fixed
- Added defensive `Directory.Exists` checks and `Directory.CreateDirectory` handling in `DatabaseTransactionLogBackupService`, `DatabaseFullBackupBackgroundService`, and `DatabaseBackupService` to prevent `System.IO.DirectoryNotFoundException` during retention policy execution when backup directories do not exist on the local filesystem.

## V6.4.14

### Changed
- Unified `ResolveUsernameFromContextAsync` logic across `ClusterInformationLogic`, `CredentialProvisioningLogic`, and `ManagementLogic` into a single shared helper `UsernameResolutionHelper`.

### Fixed
- Fixed bug in `ClusterInformationLogic` where `null` was passed instead of `publicKey` during POSIX username resolution, ensuring `publicKey` is correctly passed to SSH CA service to resolve usernames via the `signJSON` endpoint.

## V6.4.13

### Changed
- Updated NuGet packages to latest patch/minor versions: `log4net` (3.4.0), `Newtonsoft.Json` (13.0.4), `BouncyCastle.Cryptography` (2.7.0), `SSH.NET` (2026.0.0), `RestSharp` (114.0.0), and `FluentValidation` (12.1.1).

### Fixed
- Fixed `EdDSACertGeneratorV2.ToPublicKeyInAuthorizedKeysFormatFromPrivateKey` throwing `ArgumentException: Not an OpenSSH private key` when processing encrypted Ed25519 private keys or Base64-encoded Vault credentials: integrated BouncyCastle `PemReader` for robust parsing of encrypted PKCS#8 / PEM keys and added automatic Base64 decoding.

## V6.4.12

### Changed
- Rewrote `LogRequestModelFilter` for high-throughput zero-allocation request logging: replaced per-request reflection, `DefaultJsonTypeInfoResolver`, and LINQ `.ToDictionary()` allocations with a static cached `JsonSerializerOptions` instance and direct UTF-8 streaming via `Utf8JsonWriter` and `ArrayBufferWriter<byte>`, dramatically reducing request latency and GC pressure under load.
- Switched log4net `FileAppender` locking model from `MinimalLock` to `ExclusiveLock` in `RestApi` and `DataStagingAPI` logging configurations (`log4net.config`, `log4netDocker.config`), eliminating OS-level file lock contention and request serialization during high-concurrency stress testing.

### Fixed
- Fixed job log archiving failure during `DeleteJob` (`archiveLogs = true`) when stdout/stderr log files do not exist.

## V6.4.11

### Fixed
- Fixed SSH authentication failure (`Permission denied (publickey)`) on clusters requiring SSH CA certificates: `SshConnector` and `SftpFileSystemConnector` now automatically upgrade private key authentication to `SshCertificate` / `SshCertificateViaProxy` when an `sshCaToken` is available in context or `UseCertificateAuthorityForAuthentication` is enabled, without requiring manual database modification of `PreferredAuthType`.
- Added `SshCertificate` and `SshCertificateViaProxy` support to `ManagementLogic.CreateClusterAuthenticationCredentials` and `CreateCredential`, and updated `CredentialValidator` to support key generation for SSH certificate credentials.
- Fixed `Execution Timeout Expired` SQL error (error 258) in `ClusterRepository` (`GetAllWithActiveProjectFilter`, `GetById`, `AsQueryable`, `GetClustersFilteredAsync`) by adding `.AsSplitQuery()` to avoid Cartesian product explosion across multiple collection `.Include()` joins in environments with large numbers of active projects.
- Expanded `SubmittedTaskInfo.Reason` database column length to `nvarchar(max)` via migration `ExpandSubmittedTaskInfoReasonLength` to prevent SQL truncation errors when Slurm returns verbose pending reasons (e.g. extensive unavailable node lists).
- Fixed SSH port forwarding data transfer tunnels unexpectedly closing during long-running or cold-start inference jobs by preventing `ConnectionPool` cleanup timer from disconnecting physical SSH connections that host active forwarded ports (`HasActiveForwardedPorts`), maintaining tunnel liveness, and auto-detecting and recovering stale tunnels in `DataTransferLogic`.
- Transparently return the exact HTTP status code and response payload from compute job nodes in `DataTransferController.HttpGetToJobNode` and `HttpPostToJobNode` instead of wrapping non-200 responses into generic `ProblemDetails` `400 Bad Request` exceptions.

## V6.4.10

### Fixed
- Fixed credential authentication type resolution falling back to `PrivateKeyInSshAgent` instead of `SshCertificate` when SSH Certificate Authority is enabled (`UseCertificateAuthorityForAuthentication = true`).
- Added automatic credential repair during startup seeding in `MiddlewareContext` to update incorrect authentication types in the database and reset `IsInitialized` for missing keys to trigger automatic re-provisioning without requiring manual database interventions.

## V6.4.9

### Added
- Added support for `--gres=gpu:X` alongside `--gpus=X` directives in `SlurmTaskAdapter` and `SlurmSchedulerAdapter` to ensure compatibility with Slurm clusters requiring traditional GRES resource specifications.

## V6.4.8

### Added
- Added automatic round-robin DNS resolution for SSH hosts — when a hostname resolves to multiple IP addresses, HEAppE now probes each address and connects to the first responsive one, improving resilience in multi-node cluster environments.

### Fixed
- Fixed SSH CA username resolution via the `signJSON` endpoint by passing the correct cluster login node name (`MasterNodeName`) ensuring POSIX usernames are returned for the right cluster resource.
- Fixed JWT claim lookup during SSH CA username resolution to handle missing or non-standard claims safely.
- Preserved POSIX username obtained from SSH CA during credential username synchronization by passing the public key through the resolution flow.
- Fixed compilation errors introduced by the `ResolveUsernameFromContextAsync` overload and `CertificateGenerator` import alignment.

### Changed
- Changed default value of `ConnectionRetryAttempts` in `SshClientConfiguration` from `0` to `3` to improve SSH connection reliability out of the box.

## V6.4.7

### Added
- Added `SshCommandPrefix` configuration parameter (`Cluster.CustomConfiguration`) to automatically prepend custom setup commands (such as loading modules or setting environment variables) to all SSH commands executed on a cluster.
- Added `SyncScriptsViaSftp` configuration parameter (`Cluster.CustomConfiguration`) to upload script templates (`.key_scripts`) to isolated clusters via SFTP instead of running `git clone`/`git pull` on remote cluster nodes.
- Introduced `ClusterCustomConfigurationKeysExt` enum and new Dictionary API endpoint `/heappe/Dictionary/GetClusterCustomConfigurationKeys` to expose all supported metadata configuration keys.

### Fixed
- Improved SSH command failure diagnostics by falling back to standard output in exception messages when standard error is empty.

## V6.4.6

### Fixed
- Fixed Expirio token exchange deserialization failure (`JsonException`) by restoring robust fallback behavior that handles raw JSON string response formats and trims surrounding quotes.
- Optimized username resolution to skip unnecessary Kerberos-enriched resolution requests (`/kerberos/exchange`) when Kerberos authentication is not configured for any project the user has access to.

## V6.4.5

### Fixed
- Fixed resource accounting formula evaluation returning null for both background scheduler tasks and API-triggered forced accounting by eagerly loading task-level node type aggregation and active accounting rules.
- Optimised manual database-level task filtering inside the `ComputeAccounting` process instead of loading the entire task history to memory.
- Bypassed project validity checks for all job reporting API endpoints, enabling users to retrieve resource usage and detailed reports for historical or expired projects.

## V6.4.4

### Changed
- Aligned error response body `TraceId`, HTTP response headers (`X-Trace-Id` and `X-Request-Id`), and log4net `requestId` to use the active OpenTelemetry Trace ID when OpenTelemetry is enabled, falling back to `HttpContext.TraceIdentifier` when disabled.

## V6.4.3

### Fixed
- Fixed `AggregatedUserGroupResourceUsageReport` endpoint returning zero resource usage by eagerly loading `ClusterNodeTypeAggregation` in the repository queries.

## V6.4.2

### Fixed
- Added automatic transaction log shrinking (`DBCC SHRINKFILE` to 1000 MB) immediately after successful database transaction log backups, preventing `.ldf` files from growing indefinitely in `FULL` recovery mode.

## V6.4.1

### Fixed
- Fixed concurrent file upload failures by setting `MaxSessionsPerConnection` to `1` for SFTP file transfer connection pools, as `SftpClient` is not thread-safe.
- Prevented `InvalidOperationException` (stream position changed unexpectedly) during multi-file uploads by rewriting file upload endpoints (`UploadFilesToJobExecutionDir`, `UploadFilesToProjectDir`, and `UploadJobScriptsToProjectDir`) to read and process incoming multipart file streams sequentially instead of concurrently.
- Eagerly load `FileTransferTemporaryKeys` in repository queries (`GetByIdWithTasks` and `GetByIdWithTasksAsync` in `SubmittedJobInfoRepository`), resolving public key mismatch errors when calling `CloseFileTransfer` and fixing the key generation limit check.
- Made GPU/ACN partition allocation type checks (`ACN` and `GPU`) case-insensitive across the codebase to correctly match lowercase database entries.
- Added `--gpus` parameter support to Slurm sbatch dry-run and credential checking commands for GPU partitions.
- Updated the Slurm dry-run output parser regex to be resilient to extra formatting/characters (like AM/PM or timezone suffixes) in the scheduler's start time output, and configured it to return the raw stderr warning/error message as a fallback instead of an empty string.

## V6.4.0

### Added
- Implemented support for the FirecREST scheduler adapter and added support for `Http` and `Https` connection protocols.
- Implemented support for Kerberos authentication (GSSAPI) for SSH and SFTP connections, including integration with Expirio for credential management.
- Added a custom JSON configuration dictionary (`CustomConfiguration`) to the `Cluster` domain object, allowing flexible, scheduler-specific settings (such as FirecREST configuration).
- Added support for specifying memory requirements per task in job specifications for Slurm and PBS Pro schedulers.
- Introduced explicit GPU cores and nodes allocation parameters in the `CreateJob` logic.
- New management API endpoints and logic for handling generic cluster authentication credentials.
- Migrated the entire application from `log4net` to `Microsoft.Extensions.Logging` (`ILogger`), providing better integration with modern .NET observability tools and improved log context.
- Integrated OpenTelemetry with Jaeger tracing support (including automated instrumentation in `RestApi` and `DataStagingAPI`), disabled by default and configurable via `docker-compose.yml`.
- Introduced Dictionary API endpoints (`/heappe/Dictionary/...`) to expose external enum mappings (proxy types, database backup types, cluster connection protocols, usage types, synchronizable files, and cipher types).
- Improved username derivation from identity providers.
- Implemented instance-to-instance migration, allowing administrators to export and import the database backup and encrypted HashiCorp Vault secrets as a single package.

### Changed
- Aligned the entire Docker environment to run in UTC timezone by default, updating the `TZ` environment variable to `UTC` in `docker-compose.yml` across services.
- Configured log output formats for rolling file and database appenders to consistently record timestamps in UTC.
- Restructured date and time response payloads in the REST API to convert UTC timestamps to the cluster's local timezone.
- Configured SFTP file transfer last write time checks to consistently use UTC.
- Implemented endpoint-specific request size limits and optimized token handling for streaming endpoints to improve performance.
- Refactored scheduler adapters to capture full SSH output for better diagnostics and error reporting.
- Improved scheduler command execution by optimizing scheduler adapter commands with batched `xargs` operations, enhancing efficiency and reliability (#9).
- Improved database backup retention logic to handle 14-digit timestamps and automatically clean up obsolete directories.

### Fixed
- Resolved parsing errors for scheduler timestamps when cluster TimeZone is unconfigured, implementing a robust fallback to system default and supporting ISO 8601 format (#10).
- Standardized timezone handling and normalization (mapping abbreviation zones like CET/CEST, EET/EEST, WEST/WET to standard IANA identifiers) in `DateTimeZoneExtension` to prevent crashes during daylight saving time transitions.
- Fixed various regex and multi-line parsing issues in PBS Pro response processing.
- Added retry mechanisms to job submission flows to handle eventual consistency in high-load cluster environments.
- Fixed Entity Framework duplicate key violation (`DbUpdateException`) during job updates by eagerly loading `ResourceConsumed` entities in `SubmittedJobInfoRepository`.
- Fixed an `InvalidOperationException` where `JobSpecification.ClusterUser` was accessed on untracked entities during tunnel closure for finished tasks, which led to SSH port leaks and eventual `502 Tunnel Exception` (port exhaustion). Eagerly load `ClusterUser` in `GetFinishedByIds` and `GetAllFinished` queries of `SubmittedTaskInfoRepository`.
- Secured database name quoting using `SqlCommandBuilder.QuoteIdentifier` when enabling Read Committed Snapshot Isolation (RCSI) on startup in `MiddlewareContext`, resolving semgrep security scanner alerts.
- Removed unused synchronous `Disconnect` and `SynchronizeFiles` method wrappers across SSH and synchronizer layers to clean up the codebase and eliminate obsolete blocking `.GetAwaiter().GetResult()` occurrences.

## V6.3.3

### Performance
- Optimized EF Core query efficiency by utilizing `AsSplitQuery()`, `AsNoTracking()`, and eager loading `.Include()` paths across repositories to avoid lazy-loading overhead.
- Introduced database performance indexes for tables `SubmittedTaskInfo`, `SubmittedJobInfo`, `TaskSpecification`, `SubmittedTaskAllocationNodeInfo`, `ClusterProjectCredentialCheckLog`, `ClusterNodeTypeAggregationAccounting`, `ClusterProjectCredential`, and `ClusterProject` to accelerate query retrieval times.
- Optimized soft-deletion index structure by applying filtered indexes (`[IsDeleted] = 0`).
- Fixed severe API performance degradation (delay on `ListAvailableClusters` and management API endpoints) when a project has a large number of soft-deleted command templates.
- Registered `CommandTemplate` and `FileTransferTemporaryKey` with the `ISoftDeletableEntity` interface, enabling EF Core global query filtering to automatically filter out soft-deleted entities from queries and relationship loads.

## V6.3.2

### Added
- Proactively create job and task directories on the cluster during file archiving by utilizing the `create_job_directory.sh` script.

### Fixed
- Forced new cluster user credentials retrieval during file transfer operations.
- Aligned job file archiving permissions and `umask` with the `CreateJob` endpoint by passing the `sharedAccountsPoolMode` flag to directory creation scripts and copy operations.

### Changed
- Refactored `RoleAssignmentBackgroundService` to run as a single-execution startup task instead of a periodic background loop, improving system efficiency and resource allocation.

### Security
- Upgraded `log4net` to version `3.3.0` across all projects to resolve security vulnerability [GHSA-4f7c-pmjv-c25w](https://github.com/advisories/GHSA-4f7c-pmjv-c25w).
- Standardized directory permissions to ensure only the owner has access (default) or the group has access in shared account mode (`2770`/`700`).

### Performance
- Optimized `GetActualTasksInfo` calls by restricting them to only jobs that are in `Running` or `Queued` states, reducing superfluous calls to external services.

## V6.3.1

### Fixed
- Fixed a tracking conflict in `CreateProjectAssignmentToCluster` API by deduplicating credentials when a project is assigned to multiple clusters.
- Ensured the correct repository and project ID are used during job creation and management to prevent cross-project data leakage or errors.
- Fixed duplicate project entries in `AggregatedUserGroupResourceUsageReport` endpoint.
- Ensured usage consistency in `AggregatedUserGroupResourceUsageReport` by accounting for jobs without a sub-project (returned with null identifier).
- Resolved redundant grouping of cluster node types in job reporting aggregation by using stable aggregation IDs.

## V6.3.0

### Added
- Enhanced `ListAvailableClusters` response with cluster-specific storage paths (`ScratchStoragePath` and `ProjectStoragePath`) for each project.
- Storage paths are now returned in a structured collection `ClusterProjectStoragePaths` within the `ProjectExt` model, including Cluster ID and Name.

## V6.2.11

### Performance
- Optimized `SubmittedJobInfo` retrieval in the repository by implementing `AsNoTracking` for read-only queries, reducing database tracking overhead and improving API response times.

## V6.2.10

### Fixed
- Resolved issues where configuration updates were not consistently propagated across all services.

### Changed
- Refactored configuration management to utilize Dependency Injection for more reliable access to settings.
- Consolidated configuration binding logic across `RestApi`, `DataStagingAPI`, and `BackgroundThread` to reduce redundancy.
- Enhanced `SSH connection` robustness and improved pooling strategy for high-load scenarios.

## V6.2.9

### Added
- Enabled and configured JWT token introspection for Bearer authentication to ensure correct token validation.
- Introduced dynamic User-Agent for introspection clients and automated token endpoint discovery.
- Added max ssh client connections per user configuration and improved connection pooling.
- Enhanced logging with early and consistent user context, including Job ID and user details.
- Introduced a global HTTP retry policy for all external services called by HEAppE Middleware.
- Added ExpirioSettings configuration binding and enhanced Swagger API documentation.
- Differentiated user and system actions in logs for better auditability.

### Fixed
- Mapped NotFound and BadRequest from external services to 401 Unauthorized status in exception-middleware.
- Enhanced sbatch error handling and ID extraction in slurm-adapter.
- Relocated and fixed initialization logic for missing credentials to improve system robustness.
- Added `Failed to open a channel` to connection exceptions for SSH communication.
- Improved JSON deserialization error handling for external API responses.
- Corrected exception messages for missing credentials in cluster-info.

### Changed
- Decoupled SshCommandWrapper from SshCommand and improved resource management.
- Refactored Bearer authentication conditions for better consistency and reliability.
- Centralized Job ID logging context and standardized user property conversion.
- Reduced log level for response bodies in auth-middleware and removed verbose logging in performance-critical paths.
- Improved resource accounting calculation reliability.
- Refined Lexis token handling and improved external exception processing.

### Chore
- Disabled various compiler warnings and updated core dependencies.
- Standardized API request logging and improved error reporting.

## V6.2.8

### Changed
- Significant performance enhancements were implemented for endpoints responsible for fetching large volumes of job-related data.
- The reporting engine now leverages IQueryable methods, allowing for more efficient database communication and reduced memory overhead.
- By utilizing AsNoTracking() and AsSplitQuery(), the system now bypasses unnecessary entity tracking and handles complex data relationships with fewer database roundtrips.
- The reporting logic directly constructs optimized queries, ensuring faster response times even when processing extensive job histories or accounting records.

## V6.2.7

### Changed
- Improved `HEAppE Scripts` remote repository update logic when synchronizing with the remote repository at job creation.

## V6.2.6

### Changed
- Make CA name attribute in appsettings optional for SSH CA service.

## V6.2.5

### Added
- Extended `DataStagingApi` with `ProvideCredentials` endpoint.

## V6.2.4

### Fixed
- Corrected the `IsInitialized` flag handling for new cluster project credentials.
- Extended string length limits for cluster attribute validation to prevent API errors.
- Fixed various issues ensuring credentials remain consistent across project-cluster assignments and cluster info updates.

### Performance
- Disabled minimum request and response data rates to prevent premature connection timeouts in specific network environments.

## V6.2.3

### Added
- **User-specific tunnel reuse**: Implemented logic to identify and reuse existing active tunnels for the same user and task. This prevents redundant SSH connection overhead and optimizes local port utilization.
- **Resilient Database Restore:** Optimized the restoration workflow by pre-fetching backup metadata, implementing atomic state switching to prevent connection hijacking, and adding automatic recovery failsafes to eliminate the risk of databases remaining in a Restoring state.
- Added logic for invalidation all caches with required admin role.

### Changed
- UserOrg Command Template authorization service now grants access if the template is enabled in at least one matching project resource entry (if enabled).

## V6.2.2

### Changed
- Increased accounting string attribute length in the `Project` object to 150 characters.
- Enhanced HPC connection robustness to Retry and timeout logic when Initializing connection via `SSH`, `SFPT` client.
- Extended length of string atrributes of `CommandTemplate` to 1000 characters.
- Optimised data transfer and tunnel management.
- Propagated `SSH Client` error to HEAppE API responses. 


## V6.2.1

### Added
- **Robust Role Validation**: Added `HashSet`-based deduplication and enhanced navigation property checks to ensure data integrity during system role synchronization.
- Extended `TestClusterAccessForAccount` logging to handle error states more efectively.
- Increased string length for selected attributes of `Cluster`, `ClusterNodeType` and `AdaptorUser` domain object properties to 250.


### Fixed
- **EF Change Tracker Sync**: Resolved issues where the role assignment logic would fail to recognize recently added entities in the same transaction.
- Fixed error in automatic procedure for the cluster script initialization on the cluster side.
- Removed external network configuration from the docker compose to allow run multiple HEAppE instances at one VM.
- Fixed UserRole Assignment for User which created new Project.

## V6.2.0

### Added
- Added dry-run Slurm job submission endpoint `POST /heappe/JobManagement/DryRunJob` to simulate scheduling without execution, returning predicted start time and resource allocation.
- Added GPU count calculation in `SlurmTaskAdapter` for partial resource allocation.
- Added an automated procedure to monitor updates to HEAppE key scripts.
  - Implemented automatic sync procedure to the cluster user space upon detection of changes.
- New Management endpoints for file uploads:
  - `/api/DataStaging/UploadFilesToProjectDir` – Upload files to project directory (Manager role, DataStagingAPI).
  - `/api/DataStaging/UploadJobScriptsToProjectDir` – Upload job scripts to project directory and make them executable (Manager role, DataStagingAPI).
  - `/heappe/FileTransfer/UploadFilesToJobExecutionDir` – Upload files to job execution directory and optinally directly into task directory (Submitter role, RestAPI).
- Added IQueryable-based user-specific job retrieval logic for more efficient filtering.
- Added global cache invalidation mechanism with enhanced cache entry management for `ListAvalialbleClusters` endpoint.
- Added `SubmittedJobInfoId` to `GetDataTransferMethodModel` to enhance task info handling.
- Support for checking permissions of the single user to use `Command Template` by the `User Org Service`.
- Implemented automatic and on-trigger backup systems for the HEAppE vault and configuration files.
- Introduced new API endpoints for:
    - `AdaptorUsers` management.
    - `Project Role` assignment and unassignment.
    - `User Group Role` assignment and unassignment.
- Added HEAppE Admin Roles for Management and Reporting.
- Added support for `X-API-Key` header authentication, allowing full system operation without requiring `SessionCodes`.
- Added `Expirio service` adapter.
    - Implemented token exchange functionality.


### Changed
- Enhanced cluster authentication logic with improved error handling.
- Enhanced cluster listing and caching with user validation and improved filtering.
- Enhanced file listing in `SftpFileSystemManager` with better relative path handling.
- Improved exception handling for unauthorized access.
- Introduced `.part` temporary upload extension with rename after upload completion.
- Renamed `PermanentStoragePath` to `ProjectStoragePath`.
- Asynchronous Processing: extensive implementation of async/await methods across Repositories and Services for non-blocking I/O operations.
- Applied `AsNoTracking` in `JobManagementService` for read-only queries to reduce change tracker overhead.
- Utilized `AsSplitQuery` in `ClusterAuthenticationCredentialsRepository` to resolve possible `Cartesian explosion` issues during complex joins.
- Refined filtering logic for user-specific job retrieval.
- Rewrote ConnectionPool using ConcurrentDictionary and SemaphoreSlim to ensure thread safety and prevent race conditions under load.
- Optimized pooling by introducing user-specific slots.
- Updated VaultConnector to use a singleton HttpClient instance to prevent socket exhaustion.
- Implemented thread-safe caching for `Vault` data to minimize external API calls.
- Enhanced `ClusterProjectCredentialVaultPart` with null-safe JSON processing, robust serialization, and improved error handling.
- Optimized the job specification completion process and task processing logic.
- Optimized `Service Registration` logic.
- Consolidated `Lexis Token Service`.
- Improved retrieval efficiency for `AdaptorUser` and `SessionCode` entities.
- Decoupled the startup procedure from background job initialization, preventing background tasks from blocking the system boot process.
- Made `/heappe/Health` endpoint publicly accessible for all deployments.

## V6.1.1

### Fixed
- Incorrect handling of Slurm status updates for array jobs submitted paralelly under the same account. This caused tasks to be incorrectly marked as failed despite the underlying Slurm jobs being PENDING, RUNNING, or COMPLETED.

## V6.1.0

### Added
- Bearer authentication for LEXIS – implemented support for JWT bearer tokens and introspection for federated identity providers.
- SSH CA support – added API endpoints and authentication mechanism for SSH Certificate Authority (SSH CA) access on clusters.
- Management automation enhancements:
  - Background worker now automatically performs database backups according to configured schedule.
  - Automatic detection and tracking of stored account statuses.
  - Status checks are performed via dry-run jobs for verification without execution.
- New Management endpoints for database maintenance:
  - `GET /heappe/Management/Backups` – List database backups
  - `POST /heappe/Management/BackupDatabase` – Perform full database backup
  - `POST /heappe/Management/BackupDatabaseTransactionLogs` – Backup database transaction logs
  - `POST /heappe/Management/RestoreDatabase` – Restore database from a specified backup file
- DataTransfer endpoint for large payloads:
  - `POST /heappe/DataTransfer/HttpPostToJobNodeStream` – Stream large HTTP POST requests to the job node, designed for AI inference use cases.

### Changed
- Updated Swagger documentation to include new Management endpoints.
- Extended internal ManagementService with backup and restore functionalities.

### Fixed
- Minor stability and logging improvements.

### New Endpoints: 7
--------------------
POST /heappe/DataTransfer/HttpPostToJobNodeStream  
POST /heappe/Management/BackupDatabase  
POST /heappe/Management/BackupDatabaseTransactionLogs  
GET /heappe/Management/Backups  
POST /heappe/Management/RestoreDatabase  
POST /heappe/Management/Status  
POST /heappe/Management/StatusErrorLogs  

### Deleted Endpoints: 4
------------------------
DELETE /heappe/Management/SecureShellKey  
POST /heappe/Management/SecureShellKey  
PUT /heappe/Management/SecureShellKey  
POST /heappe/Management/TestClusterAccessForAccount  

### Modified Endpoints: 3
-------------------------
GET /heappe/ClusterInformation/ListAvailableClusters
- Modified query param: SessionCode
  - Required changed from true to false

POST /heappe/FileTransfer/RequestFileTransfer
- Responses changed
  - Modified response: 200
    - Content changed
      - Modified media type: application/json
        - Schema changed
          - Properties changed
            - Modified property: Credentials
              - Properties changed
                - Modified property: CredentialsAuthType
                  - New enum values: [10 11]

## V6.0.0

### Changed
- Enhanced logging in `DataTransfer` endpoints
- Redefined `Job Execution` and `Job Log Archive path` (dedicated to specific HEAppE instance and cluster user)
- Redefined path to `cluster scripts` and setup for each `ClusterAuthenticationCredential` and `Project`
- `Management/InitializeClusterScriptDirectory` body and business logic
- Response structure of the `TestClusterAccessForAccount` (added info/check about specific access to the cluster)
- Unify Attribute Names in CopyJobDataToTemp and CopyJobDataFromTemp endpoint payloads
- Optimized `ListAvailableClusters` endpoint and enhanced caching

### Added
- 1:1 user mapping to SSH key at `Project` level
- Configurable authentization method by JWT Token introspection and validation
- Possibility to send `application/json` payload with `HttpPostToJobNode`
- Support for the `EdDSA - ED25519` SSH key pair generation
- Options `ConnectionRetryAttempts` and `ConnectionTimeout` for SSH client component are now configurable from `appsettings.json`
- API HTTP Request logging with payload (redacted output on `Sensitive data`)
- Add `/heappe/Health` check endpoint
- Health checks are not visible in swagger
- `Reason` attribute propagation from the HPC job (in the HEAppE Task)
- `IsInitialized` attribute for `ClusterAuthenticationCredentials` with check for all endpoints which uses `ClusterAuthenticationCredential` to connect HPC
- Endpoints for bulk listing of `ClusterNodeTypes`, `FileTransferMethods`, `Projects`, `ClusterNodeTypeAggregationAccountings`
- Endpoint to Reset ListAvailableClusters Memory Cache
- Automatic cluster account initialization feature configurable from `appsettings.json` 

### Fixed
- `External UsageType` model conversion to `Internal UsageType` model (enum)
- Fixed wrong error messages for CommandTemplateParameters methods in ManagementService
- Typo in TaskParallelizationParameters in the `HEAppE Task` specificaton in `CreateJob` endpoint
- Corrected the `SubmittedJobInfoId` field to `SubmittedTaskInfoId` in REST API endpoints `heappe/DataTransfer/RequestDataTransfer`, `heappe/DataTransfer/HttpPostToJobNode`, and `heappe/DataTransfer/HttpGetToJobNode` to reflect that these endpoints operate on Submitted Task according to the service and business logic tier
- Implemented logic to automatically split SSH command requests to remove SSH keys in the Background Worker when exceeding the maximum SSH.NET packet size, ensuring complete removal of temporary keys without encountering the error.
- Multiple SSH Tunnel creation support and port allocation when using `heappe/DataTransfer/RequestDataTransfer` endpoint
- SessionCode regeneration method


### New Endpoints: 11
---------------------
POST /heappe/ClusterInformation/ListAvailableClustersClearCache  
GET /heappe/Health  
GET /heappe/Management/Accountings  
GET /heappe/Management/ClusterAccountStatus  
GET /heappe/Management/ClusterNodeTypeAggregationAccountings  
GET /heappe/Management/ClusterNodeTypes  
GET /heappe/Management/ClusterProxyConnections  
GET /heappe/Management/FileTransferMethods  
PUT /heappe/Management/ModifyClusterAuthenticationCredential  
GET /heappe/Management/ProjectAssignmentToClusters  
GET /heappe/Management/Projects  

### Deleted Endpoints: None
---------------------------

### Modified Endpoints: 17
--------------------------
GET /heappe/ClusterInformation/ListAvailableClusters
- New query param: ForceRefresh

POST /heappe/DataTransfer/HttpGetToJobNode

POST /heappe/DataTransfer/HttpPostToJobNode

POST /heappe/DataTransfer/RequestDataTransfer

POST /heappe/JobManagement/CopyJobDataToTemp

POST /heappe/JobManagement/CreateJob

GET /heappe/JobReporting/JobsDetailedReport
- New query param: TimeFrom
- New query param: TimeTo
- Modified query param: SessionCode
  - Description changed from 'Session code' to ''
- Modified query param: SubProjects
  - Description changed from 'SubProjects' to ''

DELETE /heappe/Management/CommandTemplateParameter
- Summary changed from 'Remove Static Command Template' to 'Remove an existing Command Template Parameter'

GET /heappe/Management/CommandTemplateParameter
- Summary changed from 'Get CommandTemplateParameter by id' to 'Get Command Template Parameter by id'

POST /heappe/Management/CommandTemplateParameter
- Summary changed from 'Create Static Command Template' to 'Create a new Command Template Parameter'

PUT /heappe/Management/CommandTemplateParameter
- Summary changed from 'Modify Static Command Template' to 'Modify an existing Command Template Parameter'

POST /heappe/Management/InitializeClusterScriptDirectory

POST /heappe/Management/Project

PUT /heappe/Management/Project

POST /heappe/Management/ProjectAssignmentToCluster

PUT /heappe/Management/ProjectAssignmentToCluster

GET /heappe/Management/TestClusterAccessForAccount
- Responses changed
  - Modified response: 200
    - Extensions changed
      - Modified extension: schema
        - Added /items with value: 'map[$ref:#/definitions/ClusterAccessReportExt]'
        - Modified /type from 'string' to 'array'

Other Changes
-------------
Extensions changed
- Modified extension: definitions
  - Added /ClusterAccessReportExt with value: 'map[additionalProperties:false properties:map[ClusterName:map[description:Cluster name type:string] IsClusterAccessible:map[description:Is cluster accessible type:boolean]] type:object]'
  - Added /ClusterAccountStatusExt with value: 'map[additionalProperties:false properties:map[Cluster:map[$ref:#/definitions/ClusterExt] IsInitialized:map[description:Is initialized type:boolean] Project:map[$ref:#/definitions/ProjectExt]] type:object]'
  - Added /ClusterExt/properties/FileTransferMethodIds with value: 'map[description:File transfer ids items:map[format:int64 type:integer] type:array]'
  - Added /ClusterNodeTypeExt/properties/ClusterId with value: 'map[description:Cluster id format:int64 type:integer]'
  - Removed /ClusterProjectExt/properties/LocalBasepath with value: 'map[description:Local base path maxLength:100 minLength:0 type:string]'
  - Added /ClusterProjectExt/properties/PermanentStoragePath with value: 'map[description:Permanent Storage Path maxLength:100 minLength:0 type:string]'
  - Added /ClusterProjectExt/properties/ScratchStoragePath with value: 'map[description:Scratch Storage Path maxLength:100 minLength:0 type:string]'
  - Modified /CommandTemplateParameterValueExt/properties/ParameterValue/maxLength from '1000' to '100000'
  - Added /CopyJobDataToTempModel/properties/CreatedJobInfoId with value: 'map[description:Created job info id format:int64 type:integer]'
  - Removed /CopyJobDataToTempModel/properties/SubmittedJobInfoId with value: 'map[description:Subbmited job info id format:int64 type:integer]'
  - Removed /CreateProjectAssignmentToClusterModel/properties/LocalBasepath with value: 'map[description:Local base path maxLength:100 minLength:0 type:string]'
  - Added /CreateProjectAssignmentToClusterModel/properties/PermanentStoragePath with value: 'map[description:Permanent Storage Path maxLength:100 minLength:0 type:string]'
  - Added /CreateProjectAssignmentToClusterModel/properties/ScratchStoragePath with value: 'map[description:Scratch Storage Path maxLength:100 minLength:0 type:string]'
  - Added /CreateProjectModel/properties/IsOneToOneMapping with value: 'map[description:Map user account to exact robot account type:boolean]'
  - Added /Database_ with value: 'map[additionalProperties:false properties:map[IsHealthy:map[description:Database is healthy type:boolean]] type:object]'
  - Added /ExtendedClusterExt/properties/FileTransferMethodIds with value: 'map[description:File transfer ids items:map[format:int64 type:integer] type:array]'
  - Modified /FileTransferCipherTypeExt/enum/0 from '0' to '1'
  - Modified /FileTransferCipherTypeExt/enum/1 from '1' to '2'
  - Modified /FileTransferCipherTypeExt/enum/2 from '2' to '3'
  - Modified /FileTransferCipherTypeExt/enum/3 from '3' to '4'
  - Modified /FileTransferCipherTypeExt/enum/4 from '4' to '5'
  - Modified /FileTransferCipherTypeExt/enum/5 from '5' to '6'
  - Added /FileTransferMethodNoCredentialsExt/properties/ClusterId with value: 'map[description:Cluster id format:int64 type:integer]'
  - Removed /GetDataTransferMethodModel/properties/SubmittedJobInfoId with value: 'map[description:Subbmited job info id format:int64 type:integer]'
  - Added /GetDataTransferMethodModel/properties/SubmittedTaskInfoId with value: 'map[description:Submitted task info id format:int64 type:integer]'
  - Added /HealthComponent_ with value: 'map[additionalProperties:false properties:map[Database:map[$ref:#/definitions/Database_] Vault:map[$ref:#/definitions/Vault_]] type:object]'
  - Added /HealthExt with value: 'map[additionalProperties:false properties:map[Component:map[$ref:#/definitions/HealthComponent_] IsHealthy:map[description:IsHealthy type:boolean] Timestamp:map[description:Timestamp format:date-time type:string] Version:map[description:Version type:string]] type:object]'
  - Removed /HttpGetToJobNodeModel/properties/SubmittedJobInfoId with value: 'map[description:Subbmited job info id format:int64 type:integer]'
  - Added /HttpGetToJobNodeModel/properties/SubmittedTaskInfoId with value: 'map[description:Submitted task info id format:int64 type:integer]'
  - Removed /HttpPostToJobNodeModel/properties/SubmittedJobInfoId with value: 'map[description:Subbmited job info id format:int64 type:integer]'
  - Added /HttpPostToJobNodeModel/properties/SubmittedTaskInfoId with value: 'map[description:Submitted task info id format:int64 type:integer]'
  - Removed /InitializeClusterScriptDirectoryModel/properties/ClusterProjectRootDirectory with value: 'map[description:Cluster project root directory type:string]'
  - Added /InitializeClusterScriptDirectoryModel/properties/OverwriteExistingProjectRootDirectory with value: 'map[description:Overwrite existing cluster project root directory type:boolean]'
  - Added /InitializeClusterScriptDirectoryModel/properties/Username with value: 'map[description:Username type:string]'
  - Added /ModifyClusterAuthenticationCredentialModel with value: 'map[additionalProperties:false properties:map[NewPassword:map[description:New password type:string] NewUsername:map[description:New username type:string] OldUsername:map[description:Old username type:string] ProjectId:map[description:Project ID format:int64 type:integer] SessionCode:map[description:Session code maxLength:50 minLength:0 type:string]] type:object]'
  - Removed /ModifyProjectAssignmentToClusterModel/properties/LocalBasepath with value: 'map[description:Local base path maxLength:100 minLength:0 type:string]'
  - Added /ModifyProjectAssignmentToClusterModel/properties/PermanentStoragePath with value: 'map[description:Permanent Storage Path maxLength:100 minLength:0 type:string]'
  - Added /ModifyProjectAssignmentToClusterModel/properties/ScratchStoragePath with value: 'map[description:Scratch Storage Path maxLength:100 minLength:0 type:string]'
  - Added /ModifyProjectModel/properties/IsOneToOneMapping with value: 'map[description:Map user account to exact robot account type:boolean]'
  - Added /ProjectExt/properties/IsOneToOneMapping with value: 'map[description:Map user account to exact robot account type:boolean]'
  - Added /SubmittedTaskInfoExt/properties/Reason with value: 'map[description:Reason (parsed from scheduler, e.g. SLURM) type:string]'
  - Removed /TaskSpecificationExt/properties/TaskParalizationParameters with value: 'map[description:Array of task paralization parameters items:map[$ref:#/definitions/TaskParalizationParameterExt] type:array]'
  - Added /TaskSpecificationExt/properties/TaskParallelizationParameters with value: 'map[description:Array of task paralelization parameters items:map[$ref:#/definitions/TaskParalizationParameterExt] type:array]'
  - Added /VaultInfo_ with value: 'map[additionalProperties:false properties:map[Initialized:map[description:Vault is initialized type:boolean] PerformanceStandby:map[description:Vault is in performance stand by type:boolean] Sealed:map[description:Vault is sealed type:boolean] StandBy:map[description:Vault is in stand by type:boolean]] type:object]'
  - Added /Vault_ with value: 'map[additionalProperties:false properties:map[Info:map[$ref:#/definitions/VaultInfo_] IsHealthy:map[description:Vault is healthy type:boolean]] type:object]'




## V5.0.0

### Changed
- Updated to the .NET 9 
- Allowed to `DeleteJob` in state `Configuring` or `WaitingForServiceAccount`

### Added
- Automatic docker compose Vault initialization and unsealing procedure
- Propagation of JobState `Deleted` into `JobSpecification`
- HPC job archive option at `DeleteJob` endpoint
- Job Log archive access from `FileTransfer` endpoints
- `ListChangedFilesForJob` endpoint job logs archive listing when HPC Job deleted and archived
- Feature to enable or disable `CommandTemplate` by `IsEnabled` property
- Advanced filter for `ListavailableClusters` endpoint
- JobState filter for `ListJobsForCurrentUser`
- Management endpoints for HEAppE entities

### Fixed
- An issue where creating and submitting a job with `MaxCores` missing
- Concurrent auth token evaluation issue and role mapping (by single user)
- Swagger models description


## V4.3.0

### Added
- Hashicorp Credentials Vault implementation as secure storage for HPC credentials
- Scripts to initialize vault and migrate data from database to vault
- SubProjects for logical organization of the Jobs under the Projects 
- SubProject management via API
- Aggregation of the Cluster Node Types
- Accounting & Reporting by specific accounting formula
- Asynchronous accounting computation endpoint and accounting state monitoring endpoint

### Fixed
- Wrong relative path propagation as result of `FileTransfer/ListChangedFilesForJob` endpoint when using `ClusterTaskSubdirectory`
- Internal error when cancelling jobs
- Internal error when using an expired session code

### Changed
- Enhanced JobReporting endpoints outputs and ability of filtering
- `JobManagement/CreateJob` endpoint body extended by optional parameter `SubProjectIdentifier` in the `JobSpecification` section

## V4.2.1

### Added
- Command Template management via API

### Fixed
- Initialize Cluster Script Directory method
- LEXIS V2 AAI
- Problem with SSH connection (.SSH Net Library)
- Cancel job functionality in exclusive mode

### Changed
- Session exception handling

### Security
- Packages update due to vulnerability

## V4.2.0

### Added
- HyperQueue scheduler support
- API Project Management support
- LEXIS V2 AAI support
- Shared pool mode support
- Cluster Scripts initialization via API
- Enhanced Exception handling 
- Enhanced HPC project information
- User role management improvement

### Fixed
- SFTP interactive mode
- HPC Identities rotation

## V4.1.1

### Fixed
- Fix Regex

## V4.1.0

### Added
- Adding SSH key for HPC identity via API
- DataStaging independent API endpoint

## V4.0.0

### Added
- Multi-HPC projects support
- SLURM scheduler QOS attribute support

### Changed
- API methods updated

## V3.1.1

### Fixed
- Update documentation

## V3.1.0

### Added
- API Memory caching for ClusterInformation Endpoint
- Database logging support

### Changed
- Job Reporting methods extended
- File transfer module updated

## V3.0.0

### Added
- Support for local computing (HPC cluster simulation)
- Management roles extension
- SLURM scheduler partition support

### Changed
- HPC schedulers layer refactor

### Security
- Security update in relation to Keycloak and OpenStack module

## V2.3.0

### Added
- Two options for HPC cluster accounts utilization

## V2.2.0

### Added
- Generic command template support: Users with direct access to HPC infrastructure can create and test their job scripts directly on the cluster system and then run it via HEAppE's generic command template job remotely without the need to setup the new dedicated command template

## V2.1.0

### Added
- ExtraLong job support:
HEAppE enables the execution of extra-long jobs that would normally exceed the maximum walltime parametr of the longest scheduler queue. When the requested job walltime exceeds the queue's maximum walltime the submitted job is automatically divided into a number of smaller ones with the dependency support.
- OpenMPI & MPI support
