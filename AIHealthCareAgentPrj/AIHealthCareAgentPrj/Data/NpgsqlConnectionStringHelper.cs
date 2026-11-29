using System;
using System.Web;

namespace AIHealthCareAgentPrj.Data;

/// <summary>
/// Normalizes PostgreSQL connection strings so that both the ADO.NET key/value
/// format (e.g. "Host=...;Username=...") and the URI format commonly provided
/// by hosting providers such as Neon (e.g. "postgresql://user:pass@host/db?sslmode=require")
/// can be used interchangeably with Npgsql.
/// </summary>
public static class NpgsqlConnectionStringHelper
{
    public static string NormalizeConnectionString(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return connectionString;
        }

        if (!connectionString.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) &&
            !connectionString.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            // Already in key/value format.
            return connectionString;
        }

        var uri = new Uri(connectionString);
        var userInfo = uri.UserInfo.Split(':', 2);
        var username = Uri.UnescapeDataString(userInfo[0]);
        var password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : string.Empty;
        var database = uri.AbsolutePath.TrimStart('/');
        var port = uri.Port > 0 ? uri.Port : 5432;

        var query = HttpUtility.ParseQueryString(uri.Query);
        var sslMode = query["sslmode"] ?? "Require";

        return $"Host={uri.Host};Port={port};Database={database};Username={username};Password={password};" +
               $"SSL Mode={sslMode};Trust Server Certificate=true";
    }
}
