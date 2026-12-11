"""Initialises, unseals and configures the HEAppE Vault running in Kubernetes.

The unseal key is stored in a Kubernetes Secret encrypted with a password that is
handed to the operator separately (VAULT_UNSEAL_PASSWORD). No root token is stored:
the initial one is revoked right after initialisation and a short-lived one is
generated from the unseal key whenever Vault needs to be configured.

Vault 2.0 and newer only accept root token generation from authenticated callers,
so initialisation also creates an AppRole that may do nothing else. Its secret is
derived from the unseal key and is therefore not stored anywhere either.
"""
from time import sleep
from typing import Any
import base64
import hashlib
import hmac
import os

from cryptography.fernet import Fernet, InvalidToken
import hvac
import hvac.exceptions
import kopf
import kubernetes
import requests.exceptions
import urllib3.exceptions


VAULT_BOOTSTRAPPER_ID = "vault-bootstrapper.heappe.eu"
VAULT_BOOTSTRAPPER_ANNOTATION = {f"{VAULT_BOOTSTRAPPER_ID}/desired-state": "initialized"}

VAULT_CONFIG_SECRET_NAME = os.environ["VAULT_CONFIG_SECRET_NAME"]
VAULT_UNSEAL_KEY_SECRET_NAME = os.environ["VAULT_UNSEAL_KEY_SECRET_NAME"]

HEAPPE_POLICY_NAME = "heappe-policy"
HEAPPE_ROLE_NAME = "heappe-role"
HEAPPE_POLICY = """
path "HEAppE/*"
{
    capabilities = ["create", "read", "update", "delete", "list", "sudo"]
}
"""

ROOT_GENERATION_POLICY_NAME = "heappe-root-generation"
ROOT_GENERATION_ROLE_NAME = "heappe-root-generation"
ROOT_GENERATION_POLICY = """
path "sys/generate-root/*"
{
    capabilities = ["create", "read", "update", "delete"]
}
"""

SCRYPT_N = 2 ** 15
SCRYPT_R = 8
SCRYPT_P = 1


class FailedToUnsealVault(kopf.TemporaryError):
    pass


def unseal_password() -> str:
    password = os.environ.get("VAULT_UNSEAL_PASSWORD", "")
    if not password:
        raise kopf.PermanentError("VAULT_UNSEAL_PASSWORD is not set; the unseal key cannot be protected.")
    return password


def _fernet(password: str, salt: bytes) -> Fernet:
    key = hashlib.scrypt(password.encode(), salt=salt, n=SCRYPT_N, r=SCRYPT_R, p=SCRYPT_P,
                         maxmem=2 ** 27, dklen=32)
    return Fernet(base64.urlsafe_b64encode(key))


def encrypt_unseal_key(unseal_key: str, password: str) -> dict[str, str]:
    """Returns the Secret data (base64 values) holding the encrypted unseal key."""
    salt = os.urandom(16)
    token = _fernet(password, salt).encrypt(unseal_key.encode())
    return {
        "unsealKey": base64.b64encode(token).decode(),
        "salt": base64.b64encode(salt).decode(),
    }


def decrypt_unseal_key(data: dict[str, str], password: str) -> str:
    salt = base64.b64decode(data["salt"])
    token = base64.b64decode(data["unsealKey"])
    try:
        return _fernet(password, salt).decrypt(token).decode()
    except InvalidToken as exc:
        raise kopf.PermanentError(
            "The unseal key cannot be decrypted: VAULT_UNSEAL_PASSWORD does not match the "
            "password the key was encrypted with."
        ) from exc


def read_secret(kub_api: kubernetes.client.CoreV1Api, namespace: str, name: str) -> dict[str, str] | None:
    try:
        return kub_api.read_namespaced_secret(name=name, namespace=namespace).data or {}
    except kubernetes.client.ApiException as exc:
        if exc.status == 404:
            return None
        raise


def unseal_key_secret(data: dict[str, str]) -> kubernetes.client.V1Secret:
    return kubernetes.client.V1Secret(
        metadata=kubernetes.client.V1ObjectMeta(
            name=VAULT_UNSEAL_KEY_SECRET_NAME,
            labels={VAULT_BOOTSTRAPPER_ID: "unseal-key"},
        ),
        data=data,
    )


def initialize_vault(namespace: str, hvac_client: hvac.Client, kub_api: kubernetes.client.CoreV1Api,
                     password: str, logger: Any) -> str:
    """Initialises Vault, stores the encrypted unseal key and returns the plain key."""
    if read_secret(kub_api, namespace, VAULT_UNSEAL_KEY_SECRET_NAME) is not None:
        raise kopf.PermanentError(
            f"Vault is not initialised but Secret {VAULT_UNSEAL_KEY_SECRET_NAME} already exists. "
            "Remove the Secret if the Vault data was wiped on purpose."
        )

    # The unseal key exists only in memory after initialisation, so make sure it can be
    # stored before Vault is initialised.
    kub_api.create_namespaced_secret(
        namespace=namespace,
        body=unseal_key_secret(encrypt_unseal_key("check", password)),
        dry_run="All",
    )

    init_results = hvac_client.sys.initialize(secret_shares=1, secret_threshold=1)
    unseal_key: str = init_results["keys"][0]
    initial_root_token: str = init_results["root_token"]

    body = unseal_key_secret(encrypt_unseal_key(unseal_key, password))
    for attempt in range(10):
        try:
            kub_api.create_namespaced_secret(namespace=namespace, body=body)
            break
        except kubernetes.client.ApiException as exc:
            logger.error(f"Storing the unseal key failed (attempt {attempt + 1}/10): {exc.reason}")
            sleep(3)
    else:
        raise kopf.PermanentError(
            "Vault was initialised but the unseal key could not be stored. "
            "The Vault data has to be wiped and initialised again."
        )

    unseal_vault(hvac_client, unseal_key, logger)

    # Nobody keeps the initial root token; a fresh one is generated when it is needed.
    hvac_client.token = initial_root_token
    try:
        enable_root_generation(hvac_client, unseal_key)
    finally:
        try:
            hvac_client.auth.token.revoke_self()
        finally:
            hvac_client.token = None

    return unseal_key


def root_generation_secret_id(unseal_key: str) -> str:
    return hmac.new(unseal_key.encode(), b"heappe-root-generation", hashlib.sha256).hexdigest()


def enable_approle(hvac_client: hvac.Client) -> None:
    approle_mount = hvac_client.sys.list_auth_methods()["data"].get("approle/")
    if approle_mount is None:
        hvac_client.sys.enable_auth_method(method_type="approle")
    elif approle_mount.get("type") != "approle":
        raise kopf.PermanentError("An auth method other than AppRole is already mounted at approle/")


def enable_root_generation(hvac_client: hvac.Client, unseal_key: str) -> None:
    """Creates the AppRole that lets the holder of the unseal key start root token generation."""
    enable_approle(hvac_client)
    hvac_client.sys.create_or_update_policy(name=ROOT_GENERATION_POLICY_NAME, policy=ROOT_GENERATION_POLICY)
    hvac_client.auth.approle.create_or_update_approle(
        role_name=ROOT_GENERATION_ROLE_NAME,
        secret_id_ttl=0,
        secret_id_num_uses=0,
        token_policies=[ROOT_GENERATION_POLICY_NAME],
        token_no_default_policy=True,
        token_ttl="2m",
        token_max_ttl="2m",
    )
    hvac_client.auth.approle.update_role_id(role_name=ROOT_GENERATION_ROLE_NAME, role_id=ROOT_GENERATION_ROLE_NAME)
    hvac_client.auth.approle.create_custom_secret_id(
        role_name=ROOT_GENERATION_ROLE_NAME, secret_id=root_generation_secret_id(unseal_key))


def unseal_vault(hvac_client: hvac.Client, unseal_key: str, logger: Any) -> None:
    hvac_client.sys.submit_unseal_key(unseal_key)

    for _ in range(10):
        seal_status = hvac_client.sys.read_seal_status()
        if not seal_status["sealed"]:
            return
        logger.info(f"Seal status is still: {seal_status}")
        sleep(1)
    raise FailedToUnsealVault("Vault stayed sealed after the unseal key was submitted.", delay=5)


def generate_root_token(hvac_client: hvac.Client, unseal_key: str) -> str:
    """Generates a new root token from the unseal key (vault operator generate-root)."""
    try:
        hvac_client.auth.approle.login(
            role_id=ROOT_GENERATION_ROLE_NAME, secret_id=root_generation_secret_id(unseal_key))
    except hvac.exceptions.VaultError as exc:
        raise kopf.PermanentError(
            "Vault refused the root generation AppRole, so it cannot be configured. Its "
            "initialisation was most likely interrupted; wipe the Vault data and the Secret "
            f"{VAULT_UNSEAL_KEY_SECRET_NAME} and let it initialise again."
        ) from exc

    progress = hvac_client.sys.read_root_generation_progress()
    if progress.get("started"):
        hvac_client.sys.cancel_root_generation()

    attempt = hvac_client.sys.start_root_token_generation()
    otp: str = attempt["otp"]
    result = hvac_client.sys.generate_root(key=unseal_key, nonce=attempt["nonce"])
    if not result.get("complete"):
        hvac_client.sys.cancel_root_generation()
        raise kopf.TemporaryError("Root token generation did not complete.", delay=10)

    encoded = result.get("encoded_token") or result.get("encoded_root_token")
    raw = base64.b64decode(encoded + "=" * (-len(encoded) % 4))
    return bytes(a ^ b for a, b in zip(raw, otp.encode())).decode()


def configure_vault(hvac_client: hvac.Client) -> dict[str, str]:
    """Creates the HEAppE secrets engine, policy and AppRole; returns the AppRole credentials."""
    mounts = hvac_client.sys.list_mounted_secrets_engines()["data"]
    for path in ("kv-v2", "HEAppE"):
        if f"{path}/" not in mounts:
            hvac_client.sys.enable_secrets_engine(backend_type="kv", path=path, options={"version": "2"})

    enable_approle(hvac_client)

    hvac_client.sys.create_or_update_policy(name=HEAPPE_POLICY_NAME, policy=HEAPPE_POLICY)

    hvac_client.auth.approle.create_or_update_approle(
        role_name=HEAPPE_ROLE_NAME,
        secret_id_ttl=0,
        token_policies=[HEAPPE_POLICY_NAME],
        token_num_uses=0,
        token_ttl="5m",
        token_max_ttl="10m",
        secret_id_num_uses=0,
    )

    role_id = hvac_client.auth.approle.read_role_id(role_name=HEAPPE_ROLE_NAME)["data"]["role_id"]
    secret_id = hvac_client.auth.approle.generate_secret_id(role_name=HEAPPE_ROLE_NAME)["data"]["secret_id"]
    return {"role_id": role_id, "secret_id": secret_id}


def configure_with_temporary_root(namespace: str, hvac_client: hvac.Client,
                                  kub_api: kubernetes.client.CoreV1Api, unseal_key: str, logger: Any) -> None:
    hvac_client.token = generate_root_token(hvac_client, unseal_key)
    try:
        credentials = configure_vault(hvac_client)
        kub_api.create_namespaced_secret(
            namespace=namespace,
            body=kubernetes.client.V1Secret(
                metadata=kubernetes.client.V1ObjectMeta(name=VAULT_CONFIG_SECRET_NAME),
                data={k: base64.b64encode(v.encode()).decode() for k, v in credentials.items()},
            ),
        )
        logger.info(f"Created Secret {namespace}/{VAULT_CONFIG_SECRET_NAME} with AppRole credentials.")
    finally:
        try:
            hvac_client.auth.token.revoke_self()
        finally:
            hvac_client.token = None


def reconcile(namespace: str, hvac_client: hvac.Client, kub_api: kubernetes.client.CoreV1Api,
              logger: Any) -> None:
    """Brings Vault to the initialised, unsealed and configured state. Safe to call repeatedly."""
    password = unseal_password()
    seal_status = hvac_client.sys.read_seal_status()
    logger.debug(f"Seal status: {seal_status}")

    unseal_key: str | None = None
    if not seal_status["initialized"]:
        logger.info("Vault is not initialized, initializing now")
        unseal_key = initialize_vault(namespace, hvac_client, kub_api, password, logger)
        logger.info("Vault has been initialized and unsealed.")
    elif seal_status["sealed"]:
        unseal_key = load_unseal_key(namespace, kub_api, password)
        unseal_vault(hvac_client, unseal_key, logger)
        logger.info("Vault has been unsealed.")

    if read_secret(kub_api, namespace, VAULT_CONFIG_SECRET_NAME) is None:
        logger.info("Vault is not configured for HEAppE yet, configuring now")
        if unseal_key is None:
            unseal_key = load_unseal_key(namespace, kub_api, password)
        configure_with_temporary_root(namespace, hvac_client, kub_api, unseal_key, logger)
        logger.info("Vault has been configured.")


def load_unseal_key(namespace: str, kub_api: kubernetes.client.CoreV1Api, password: str) -> str:
    data = read_secret(kub_api, namespace, VAULT_UNSEAL_KEY_SECRET_NAME)
    if data is None:
        raise kopf.PermanentError(
            f"Vault is initialised but Secret {VAULT_UNSEAL_KEY_SECRET_NAME} with the unseal key is missing."
        )
    return decrypt_unseal_key(data, password)


@kopf.on.startup()
def configure(settings: kopf.OperatorSettings, **_: Any) -> None:
    settings.scanning.disabled = True


@kopf.on.create('', 'v1', 'service', annotations=VAULT_BOOTSTRAPPER_ANNOTATION, labels={"vault-internal": "true"})
@kopf.on.timer('', 'v1', 'service', annotations=VAULT_BOOTSTRAPPER_ANNOTATION, labels={"vault-internal": "true"}, interval=30., initial_delay=5.)
def bootstrap_vault(spec: kopf.Spec, name: str, namespace: str | None, logger: kopf.Logger, **_: Any) -> None:
    ports = {p['name']: p['port'] for p in spec['ports']}
    hvac_client = hvac.Client(url=f"http://{name}:{ports['http']}")
    kub_api = kubernetes.client.CoreV1Api()

    try:
        reconcile(namespace, hvac_client, kub_api, logger)
    except (requests.exceptions.ConnectionError, urllib3.exceptions.NameResolutionError,
            hvac.exceptions.VaultDown) as exc:
        raise kopf.TemporaryError("Vault doesn't seem to be ready yet.", delay=5) from exc
