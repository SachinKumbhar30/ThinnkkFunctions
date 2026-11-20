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

public class LedgerGroup
{
    private readonly ILogger<LedgerGroup> _logger;

    public LedgerGroup(ILogger<LedgerGroup> logger)
    {
        _logger = logger;
    }

    [Function("LedgerGroupList")]
    public async Task<IActionResult> List(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "ledger-group/list")] HttpRequest req)
    {
        _logger.LogInformation("Ledger group list request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out _, out _))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        if (!req.Query.TryGetValue("companyId", out var companyIdValue) ||
            string.IsNullOrWhiteSpace(companyIdValue.FirstOrDefault()) ||
            !long.TryParse(companyIdValue.FirstOrDefault(), out var companyId) ||
            companyId <= 0)
        {
            return new BadRequestObjectResult(new
            {
                success = false,
                message = "companyId is required and must be greater than 0."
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

            await using var command = new SqlCommand("dbo.LedgerGroups_List", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = companyId });

            var ledgerGroups = new List<object>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                ledgerGroups.Add(new
                {
                    ledgerGroupId = reader.GetInt64(reader.GetOrdinal("LedgerGroupId")),
                    ledgerGroup = reader.GetString(reader.GetOrdinal("LedgerGroup")),
                    primaryLedgerGroupId = ReadNullableInt64(reader, "PrimaryLedgerGroupId"),
                    primaryLedgerGroup = ReadNullableString(reader, "PrimaryLedgerGroup"),
                    companyId = reader.GetInt64(reader.GetOrdinal("CompanyId")),
                    isSystem = reader.GetBoolean(reader.GetOrdinal("IsSystem")),
                    isActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
                    createdAtUtc = reader.GetDateTime(reader.GetOrdinal("CreatedAtUtc")),
                    updatedAtUtc = ReadNullableDateTime(reader, "UpdatedAtUtc")
                });
            }

            return new OkObjectResult(new
            {
                success = true,
                message = "Ledger groups fetched successfully.",
                data = ledgerGroups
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
            _logger.LogError(ex, "Failed to list ledger groups for CompanyId {CompanyId}.", companyId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to fetch ledger groups."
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

    private static long? ReadNullableInt64(SqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? (long?)null : reader.GetInt64(ordinal);
    }

    private static DateTime? ReadNullableDateTime(SqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? (DateTime?)null : reader.GetDateTime(ordinal);
    }

    private static bool TryGetCustomerAndApplicationIdFromToken(HttpRequest req, out long customerId, out int applicationId)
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
