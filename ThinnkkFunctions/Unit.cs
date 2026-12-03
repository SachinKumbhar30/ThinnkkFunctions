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

public class Unit
{
    private readonly ILogger<Unit> _logger;

    public Unit(ILogger<Unit> logger)
    {
        _logger = logger;
    }

    [Function("UnitList")]
    public async Task<IActionResult> List(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "unit/list")] HttpRequest req)
    {
        _logger.LogInformation("Unit list request received.");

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
            (companyId, includeInactive) = await ReadUnitListRequestAsync(req);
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

            await using var command = new SqlCommand("dbo.Units_List", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = companyId });
            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });
            command.Parameters.Add(new SqlParameter("@IncludeInactive", SqlDbType.Bit) { Value = includeInactive });

            var units = new List<object>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                units.Add(MapUnit(reader));
            }

            return new OkObjectResult(new
            {
                success = true,
                message = "Units fetched successfully.",
                data = units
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
            _logger.LogError(ex, "Failed to list units for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.", companyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to fetch units."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    [Function("UnitCreate")]
    public async Task<IActionResult> Create(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "unit/create")] HttpRequest req)
    {
        _logger.LogInformation("Unit create request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        UnitCreateRequestModel request;
        try
        {
            request = await ReadUnitCreateRequestAsync(req);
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

            await using var command = new SqlCommand("dbo.Units_Create", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });
            command.Parameters.Add(new SqlParameter("@UnitName", SqlDbType.NVarChar, 100) { Value = request.UnitName! });
            command.Parameters.Add(new SqlParameter("@UnitSymbol", SqlDbType.NVarChar, 20) { Value = request.UnitSymbol! });
            command.Parameters.Add(new SqlParameter("@UnitCode", SqlDbType.NVarChar, 20) { Value = (object?)request.UnitCode ?? DBNull.Value });
            command.Parameters.Add(new SqlParameter("@IsActive", SqlDbType.Bit) { Value = request.IsActive ?? true });

            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                return new ObjectResult(new
                {
                    success = false,
                    message = "Failed to create unit."
                })
                {
                    StatusCode = StatusCodes.Status500InternalServerError
                };
            }

            var unit = MapUnit(reader);
            return new OkObjectResult(new
            {
                success = true,
                message = "Unit created successfully.",
                data = unit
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
            _logger.LogError(ex, "Failed to create unit for CustomerId {CustomerId}, ApplicationId {ApplicationId}.", customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to create unit."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    [Function("UnitUpdate")]
    public async Task<IActionResult> Update(
        [HttpTrigger(AuthorizationLevel.Function, "put", Route = "unit/update")] HttpRequest req)
    {
        _logger.LogInformation("Unit update request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        UnitUpdateRequestModel request;
        try
        {
            request = await ReadUnitUpdateRequestAsync(req);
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

            await using var command = new SqlCommand("dbo.Units_Update", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });
            command.Parameters.Add(new SqlParameter("@UnitId", SqlDbType.BigInt) { Value = request.UnitId!.Value });
            command.Parameters.Add(new SqlParameter("@UnitName", SqlDbType.NVarChar, 100) { Value = request.UnitName! });
            command.Parameters.Add(new SqlParameter("@UnitSymbol", SqlDbType.NVarChar, 20) { Value = request.UnitSymbol! });
            command.Parameters.Add(new SqlParameter("@UnitCode", SqlDbType.NVarChar, 20) { Value = (object?)request.UnitCode ?? DBNull.Value });
            command.Parameters.Add(new SqlParameter("@IsActive", SqlDbType.Bit) { Value = request.IsActive!.Value });

            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                return new NotFoundObjectResult(new
                {
                    success = false,
                    message = "Unit not found."
                });
            }

            var unit = MapUnit(reader);
            return new OkObjectResult(new
            {
                success = true,
                message = "Unit updated successfully.",
                data = unit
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
            _logger.LogError(ex, "Failed to update UnitId {UnitId} for CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                request.UnitId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to update unit."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    [Function("UnitDelete")]
    public async Task<IActionResult> Delete(
        [HttpTrigger(AuthorizationLevel.Function, "delete", Route = "unit/delete")] HttpRequest req)
    {
        _logger.LogInformation("Unit delete request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        long unitId;
        try
        {
            unitId = await ReadUnitDeleteRequestAsync(req);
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

            await using var command = new SqlCommand("dbo.Units_Delete", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });
            command.Parameters.Add(new SqlParameter("@UnitId", SqlDbType.BigInt) { Value = unitId });

            var affectedRows = await command.ExecuteNonQueryAsync();
            if (affectedRows <= 0)
            {
                return new NotFoundObjectResult(new
                {
                    success = false,
                    message = "Unit not found."
                });
            }

            return new OkObjectResult(new
            {
                success = true,
                message = "Unit deleted successfully."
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
            _logger.LogError(ex, "Failed to delete UnitId {UnitId} for CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                unitId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to delete unit."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    private static object MapUnit(SqlDataReader reader)
    {
        return new
        {
            unitId = reader.GetInt64(reader.GetOrdinal("UnitId")),
            unitName = reader.GetString(reader.GetOrdinal("UnitName")),
            unitSymbol = reader.GetString(reader.GetOrdinal("UnitSymbol")),
            unitCode = ReadNullableString(reader, "UnitCode"),
            isActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
            createdAtUtc = reader.GetDateTime(reader.GetOrdinal("CreatedAtUtc")),
            updatedAtUtc = ReadNullableDateTime(reader, "UpdatedAtUtc")
        };
    }

    private static async Task<UnitCreateRequestModel> ReadUnitCreateRequestAsync(HttpRequest req)
    {
        var request = await DeserializeRequestAsync<UnitCreateRequestModel>(req);

        if (string.IsNullOrWhiteSpace(request.UnitName))
        {
            throw new InvalidOperationException("UnitName is required.");
        }

        if (string.IsNullOrWhiteSpace(request.UnitSymbol))
        {
            throw new InvalidOperationException("UnitSymbol is required.");
        }

        request.UnitName = request.UnitName.Trim();
        request.UnitSymbol = request.UnitSymbol.Trim();
        request.UnitCode = string.IsNullOrWhiteSpace(request.UnitCode) ? null : request.UnitCode.Trim();

        return request;
    }

    private static async Task<UnitUpdateRequestModel> ReadUnitUpdateRequestAsync(HttpRequest req)
    {
        var request = await DeserializeRequestAsync<UnitUpdateRequestModel>(req);

        if (!request.UnitId.HasValue || request.UnitId.Value <= 0)
        {
            throw new InvalidOperationException("UnitId must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(request.UnitName))
        {
            throw new InvalidOperationException("UnitName is required.");
        }

        if (string.IsNullOrWhiteSpace(request.UnitSymbol))
        {
            throw new InvalidOperationException("UnitSymbol is required.");
        }

        if (!request.IsActive.HasValue)
        {
            throw new InvalidOperationException("IsActive is required.");
        }

        request.UnitName = request.UnitName.Trim();
        request.UnitSymbol = request.UnitSymbol.Trim();
        request.UnitCode = string.IsNullOrWhiteSpace(request.UnitCode) ? null : request.UnitCode.Trim();

        return request;
    }

    private static async Task<long> ReadUnitDeleteRequestAsync(HttpRequest req)
    {
        var request = await DeserializeRequestAsync<UnitDeleteRequestModel>(req);

        if (!request.UnitId.HasValue || request.UnitId.Value <= 0)
        {
            throw new InvalidOperationException("UnitId must be greater than zero.");
        }

        return request.UnitId.Value;
    }

    private static async Task<(long companyId, bool includeInactive)> ReadUnitListRequestAsync(HttpRequest req)
    {
        var request = await DeserializeRequestAsync<UnitListRequestModel>(req);

        if (!request.CompanyId.HasValue || request.CompanyId.Value <= 0)
        {
            throw new InvalidOperationException("CompanyId must be greater than zero.");
        }

        return (request.CompanyId.Value, request.IncludeInactive ?? false);
    }

    private static async Task<T> DeserializeRequestAsync<T>(HttpRequest req)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        var request = await JsonSerializer.DeserializeAsync<T>(req.Body, options);
        return request ?? throw new InvalidOperationException("Request payload is required.");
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

    private sealed class UnitCreateRequestModel
    {
        public string? UnitName { get; set; }
        public string? UnitSymbol { get; set; }
        public string? UnitCode { get; set; }
        public bool? IsActive { get; set; }
    }

    private sealed class UnitUpdateRequestModel
    {
        public long? UnitId { get; set; }
        public string? UnitName { get; set; }
        public string? UnitSymbol { get; set; }
        public string? UnitCode { get; set; }
        public bool? IsActive { get; set; }
    }

    private sealed class UnitDeleteRequestModel
    {
        public long? UnitId { get; set; }
    }

    private sealed class UnitListRequestModel
    {
        public long? CompanyId { get; set; }
        public bool? IncludeInactive { get; set; }
    }
}
