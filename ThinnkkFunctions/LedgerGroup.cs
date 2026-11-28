using System;
using System.Collections.Generic;
using System.Data;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Text.Json;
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
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "ledger-group/list")] HttpRequest req)
    {
        _logger.LogInformation("Ledger group list request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        long companyId;
        try
        {
            companyId = await ReadLedgerGroupListRequestAsync(req);
        }
        catch (InvalidOperationException ex)
        {
            return new BadRequestObjectResult(new
            {
                success = false,
                message = ex.Message
            });
        }
        catch (JsonException)
        {
            return new BadRequestObjectResult(new
            {
                success = false,
                message = "Invalid JSON payload."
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
            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });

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

    [Function("LedgerGroupCreate")]
    public async Task<IActionResult> Create(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "ledger-group/create")] HttpRequest req)
    {
        _logger.LogInformation("Ledger group create request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        LedgerGroupCreateRequestModel request;
        try
        {
            request = await ReadLedgerGroupCreateRequestAsync(req);
        }
        catch (InvalidOperationException ex)
        {
            return new BadRequestObjectResult(new
            {
                success = false,
                message = ex.Message
            });
        }
        catch (JsonException)
        {
            return new BadRequestObjectResult(new
            {
                success = false,
                message = "Invalid JSON payload."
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

            await using var command = new SqlCommand("dbo.LedgerGroups_Create", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.BigInt) { Value = applicationId });
            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = request.CompanyId!.Value });
            command.Parameters.Add(new SqlParameter("@LedgerGroup", SqlDbType.NVarChar, 100) { Value = request.LedgerGroup! });
            command.Parameters.Add(new SqlParameter("@PrimaryLedgerGroupId", SqlDbType.BigInt) { Value = request.PrimaryLedgerGroupId!.Value });

            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                return new ObjectResult(new
                {
                    success = false,
                    message = "Failed to create ledger group."
                })
                {
                    StatusCode = StatusCodes.Status500InternalServerError
                };
            }

            var createdLedgerGroup = new
            {
                ledgerGroupId = reader.GetInt64(reader.GetOrdinal("LedgerGroupId")),
                companyId = reader.GetInt64(reader.GetOrdinal("CompanyId")),
                isActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
                createdAtUtc = reader.GetDateTime(reader.GetOrdinal("CreatedAtUtc")),
                updatedAtUtc = ReadNullableDateTime(reader, "UpdatedAtUtc")
            };

            return new OkObjectResult(new
            {
                success = true,
                message = "Ledger group created successfully.",
                data = createdLedgerGroup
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
            _logger.LogError(ex, "Failed to create ledger group for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                request.CompanyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to create ledger group."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    [Function("LedgerGroupUpdate")]
    public async Task<IActionResult> Update(
        [HttpTrigger(AuthorizationLevel.Function, "put", Route = "ledger-group/update")] HttpRequest req)
    {
        _logger.LogInformation("Ledger group update request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        LedgerGroupUpdateRequestModel request;
        try
        {
            request = await ReadLedgerGroupUpdateRequestAsync(req);
        }
        catch (InvalidOperationException ex)
        {
            return new BadRequestObjectResult(new
            {
                success = false,
                message = ex.Message
            });
        }
        catch (JsonException)
        {
            return new BadRequestObjectResult(new
            {
                success = false,
                message = "Invalid JSON payload."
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

            await using var command = new SqlCommand("dbo.LedgerGroups_Update", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@LedgerGroupId", SqlDbType.BigInt) { Value = request.LedgerGroupId!.Value });
            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.BigInt) { Value = applicationId });
            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = request.CompanyId!.Value });
            command.Parameters.Add(new SqlParameter("@LedgerGroup", SqlDbType.NVarChar, 100) { Value = request.LedgerGroup! });
            command.Parameters.Add(new SqlParameter("@PrimaryLedgerGroupId", SqlDbType.BigInt) { Value = request.PrimaryLedgerGroupId!.Value });
            command.Parameters.Add(new SqlParameter("@IsActive", SqlDbType.Bit) { Value = request.IsActive ?? true });

            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                return new NotFoundObjectResult(new
                {
                    success = false,
                    message = "Ledger group not found for this company, customer and application."
                });
            }

            var updatedLedgerGroup = new
            {
                ledgerGroupId = reader.GetInt64(reader.GetOrdinal("LedgerGroupId")),
                companyId = reader.GetInt64(reader.GetOrdinal("CompanyId")),
                isActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
                updatedAtUtc = ReadNullableDateTime(reader, "UpdatedAtUtc")
            };

            return new OkObjectResult(new
            {
                success = true,
                message = "Ledger group updated successfully.",
                data = updatedLedgerGroup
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
        catch (SqlException ex) when (ex.Number == 50002)
        {
            return new NotFoundObjectResult(new
            {
                success = false,
                message = ex.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update ledger group {LedgerGroupId} for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                request.LedgerGroupId, request.CompanyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to update ledger group."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    [Function("LedgerGroupDelete")]
    public async Task<IActionResult> Delete(
        [HttpTrigger(AuthorizationLevel.Function, "delete", Route = "ledger-group/delete")] HttpRequest req)
    {
        _logger.LogInformation("Ledger group delete request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        (long ledgerGroupId, long companyId) identifiers;
        try
        {
            identifiers = await ReadDeleteLedgerGroupIdentifiersAsync(req);
        }
        catch (InvalidOperationException ex)
        {
            return new BadRequestObjectResult(new
            {
                success = false,
                message = ex.Message
            });
        }
        catch (JsonException)
        {
            return new BadRequestObjectResult(new
            {
                success = false,
                message = "Invalid JSON payload."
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

            await using var command = new SqlCommand("dbo.LedgerGroups_Delete", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@LedgerGroupId", SqlDbType.BigInt) { Value = identifiers.ledgerGroupId });
            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = identifiers.companyId });
            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.BigInt) { Value = applicationId });

            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                return new ObjectResult(new
                {
                    success = false,
                    message = "Failed to delete ledger group."
                })
                {
                    StatusCode = StatusCodes.Status500InternalServerError
                };
            }

            var success = reader.GetBoolean(reader.GetOrdinal("Success"));
            var message = reader.GetString(reader.GetOrdinal("Message"));

            if (!success)
            {
                return new BadRequestObjectResult(new
                {
                    success = false,
                    message
                });
            }

            return new OkObjectResult(new
            {
                success = true,
                message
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
        catch (SqlException ex) when (ex.Number == 50002)
        {
            return new NotFoundObjectResult(new
            {
                success = false,
                message = ex.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete ledger group {LedgerGroupId} for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                identifiers.ledgerGroupId, identifiers.companyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to delete ledger group."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    private static async Task<LedgerGroupCreateRequestModel> ReadLedgerGroupCreateRequestAsync(HttpRequest req)
    {
        using var document = await JsonDocument.ParseAsync(req.Body);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Request body must be a JSON object.");
        }

        var request = new LedgerGroupCreateRequestModel();

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.NameEquals("companyId"))
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var companyId))
                {
                    request.CompanyId = companyId;
                    continue;
                }

                throw new InvalidOperationException("companyId must be a valid number.");
            }

            if (property.NameEquals("ledgerGroup"))
            {
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    request.LedgerGroup = property.Value.GetString();
                    continue;
                }

                throw new InvalidOperationException("ledgerGroup must be a valid string.");
            }

            if (property.NameEquals("primaryLedgerGroupId"))
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var primaryLedgerGroupId))
                {
                    request.PrimaryLedgerGroupId = primaryLedgerGroupId;
                    continue;
                }

                throw new InvalidOperationException("primaryLedgerGroupId must be a valid number.");
            }

            throw new InvalidOperationException("Only companyId, ledgerGroup and primaryLedgerGroupId are allowed in request body.");
        }

        if (!request.CompanyId.HasValue || request.CompanyId.Value <= 0)
        {
            throw new InvalidOperationException("companyId is required and must be greater than 0.");
        }

        if (string.IsNullOrWhiteSpace(request.LedgerGroup))
        {
            throw new InvalidOperationException("ledgerGroup is required.");
        }

        request.LedgerGroup = request.LedgerGroup.Trim();

        if (!request.PrimaryLedgerGroupId.HasValue)
        {
            throw new InvalidOperationException("primaryLedgerGroupId is required.");
        }

        if (request.PrimaryLedgerGroupId.Value < 0)
        {
            throw new InvalidOperationException("primaryLedgerGroupId must be greater than or equal to 0.");
        }

        return request;
    }

    private static async Task<LedgerGroupUpdateRequestModel> ReadLedgerGroupUpdateRequestAsync(HttpRequest req)
    {
        using var document = await JsonDocument.ParseAsync(req.Body);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Request body must be a JSON object.");
        }

        var request = new LedgerGroupUpdateRequestModel();

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.NameEquals("ledgerGroupId"))
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var ledgerGroupId))
                {
                    request.LedgerGroupId = ledgerGroupId;
                    continue;
                }

                throw new InvalidOperationException("ledgerGroupId must be a valid number.");
            }

            if (property.NameEquals("companyId"))
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var companyId))
                {
                    request.CompanyId = companyId;
                    continue;
                }

                throw new InvalidOperationException("companyId must be a valid number.");
            }

            if (property.NameEquals("ledgerGroup"))
            {
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    request.LedgerGroup = property.Value.GetString();
                    continue;
                }

                throw new InvalidOperationException("ledgerGroup must be a valid string.");
            }

            if (property.NameEquals("primaryLedgerGroupId"))
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var primaryLedgerGroupId))
                {
                    request.PrimaryLedgerGroupId = primaryLedgerGroupId;
                    continue;
                }

                throw new InvalidOperationException("primaryLedgerGroupId must be a valid number.");
            }

            if (property.NameEquals("isActive"))
            {
                if (property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    request.IsActive = property.Value.GetBoolean();
                    continue;
                }

                throw new InvalidOperationException("isActive must be true or false.");
            }

            throw new InvalidOperationException("Invalid field in request body.");
        }

        if (!request.LedgerGroupId.HasValue || request.LedgerGroupId.Value <= 0)
        {
            throw new InvalidOperationException("ledgerGroupId is required and must be greater than 0.");
        }

        if (!request.CompanyId.HasValue || request.CompanyId.Value <= 0)
        {
            throw new InvalidOperationException("companyId is required and must be greater than 0.");
        }

        if (string.IsNullOrWhiteSpace(request.LedgerGroup))
        {
            throw new InvalidOperationException("ledgerGroup is required.");
        }

        request.LedgerGroup = request.LedgerGroup.Trim();

        if (!request.PrimaryLedgerGroupId.HasValue)
        {
            throw new InvalidOperationException("primaryLedgerGroupId is required.");
        }

        if (request.PrimaryLedgerGroupId.Value < 0)
        {
            throw new InvalidOperationException("primaryLedgerGroupId must be greater than or equal to 0.");
        }

        return request;
    }

    private static async Task<(long ledgerGroupId, long companyId)> ReadDeleteLedgerGroupIdentifiersAsync(HttpRequest req)
    {
        using var document = await JsonDocument.ParseAsync(req.Body);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Request body must be a JSON object.");
        }

        long? ledgerGroupId = null;
        long? companyId = null;

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.NameEquals("ledgerGroupId"))
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var id))
                {
                    ledgerGroupId = id;
                    continue;
                }

                throw new InvalidOperationException("ledgerGroupId must be a valid number.");
            }

            if (property.NameEquals("companyId"))
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var id))
                {
                    companyId = id;
                    continue;
                }

                throw new InvalidOperationException("companyId must be a valid number.");
            }

            throw new InvalidOperationException("Only ledgerGroupId and companyId are allowed in request body.");
        }

        if (!ledgerGroupId.HasValue || ledgerGroupId.Value <= 0)
        {
            throw new InvalidOperationException("ledgerGroupId is required and must be greater than 0.");
        }

        if (!companyId.HasValue || companyId.Value <= 0)
        {
            throw new InvalidOperationException("companyId is required and must be greater than 0.");
        }

        return (ledgerGroupId.Value, companyId.Value);
    }

    private static async Task<long> ReadLedgerGroupListRequestAsync(HttpRequest req)
    {
        using var document = await JsonDocument.ParseAsync(req.Body);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Request body must be a JSON object.");
        }

        long? companyId = null;

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.NameEquals("companyId"))
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var id))
                {
                    companyId = id;
                    continue;
                }

                throw new InvalidOperationException("companyId must be a valid number.");
            }

            throw new InvalidOperationException("Invalid field in request body.");
        }

        if (!companyId.HasValue || companyId.Value <= 0)
        {
            throw new InvalidOperationException("companyId is required and must be greater than 0.");
        }

        return companyId.Value;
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

    private sealed class LedgerGroupCreateRequestModel
    {
        public long? CompanyId { get; set; }
        public string? LedgerGroup { get; set; }
        public long? PrimaryLedgerGroupId { get; set; }
    }

    private sealed class LedgerGroupUpdateRequestModel
    {
        public long? LedgerGroupId { get; set; }
        public long? CompanyId { get; set; }
        public string? LedgerGroup { get; set; }
        public long? PrimaryLedgerGroupId { get; set; }
        public bool? IsActive { get; set; }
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
