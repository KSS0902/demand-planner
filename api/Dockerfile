FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Copied first, so changing the code doesn't download the packages again.
COPY *.csproj ./
RUN dotnet restore
COPY . .
RUN dotnet publish --no-restore -c Release -o /app

# The final image has only what is needed to run, not to build.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "DemandPlanner.Api.dll"]
