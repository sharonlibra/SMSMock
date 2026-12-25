ARG SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:8.0
ARG RUNTIME_IMAGE=mcr.microsoft.com/dotnet/aspnet:8.0

FROM ${SDK_IMAGE} AS build
WORKDIR /src

COPY global.json SMSMock.csproj ./
RUN dotnet restore SMSMock.csproj

COPY . .
RUN dotnet publish SMSMock.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM ${RUNTIME_IMAGE} AS final

# aspnet:8.0 does not ship curl; install it for HEALTHCHECK only.
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app ./

ENV ASPNETCORE_URLS=http://0.0.0.0:18081 \
    TZ=Asia/Shanghai \
    DOTNET_RUNNING_IN_CONTAINER=true \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false

EXPOSE 18081

HEALTHCHECK --interval=10s --timeout=3s --start-period=5s --retries=5 \
    CMD curl -fsS http://127.0.0.1:18081/health || exit 1

ENTRYPOINT ["dotnet", "SMSMock.dll"]
