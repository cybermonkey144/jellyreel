FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Jellyfin.Plugin.Jellyreel/ Jellyfin.Plugin.Jellyreel/
RUN dotnet publish Jellyfin.Plugin.Jellyreel -c Release -o /out

FROM scratch AS artifact
COPY --from=build /out/Jellyfin.Plugin.Jellyreel.dll /
