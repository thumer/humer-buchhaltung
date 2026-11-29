# The tool that runs on the NAS: fetches the encrypted backups and keeps them.
# Build context is the repository root:
#   docker build -f tools/HumerBuchhaltung.BackupTool/Dockerfile .
#
# Built on the machine's own architecture and compiled for the target one, so that an image
# for an ARM NAS does not need an emulator.

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG TARGETARCH
ARG SOURCE_REVISION=unknown
WORKDIR /source

COPY .editorconfig Directory.Build.props Directory.Packages.props global.json ./
COPY src/HumerBuchhaltung.Backup/ src/HumerBuchhaltung.Backup/
COPY src/HumerBuchhaltung.Infrastructure/Persistence/LocalDbConnection.cs src/HumerBuchhaltung.Infrastructure/Persistence/
COPY tools/HumerBuchhaltung.BackupTool/ tools/HumerBuchhaltung.BackupTool/

RUN dotnet publish tools/HumerBuchhaltung.BackupTool \
      --configuration Release \
      --arch "$TARGETARCH" \
      --self-contained false \
      -p:SourceRevisionId="$SOURCE_REVISION" \
      --output /app

FROM mcr.microsoft.com/dotnet/runtime:11.0
WORKDIR /app
COPY --from=build /app .

# Backups go to /backup; mount a folder of the NAS there.
ENV HB_DIR=/backup
VOLUME /backup

ENTRYPOINT ["dotnet", "hb-backup.dll"]
CMD ["pull"]
