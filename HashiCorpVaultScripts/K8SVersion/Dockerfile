# Build stage: uv installs Python and the locked dependencies; neither uv nor its cache reach the final image
FROM registry.access.redhat.com/ubi9/ubi-minimal:9.9 AS build

# Copy the uv binary from the official Astral image
COPY --from=ghcr.io/astral-sh/uv:latest /uv /usr/local/bin/

# Python goes to a path that is copied to the final image and readable by any UID
ENV UV_PYTHON_INSTALL_DIR=/opt/python \
    UV_LINK_MODE=copy

WORKDIR /opt/app-root/src

# Copy dependency definitions first for layer caching
COPY pyproject.toml uv.lock ./

# pip and ensurepip ship with the standalone Python but are not needed at run time
RUN uv sync --frozen --no-dev --compile-bytecode \
    && find /opt/python -type d \( -name pip -o -name 'pip-*.dist-info' -o -name ensurepip \) -prune -exec rm -rf {} +

FROM registry.access.redhat.com/ubi9/ubi-minimal:9.9

# Pick up the security updates released after the base image was built
RUN microdnf upgrade -y --nodocs && microdnf clean all

# kopf derives its peer identity from the user name; OpenShift's random UID has no passwd entry
ENV USER=vault-bootstrapper \
    PATH=/opt/app-root/src/.venv/bin:$PATH

WORKDIR /opt/app-root/src

COPY --from=build /opt/python /opt/python
COPY --from=build /opt/app-root/src/.venv .venv
COPY --chown=1001:0 vault-bootstrapper.py ./

USER 1001
CMD [ "kopf", "run", "--namespace", "heappe", "vault-bootstrapper.py" ]
