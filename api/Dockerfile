FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["Hintdesk.Siftly.Api/Hintdesk.Siftly.Api.csproj", "Hintdesk.Siftly.Api/"]
RUN dotnet restore "Hintdesk.Siftly.Api/Hintdesk.Siftly.Api.csproj"
COPY Hintdesk.Siftly.Api/ Hintdesk.Siftly.Api/
RUN dotnet publish "Hintdesk.Siftly.Api/Hintdesk.Siftly.Api.csproj" \
    --configuration Release --no-restore --output /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish/ ./

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Hintdesk.Siftly.Api.dll"]
