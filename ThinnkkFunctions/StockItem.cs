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

public class StockItem
{
    private readonly ILogger<StockItem> _logger;

    public StockItem(ILogger<StockItem> logger)
    {
        _logger = logger;
    }

    [Function("StockItemList")]
    public async Task<IActionResult> List(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "stock-item/list")] HttpRequest req)
    {
        _logger.LogInformation("Stock item list request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        StockItemListRequestModel request;
        try
        {
            request = await ReadStockItemListRequestAsync(req);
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

            await using var command = new SqlCommand("dbo.StockItems_List", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = request.CompanyId!.Value });
            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });
            command.Parameters.Add(new SqlParameter("@IncludeInactive", SqlDbType.Bit) { Value = request.IncludeInactive ?? false });

            var stockItems = new List<object>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                stockItems.Add(MapStockItem(reader));
            }

            return new OkObjectResult(new
            {
                success = true,
                message = "Stock items fetched successfully.",
                data = stockItems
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
            _logger.LogError(ex, "Failed to list stock items for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                request.CompanyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to fetch stock items."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    [Function("StockItemCreate")]
    public async Task<IActionResult> Create(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "stock-item/create")] HttpRequest req)
    {
        _logger.LogInformation("Stock item create request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        StockItemCreateRequestModel request;
        try
        {
            request = await ReadStockItemCreateRequestAsync(req);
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

            await using var command = new SqlCommand("dbo.StockItems_Create", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            AddCommonParameters(command, customerId, applicationId, request.CompanyId!.Value);
            AddStockItemParameters(command, request, includeStockItemId: false);

            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                return new ObjectResult(new
                {
                    success = false,
                    message = "Failed to create stock item."
                })
                {
                    StatusCode = StatusCodes.Status500InternalServerError
                };
            }

            var stockItem = MapStockItem(reader);
            return new OkObjectResult(new
            {
                success = true,
                message = "Stock item created successfully.",
                data = stockItem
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
            _logger.LogError(ex, "Failed to create stock item for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                request.CompanyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to create stock item."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    [Function("StockItemUpdate")]
    public async Task<IActionResult> Update(
        [HttpTrigger(AuthorizationLevel.Function, "put", Route = "stock-item/update")] HttpRequest req)
    {
        _logger.LogInformation("Stock item update request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        StockItemUpdateRequestModel request;
        try
        {
            request = await ReadStockItemUpdateRequestAsync(req);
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

            await using var command = new SqlCommand("dbo.StockItems_Update", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            AddCommonParameters(command, customerId, applicationId, request.CompanyId!.Value);
            AddStockItemParameters(command, request, includeStockItemId: true);

            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                return new NotFoundObjectResult(new
                {
                    success = false,
                    message = "Stock item not found."
                });
            }

            var stockItem = MapStockItem(reader);
            return new OkObjectResult(new
            {
                success = true,
                message = "Stock item updated successfully.",
                data = stockItem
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
            _logger.LogError(ex, "Failed to update StockItemId {StockItemId} for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                request.StockItemId, request.CompanyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to update stock item."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    [Function("StockItemDelete")]
    public async Task<IActionResult> Delete(
        [HttpTrigger(AuthorizationLevel.Function, "delete", Route = "stock-item/delete")] HttpRequest req)
    {
        _logger.LogInformation("Stock item delete request received.");

        if (!TryGetCustomerAndApplicationIdFromToken(req, out var customerId, out var applicationId))
        {
            return new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Invalid or missing bearer token."
            });
        }

        StockItemDeleteRequestModel request;
        try
        {
            request = await ReadStockItemDeleteRequestAsync(req);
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

            await using var command = new SqlCommand("dbo.StockItems_Delete", connection)
            {
                CommandType = CommandType.StoredProcedure
            };

            command.Parameters.Add(new SqlParameter("@StockItemId", SqlDbType.BigInt) { Value = request.StockItemId!.Value });
            command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = request.CompanyId!.Value });
            command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
            command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });

            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                return new NotFoundObjectResult(new
                {
                    success = false,
                    message = "Stock item not found."
                });
            }

            return new OkObjectResult(new
            {
                success = true,
                message = "Stock item deleted successfully.",
                data = new
                {
                    stockItemId = reader.GetInt64(reader.GetOrdinal("StockItemId")),
                    stockItem = reader.GetString(reader.GetOrdinal("StockItem")),
                    companyId = reader.GetInt64(reader.GetOrdinal("CompanyId")),
                    isActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
                    updatedAtUtc = ReadNullableDateTime(reader, "UpdatedAtUtc")
                }
            });
        }
        catch (SqlException ex) when (ex.Number == 50019)
        {
            return new NotFoundObjectResult(new
            {
                success = false,
                message = ex.Message
            });
        }
        catch (SqlException ex) when ((ex.Number >= 50001 && ex.Number <= 50009) || ex.Number == 50018)
        {
            return new BadRequestObjectResult(new
            {
                success = false,
                message = ex.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete StockItemId {StockItemId} for CompanyId {CompanyId}, CustomerId {CustomerId}, ApplicationId {ApplicationId}.",
                request.StockItemId, request.CompanyId, customerId, applicationId);
            return new ObjectResult(new
            {
                success = false,
                message = "Failed to delete stock item."
            })
            {
                StatusCode = StatusCodes.Status500InternalServerError
            };
        }
    }

    private static void AddCommonParameters(SqlCommand command, long customerId, int applicationId, long companyId)
    {
        command.Parameters.Add(new SqlParameter("@CompanyId", SqlDbType.BigInt) { Value = companyId });
        command.Parameters.Add(new SqlParameter("@CustomerId", SqlDbType.BigInt) { Value = customerId });
        command.Parameters.Add(new SqlParameter("@ApplicationId", SqlDbType.Int) { Value = applicationId });
    }

    private static void AddStockItemParameters(SqlCommand command, StockItemRequestModelBase request, bool includeStockItemId)
    {
        if (includeStockItemId)
        {
            command.Parameters.Add(new SqlParameter("@StockItemId", SqlDbType.BigInt) { Value = request.StockItemId!.Value });
        }

        command.Parameters.Add(new SqlParameter("@StockItem", SqlDbType.NVarChar, 250) { Value = request.StockItem! });
        command.Parameters.Add(new SqlParameter("@StockGroupId", SqlDbType.BigInt) { Value = (object?)request.StockGroupId ?? DBNull.Value });
        command.Parameters.Add(new SqlParameter("@UnitId", SqlDbType.BigInt) { Value = (object?)request.UnitId ?? DBNull.Value });
        command.Parameters.Add(new SqlParameter("@HSN", SqlDbType.NVarChar, 50) { Value = (object?)request.Hsn ?? DBNull.Value });
        command.Parameters.Add(new SqlParameter("@OpeningQuantity", SqlDbType.Decimal)
        {
            Precision = 18,
            Scale = 3,
            Value = (object?)request.OpeningQuantity ?? DBNull.Value
        });
        command.Parameters.Add(new SqlParameter("@OpeningRate", SqlDbType.Decimal)
        {
            Precision = 18,
            Scale = 2,
            Value = (object?)request.OpeningRate ?? DBNull.Value
        });
        command.Parameters.Add(new SqlParameter("@OpeningValue", SqlDbType.Decimal)
        {
            Precision = 18,
            Scale = 2,
            Value = (object?)request.OpeningValue ?? DBNull.Value
        });
        command.Parameters.Add(new SqlParameter("@OpeningBalanceDate", SqlDbType.Date) { Value = (object?)request.OpeningBalanceDate ?? DBNull.Value });
        command.Parameters.Add(new SqlParameter("@CurrentRate", SqlDbType.Decimal)
        {
            Precision = 18,
            Scale = 2,
            Value = (object?)request.CurrentRate ?? DBNull.Value
        });
        command.Parameters.Add(new SqlParameter("@PurchaseRate", SqlDbType.Decimal)
        {
            Precision = 18,
            Scale = 2,
            Value = (object?)request.PurchaseRate ?? DBNull.Value
        });
        command.Parameters.Add(new SqlParameter("@ReorderLevel", SqlDbType.Decimal)
        {
            Precision = 18,
            Scale = 3,
            Value = (object?)request.ReorderLevel ?? DBNull.Value
        });
        command.Parameters.Add(new SqlParameter("@TargetStockLevel", SqlDbType.Decimal)
        {
            Precision = 18,
            Scale = 3,
            Value = (object?)request.TargetStockLevel ?? DBNull.Value
        });
        command.Parameters.Add(new SqlParameter("@IsDiscontinued", SqlDbType.Bit) { Value = request.IsDiscontinued ?? false });
        command.Parameters.Add(new SqlParameter("@Narration", SqlDbType.NVarChar, 250) { Value = (object?)request.Narration ?? DBNull.Value });
    }

    private static object MapStockItem(SqlDataReader reader)
    {
        return new
        {
            stockItemId = reader.GetInt64(reader.GetOrdinal("StockItemId")),
            stockItem = reader.GetString(reader.GetOrdinal("StockItem")),
            stockGroupId = ReadNullableInt64(reader, "StockGroupId"),
            unitId = ReadNullableInt64(reader, "UnitId"),
            hsn = ReadNullableString(reader, "HSN"),
            openingQuantity = ReadNullableDecimal(reader, "OpeningQuantity"),
            openingRate = ReadNullableDecimal(reader, "OpeningRate"),
            openingValue = ReadNullableDecimal(reader, "OpeningValue"),
            openingBalanceDate = ReadNullableDateTime(reader, "OpeningBalanceDate"),
            currentRate = ReadNullableDecimal(reader, "CurrentRate"),
            purchaseRate = ReadNullableDecimal(reader, "PurchaseRate"),
            reorderLevel = ReadNullableDecimal(reader, "ReorderLevel"),
            targetStockLevel = ReadNullableDecimal(reader, "TargetStockLevel"),
            isDiscontinued = reader.GetBoolean(reader.GetOrdinal("IsDiscontinued")),
            narration = ReadNullableString(reader, "Narration"),
            companyId = reader.GetInt64(reader.GetOrdinal("CompanyId")),
            isActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
            createdAtUtc = reader.GetDateTime(reader.GetOrdinal("CreatedAtUtc")),
            updatedAtUtc = ReadNullableDateTime(reader, "UpdatedAtUtc")
        };
    }

    private static async Task<StockItemCreateRequestModel> ReadStockItemCreateRequestAsync(HttpRequest req)
    {
        var request = await DeserializeRequestAsync<StockItemCreateRequestModel>(req);
        ValidateAndNormalizeStockItemRequest(request, requireStockItemId: false, requireIsActive: false, requireIsDiscontinued: false);
        return request;
    }

    private static async Task<StockItemUpdateRequestModel> ReadStockItemUpdateRequestAsync(HttpRequest req)
    {
        var request = await DeserializeRequestAsync<StockItemUpdateRequestModel>(req);
        ValidateAndNormalizeStockItemRequest(request, requireStockItemId: true, requireIsActive: false, requireIsDiscontinued: true);
        return request;
    }

    private static async Task<StockItemDeleteRequestModel> ReadStockItemDeleteRequestAsync(HttpRequest req)
    {
        var request = await DeserializeRequestAsync<StockItemDeleteRequestModel>(req);

        if (!request.StockItemId.HasValue || request.StockItemId.Value <= 0)
        {
            throw new InvalidOperationException("StockItemId must be greater than zero.");
        }

        if (!request.CompanyId.HasValue || request.CompanyId.Value <= 0)
        {
            throw new InvalidOperationException("CompanyId must be greater than zero.");
        }

        return request;
    }

    private static async Task<StockItemListRequestModel> ReadStockItemListRequestAsync(HttpRequest req)
    {
        var request = await DeserializeRequestAsync<StockItemListRequestModel>(req);

        if (!request.CompanyId.HasValue || request.CompanyId.Value <= 0)
        {
            throw new InvalidOperationException("CompanyId must be greater than zero.");
        }

        return request;
    }

    private static void ValidateAndNormalizeStockItemRequest(
        StockItemRequestModelBase request,
        bool requireStockItemId,
        bool requireIsActive,
        bool requireIsDiscontinued)
    {
        if (requireStockItemId && (!request.StockItemId.HasValue || request.StockItemId.Value <= 0))
        {
            throw new InvalidOperationException("StockItemId must be greater than zero.");
        }

        if (!request.CompanyId.HasValue || request.CompanyId.Value <= 0)
        {
            throw new InvalidOperationException("CompanyId must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(request.StockItem))
        {
            throw new InvalidOperationException("StockItem is required.");
        }

        if (request.StockGroupId.HasValue && request.StockGroupId.Value <= 0)
        {
            throw new InvalidOperationException("StockGroupId must be greater than zero when provided.");
        }

        if (request.UnitId.HasValue && request.UnitId.Value <= 0)
        {
            throw new InvalidOperationException("UnitId must be greater than zero when provided.");
        }

        if (requireIsActive && !request.IsActive.HasValue)
        {
            throw new InvalidOperationException("IsActive is required.");
        }

        if (requireIsDiscontinued && !request.IsDiscontinued.HasValue)
        {
            throw new InvalidOperationException("IsDiscontinued is required.");
        }

        request.StockItem = request.StockItem.Trim();
        request.Hsn = string.IsNullOrWhiteSpace(request.Hsn) ? null : request.Hsn.Trim();
        request.Narration = string.IsNullOrWhiteSpace(request.Narration) ? null : request.Narration.Trim();

        if (request.OpeningBalanceDate.HasValue)
        {
            request.OpeningBalanceDate = request.OpeningBalanceDate.Value.Date;
        }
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

    private static long? ReadNullableInt64(SqlDataReader reader, string columnName)
    {
        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? (long?)null : reader.GetInt64(ordinal);
    }

    private static decimal? ReadNullableDecimal(SqlDataReader reader, string columnName)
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

    private abstract class StockItemRequestModelBase
    {
        public long? StockItemId { get; set; }
        public string? StockItem { get; set; }
        public long? StockGroupId { get; set; }
        public long? UnitId { get; set; }
        public string? Hsn { get; set; }
        public decimal? OpeningQuantity { get; set; }
        public decimal? OpeningRate { get; set; }
        public decimal? OpeningValue { get; set; }
        public DateTime? OpeningBalanceDate { get; set; }
        public decimal? CurrentRate { get; set; }
        public decimal? PurchaseRate { get; set; }
        public decimal? ReorderLevel { get; set; }
        public decimal? TargetStockLevel { get; set; }
        public bool? IsDiscontinued { get; set; }
        public string? Narration { get; set; }
        public long? CompanyId { get; set; }
        public bool? IsActive { get; set; }
    }

    private sealed class StockItemCreateRequestModel : StockItemRequestModelBase
    {
    }

    private sealed class StockItemUpdateRequestModel : StockItemRequestModelBase
    {
    }

    private sealed class StockItemDeleteRequestModel
    {
        public long? StockItemId { get; set; }
        public long? CompanyId { get; set; }
    }

    private sealed class StockItemListRequestModel
    {
        public long? CompanyId { get; set; }
        public bool? IncludeInactive { get; set; }
    }
}
