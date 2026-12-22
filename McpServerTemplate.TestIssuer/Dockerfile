# The test issuer image — test only (contract-005 · G-6).
#
# Built by the end-to-end harness from the repository root, so the root .dockerignore applies. It is
# tagged mcp-e2e-testissuer, labelled test-only, and never pushed. The product's Dockerfile knows
# nothing of it and copies nothing of it.
#
# The same digest-pinned base images as the server image (see the root Dockerfile).
#
# contract-005 · G-17 round 3 (CON-R3-01) — built by BuildKit, as the harness builds every image now, and laid out the
# same under either builder: WORKDIR makes /app as the user in force, so the tree is laid out as root and every COPY
# names its owner; the app user comes back last. It writes nothing of its own there: its keys are made in memory.

FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e AS build
WORKDIR /src

COPY global.json Directory.Build.props .editorconfig ./
COPY McpServerTemplate.Testing/McpServerTemplate.Testing.csproj McpServerTemplate.Testing/packages.lock.json McpServerTemplate.Testing/
COPY McpServerTemplate.TestIssuer/McpServerTemplate.TestIssuer.csproj McpServerTemplate.TestIssuer/packages.lock.json McpServerTemplate.TestIssuer/
RUN dotnet restore McpServerTemplate.TestIssuer/McpServerTemplate.TestIssuer.csproj --locked-mode

COPY McpServerTemplate.Testing/ McpServerTemplate.Testing/
COPY McpServerTemplate.TestIssuer/ McpServerTemplate.TestIssuer/
RUN dotnet publish McpServerTemplate.TestIssuer/McpServerTemplate.TestIssuer.csproj -c Release --no-restore -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@sha256:b0d2fb5222beaf8dd6501192a8cafbef42a04fcfcc72602ecd4c4e756aacc2fb
USER 0:0
WORKDIR /app
COPY --from=build --chown=0:0 /app ./
USER 1654
LABEL org.opencontainers.image.title="McpServerTemplate test issuer" \
      org.mcp-server-template.test-only="true"
ENTRYPOINT ["dotnet", "McpServerTemplate.TestIssuer.dll"]
