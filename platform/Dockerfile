# The .NET services and the web front ends. Build one of them with --target api, ingest, edge or devhub.

FROM node:24-alpine AS ui
WORKDIR /src
COPY styles/ styles/
COPY web/package.json web/package-lock.json web/
COPY console/package.json console/package-lock.json console/
RUN npm ci --prefix styles && npm ci --prefix web && npm ci --prefix console
COPY web/ web/
COPY console/ console/
RUN npm run build --prefix styles && npm run build --prefix web && npm run build --prefix console
RUN mkdir -p /wwwroot/theme && cp -r web/dist/. /wwwroot/ && cp -r console/dist/browser /wwwroot/console && cp styles/dist/plenum.css /wwwroot/theme/

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY platform/global.json platform/Directory.*.props ./
COPY platform/src/Plenum.Api/*.csproj src/Plenum.Api/
COPY platform/src/Plenum.Contracts/*.csproj src/Plenum.Contracts/
COPY platform/src/Plenum.Data/*.csproj src/Plenum.Data/
COPY platform/src/Plenum.DevHub/*.csproj src/Plenum.DevHub/
COPY platform/src/Plenum.Edge/*.csproj src/Plenum.Edge/
COPY platform/src/Plenum.Ingest/*.csproj src/Plenum.Ingest/
RUN for service in Api Ingest Edge DevHub; do dotnet restore src/Plenum.$service || exit 1; done
COPY platform/src/ src/
RUN for service in Api Ingest Edge DevHub; do dotnet publish src/Plenum.$service --no-restore -c Release -o /out/$service || exit 1; done
RUN mkdir /data

# No shell, no package manager, and a user without rights: little to work with for somebody who gets in.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra AS runtime
WORKDIR /app
COPY --from=build --chown=$APP_UID:$APP_UID /data /data
USER $APP_UID

FROM runtime AS ingest
COPY --from=build /out/Ingest .
ENTRYPOINT ["dotnet", "Plenum.Ingest.dll"]

FROM runtime AS edge
COPY --from=build /out/Edge .
ENTRYPOINT ["dotnet", "Plenum.Edge.dll"]

FROM runtime AS devhub
COPY --from=build /out/DevHub .
ENTRYPOINT ["dotnet", "Plenum.DevHub.dll"]

FROM runtime AS api
COPY --from=build /out/Api .
COPY --from=ui /wwwroot wwwroot
ENTRYPOINT ["dotnet", "Plenum.Api.dll"]
