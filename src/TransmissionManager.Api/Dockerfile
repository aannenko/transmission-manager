# Use SDK image
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0-resolute AS build
ARG TARGETARCH
ARG BINARY_VERSION
WORKDIR /source

# Copy everything and publish the app
COPY Directory.Build.props Directory.Packages.props .editorconfig global.json ./
COPY TransmissionManager.Database/. TransmissionManager.Database/
COPY TransmissionManager.Http/. TransmissionManager.Http/
COPY TransmissionManager.TorrentSources/. TransmissionManager.TorrentSources/
COPY TransmissionManager.Transmission/. TransmissionManager.Transmission/
COPY TransmissionManager.Api.Common/. TransmissionManager.Api.Common/
COPY TransmissionManager.Api/. TransmissionManager.Api/
RUN (echo "$BINARY_VERSION" | grep -Eq "^[0-9]+\.[0-9]+\.[0-9]+(-[a-z0-9.]+)?$") && \
    dotnet publish TransmissionManager.Api -a $TARGETARCH -o /app -p:Version=$BINARY_VERSION || \
    dotnet publish TransmissionManager.Api -a $TARGETARCH -o /app
RUN mkdir -p /app/data/db

# Use runtime image
FROM mcr.microsoft.com/dotnet/runtime-deps:11.0-resolute-chiseled-extra
ARG PUID
ARG PGID
WORKDIR /app
USER $PUID:$PGID
COPY --from=build /app/ /app/
ENTRYPOINT ["./TransmissionManager.Api"]
