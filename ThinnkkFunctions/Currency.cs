using System;
using System.Collections.Generic;
using System.Data;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace ThinnkkFunctions;

public class Currency
{
    private readonly ILogger<Currency> _logger;

    public Currency(ILogger<Currency> logger)
    {
        _logger = logger;
    }

    [Function("CurrenciesList")]
    public async Task<IActionResult> List(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "currencies/list")] HttpRequest req)
    {
        _logger.LogInformation("Currencies list request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out _, out _))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        var connectionString = Environment.GetEnvironmentVariable("SQLCONNSTR_SqlConnectionString");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            _logger.LogError("SQLCONNSTR_SqlConnectionString environment variable is not configured.");
            return new ObjectResult(new
            {
                success = false,
                message = "Database connection is not configured."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }

        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync();

            await using var command = new SqlCommand("dbo.Currencies_List", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            var currencies = new List<object>();
            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                currencies.Add(new
                {
                    currencyId = reader.GetInt32(reader.GetOrdinal("CurrencyId")),
                    currencyCode = reader.GetString(reader.GetOrdinal("CurrencyCode")),
                    currencyName = reader.GetString(reader.GetOrdinal("CurrencyName")),
                    currencySymbol = ReadNullableString(reader, "CurrencySymbol"),
                    isActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
                    createdAtUtc = reader.GetDateTime(reader.GetOrdinal("CreatedAtUtc")),
                    updatedAtUtc = ReadNullableDateTime(reader, "UpdatedAtUtc")
                });
            }

            return new OkObjectResult(new
            {
                success = true,
                message = "Currencies fetched successfully.",
                data = currencies
            });
        }
        catch (SqlException ex) when (ex.Number == 50001)
        {
            return new BadRequestObjectResult(new
            {
                success = false,
                message = ex.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to list currencies.");
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to fetch currencies."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    private static string? ReadNullableString(SqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static DateTime? ReadNullableDateTime(SqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? (DateTime?)null : reader.GetDateTime(ordinal);
    }

    private static bool TryGetCustomerAndApplicationIdFromToken(
        HttpRequest req,
        out long customerId,
        out int applicationId)
    {
        customerId = 0;
        applicationId = 0;

        if (!TryGetJwtToken(req, out var jwt))
        {
            return false;
        }

        var customerIdClaim = jwt.Claims.FirstOrDefault(c =>
            string.Equals(c.Type, "customerId", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(c.Type, JwtRegisteredClaimNames.Sub, StringComparison.OrdinalIgnoreCase));

        var applicationIdClaim = jwt.Claims.FirstOrDefault(c =>
            string.Equals(c.Type, "applicationId", StringComparison.OrdinalIgnoreCase));

        return customerIdClaim is not null &&
               long.TryParse(customerIdClaim.Value, out customerId) &&
               applicationIdClaim is not null &&
               int.TryParse(applicationIdClaim.Value, out applicationId) &&
               applicationId > 0;
    }

    private static bool TryGetJwtToken(HttpRequest req, out JwtSecurityToken jwt)
    {
        jwt = null!;

        if (!req.Headers.TryGetValue("Authorization", out var authorizationHeader))
        {
            return false;
        }

        var headerValue = authorizationHeader.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(headerValue) ||
            !headerValue.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var token = headerValue["Bearer ".Length..].Trim();
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        try
        {
            jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
