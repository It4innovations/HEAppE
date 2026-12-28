# HEAppE Helm Chart

Deploys the HEAppE Middleware to Kubernetes / OpenShift: the REST API, the
DataStaging API, a Microsoft SQL Server database, HashiCorp Vault and, optionally,
OpenTelemetry Collector with Jaeger.

> The chart has been developed and tested on OpenShift. It creates an OpenShift
> `Route` unconditionally, so it does not install on a plain Kubernetes cluster
> without removing or replacing that template. See [Known limitations](#known-limitations).

## Components and image sources

Everything maintained by the HEAppE team is published from this repository to
`ghcr.io/it4innovations`. Third-party software is pulled from its vendor.

| Component | Image / chart | Source |
|---|---|---|
| HEAppE REST API | `ghcr.io/it4innovations/heappe` | this repository |
| DataStaging API | `ghcr.io/it4innovations/datastagingapi` | this repository |
| Vault bootstrapper | `ghcr.io/it4innovations/vault-bootstrapper` | this repository (`HashiCorpVaultScripts/K8SVersion`) |
| HEAppE chart | `oci://ghcr.io/it4innovations/charts/heappe` | this repository (`deploy/helm/heappe`) |
| SQL Server | `mcr.microsoft.com/mssql/server` | Microsoft |
| SQL tools (init container) | `mcr.microsoft.com/mssql-tools` | Microsoft |
| Vault, Vault Agent | `registry.connect.redhat.com/hashicorp/vault` | HashiCorp (Red Hat certified) |
| Vault chart (dependency) | `https://helm.releases.hashicorp.com` | HashiCorp |
| OpenTelemetry Collector | `otel/opentelemetry-collector-contrib` | OpenTelemetry |
| Jaeger | `cr.jaegertracing.io/jaegertracing/jaeger` | Jaeger |

Images of the three HEAppE components default to the chart `appVersion`, so a
chart of version `X.Y.Z` deploys HEAppE `X.Y.Z`.

## Prerequisites

- OpenShift 4.x (or Kubernetes with the `route.openshift.io/v1` API available)
- Helm 3.8 or newer (OCI registry support)
- A default `StorageClass`, or one set explicitly in the values
- A Secret with the OIDC client used for token introspection. The API pod does
  not start without it:

  ```bash
  kubectl create secret generic <release>-oidc -n <namespace> \
    --from-literal=ClientId=<client-id> \
    --from-literal=ClientSecret=<client-secret>
  ```

  The Secret name is `<fullname>-oidc`, where `<fullname>` is the release name
  when it contains `heappe`, otherwise `<release>-heappe`.

## Installation

### From the published chart

```bash
helm install heappe oci://ghcr.io/it4innovations/charts/heappe \
  --version <version> \
  --namespace heappe --create-namespace \
  --set api.route.host=heappe.apps.example.com
```

### From the sources

```bash
helm dependency update deploy/helm/heappe
helm install heappe deploy/helm/heappe \
  --namespace heappe --create-namespace \
  --set api.route.host=heappe.apps.example.com
```

Prefer a values file over `--set` for anything beyond a quick test:

```bash
helm install heappe deploy/helm/heappe -n heappe -f my-values.yaml
```

## First login

The chart creates a local `admin` user with the Administrator role. Its password
is generated randomly on the first install and kept across upgrades:

```bash
kubectl get secret <release>-admin -n <namespace> -o jsonpath='{.data.password}' | base64 -d
```

To supply the password yourself, create a Secret and reference it with
`api.admin.existingSecret`:

```bash
kubectl create secret generic heappe-admin-custom -n <namespace> \
  --from-literal=password='<password>' \
  --from-literal=createdAt="$(date -u '+%Y-%m-%d %H:%M:%S')"
```

Do this, together with `mssql.existingSecret`, when the chart is deployed by a
tool that only renders it (Argo CD, `helm template`): such tools cannot see the
Secrets already in the cluster, so generated passwords would change on every
render. The admin account is seeded only once, on the first start against an
empty database; changing the Secret later does not change the password.

The generated seed contains only the admin user, its group and the user roles.
Clusters, projects and command templates are added afterwards through the
Management API.

## Configuration

The full list of options with comments is in [values.yaml](values.yaml). The most
relevant ones:

| Key | Default | Description |
|---|---|---|
| `global.imageRegistry` | `""` | Registry prefix for the HEAppE and DataStaging images (for mirrors) |
| `global.imagePullSecrets` | `[]` | Image pull secrets |
| `api.image.tag` | chart `appVersion` | HEAppE REST API image tag |
| `api.route.host` | `""` | Host name of the OpenShift Route; empty lets OpenShift generate one. Also used as the Swagger server URL |
| `api.containerPort` | `8080` | Port the API listens on inside the pod |
| `api.appsettings` | see values | HEAppE `appsettings.json` as structured YAML |
| `api.autoscaling.enabled` | `false` | Horizontal Pod Autoscaler for the API |
| `datastaging.appSettings` | see values | DataStaging API `appsettings.json` |
| `mssql.enabled` | `true` | Deploy SQL Server with the chart |
| `mssql.image.tag` | `2022-latest` | SQL Server image tag |
| `mssql.edition` | `Express` | SQL Server edition (`MSSQL_PID`) |
| `mssql.saPassword` | `""` | SA password; empty generates a random one |
| `mssql.existingSecret` | `""` | Existing Secret with key `mssql-root-password` |
| `mssql.persistence.size` | `8Gi` | Database volume size |
| `mssql.persistence.storageClass` | `""` | Storage class; empty uses the cluster default |
| `vault.enabled` | `true` | Deploy Vault, the Vault Agent sidecar and the Vault bootstrapper; `false` runs HEAppE [without Vault](#without-vault) |
| `vault.vaultBootstrapper.enabled` | `true` | Initialise, auto-unseal and configure Vault |
| `vault.vaultBootstrapper.unsealPassword.existingSecret` | `""` | Existing Secret with the password protecting the unseal key (generated when empty) |
| `vault.vaultBootstrapper.unsealPassword.existingSecretKey` | `password` | Key in that Secret |
| `telemetry.enabled` | `false` | Deploy OpenTelemetry Collector and Jaeger |

Secrets such as the OIDC client secret are passed through Kubernetes Secrets and
environment variables, not through `api.appsettings`, which ends up in a ConfigMap.

### Application settings and token exchange

`api.appsettings` mirrors `RestApi/appsettings.example.json` of the same HEAppE
version; keys left out fall back to the application defaults. The database
connection string and the introspection client credentials are injected by the
chart and must not be set there.

The addresses of external services in the default values (`SshCaSettings.BaseUri`,
`ExpirioSettings.BaseUrl`, `LexisAuthenticationConfiguration.BaseAddress`) are
`example.com` placeholders. Replace them with the real endpoints before enabling
the corresponding feature.

Token exchange is configured through `api.appsettings.TokenExchangeTargets`
(targets `idp`, `sshca`, `userorg` and `expirio`, all disabled by default).
Enable a target and fill in its endpoints in the values file, and pass its
client secret from a Secret through `api.extraEnv` so it does not end up in the
ConfigMap. The array index follows the order of the targets:

```yaml
api:
  extraEnv:
    - name: TokenExchangeTargets__0__ClientSecret
      valueFrom:
        secretKeyRef:
          name: heappe-token-exchange
          key: idpClientSecret
```

The same applies to `MigrationSettings__EncryptionKey` and any other secret value.

### SQL Server

A single SQL Server instance runs as a StatefulSet with one persistent volume.
By using it you accept the Microsoft SQL Server EULA (`mssql.acceptEula`).

The security context in the default values (`runAsUser`, `fsGroup`) is set for
one particular OpenShift project. Adjust `mssql.podSecurityContext` and
`mssql.containerSecurityContext` to the UID range of your namespace, or clear
them on clusters that assign the UID themselves.

The SA password is stored in the Secret `<fullname>-mssql`:

```bash
kubectl get secret <release>-mssql -n <namespace> -o jsonpath='{.data.mssql-root-password}' | base64 -d
```

To use a database managed elsewhere, set `mssql.enabled=false` and provide a
Service and a Secret named `<fullname>-mssql` (key `mssql-root-password`)
pointing to it.

### Vault

Vault is deployed through the official HashiCorp chart; a Vault Agent sidecar in
the API pod provides HEAppE with access to cluster credentials.

The Vault bootstrapper is a small operator that initialises Vault, unseals it
after every restart and configures it for HEAppE (secrets engine, policy and an
AppRole whose credentials end up in the Secret `<fullname>-vault-config` used by
the Vault Agent).

- **Unseal key:** stored in the Secret `<fullname>-vault-unseal-key`, encrypted
  with the unseal password. Without the password the Secret is useless.
- **Unseal password:** read from `vault.vaultBootstrapper.unsealPassword.existingSecret`.
  When that is empty the chart generates a random password once and keeps it in
  the immutable Secret `<fullname>-vault-unseal-password`, which also survives
  `helm uninstall`. With Argo CD or `helm template` a generated value cannot be
  preserved, so create the Secret yourself and set `existingSecret`.
- **Root token:** never stored. The initial one is revoked after initialisation
  and a temporary one is generated from the unseal key only while Vault is being
  configured.
- **Permissions:** the operator can create Secrets and read only the two Secrets
  it owns.

Back up the unseal password and the unseal key Secret together with the Vault
volume: **losing either of them makes the Vault data unrecoverable.** Anyone who
can read both can unseal Vault and generate a root token, so limit who may read
Secrets in the namespace. For stricter requirements set
`vault.vaultBootstrapper.enabled=false`, initialise and unseal Vault manually and
create the `<fullname>-vault-config` Secret (keys `role_id`, `secret_id`) yourself.

### Without Vault

`vault.enabled=false` leaves out Vault, the Vault Agent sidecar and the Vault
bootstrapper and sets `VaultConnectorSettings.Enabled` to `false` in both APIs.
HEAppE then stores no password or private key. Each user connects to the cluster
with an Ed25519 key pair that is generated in memory, signed by the SSH CA with
the token of that user and discarded when the connections of the user are closed;
a restart of the pod discards all keys.

The chart refuses to render unless `api.appsettings.SshCaSettings` has
`UseCertificateAuthorityForAuthentication` and `UseEphemeralKeys` set to `true`;
[`examples/values-no-vault.yaml`](examples/values-no-vault.yaml) sets both.
Without Vault:

- cluster authentication credentials can have neither a password nor a private
  key, and a seed that contains one stops the start of HEAppE;
- cluster secrets (`CustomConfigurationVaultToggles`) cannot be stored;
- the health endpoint reports Vault as healthy without checking it;
- job states are refreshed on request only, as with any SSH CA deployment.

### Logs

Both APIs write their log to the standard output as JSON, one entry per line
(`Logging.JsonConsole: true` in `api.appsettings` and `datastaging.appSettings`),
so the log collector of the cluster picks it up. Each entry carries the request
ID, the user ID and the token `sub` and `sid`. The user name is written only for
local HEAppE accounts, not for accounts that come from an identity provider;
e-mail addresses are not part of the log. The level follows `Logging.LogLevel`.

The log files under `/opt/heappe/logs` are on an `emptyDir` volume and are lost
when the pod is deleted.

### Telemetry

`telemetry.enabled=true` adds an OpenTelemetry Collector and Jaeger and points
both APIs at the collector.

## Production checklist

Complete examples are in [`examples/`](examples); replace every `example.com` address and
`<placeholder>` before use:

| Values file | Scenario |
|---|---|
| [`values-single-idp-userorg.yaml`](examples/values-single-idp-userorg.yaml) | One identity provider; the token is introspected and exchanged for UserOrg and Expirio audiences |
| [`values-two-idp-sshca.yaml`](examples/values-two-idp-sshca.yaml) | Two identity providers, both introspected; Expirio, UserOrg and exchange for the SSH CA audience |
| [`values-idp-groups.yaml`](examples/values-idp-groups.yaml) | One identity provider; introspection and roles from the `groups` claim |
| [`values-no-vault.yaml`](examples/values-no-vault.yaml) | Overlay that switches Vault off; used on top of an example with the SSH CA, e.g. `-f examples/values-two-idp-sshca.yaml -f examples/values-no-vault.yaml` |

[`examples/create-secrets.sh`](examples/create-secrets.sh) creates the Secrets each of them
refers to.

Before the installation:

- Create the Secrets yourself instead of relying on generated values and
  reference them with `vault.vaultBootstrapper.unsealPassword.existingSecret`,
  `api.admin.existingSecret` and `mssql.existingSecret`. This is required with
  Argo CD or `helm template`.
- Create the `<fullname>-oidc` Secret (see [Prerequisites](#prerequisites)).
- Replace the `example.com` placeholders and set `api.route.host`.
- Turn off the Swagger UI:
  `api.appsettings.ApplicationAPISettings.SwaggerDocSettings.Enabled=false`.
- Make sure the cluster can pull from `registry.connect.redhat.com` (the Vault images need a
  Red Hat registry login, which OpenShift's global pull secret normally provides) and from
  `mcr.microsoft.com`; otherwise mirror the images and override the repositories.
- Pin `mssql.image.tag` to a specific SQL Server build instead of `2022-latest`.
- Adjust `mssql.podSecurityContext` and `mssql.containerSecurityContext` to the
  UID range of the namespace.
- Install into a namespace used only by HEAppE.

Access:

- Limit who may read Secrets in the namespace. Whoever can read both the unseal
  password and the unseal key Secret can unseal Vault, generate a root token and
  read the cluster credentials stored there.
- Enable encryption of Secrets at rest on the cluster.

Backups:

- Back up together: the unseal password, the Secret `<fullname>-vault-unseal-key`
  and the Vault volume. Without the first two the Vault data cannot be recovered.
- Back up the SQL Server volume (the chart does not schedule backups) and the
  Secret `<fullname>-vault-config`.
- Test the restore on a non-production cluster.

After the installation:

- Check the health endpoint of the API; it reports the state of Vault and the
  database.
- Restart the Vault pod once and confirm that it is unsealed again within a minute.
- Do not edit the unseal password: the stored unseal key could no longer be
  decrypted. The chart has no procedure for rotating it yet.

Deploy to a test cluster first. See also [Known limitations](#known-limitations).

## Upgrade

```bash
helm upgrade heappe oci://ghcr.io/it4innovations/charts/heappe \
  --version <new-version> -n heappe -f my-values.yaml
```

The generated admin, SA and Vault unseal passwords are preserved.

Installations created with a chart version that used the external `mssql`
subchart need one manual step, because the StatefulSet selector changed and
Kubernetes does not allow changing it in place. Back up the database, delete the
old StatefulSet and then upgrade:

```bash
kubectl delete statefulset <release>-mssql -n <namespace>
```

The persistent volume claim is not deleted with the StatefulSet. It is reused
when the release name contains `heappe` (the claim name stays
`data-<release>-mssql-0`); otherwise a new, empty volume is created and the
database has to be restored from the backup.

## Uninstall

```bash
helm uninstall heappe -n heappe
```

The following is left in the namespace and has to be deleted explicitly when the
data is no longer needed:

- persistent volume claims of SQL Server and Vault
- the Secret `<fullname>-vault-unseal-password` (kept on purpose)
- the Secrets `<fullname>-vault-unseal-key` and `<fullname>-vault-config`, which
  are created by the Vault bootstrapper and not managed by Helm

Keep the two unseal Secrets for as long as the Vault volume exists. A new
installation over an existing Vault volume needs them to unseal Vault; if the
volume is deleted, delete the unseal key Secret as well, otherwise the
bootstrapper refuses to initialise the new, empty Vault.

## Releasing

The release workflow (`.github/workflows/release.yml`) reads the version from
`CHANGELOG.md` and publishes, under that version:

- the `heappe`, `datastagingapi` and `vault-bootstrapper` images
- this chart, with both `version` and `appVersion` set to the release version

Running the workflow in dry-run mode builds the images and packages the chart
without pushing anything.

`Chart.yaml` and the version in `values.yaml` are kept in step with `CHANGELOG.md` by the
build of `RestApi`, the same way as `appsettings.example.json`: add the new version heading
to the changelog, build, and commit the updated files.

## Known limitations

- The OpenShift `Route` is always created; there is no switch to turn it off.
  `api.ingress` exists for plain Kubernetes, but the Route template still has to
  be removed there.
- The `<fullname>-oidc` Secret is mandatory even when external authentication is
  not used.
- The connection string always targets the in-cluster SQL Server Service and the
  `sa` login.
- Logging to the database (`ConnectionStrings:Logging`) is not configured.
- SQL Server runs as a single instance without replication or scheduled backups.
- Vault and the APIs run as single replicas by default; a pod restart means a
  short outage. Vault high availability is not configured.
- The Vault Agent talks to Vault over plain HTTP inside the cluster; TLS between
  them is not configured.
- The init containers of the API pod use images without a pinned version
  (`mcr.microsoft.com/mssql-tools:latest`, `alpine`).
- The chart and the Vault bootstrapper image have not been verified on a
  production cluster yet.
