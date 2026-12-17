FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore AurqythGuard.sln
RUN dotnet publish src/AurqythGuard.Api/AurqythGuard.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
ENV ASPNETCORE_ENVIRONMENT=Production
RUN addgroup --system app && adduser --system --ingroup app app
COPY --from=build /app/publish .
RUN mkdir -p /var/lib/aurqythguard/keyring /var/lib/aurqythguard/documents && chown -R app:app /var/lib/aurqythguard
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet","AurqythGuard.Api.dll"]
