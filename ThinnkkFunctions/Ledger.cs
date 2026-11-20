using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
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

public class Ledger
{
    private readonly ILogger<Ledger> _logger;

    public Ledger(ILogger<Ledger> logger)
    {
        _logger = logger;
    }

    [Function("LedgerCreate")]
    public async Task<IActionResult> Create(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "ledger/create")] HttpRequest req)
    {
        _logger.LogInformation("Ledger create request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        LedgerRequestModel request;
        try
        {
            request = await ReadLedgerRequestAsync(req, requireLedgerId: false);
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

            await using var command = new SqlCommand("dbo.Ledgers_Create", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });
            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = request.CompanyId!.Value });
            command.Parameters.Add(new SqlParameter("@Ledger", SqlDbType.NVarChar, 100) { Value = request.Ledger! });
            command.Parameters.Add(new SqlParameter("@LedgerGroupId", SqlDbType.BigInt) { Value = request.LedgerGroupId!.Value });
            command.Parameters.Add(new SqlParameter("@Balance", SqlDbType.Decimal) { Precision = 18, Scale = 2, Value = request.Balance!.Value });
            command.Parameters.Add(new SqlParameter("@CrDrId", SqlDbType.Int) { Value = (object?)request.CrDrId ?? DBNull.Value });
            command.Parameters.Add(new SqlParameter("@OpeningBalanceDate", SqlDbType.Date) { Value = (object?)request.OpeningBalanceDate ?? DBNull.Value });
            command.Parameters.Add(new SqlParameter("@CurrencyId", SqlDbType.Int) { Value = (object?)request.CurrencyId ?? DBNull.Value });
            command.Parameters.Add(new SqlParameter("@TaxPercentage", SqlDbType.Decimal) { Precision = 18, Scale = 2, Value = (object?)request.TaxPercentage ?? DBNull.Value });

            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                return new ObjectResult(new
                {
                    success = false,
                    message = "Failed to create ledger."
                })
                {
                    StatusCode = StatusCodes.Status500InternalServerError
                };
            }

            var ledger = MapLedger(reader);
            return new OkObjectResult(new
            {
                success = true,
                message = "Ledger created successfully.",
                data = ledger
            });
        }
        catch (SqlException ex) when (ex.Number >= 50001 && ex.Number <= 50009)
        {
            return new BadRequestObjectResult(new
            {
                success = false,
                message = ex.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create ledger for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                request.CompanyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to create ledger."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    [Function("LedgerUpdate")]
    public async Task<IActionResult> Update(
        [HttpTrigger(AuthorizationLevel.Function, "put", Route = "ledger/update")] HttpRequest req)
    {
        _logger.LogInformation("Ledger update request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        LedgerRequestModel request;
        try
        {
            request = await ReadLedgerRequestAsync(req, requireLedgerId: true);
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

            await using var command = new SqlCommand("dbo.Ledgers_Update", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@LedgerId", SqlDbType.BigInt) { Value = request.LedgerId!.Value });
            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });
            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = request.CompanyId!.Value });
            command.Parameters.Add(new SqlParameter("@Ledger", SqlDbType.NVarChar, 100) { Value = request.Ledger! });
            command.Parameters.Add(new SqlParameter("@LedgerGroupId", SqlDbType.BigInt) { Value = request.LedgerGroupId!.Value });
            command.Parameters.Add(new SqlParameter("@Balance", SqlDbType.Decimal) { Precision = 18, Scale = 2, Value = request.Balance!.Value });
            command.Parameters.Add(new SqlParameter("@CrDrId", SqlDbType.Int) { Value = (object?)request.CrDrId ?? DBNull.Value });
            command.Parameters.Add(new SqlParameter("@OpeningBalanceDate", SqlDbType.Date) { Value = (object?)request.OpeningBalanceDate ?? DBNull.Value });
            command.Parameters.Add(new SqlParameter("@CurrencyId", SqlDbType.Int) { Value = (object?)request.CurrencyId ?? DBNull.Value });
            command.Parameters.Add(new SqlParameter("@TaxPercentage", SqlDbType.Decimal) { Precision = 18, Scale = 2, Value = (object?)request.TaxPercentage ?? DBNull.Value });
            command.Parameters.Add(new SqlParameter("@IsActive", SqlDbType.Bit) { Value = request.IsActive ?? true });

            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                return new NotFoundObjectResult(new
                {
                    success = false,
                    message = "Ledger not found for this company, customer and application."
                });
            }

            var ledger = MapLedger(reader);
            return new OkObjectResult(new
            {
                success = true,
                message = "Ledger updated successfully.",
                data = ledger
            });
        }
        catch (SqlException ex) when (ex.Number is 50010 or 50011 or 50012 or 50013 or 50015 or 50016)
        {
            return new BadRequestObjectResult(new
            {
                success = false,
                message = ex.Message
            });
        }
        catch (SqlException ex) when (ex.Number == 50014)
        {
            return new NotFoundObjectResult(new
            {
                success = false,
                message = ex.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update ledger {LedgerId} for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                request.LedgerId, request.CompanyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to update ledger."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    [Function("LedgerDelete")]
    public async Task<IActionResult> Delete(
        [HttpTrigger(AuthorizationLevel.Function, "delete", Route = "ledger/delete")] HttpRequest req)
    {
        _logger.LogInformation("Ledger delete request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        (long ledgerId, long companyId) identifiers;
        try
        {
            identifiers = await ReadDeleteLedgerIdentifiersAsync(req);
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

            await using var command = new SqlCommand("dbo.Ledgers_Delete", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@LedgerId", SqlDbType.BigInt) { Value = identifiers.ledgerId });
            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = identifiers.companyId });
            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });

            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                return new ObjectResult(new
                {
                    success = false,
                    message = "Failed to delete ledger."
                })
                {
                    StatusCode = StatusCodes.Status500InternalServerError
                };
            }

            var deletedLedger = new
            {
                ledgerId = reader.GetInt64(reader.GetOrdinal("LedgerId")),
                companyId = reader.GetInt64(reader.GetOrdinal("CompanyId")),
                isActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
                updatedAtUtc = ReadNullableDateTime(reader, "UpdatedAtUtc")
            };

            return new OkObjectResult(new
            {
                success = true,
                message = "Ledger deleted successfully.",
                data = deletedLedger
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
            _logger.LogError(ex, "Failed to delete ledger {LedgerId} for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                identifiers.ledgerId, identifiers.companyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to delete ledger."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    [Function("LedgerList")]
    public async Task<IActionResult> List(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "ledger/list")] HttpRequest req)
    {
        _logger.LogInformation("Ledger list request received.");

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
            (companyId, includeInactive) = await ReadLedgerListRequestAsync(req);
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

            await using var command = new SqlCommand("dbo.Ledgers_List", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = companyId });
            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });
            command.Parameters.Add(new SqlParameter("@IncludeInactive", SqlDbType.Bit) { Value = includeInactive });

            var ledgers = new List<object>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                ledgers.Add(MapLedger(reader));
            }

            return new OkObjectResult(new
            {
                success = true,
                message = "Ledgers fetched successfully.",
                data = ledgers
            });
        }
        catch (SqlException ex) when (ex.Number is 50017 or 50018)
        {
            return new BadRequestObjectResult(new
            {
                success = false,
                message = ex.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to list ledgers for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                companyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to fetch ledgers."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    private static async Task<(long companyId, bool includeInactive)> ReadLedgerListRequestAsync(HttpRequest req)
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

    private static async Task<(long ledgerId, long companyId)> ReadDeleteLedgerIdentifiersAsync(HttpRequest req)
    {
        using var document = await JsonDocument.ParseAsync(req.Body);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Request body must be a JSON object.");
        }

        long? ledgerId = null;
        long? companyId = null;

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.NameEquals("ledgerId"))
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var id))
                {
                    ledgerId = id;
                    continue;
                }

                throw new InvalidOperationException("ledgerId must be a valid number.");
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

            throw new InvalidOperationException("Only ledgerId and companyId are allowed in request body.");
        }

        if (!ledgerId.HasValue || ledgerId.Value <= 0)
        {
            throw new InvalidOperationException("ledgerId is required and must be greater than 0.");
        }

        if (!companyId.HasValue || companyId.Value <= 0)
        {
            throw new InvalidOperationException("companyId is required and must be greater than 0.");
        }

        return (ledgerId.Value, companyId.Value);
    }

    private static async Task<LedgerRequestModel> ReadLedgerRequestAsync(HttpRequest req, bool requireLedgerId)
    {
        using var document = await JsonDocument.ParseAsync(req.Body);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Request body must be a JSON object.");
        }

        var request = new LedgerRequestModel();

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.NameEquals("ledgerId"))
            {
                request.LedgerId = ReadNullableInt64(property.Value, "ledgerId");
                continue;
            }

            if (property.NameEquals("ledger"))
            {
                request.Ledger = NormalizeNullableString(property.Value, "ledger");
                continue;
            }

            if (property.NameEquals("ledgerGroupId"))
            {
                request.LedgerGroupId = ReadNullableInt64(property.Value, "ledgerGroupId");
                continue;
            }

            if (property.NameEquals("balance"))
            {
                request.Balance = ReadNullableDecimal(property.Value, "balance");
                continue;
            }

            if (property.NameEquals("crDrId"))
            {
                request.CrDrId = ReadNullableInt32(property.Value, "crDrId");
                continue;
            }

            if (property.NameEquals("openingBalanceDate"))
            {
                request.OpeningBalanceDate = NormalizeNullableDate(property.Value, "openingBalanceDate");
                continue;
            }

            if (property.NameEquals("currencyId"))
            {
                request.CurrencyId = ReadNullableInt32(property.Value, "currencyId");
                continue;
            }

            if (property.NameEquals("taxPercentage"))
            {
                request.TaxPercentage = ReadNullableDecimal(property.Value, "taxPercentage");
                continue;
            }

            if (property.NameEquals("companyId"))
            {
                request.CompanyId = ReadNullableInt64(property.Value, "companyId");
                continue;
            }

            if (property.NameEquals("isActive"))
            {
                if (property.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                {
                    request.IsActive = null;
                    continue;
                }

                if (property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    request.IsActive = property.Value.GetBoolean();
                    continue;
                }

                throw new InvalidOperationException("isActive must be true or false.");
            }

            throw new InvalidOperationException("Invalid field in request body.");
        }

        if (requireLedgerId && (!request.LedgerId.HasValue || request.LedgerId.Value <= 0))
        {
            throw new InvalidOperationException("ledgerId is required and must be greater than 0.");
        }

        if (!request.CompanyId.HasValue || request.CompanyId.Value <= 0)
        {
            throw new InvalidOperationException("companyId is required and must be greater than 0.");
        }

        if (string.IsNullOrWhiteSpace(request.Ledger))
        {
            throw new InvalidOperationException("ledger is required.");
        }

        request.Ledger = request.Ledger.Trim();

        if (!request.LedgerGroupId.HasValue || request.LedgerGroupId.Value <= 0)
        {
            throw new InvalidOperationException("ledgerGroupId is required and must be greater than 0.");
        }

        if (!request.Balance.HasValue)
        {
            throw new InvalidOperationException("balance is required.");
        }

        if (request.CrDrId.HasValue && request.CrDrId.Value <= 0)
        {
            throw new InvalidOperationException("crDrId must be greater than 0 when provided.");
        }

        if (request.CurrencyId.HasValue && request.CurrencyId.Value <= 0)
        {
            throw new InvalidOperationException("currencyId must be greater than 0 when provided.");
        }

        if (request.TaxPercentage.HasValue &&
            (request.TaxPercentage.Value < 0 || request.TaxPercentage.Value > 100))
        {
            throw new InvalidOperationException("taxPercentage must be between 0 and 100.");
        }

        return request;
    }

    private static object MapLedger(SqlDataReader reader)
    {
        return new
        {
            ledgerId = reader.GetInt64(reader.GetOrdinal("LedgerId")),
            ledger = reader.GetString(reader.GetOrdinal("Ledger")),
            ledgerGroupId = reader.GetInt64(reader.GetOrdinal("LedgerGroupId")),
            balance = reader.GetDecimal(reader.GetOrdinal("Balance")),
            crDrId = ReadNullableInt32(reader, "CrDrId"),
            openingBalanceDate = ReadNullableDateTime(reader, "OpeningBalanceDate")?.Date,
            currencyId = ReadNullableInt32(reader, "CurrencyId"),
            taxPercentage = ReadNullableDecimalFromReader(reader, "TaxPercentage"),
            companyId = reader.GetInt64(reader.GetOrdinal("CompanyId")),
            isActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
            createdAtUtc = reader.GetDateTime(reader.GetOrdinal("CreatedAtUtc")),
            updatedAtUtc = ReadNullableDateTime(reader, "UpdatedAtUtc")
        };
    }

    private static long? ReadNullableInt64(JsonElement value, string fieldName)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var result))
            return result;

        throw new InvalidOperationException($"{fieldName} must be a valid number.");
    }

    private static int? ReadNullableInt32(JsonElement value, string fieldName)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var result))
            return result;

        throw new InvalidOperationException($"{fieldName} must be a valid number.");
    }

    private static decimal? ReadNullableDecimal(JsonElement value, string fieldName)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var result))
            return result;

        throw new InvalidOperationException($"{fieldName} must be a valid decimal number.");
    }

    private static DateTime? NormalizeNullableDate(JsonElement value, string fieldName)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;

        var rawValue = value.ToString();
        if (string.IsNullOrWhiteSpace(rawValue))
            return null;

        if (DateTime.TryParse(rawValue, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
            return parsedDate.Date;

        throw new InvalidOperationException($"{fieldName} must be a valid date in YYYY-MM-DD format.");
    }

    private static string? NormalizeNullableString(JsonElement value, string fieldName)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;

        if (value.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException($"{fieldName} must be a string.");

        var result = value.GetString();
        return string.IsNullOrWhiteSpace(result) ? null : result.Trim();
    }

    private static int? ReadNullableInt32(SqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? (int?)null : reader.GetInt32(ordinal);
    }

    private static decimal? ReadNullableDecimalFromReader(SqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? (decimal?)null : reader.GetDecimal(ordinal);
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
            return false;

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
            return false;

        var headerValue = authorizationHeader.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(headerValue) ||
            !headerValue.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return false;

        var token = headerValue["Bearer ".Length..].Trim();
        if (string.IsNullOrWhiteSpace(token))
            return false;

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

    private sealed class LedgerRequestModel
    {
        public long? LedgerId { get; set; }
        public string? Ledger { get; set; }
        public long? LedgerGroupId { get; set; }
        public decimal? Balance { get; set; }
        public int? CrDrId { get; set; }
        public DateTime? OpeningBalanceDate { get; set; }
        public int? CurrencyId { get; set; }
        public decimal? TaxPercentage { get; set; }
        public long? CompanyId { get; set; }
        public bool? IsActive { get; set; }
    }
}
