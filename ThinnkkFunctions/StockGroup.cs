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

public class StockGroup
{
    private readonly ILogger<StockGroup> _logger;

    public StockGroup(ILogger<StockGroup> logger)
    {
        _logger = logger;
    }

    [Function("StockGroupList")]
    public async Task<IActionResult> List(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "stock-group/list")] HttpRequest req)
    {
        _logger.LogInformation("Stock group list request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        long companyId;
        bool includeInactive;
        try
        {
            (companyId, includeInactive) = await ReadStockGroupListRequestAsync(req);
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

            await using var command = new SqlCommand("dbo.StockGroups_List", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = companyId });
            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });
            command.Parameters.Add(new SqlParameter("@IncludeInactive", SqlDbType.Bit) { Value = includeInactive });

            var stockGroups = new List<object>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                stockGroups.Add(new
                {
                    stockGroupId = reader.GetInt64(reader.GetOrdinal("StockGroupId")),
                    stockGroup = reader.GetString(reader.GetOrdinal("StockGroup")),
                    companyId = reader.GetInt64(reader.GetOrdinal("CompanyId")),
                    isActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
                    createdAtUtc = reader.GetDateTime(reader.GetOrdinal("CreatedAtUtc")),
                    updatedAtUtc = ReadNullableDateTime(reader, "UpdatedAtUtc")
                });
            }

            return new OkObjectResult(new
            {
                success = true,
                message = "Stock groups fetched successfully.",
                data = stockGroups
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
            _logger.LogError(ex, "Failed to list stock groups for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                companyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to fetch stock groups."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    [Function("StockGroupCreate")]
    public async Task<IActionResult> Create(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "stock-group/create")] HttpRequest req)
    {
        _logger.LogInformation("Stock group create request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        StockGroupCreateRequestModel request;
        try
        {
            request = await ReadStockGroupCreateRequestAsync(req);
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

            await using var command = new SqlCommand("dbo.StockGroups_Create", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = request.CompanyId!.Value });
            command.Parameters.Add(new SqlParameter("@StockGroup", SqlDbType.NVarChar, 100) { Value = request.StockGroup! });
            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });
            command.Parameters.Add(new SqlParameter("@IncludeInactive", SqlDbType.Bit) { Value = request.IncludeInactive });

            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                return new ObjectResult(new
                {
                    success = false,
                    message = "Failed to create stock group."
                })
                {
                    StatusCode = StatusCodes.Status500InternalServerError
                };
            }

            var createdStockGroup = new
            {
                stockGroupId = reader.GetInt64(reader.GetOrdinal("StockGroupId")),
                stockGroup = reader.GetString(reader.GetOrdinal("StockGroup")),
                companyId = reader.GetInt64(reader.GetOrdinal("CompanyId")),
                isActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
                createdAtUtc = reader.GetDateTime(reader.GetOrdinal("CreatedAtUtc")),
                updatedAtUtc = ReadNullableDateTime(reader, "UpdatedAtUtc")
            };

            return new OkObjectResult(new
            {
                success = true,
                message = "Stock group created successfully.",
                data = createdStockGroup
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
            _logger.LogError(ex, "Failed to create stock group for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                request.CompanyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to create stock group."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    [Function("StockGroupUpdate")]
    public async Task<IActionResult> Update(
        [HttpTrigger(AuthorizationLevel.Function, "put", Route = "stock-group/update")] HttpRequest req)
    {
        _logger.LogInformation("Stock group update request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        StockGroupUpdateRequestModel request;
        try
        {
            request = await ReadStockGroupUpdateRequestAsync(req);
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

            await using var command = new SqlCommand("dbo.StockGroups_Update", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@StockGroupId", SqlDbType.BigInt) { Value = request.StockGroupId!.Value });
            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = request.CompanyId!.Value });
            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });
            command.Parameters.Add(new SqlParameter("@StockGroup", SqlDbType.NVarChar, 100) { Value = request.StockGroup! });
            command.Parameters.Add(new SqlParameter("@IsActive", SqlDbType.Bit) { Value = request.IsActive ?? true });

            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                return new NotFoundObjectResult(new
                {
                    success = false,
                    message = "Stock group not found for this company, customer and application."
                });
            }

            var updatedStockGroup = new
            {
                stockGroupId = reader.GetInt64(reader.GetOrdinal("StockGroupId")),
                stockGroup = reader.GetString(reader.GetOrdinal("StockGroup")),
                companyId = reader.GetInt64(reader.GetOrdinal("CompanyId")),
                isActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
                updatedAtUtc = ReadNullableDateTime(reader, "UpdatedAtUtc")
            };

            return new OkObjectResult(new
            {
                success = true,
                message = "Stock group updated successfully.",
                data = updatedStockGroup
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
            _logger.LogError(ex, "Failed to update stock group {StockGroupId} for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                request.StockGroupId, request.CompanyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to update stock group."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    [Function("StockGroupDelete")]
    public async Task<IActionResult> Delete(
        [HttpTrigger(AuthorizationLevel.Function, "delete", Route = "stock-group/delete")] HttpRequest req)
    {
        _logger.LogInformation("Stock group delete request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        (long stockGroupId, long companyId) identifiers;
        try
        {
            identifiers = await ReadDeleteStockGroupIdentifiersAsync(req);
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

            await using var command = new SqlCommand("dbo.StockGroups_Delete", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@StockGroupId", SqlDbType.BigInt) { Value = identifiers.stockGroupId });
            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = identifiers.companyId });
            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });

            await command.ExecuteNonQueryAsync();

            return new OkObjectResult(new
            {
                success = true,
                message = "Stock group deleted successfully."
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
            _logger.LogError(ex, "Failed to delete stock group {StockGroupId} for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                identifiers.stockGroupId, identifiers.companyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to delete stock group."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    private static async Task<StockGroupCreateRequestModel> ReadStockGroupCreateRequestAsync(HttpRequest req)
    {
        using var document = await JsonDocument.ParseAsync(req.Body);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Request body must be a JSON object.");
        }

        var request = new StockGroupCreateRequestModel();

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

            if (property.NameEquals("stockGroup"))
            {
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    request.StockGroup = property.Value.GetString();
                    continue;
                }

                throw new InvalidOperationException("stockGroup must be a valid string.");
            }

            if (property.NameEquals("includeInactive"))
            {
                if (property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    request.IncludeInactive = property.Value.GetBoolean();
                    continue;
                }

                throw new InvalidOperationException("includeInactive must be true or false.");
            }

            throw new InvalidOperationException("Only companyId, stockGroup and includeInactive are allowed in request body.");
        }

        if (!request.CompanyId.HasValue || request.CompanyId.Value <= 0)
        {
            throw new InvalidOperationException("companyId is required and must be greater than 0.");
        }

        if (string.IsNullOrWhiteSpace(request.StockGroup))
        {
            throw new InvalidOperationException("stockGroup is required.");
        }

        request.StockGroup = request.StockGroup.Trim();

        return request;
    }

    private static async Task<StockGroupUpdateRequestModel> ReadStockGroupUpdateRequestAsync(HttpRequest req)
    {
        using var document = await JsonDocument.ParseAsync(req.Body);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Request body must be a JSON object.");
        }

        var request = new StockGroupUpdateRequestModel();

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.NameEquals("stockGroupId"))
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var stockGroupId))
                {
                    request.StockGroupId = stockGroupId;
                    continue;
                }

                throw new InvalidOperationException("stockGroupId must be a valid number.");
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

            if (property.NameEquals("stockGroup"))
            {
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    request.StockGroup = property.Value.GetString();
                    continue;
                }

                throw new InvalidOperationException("stockGroup must be a valid string.");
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

        if (!request.StockGroupId.HasValue || request.StockGroupId.Value <= 0)
        {
            throw new InvalidOperationException("stockGroupId is required and must be greater than 0.");
        }

        if (!request.CompanyId.HasValue || request.CompanyId.Value <= 0)
        {
            throw new InvalidOperationException("companyId is required and must be greater than 0.");
        }

        if (string.IsNullOrWhiteSpace(request.StockGroup))
        {
            throw new InvalidOperationException("stockGroup is required.");
        }

        request.StockGroup = request.StockGroup.Trim();

        return request;
    }

    private static async Task<(long stockGroupId, long companyId)> ReadDeleteStockGroupIdentifiersAsync(HttpRequest req)
    {
        using var document = await JsonDocument.ParseAsync(req.Body);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Request body must be a JSON object.");
        }

        long? stockGroupId = null;
        long? companyId = null;

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.NameEquals("stockGroupId"))
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var id))
                {
                    stockGroupId = id;
                    continue;
                }

                throw new InvalidOperationException("stockGroupId must be a valid number.");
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

            throw new InvalidOperationException("Only stockGroupId and companyId are allowed in request body.");
        }

        if (!stockGroupId.HasValue || stockGroupId.Value <= 0)
        {
            throw new InvalidOperationException("stockGroupId is required and must be greater than 0.");
        }

        if (!companyId.HasValue || companyId.Value <= 0)
        {
            throw new InvalidOperationException("companyId is required and must be greater than 0.");
        }

        return (stockGroupId.Value, companyId.Value);
    }

    private static async Task<(long companyId, bool includeInactive)> ReadStockGroupListRequestAsync(HttpRequest req)
    {
        using var document = await JsonDocument.ParseAsync(req.Body);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Request body must be a JSON object.");
        }

        long? companyId = null;
        var includeInactive = false;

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

            if (property.NameEquals("includeInactive"))
            {
                if (property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    includeInactive = property.Value.GetBoolean();
                    continue;
                }

                throw new InvalidOperationException("includeInactive must be true or false.");
            }

            throw new InvalidOperationException("Invalid field in request body.");
        }

        if (!companyId.HasValue || companyId.Value <= 0)
        {
            throw new InvalidOperationException("companyId is required and must be greater than 0.");
        }

        return (companyId.Value, includeInactive);
    }

    private static DateTime? ReadNullableDateTime(SqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? (DateTime?)null : reader.GetDateTime(ordinal);
    }

    private sealed class StockGroupCreateRequestModel
    {
        public long? CompanyId { get; set; }
        public string? StockGroup { get; set; }
        public bool IncludeInactive { get; set; }
    }

    private sealed class StockGroupUpdateRequestModel
    {
        public long? StockGroupId { get; set; }
        public long? CompanyId { get; set; }
        public string? StockGroup { get; set; }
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
