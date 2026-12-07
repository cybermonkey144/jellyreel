FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG FRAMEWORK=net10.0
WORKDIR /src
COPY Jellyfin.Plugin.Jellyreel/ Jellyfin.Plugin.Jellyreel/
RUN dotnet publish Jellyfin.Plugin.Jellyreel -c Release -f "$FRAMEWORK" -o /out

FROM scratch AS artifact
COPY --from=build /out/Jellyfin.Plugin.Jellyreel.dll /
