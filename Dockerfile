FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Restore first so the package layer is cached between deploys.
COPY AIHealthCareAgentPrj/AIHealthCareAgentPrj/AIHealthCareAgentPrj.csproj AIHealthCareAgentPrj/AIHealthCareAgentPrj/
RUN dotnet restore AIHealthCareAgentPrj/AIHealthCareAgentPrj/AIHealthCareAgentPrj.csproj

COPY AIHealthCareAgentPrj/AIHealthCareAgentPrj/ AIHealthCareAgentPrj/AIHealthCareAgentPrj/
RUN dotnet publish AIHealthCareAgentPrj/AIHealthCareAgentPrj/AIHealthCareAgentPrj.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .

# Work around a known .NET 8 JIT SIGSEGV (exit 139) crash on some hosting
# environments (e.g. Render) caused by the Write^Execute memory protection
# feature not being fully supported by the underlying sandbox/kernel.
ENV DOTNET_EnableWriteXorExecute=0

# Render provides PORT; fall back to 10000 when it is not set.
CMD ["sh", "-c", "ASPNETCORE_URLS=http://0.0.0.0:${PORT:-10000} exec dotnet AIHealthCareAgentPrj.dll"]
