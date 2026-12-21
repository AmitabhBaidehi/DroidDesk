using Microsoft.AspNetCore.SignalR;
using DroidDesk.Contracts.v1;
using DroidDesk.Server.Api.Data;
using DroidDesk.Server.Api.Middleware;
using DroidDesk.Server.Api.Services;
using DroidDesk.Server.Contracts;
using DroidDesk.Server.Signaling;
using DroidDesk.Windows.Commands;
using DroidDesk.Windows.Contracts;
using DroidDesk.Windows.Files;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddSignalR(options =>
{
    // Must exceed base64-encoded 64 KiB FileRelayChunkDto (~88 KiB) + JSON envelope.
    options.MaximumReceiveMessageSize = 128 * 1024;
});
builder.Services.AddProblemDetails();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("api", opt =>
    {
        opt.Window = TimeSpan.FromMinutes(1);
        opt.PermitLimit = 120;
        opt.QueueLimit = 0;
    });
});

builder.Services.AddSingleton<SqliteDbFactory>();
builder.Services.AddScoped<SqliteDeviceRepository>();
builder.Services.AddScoped<IDeviceRepository>(sp => sp.GetRequiredService<SqliteDeviceRepository>());
builder.Services.AddScoped<IAuditLogger>(sp => sp.GetRequiredService<SqliteDeviceRepository>());
builder.Services.AddScoped<IDeviceIdentityService, DeviceIdentityService>();
builder.Services.AddScoped<IDeviceAuthenticationService, DeviceAuthenticationService>();
builder.Services.AddScoped<DevicePairingService>();
builder.Services.AddScoped<IDeviceHeartbeatService, DeviceHeartbeatService>();
builder.Services.AddScoped<SessionManagerService>();
builder.Services.AddScoped<ISessionManager>(sp => sp.GetRequiredService<SessionManagerService>());
builder.Services.AddScoped<ISessionAuthorizationService>(sp => sp.GetRequiredService<SessionManagerService>());
builder.Services.AddScoped<WireGuardPeerService>();
builder.Services.AddSingleton<AgentFileRelayService>();
builder.Services.AddSingleton<AgentCommandRelayService>();
builder.Services.AddSingleton<AgentTelemetryRelayService>();
builder.Services.AddSingleton<AgentPowerRelayService>();
builder.Services.AddSingleton<TelemetryHistoryRepository>();
builder.Services.AddSingleton<ISandboxedFileService>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var configuredRoots = config.GetSection("FileManagement:RootAliases").Get<Dictionary<string, string>>();
    var roots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    if (configuredRoots is { Count: > 0 })
    {
        foreach (var (alias, path) in configuredRoots)
        {
            if (!string.IsNullOrWhiteSpace(alias) && !string.IsNullOrWhiteSpace(path))
            {
                roots[alias.Trim()] = Path.GetFullPath(path);
            }
        }
    }
    else
    {
        var defaultRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DroidDesk",
            "SharedFiles");
        Directory.CreateDirectory(defaultRoot);
        roots["shared_files"] = defaultRoot;
    }

    var maxUploadBytes = config.GetValue<long?>("FileManagement:MaxUploadBytes") ?? SandboxedFileService.DefaultMaxUploadBytes;
    var chunkSizeBytes = config.GetValue<int?>("FileManagement:ChunkSizeBytes") ?? SandboxedFileService.DefaultChunkSizeBytes;
    return new SandboxedFileService(roots, maxUploadBytes, chunkSizeBytes);
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<SqliteDbFactory>();
    await db.InitializeSchemaAsync();
}

app.UseExceptionHandler(exceptionApp =>
{
    exceptionApp.Run(async context =>
    {
        var exceptionFeature = context.Features.Get<IExceptionHandlerFeature>();
        var correlationId = context.TraceIdentifier;

        var error = new ApiErrorResponse
        {
            Code = "INTERNAL_ERROR",
            Message = "An unexpected error occurred.",
            StatusCode = StatusCodes.Status500InternalServerError,
            CorrelationId = correlationId,
            RequestId = context.TraceIdentifier
        };

        if (exceptionFeature?.Error is ArgumentException argEx)
        {
            error = error with
            {
                Code = "INVALID_ARGUMENT",
                Message = argEx.Message,
                StatusCode = StatusCodes.Status400BadRequest
            };
        }
        else if (exceptionFeature?.Error is InvalidOperationException opEx)
        {
            error = error with
            {
                Code = "INVALID_OPERATION",
                Message = opEx.Message,
                StatusCode = StatusCodes.Status409Conflict
            };
        }
        else if (exceptionFeature?.Error is FileNotFoundException or DirectoryNotFoundException)
        {
            error = error with
            {
                Code = "NOT_FOUND",
                Message = exceptionFeature.Error.Message,
                StatusCode = StatusCodes.Status404NotFound
            };
        }
        else if (exceptionFeature?.Error is InvalidDataException dataEx)
        {
            var isTooLarge = dataEx.Message.Contains("maximum allowed size", StringComparison.OrdinalIgnoreCase);
            error = error with
            {
                Code = isTooLarge ? "PAYLOAD_TOO_LARGE" : "INVALID_DATA",
                Message = dataEx.Message,
                StatusCode = isTooLarge ? StatusCodes.Status413PayloadTooLarge : StatusCodes.Status400BadRequest
            };
        }
        else if (exceptionFeature?.Error is UnauthorizedAccessException unauthEx)
        {
            error = error with
            {
                Code = "UNAUTHORIZED",
                Message = unauthEx.Message,
                StatusCode = StatusCodes.Status401Unauthorized
            };
        }

        context.Response.StatusCode = error.StatusCode;
        await context.Response.WriteAsJsonAsync(error);
    });
});

app.Use(async (context, next) =>
{
    if (!context.Request.Headers.TryGetValue(AuthHeaders.CorrelationId, out var correlationId) ||
        string.IsNullOrWhiteSpace(correlationId))
    {
        correlationId = Guid.NewGuid().ToString("N");
    }

    context.TraceIdentifier = correlationId!;
    context.Response.Headers[AuthHeaders.CorrelationId] = correlationId.ToString();
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});

app.UseRateLimiter();

app.UseMiddleware<DeviceAuthMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

var v1 = app.MapGroup($"/{ApiVersions.RoutePrefix}");

v1.MapGet("/health", () => Results.Ok(new
{
    status = "Healthy",
    apiVersion = ApiVersions.V1,
    timestampUtc = DateTimeOffset.UtcNow
}))
.WithName("GetHealth");

v1.MapGet("/health/live", () => Results.Ok(new { status = "Live" }));

v1.MapGet("/health/ready", async (SqliteDbFactory dbFactory, CancellationToken ct) =>
{
    await using var conn = dbFactory.CreateConnection();
    await conn.OpenAsync(ct);
    await using var cmd = conn.CreateCommand();
    cmd.CommandText = "SELECT 1";
    await cmd.ExecuteScalarAsync(ct);
    return Results.Ok(new { status = "Ready", database = "SQLite" });
});

v1.MapPost("/devices/register", async (
    RegisterDeviceRequest request,
    IDeviceIdentityService identityService,
    CancellationToken ct) =>
{
    var response = await identityService.RegisterAsync(request, ct);
    return Results.Created($"/{ApiVersions.RoutePrefix}/devices/{response.DeviceId}/status", response);
});

var shortCodeMap = new System.Collections.Concurrent.ConcurrentDictionary<string, (Guid TargetDeviceId, string TargetDeviceName, string ChallengeToken, DateTimeOffset ExpiresAtUtc)>();

v1.MapPost("/devices/pair/challenge", async (
    CreatePairingChallengeRequest request,
    HttpContext httpContext,
    DevicePairingService pairingService,
    CancellationToken ct) =>
{
    var deviceId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
    var response = await pairingService.CreateChallengeAsync(deviceId, request.TtlSeconds, ct);
    var shortCode = System.Security.Cryptography.RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
    shortCodeMap[shortCode] = (deviceId, "Windows Workstation", response.ChallengeToken, response.ExpiresAtUtc);
    return Results.Ok(new
    {
        response.PairingSessionId,
        response.ChallengeToken,
        response.ExpiresAtUtc,
        ShortCode = shortCode
    });
});

static async Task<IResult?> AuthorizeFileRequestAsync(
    Guid targetDeviceId,
    Guid? sessionId,
    HttpContext httpContext,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    CancellationToken ct)
{
    var callerId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
    var caller = await deviceRepo.GetDeviceAsync(callerId, ct);
    if (caller is null || caller.Status != DeviceStatus.Paired)
    {
        return Results.Json(new ApiErrorResponse
        {
            Code = "DEVICE_UNAUTHORIZED",
            Message = "Calling device is not paired or has been revoked.",
            StatusCode = StatusCodes.Status403Forbidden,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status403Forbidden);
    }

    var target = await deviceRepo.GetDeviceAsync(targetDeviceId, ct);
    if (target is null || target.Status != DeviceStatus.Paired)
    {
        return Results.Json(new ApiErrorResponse
        {
            Code = "TARGET_DEVICE_UNAVAILABLE",
            Message = "Target Windows device is not paired or has been revoked.",
            StatusCode = StatusCodes.Status403Forbidden,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status403Forbidden);
    }

    if (sessionId.HasValue && sessionId.Value != Guid.Empty)
    {
        var authorized = await sessionAuth.IsDeviceAuthorizedForSessionAsync(callerId, sessionId.Value, ct);
        if (!authorized)
        {
            return Results.Json(new ApiErrorResponse
            {
                Code = "SESSION_UNAUTHORIZED",
                Message = "Session is invalid, expired, revoked, or does not belong to this device.",
                StatusCode = StatusCodes.Status403Forbidden,
                CorrelationId = httpContext.TraceIdentifier,
                RequestId = httpContext.TraceIdentifier
            }, statusCode: StatusCodes.Status403Forbidden);
        }

        var session = await sessionManager.GetSessionAsync(sessionId.Value, ct);
        if (session is null || session.TargetDeviceId != targetDeviceId)
        {
            return Results.Json(new ApiErrorResponse
            {
                Code = "SESSION_TARGET_MISMATCH",
                Message = "Session does not target the specified Windows device.",
                StatusCode = StatusCodes.Status403Forbidden,
                CorrelationId = httpContext.TraceIdentifier,
                RequestId = httpContext.TraceIdentifier
            }, statusCode: StatusCodes.Status403Forbidden);
        }
    }

    return null;
}

static bool IsRelayMode(IConfiguration config) =>
    string.Equals(config["FileManagement:Mode"], "Relay", StringComparison.OrdinalIgnoreCase);

static IResult MapRelayError(FileRelayResponseDto resp, HttpContext httpContext)
{
    var status = resp.ErrorCode switch
    {
        "ACCESS_DENIED" or "TRANSFER_UNAUTHORIZED" or "SESSION_UNAUTHORIZED" or "TARGET_MISMATCH" => StatusCodes.Status403Forbidden,
        "NOT_FOUND" or "TRANSFER_NOT_FOUND" => StatusCodes.Status404NotFound,
        "CONFLICT" => StatusCodes.Status409Conflict,
        "PAYLOAD_TOO_LARGE" => StatusCodes.Status413PayloadTooLarge,
        "AGENT_DISCONNECTED" => StatusCodes.Status503ServiceUnavailable,
        "INVALID_ARGUMENT" or "INVALID_DATA" or "HASH_MISMATCH" or "IS_DIRECTORY" or "OUT_OF_ORDER_CHUNK" => StatusCodes.Status400BadRequest,
        _ => StatusCodes.Status502BadGateway
    };

    return Results.Json(new ApiErrorResponse
    {
        Code = resp.ErrorCode ?? "RELAY_ERROR",
        Message = resp.ErrorMessage ?? "Windows Agent file operation failed.",
        StatusCode = status,
        CorrelationId = httpContext.TraceIdentifier,
        RequestId = httpContext.TraceIdentifier
    }, statusCode: status);
}

static async Task<FileRelayResponseDto?> TryDispatchRelayAsync(
    FileRelayOperationType op,
    Guid callerId,
    Guid targetId,
    Guid sessionId,
    string payloadJson,
    AgentFileRelayService relay,
    IHubContext<ControlPlaneHub> hubContext,
    CancellationToken ct)
{
    var req = new FileRelayRequestDto
    {
        CorrelationId = Guid.NewGuid().ToString("N"),
        OperationType = op,
        CallerDeviceId = callerId,
        TargetDeviceId = targetId,
        SessionId = sessionId,
        ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(30),
        PayloadJson = payloadJson
    };

    return await relay.SendRequestAsync(
        req,
        (connId, r) => hubContext.Clients.Client(connId).SendAsync("ReceiveFileRelayRequest", r, ct),
        AgentFileRelayService.DefaultRequestTimeout,
        ct);
}

v1.MapGet("/devices/{id:guid}/files/roots", async (
    Guid id,
    HttpContext httpContext,
    IConfiguration config,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    ISandboxedFileService fileService,
    AgentFileRelayService relay,
    IHubContext<ControlPlaneHub> hubContext,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, null, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }

    if (IsRelayMode(config))
    {
        if (!relay.IsAgentConnected(id))
        {
            return Results.Json(new ApiErrorResponse
            {
                Code = "AGENT_OFFLINE",
                Message = "Paired Windows Agent is not connected.",
                StatusCode = StatusCodes.Status503ServiceUnavailable,
                CorrelationId = httpContext.TraceIdentifier,
                RequestId = httpContext.TraceIdentifier
            }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var callerId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
        var resp = await TryDispatchRelayAsync(FileRelayOperationType.ListRoots, callerId, id, Guid.Empty, "{}", relay, hubContext, ct);
        if (resp is null || !resp.Success)
        {
            return MapRelayError(resp ?? new FileRelayResponseDto { CorrelationId = "", ResponderDeviceId = id, Success = false }, httpContext);
        }
        return Results.Content(resp.PayloadJson ?? "{}", "application/json");
    }

    return Results.Ok(new FileRootsResponse
    {
        Roots = fileService.GetRootAliases(),
        MaxUploadBytes = fileService.MaxUploadBytes,
        ChunkSizeBytes = fileService.ChunkSizeBytes
    });
});

v1.MapPost("/devices/{id:guid}/files/list", async (
    Guid id,
    FileLocationRequest request,
    HttpContext httpContext,
    IConfiguration config,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    ISandboxedFileService fileService,
    AgentFileRelayService relay,
    IHubContext<ControlPlaneHub> hubContext,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, request.SessionId, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }

    if (IsRelayMode(config))
    {
        if (!relay.IsAgentConnected(id))
        {
            return Results.Json(new ApiErrorResponse { Code = "AGENT_OFFLINE", Message = "Paired Windows Agent is not connected.", StatusCode = StatusCodes.Status503ServiceUnavailable, CorrelationId = httpContext.TraceIdentifier, RequestId = httpContext.TraceIdentifier }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        var callerId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
        var resp = await TryDispatchRelayAsync(FileRelayOperationType.ListDirectory, callerId, id, request.SessionId, System.Text.Json.JsonSerializer.Serialize(request), relay, hubContext, ct);
        return resp is { Success: true } ? Results.Content(resp.PayloadJson ?? "{}", "application/json") : MapRelayError(resp ?? new FileRelayResponseDto { CorrelationId = "", ResponderDeviceId = id, Success = false }, httpContext);
    }

    var listing = await fileService.ListDirectoryAsync(request, ct);
    return Results.Ok(listing);
});

v1.MapPost("/devices/{id:guid}/files/metadata", async (
    Guid id,
    FileLocationRequest request,
    HttpContext httpContext,
    IConfiguration config,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    ISandboxedFileService fileService,
    AgentFileRelayService relay,
    IHubContext<ControlPlaneHub> hubContext,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, request.SessionId, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }

    if (IsRelayMode(config))
    {
        if (!relay.IsAgentConnected(id))
        {
            return Results.Json(new ApiErrorResponse { Code = "AGENT_OFFLINE", Message = "Paired Windows Agent is not connected.", StatusCode = StatusCodes.Status503ServiceUnavailable, CorrelationId = httpContext.TraceIdentifier, RequestId = httpContext.TraceIdentifier }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        var callerId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
        var resp = await TryDispatchRelayAsync(FileRelayOperationType.GetMetadata, callerId, id, request.SessionId, System.Text.Json.JsonSerializer.Serialize(request), relay, hubContext, ct);
        return resp is { Success: true } ? Results.Content(resp.PayloadJson ?? "{}", "application/json") : MapRelayError(resp ?? new FileRelayResponseDto { CorrelationId = "", ResponderDeviceId = id, Success = false }, httpContext);
    }

    var meta = await fileService.GetMetadataAsync(request, ct);
    return Results.Ok(meta);
});

v1.MapPost("/devices/{id:guid}/files/mkdir", async (
    Guid id,
    CreateDirectoryRequest request,
    HttpContext httpContext,
    IConfiguration config,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    ISandboxedFileService fileService,
    AgentFileRelayService relay,
    IHubContext<ControlPlaneHub> hubContext,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, request.Target.SessionId, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }

    if (IsRelayMode(config))
    {
        if (!relay.IsAgentConnected(id))
        {
            return Results.Json(new ApiErrorResponse { Code = "AGENT_OFFLINE", Message = "Paired Windows Agent is not connected.", StatusCode = StatusCodes.Status503ServiceUnavailable, CorrelationId = httpContext.TraceIdentifier, RequestId = httpContext.TraceIdentifier }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        var callerId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
        var resp = await TryDispatchRelayAsync(FileRelayOperationType.CreateDirectory, callerId, id, request.Target.SessionId, System.Text.Json.JsonSerializer.Serialize(request), relay, hubContext, ct);
        return resp is { Success: true } ? Results.Content(resp.PayloadJson ?? "{}", "application/json", statusCode: StatusCodes.Status201Created) : MapRelayError(resp ?? new FileRelayResponseDto { CorrelationId = "", ResponderDeviceId = id, Success = false }, httpContext);
    }

    var created = await fileService.CreateDirectoryAsync(request.Target, ct);
    return Results.Created($"/{ApiVersions.RoutePrefix}/devices/{id}/files/metadata", created);
});

v1.MapPost("/devices/{id:guid}/files/rename", async (
    Guid id,
    RenameFileRequest request,
    HttpContext httpContext,
    IConfiguration config,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    ISandboxedFileService fileService,
    AgentFileRelayService relay,
    IHubContext<ControlPlaneHub> hubContext,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, request.Source.SessionId, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }

    if (IsRelayMode(config))
    {
        if (!relay.IsAgentConnected(id))
        {
            return Results.Json(new ApiErrorResponse { Code = "AGENT_OFFLINE", Message = "Paired Windows Agent is not connected.", StatusCode = StatusCodes.Status503ServiceUnavailable, CorrelationId = httpContext.TraceIdentifier, RequestId = httpContext.TraceIdentifier }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        var callerId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
        var resp = await TryDispatchRelayAsync(FileRelayOperationType.Rename, callerId, id, request.Source.SessionId, System.Text.Json.JsonSerializer.Serialize(request), relay, hubContext, ct);
        return resp is { Success: true } ? Results.Content(resp.PayloadJson ?? "{}", "application/json") : MapRelayError(resp ?? new FileRelayResponseDto { CorrelationId = "", ResponderDeviceId = id, Success = false }, httpContext);
    }

    var updated = await fileService.RenameAsync(request, ct);
    return Results.Ok(updated);
});

v1.MapPost("/devices/{id:guid}/files/delete", async (
    Guid id,
    DeleteFileRequest request,
    HttpContext httpContext,
    IConfiguration config,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    ISandboxedFileService fileService,
    AgentFileRelayService relay,
    IHubContext<ControlPlaneHub> hubContext,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, request.Target.SessionId, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }

    if (IsRelayMode(config))
    {
        if (!relay.IsAgentConnected(id))
        {
            return Results.Json(new ApiErrorResponse { Code = "AGENT_OFFLINE", Message = "Paired Windows Agent is not connected.", StatusCode = StatusCodes.Status503ServiceUnavailable, CorrelationId = httpContext.TraceIdentifier, RequestId = httpContext.TraceIdentifier }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        var callerId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
        var resp = await TryDispatchRelayAsync(FileRelayOperationType.Delete, callerId, id, request.Target.SessionId, System.Text.Json.JsonSerializer.Serialize(request), relay, hubContext, ct);
        return resp is { Success: true } ? Results.NoContent() : MapRelayError(resp ?? new FileRelayResponseDto { CorrelationId = "", ResponderDeviceId = id, Success = false }, httpContext);
    }

    await fileService.DeleteAsync(request, ct);
    return Results.NoContent();
});

v1.MapPost("/devices/{id:guid}/files/upload", async (
    Guid id,
    string rootAlias,
    string relativePath,
    bool? overwrite,
    string? sha256,
    Guid? sessionId,
    HttpContext httpContext,
    IConfiguration config,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    ISandboxedFileService fileService,
    AgentFileRelayService relay,
    IHubContext<ControlPlaneHub> hubContext,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, sessionId, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }

    var target = new FileLocationRequest
    {
        SessionId = sessionId ?? Guid.Empty,
        RootAlias = rootAlias,
        RelativePath = relativePath
    };

    if (IsRelayMode(config))
    {
        if (!relay.IsAgentConnected(id))
        {
            return Results.Json(new ApiErrorResponse { Code = "AGENT_OFFLINE", Message = "Paired Windows Agent is not connected.", StatusCode = StatusCodes.Status503ServiceUnavailable, CorrelationId = httpContext.TraceIdentifier, RequestId = httpContext.TraceIdentifier }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        var callerId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
        var transferId = Guid.NewGuid();
        var beginPayload = new FileRelayUploadBeginDto
        {
            TransferId = transferId,
            Target = target,
            Overwrite = overwrite ?? false,
            ExpectedSizeBytes = httpContext.Request.ContentLength ?? 0L,
            ExpectedSha256Hex = sha256
        };
        var beginResp = await TryDispatchRelayAsync(FileRelayOperationType.UploadBegin, callerId, id, target.SessionId, System.Text.Json.JsonSerializer.Serialize(beginPayload), relay, hubContext, ct);
        if (beginResp is null || !beginResp.Success)
        {
            return MapRelayError(beginResp ?? new FileRelayResponseDto { CorrelationId = "", ResponderDeviceId = id, Success = false }, httpContext);
        }

        try
        {
            var chunkBuf = new byte[AgentFileRelayService.MaxRawChunkBytes];
            int chunkIdx = 0;
            int read;
            while ((read = await httpContext.Request.Body.ReadAsync(chunkBuf.AsMemory(0, chunkBuf.Length), ct)) > 0)
            {
                var chunkDto = new FileRelayChunkDto
                {
                    TransferId = transferId,
                    CorrelationId = Guid.NewGuid().ToString("N"),
                    CallerDeviceId = callerId,
                    TargetDeviceId = id,
                    SessionId = target.SessionId,
                    ChunkIndex = chunkIdx++,
                    DataBase64 = Convert.ToBase64String(chunkBuf, 0, read),
                    IsLastChunk = false
                };
                var chunkResp = await TryDispatchRelayAsync(FileRelayOperationType.UploadChunk, callerId, id, target.SessionId, System.Text.Json.JsonSerializer.Serialize(chunkDto), relay, hubContext, ct);
                if (chunkResp is null || !chunkResp.Success)
                {
                    _ = TryDispatchRelayAsync(FileRelayOperationType.CancelTransfer, callerId, id, target.SessionId, System.Text.Json.JsonSerializer.Serialize(new FileRelayCancelDto { TransferId = transferId }), relay, hubContext, CancellationToken.None);
                    return MapRelayError(chunkResp ?? new FileRelayResponseDto { CorrelationId = "", ResponderDeviceId = id, Success = false }, httpContext);
                }
            }

            var commitDto = new FileRelayUploadCommitDto { TransferId = transferId, ExpectedSha256Hex = sha256 };
            var commitResp = await TryDispatchRelayAsync(FileRelayOperationType.UploadCommit, callerId, id, target.SessionId, System.Text.Json.JsonSerializer.Serialize(commitDto), relay, hubContext, ct);
            return commitResp is { Success: true } ? Results.Content(commitResp.PayloadJson ?? "{}", "application/json") : MapRelayError(commitResp ?? new FileRelayResponseDto { CorrelationId = "", ResponderDeviceId = id, Success = false }, httpContext);
        }
        catch
        {
            if (relay.IsAgentConnected(id))
            {
                try { await TryDispatchRelayAsync(FileRelayOperationType.CancelTransfer, callerId, id, target.SessionId, System.Text.Json.JsonSerializer.Serialize(new FileRelayCancelDto { TransferId = transferId }), relay, hubContext, CancellationToken.None); } catch { }
            }
            throw;
        }
    }

    var result = await fileService.UploadStreamAsync(
        target,
        httpContext.Request.Body,
        overwrite ?? false,
        sha256,
        ct);

    return Results.Ok(result);
});

v1.MapPost("/devices/{id:guid}/files/download", async (
    Guid id,
    FileLocationRequest request,
    HttpContext httpContext,
    IConfiguration config,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    ISandboxedFileService fileService,
    AgentFileRelayService relay,
    IHubContext<ControlPlaneHub> hubContext,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, request.SessionId, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }

    if (IsRelayMode(config))
    {
        if (!relay.IsAgentConnected(id))
        {
            return Results.Json(new ApiErrorResponse { Code = "AGENT_OFFLINE", Message = "Paired Windows Agent is not connected.", StatusCode = StatusCodes.Status503ServiceUnavailable, CorrelationId = httpContext.TraceIdentifier, RequestId = httpContext.TraceIdentifier }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        var callerId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
        var transferId = Guid.NewGuid();
        var reader = relay.OpenDownloadStream(transferId, callerId, id, request.SessionId);
        var dlBegin = new FileRelayDownloadBeginDto { TransferId = transferId, Target = request, ChunkSizeBytes = AgentFileRelayService.MaxRawChunkBytes };

        var agentTask = TryDispatchRelayAsync(FileRelayOperationType.DownloadBegin, callerId, id, request.SessionId, System.Text.Json.JsonSerializer.Serialize(dlBegin), relay, hubContext, ct);
        httpContext.Response.ContentType = "application/octet-stream";

        try
        {
            await foreach (var chunk in reader.ReadAllAsync(ct))
            {
                if (!string.IsNullOrEmpty(chunk.DataBase64))
                {
                    var bytes = Convert.FromBase64String(chunk.DataBase64);
                    await httpContext.Response.Body.WriteAsync(bytes, ct);
                }
                if (chunk.IsLastChunk)
                {
                    break;
                }
            }
            var finalResp = await agentTask;
            if (finalResp is { Success: false } && !httpContext.Response.HasStarted)
            {
                return MapRelayError(finalResp, httpContext);
            }
            return Results.Empty;
        }
        finally
        {
            relay.CloseDownloadStream(transferId);
        }
    }

    var metaBefore = await fileService.GetMetadataAsync(request, ct);
    if (metaBefore.IsDirectory)
    {
        return Results.BadRequest(new ApiErrorResponse
        {
            Code = "IS_DIRECTORY",
            Message = "Cannot download a directory.",
            StatusCode = StatusCodes.Status400BadRequest,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        });
    }

    await using var stream = await fileService.OpenReadAsync(request, ct);
    httpContext.Response.Headers["X-DroidDesk-LastModifiedUtc"] = metaBefore.LastModifiedUtc.ToString("O");
    httpContext.Response.Headers["X-DroidDesk-SizeBytes"] = metaBefore.SizeBytes.ToString();
    httpContext.Response.ContentType = "application/octet-stream";
    httpContext.Response.ContentLength = metaBefore.SizeBytes;
    httpContext.Response.Headers.ContentDisposition = $"attachment; filename=\"{Uri.EscapeDataString(metaBefore.Name)}\"";

    var buffer = new byte[fileService.ChunkSizeBytes];
    int bytesRead;
    while ((bytesRead = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
    {
        await httpContext.Response.Body.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
    }

    return Results.Empty;
});

v1.MapGet("/devices/{id:guid}/commands/profiles", async (
    Guid id,
    HttpContext httpContext,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, null, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }
    return Results.Ok(AllowlistedCommandExecutor.GetSupportedProfiles());
});

v1.MapPost("/devices/{id:guid}/commands/execute", async (
    Guid id,
    ExecuteCommandApiRequest request,
    HttpContext httpContext,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    AgentCommandRelayService commandRelay,
    IHubContext<ControlPlaneHub> hubContext,
    IAuditLogger audit,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, request.SessionId, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }

    var callerId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
    var trimmedKey = request.CommandKey?.Trim() ?? string.Empty;
    if (!AllowlistedCommandExecutor.GetSupportedProfiles().Any(p => string.Equals(p.Key, trimmedKey, StringComparison.OrdinalIgnoreCase)))
    {
        await audit.LogEventAsync("command.rejected", callerId, httpContext.TraceIdentifier,
            $"Rejected non-allowlisted command '{trimmedKey}' for device {id}", ct);
        return Results.Json(new ApiErrorResponse
        {
            Code = "COMMAND_REJECTED",
            Message = "Command profile is not in the allowlist.",
            StatusCode = StatusCodes.Status400BadRequest,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status400BadRequest);
    }

    if (!commandRelay.IsAgentConnected(id))
    {
        await audit.LogEventAsync("command.agent_offline", callerId, httpContext.TraceIdentifier,
            $"Rejected command '{trimmedKey}' for offline device {id}", ct);
        return Results.Json(new ApiErrorResponse
        {
            Code = "AGENT_OFFLINE",
            Message = "Paired Windows Agent is not connected. Commands never fall back to the API host.",
            StatusCode = StatusCodes.Status503ServiceUnavailable,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    var commandId = Guid.NewGuid();
    var corrId = httpContext.TraceIdentifier;
    await audit.LogEventAsync("command.requested", callerId, corrId,
        $"Accepted async command '{trimmedKey}' (cmd={commandId}) for device {id}", ct);

    var relayReq = new CommandRelayRequestDto
    {
        CorrelationId = corrId,
        CommandId = commandId,
        CallerDeviceId = callerId,
        TargetDeviceId = id,
        SessionId = request.SessionId ?? Guid.Empty,
        CommandKey = trimmedKey,
        Parameters = request.Parameters,
        ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(30)
    };

    var resp = await commandRelay.StartCommandAsync(
        relayReq,
        (connId, r) => hubContext.Clients.Client(connId).SendAsync("ReceiveCommandRelayRequest", r, CancellationToken.None),
        AgentCommandRelayService.DefaultCommandTimeout);

    if (!resp.Success)
    {
        var status = resp.ErrorCode switch
        {
            "AGENT_OFFLINE" or "AGENT_DISCONNECTED" => StatusCodes.Status503ServiceUnavailable,
            "SESSION_UNAUTHORIZED" or "TARGET_MISMATCH" or "COMMAND_UNAUTHORIZED" => StatusCodes.Status403Forbidden,
            "COMMAND_REJECTED" => StatusCodes.Status400BadRequest,
            "DUPLICATE_COMMAND_ID" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status502BadGateway
        };
        return Results.Json(new ApiErrorResponse
        {
            Code = resp.ErrorCode ?? "COMMAND_FAILED",
            Message = resp.ErrorMessage ?? "Command execution could not be started on Windows Agent.",
            StatusCode = status,
            CorrelationId = corrId,
            RequestId = corrId
        }, statusCode: status);
    }

    httpContext.Response.Headers["X-Correlation-Id"] = corrId;
    return Results.Accepted($"/api/v1/devices/{id}/commands/{commandId}", resp.Result);
});

v1.MapGet("/devices/{id:guid}/commands/{commandId:guid}", async (
    Guid id,
    Guid commandId,
    HttpContext httpContext,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    AgentCommandRelayService commandRelay,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, null, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }

    var callerId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
    var lookup = commandRelay.GetCommandStatus(callerId, id, commandId);
    if (!lookup.Found)
    {
        return Results.Json(new ApiErrorResponse
        {
            Code = "NOT_FOUND",
            Message = "Command not found.",
            StatusCode = StatusCodes.Status404NotFound,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status404NotFound);
    }

    if (!lookup.Authorized)
    {
        return Results.Json(new ApiErrorResponse
        {
            Code = "COMMAND_UNAUTHORIZED",
            Message = "Caller is not authorized to view this command.",
            StatusCode = StatusCodes.Status403Forbidden,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status403Forbidden);
    }

    return Results.Ok(lookup.Status);
});

v1.MapPost("/devices/{id:guid}/commands/{commandId:guid}/cancel", async (
    Guid id,
    Guid commandId,
    HttpContext httpContext,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    AgentCommandRelayService commandRelay,
    IHubContext<ControlPlaneHub> hubContext,
    IAuditLogger audit,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, null, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }

    var callerId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
    var check = commandRelay.CheckCancelEligibility(callerId, id, commandId);
    if (!check.Found)
    {
        return Results.Json(new ApiErrorResponse
        {
            Code = "NOT_FOUND",
            Message = "Command not found.",
            StatusCode = StatusCodes.Status404NotFound,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status404NotFound);
    }

    if (!check.Authorized)
    {
        await audit.LogEventAsync("command.cancel_unauthorized", callerId, httpContext.TraceIdentifier,
            $"Blocked unauthorized cancel for cmd={commandId} on device {id}", ct);
        return Results.Json(new ApiErrorResponse
        {
            Code = "COMMAND_UNAUTHORIZED",
            Message = "Caller is not authorized to cancel this command.",
            StatusCode = StatusCodes.Status403Forbidden,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status403Forbidden);
    }

    if (check.AlreadyCompleted)
    {
        return Results.Json(new ApiErrorResponse
        {
            Code = check.AlreadyCancelled ? "ALREADY_CANCELLED" : "ALREADY_COMPLETED",
            Message = check.AlreadyCancelled ? "Command is already cancelled." : "Command has already completed.",
            StatusCode = StatusCodes.Status409Conflict,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status409Conflict);
    }

    if (!commandRelay.IsAgentConnected(id))
    {
        commandRelay.ClearCancelFlagIfFailed(commandId);
        return Results.Json(new ApiErrorResponse
        {
            Code = "AGENT_OFFLINE",
            Message = "Paired Windows Agent is not connected.",
            StatusCode = StatusCodes.Status503ServiceUnavailable,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    var corrId = Guid.NewGuid().ToString("N");
    await audit.LogEventAsync("command.cancel_requested", callerId, corrId,
        $"Dispatching cancel for cmd={commandId} to device {id}", ct);

    var relayReq = new CommandRelayRequestDto
    {
        CorrelationId = corrId,
        CommandId = commandId,
        CallerDeviceId = callerId,
        TargetDeviceId = id,
        SessionId = check.SessionId,
        CommandKey = check.CommandKey ?? "cancel",
        ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(15),
        IsCancel = true
    };

    var resp = await commandRelay.SendCommandAsync(
        relayReq,
        (connId, r) => hubContext.Clients.Client(connId).SendAsync("ReceiveCommandRelayRequest", r, ct),
        TimeSpan.FromSeconds(10),
        ct);

    if (!resp.Success)
    {
        commandRelay.ClearCancelFlagIfFailed(commandId);
        var status = resp.ErrorCode switch
        {
            "AGENT_OFFLINE" or "AGENT_DISCONNECTED" => StatusCodes.Status503ServiceUnavailable,
            "COMMAND_UNAUTHORIZED" or "TARGET_MISMATCH" => StatusCodes.Status403Forbidden,
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status400BadRequest
        };
        return Results.Json(new ApiErrorResponse
        {
            Code = resp.ErrorCode ?? "CANCEL_FAILED",
            Message = resp.ErrorMessage ?? "Could not cancel command.",
            StatusCode = status,
            CorrelationId = corrId,
            RequestId = corrId
        }, statusCode: status);
    }

    commandRelay.MarkCancelled(commandId, resp.Result);
    return Results.Ok(resp.Result);
});

v1.MapPost("/devices/{id:guid}/power", async (
    Guid id,
    PowerExecutionRequestDto request,
    HttpContext httpContext,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    AgentPowerRelayService powerRelay,
    IHubContext<ControlPlaneHub> hubContext,
    IAuditLogger audit,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, null, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }

    var callerId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
    var action = (request.Action ?? string.Empty).Trim().ToLowerInvariant();
    var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "lock", "sleep", "restart", "shutdown", "cancel_shutdown" };
    if (!allowed.Contains(action))
    {
        await audit.LogEventAsync("power.rejected", callerId, httpContext.TraceIdentifier,
            $"Rejected invalid power action '{action}' for device {id}", ct);
        return Results.Json(new ApiErrorResponse
        {
            Code = "INVALID_POWER_ACTION",
            Message = "Unsupported power action.",
            StatusCode = StatusCodes.Status400BadRequest,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status400BadRequest);
    }

    if (action is "sleep" or "restart" or "shutdown" && !request.Confirmed)
    {
        return Results.Json(new ApiErrorResponse
        {
            Code = "CONFIRMATION_REQUIRED",
            Message = $"Explicit confirmation is required for '{action}'.",
            StatusCode = StatusCodes.Status400BadRequest,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status400BadRequest);
    }

    if (action is "restart" or "shutdown" && (request.DelaySeconds < 5 || request.DelaySeconds > 3600))
    {
        return Results.Json(new ApiErrorResponse
        {
            Code = "INVALID_DELAY",
            Message = "Countdown delay must be between 5 and 3600 seconds.",
            StatusCode = StatusCodes.Status400BadRequest,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status400BadRequest);
    }

    if (!powerRelay.IsAgentConnected(id))
    {
        await audit.LogEventAsync("power.agent_offline", callerId, httpContext.TraceIdentifier,
            $"Rejected power action '{action}' for offline device {id}", ct);
        return Results.Json(new ApiErrorResponse
        {
            Code = "AGENT_OFFLINE",
            Message = "Paired Windows Agent is not connected. Power actions never execute on the API host.",
            StatusCode = StatusCodes.Status503ServiceUnavailable,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    var corrId = httpContext.TraceIdentifier;
    var opId = Guid.NewGuid();
    await audit.LogEventAsync("power.requested", callerId, corrId,
        $"Dispatching power action '{action}' (op={opId}, delay={request.DelaySeconds}s) to device {id}", ct);

    var relayReq = new PowerRelayRequestDto
    {
        CorrelationId = corrId,
        OperationId = opId,
        CallerDeviceId = callerId,
        TargetDeviceId = id,
        Action = action,
        DelaySeconds = request.DelaySeconds,
        Confirmed = request.Confirmed,
        TargetOperationId = request.TargetOperationId,
        ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(15)
    };

    var resp = await powerRelay.SendPowerAsync(
        relayReq,
        (connId, r) => hubContext.Clients.Client(connId).SendAsync("ReceivePowerRelayRequest", r, ct),
        AgentPowerRelayService.DefaultTimeout,
        ct);

    if (!resp.Success || resp.Result is null)
    {
        var code = resp.ErrorCode ?? "POWER_FAILED";
        var status = code switch
        {
            "AGENT_OFFLINE" or "AGENT_DISCONNECTED" => StatusCodes.Status503ServiceUnavailable,
            "TARGET_MISMATCH" or "POWER_UNAUTHORIZED" => StatusCodes.Status403Forbidden,
            "NO_PENDING_POWER_OP" => StatusCodes.Status404NotFound,
            "ALREADY_SCHEDULED" or "OPERATION_MISMATCH" or "OPERATION_EXPIRED" => StatusCodes.Status409Conflict,
            "INVALID_POWER_ACTION" or "INVALID_DELAY" or "CONFIRMATION_REQUIRED" => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status502BadGateway
        };
        return Results.Json(new ApiErrorResponse
        {
            Code = code,
            Message = resp.ErrorMessage ?? "Power action failed on Windows Agent.",
            StatusCode = status,
            CorrelationId = corrId,
            RequestId = corrId
        }, statusCode: status);
    }

    httpContext.Response.Headers["X-Correlation-Id"] = corrId;
    return Results.Ok(resp.Result);
});

v1.MapPost("/devices/pair/resolve", (ResolvePairingCodeRequest request) =>
{
    var normalized = new string((request.Code ?? string.Empty).Where(char.IsDigit).ToArray());
    if (normalized.Length != 6)
        return Results.BadRequest(new { error = "Pairing code must be 6 digits." });
    if (!shortCodeMap.TryGetValue(normalized, out var entry) || entry.ExpiresAtUtc <= DateTimeOffset.UtcNow)
    {
        shortCodeMap.TryRemove(normalized, out _);
        return Results.NotFound(new { error = "Invalid or expired pairing code." });
    }
    return Results.Ok(new
    {
        targetDeviceId = entry.TargetDeviceId,
        targetDeviceName = entry.TargetDeviceName,
        challengeToken = entry.ChallengeToken,
        expiresAtUtc = entry.ExpiresAtUtc.ToString("O")
    });
});

v1.MapPost("/devices/pair", async (
    InitiatePairingRequest request,
    HttpContext httpContext,
    DevicePairingService pairingService,
    CancellationToken ct) =>
{
    var initiatorId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
    var response = await pairingService.InitiatePairingAsync(initiatorId, request, ct);
    return Results.Ok(response);
});

v1.MapGet("/devices/pair/pending", async (
    HttpContext httpContext,
    SqliteDbFactory dbFactory,
    CancellationToken ct) =>
{
    var deviceId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
    await using var conn = dbFactory.CreateConnection();
    await conn.OpenAsync(ct);
    await using var cmd = conn.CreateCommand();
    cmd.CommandText = "SELECT PairingSessionId, InitiatorDeviceId, ExpiresAtUtc FROM PairingSessions WHERE TargetDeviceId = @id AND Status = 'AwaitingApproval' ORDER BY CreatedAtUtc DESC LIMIT 1";
    cmd.Parameters.AddWithValue("@id", deviceId.ToString("D"));
    await using var reader = await cmd.ExecuteReaderAsync(ct);
    if (!await reader.ReadAsync(ct))
    {
        return Results.NoContent();
    }
    return Results.Ok(new
    {
        PairingSessionId = Guid.Parse(reader.GetString(0)),
        InitiatingDeviceId = reader.IsDBNull(1) ? (Guid?)null : Guid.Parse(reader.GetString(1)),
        ExpiresAtUtc = DateTimeOffset.Parse(reader.GetString(2))
    });
});

v1.MapPost("/devices/pair/approve", async (
    ApprovePairingRequest request,
    HttpContext httpContext,
    DevicePairingService pairingService,
    CancellationToken ct) =>
{
    var targetId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
    var response = await pairingService.ApprovePairingAsync(targetId, request, ct);
    return Results.Ok(response);
});

v1.MapPost("/devices/heartbeat", async (
    DeviceHeartbeatRequest request,
    HttpContext httpContext,
    IDeviceHeartbeatService heartbeatService,
    CancellationToken ct) =>
{
    var deviceId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
    var response = await heartbeatService.RecordHeartbeatAsync(deviceId, request, ct);
    return Results.Ok(response);
});

v1.MapGet("/devices", async (
    IDeviceIdentityService identityService,
    CancellationToken ct) =>
{
    var devices = await identityService.ListDevicesAsync(ct);
    return Results.Ok(devices);
});

v1.MapGet("/devices/{deviceId:guid}/status", async (
    Guid deviceId,
    IDeviceHeartbeatService heartbeatService,
    AgentTelemetryRelayService telemetryRelay,
    CancellationToken ct) =>
{
    var status = await heartbeatService.GetDeviceStatusAsync(deviceId, ct);
    if (status is null)
    {
        return Results.NotFound();
    }

    // Reflect live SignalR Agent connection state alongside persisted heartbeat data.
    var liveOnline = status.IsOnline || telemetryRelay.IsAgentConnected(deviceId);
    return Results.Ok(status with { IsOnline = liveOnline });
});

v1.MapGet("/devices/{id:guid}/telemetry", async (
    Guid id,
    string? sort,
    int? maxProcesses,
    HttpContext httpContext,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    AgentTelemetryRelayService telemetryRelay,
    TelemetryHistoryRepository historyRepo,
    IHubContext<ControlPlaneHub> hubContext,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, null, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }

    var callerId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
    if (!telemetryRelay.IsAgentConnected(id))
    {
        return Results.Json(new ApiErrorResponse
        {
            Code = "AGENT_OFFLINE",
            Message = "Paired Windows Agent is not connected. Telemetry never falls back to the API host.",
            StatusCode = StatusCodes.Status503ServiceUnavailable,
            CorrelationId = httpContext.TraceIdentifier,
            RequestId = httpContext.TraceIdentifier
        }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    var corrId = httpContext.TraceIdentifier;
    var relayReq = new TelemetryRelayRequestDto
    {
        CorrelationId = corrId,
        CallerDeviceId = callerId,
        TargetDeviceId = id,
        ProcessSort = string.Equals(sort, "cpu", StringComparison.OrdinalIgnoreCase) ? "cpu" : "memory",
        MaxProcesses = Math.Clamp(maxProcesses ?? 20, 1, 50),
        ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10)
    };

    var resp = await telemetryRelay.RequestTelemetryAsync(
        relayReq,
        (connId, r) => hubContext.Clients.Client(connId).SendAsync("ReceiveTelemetryRelayRequest", r, ct),
        AgentTelemetryRelayService.DefaultTimeout,
        ct);

    if (!resp.Success || resp.Snapshot is null)
    {
        var code = resp.ErrorCode ?? "TELEMETRY_FAILED";
        var status = code is "AGENT_OFFLINE" or "AGENT_DISCONNECTED"
            ? StatusCodes.Status503ServiceUnavailable
            : code == "TARGET_MISMATCH"
                ? StatusCodes.Status403Forbidden
                : StatusCodes.Status502BadGateway;
        return Results.Json(new ApiErrorResponse
        {
            Code = code,
            Message = resp.ErrorMessage ?? "Failed to collect telemetry from Windows Agent.",
            StatusCode = status,
            CorrelationId = corrId,
            RequestId = corrId
        }, statusCode: status);
    }

    try
    {
        await historyRepo.RecordSnapshotAsync(resp.Snapshot, ct);
    }
    catch
    {
        // Do not fail live telemetry response if history persistence hits a transient lock.
    }

    httpContext.Response.Headers["X-Correlation-Id"] = corrId;
    return Results.Ok(resp.Snapshot);
});

v1.MapGet("/devices/{id:guid}/telemetry/history", async (
    Guid id,
    string? range,
    HttpContext httpContext,
    IDeviceRepository deviceRepo,
    ISessionAuthorizationService sessionAuth,
    ISessionManager sessionManager,
    TelemetryHistoryRepository historyRepo,
    CancellationToken ct) =>
{
    var authError = await AuthorizeFileRequestAsync(id, null, httpContext, deviceRepo, sessionAuth, sessionManager, ct);
    if (authError is not null)
    {
        return authError;
    }

    var history = await historyRepo.GetHistoryAsync(id, range ?? "15m", ct);
    return Results.Ok(history);
});

v1.MapDelete("/devices/{deviceId:guid}", async (
    Guid deviceId,
    IDeviceIdentityService identityService,
    CancellationToken ct) =>
{
    var revoked = await identityService.RevokeDeviceAsync(deviceId, new RevokeDeviceRequest
    {
        Reason = "Revoked via API"
    }, ct);
    return revoked ? Results.NoContent() : Results.NotFound();
});

v1.MapPost("/sessions", async (
    CreateSessionRequest request,
    HttpContext httpContext,
    ISessionManager sessionManager,
    Microsoft.AspNetCore.SignalR.IHubContext<DroidDesk.Server.Signaling.ControlPlaneHub> hubContext,
    CancellationToken ct) =>
{
    var clientId = (Guid)httpContext.Items[DeviceAuthMiddleware.AuthenticatedDeviceIdKey]!;
    var response = await sessionManager.CreateSessionAsync(clientId, request, ct);
    await hubContext.Clients.Group($"device:{request.TargetWindowsDeviceId:D}").SendAsync("SessionRequested", response.SessionId, request.TargetWindowsDeviceId, ct);
    return Results.Created($"/{ApiVersions.RoutePrefix}/sessions/{response.SessionId}", response);
});

v1.MapGet("/sessions/{sessionId:guid}", async (
    Guid sessionId,
    ISessionManager sessionManager,
    CancellationToken ct) =>
{
    var status = await sessionManager.GetSessionAsync(sessionId, ct);
    return status is null ? Results.NotFound() : Results.Ok(status);
});

v1.MapDelete("/sessions/{sessionId:guid}", async (
    Guid sessionId,
    ISessionManager sessionManager,
    CancellationToken ct) =>
{
    var terminated = await sessionManager.TerminateSessionAsync(sessionId, ct);
    return terminated ? Results.NoContent() : Results.NotFound();
});

v1.MapGet("/sessions/{sessionId:guid}/ice-servers", (IConfiguration config) =>
{
    var stunUrl = config["WebRtc:StunUrl"] ?? "stun:stun.l.google.com:19302";
    var servers = new List<IceServerConfigDto>
    {
        new() { Urls = stunUrl }
    };
    var turnUrl = config["WebRtc:TurnUrl"];
    if (!string.IsNullOrWhiteSpace(turnUrl))
    {
        servers.Add(new IceServerConfigDto
        {
            Urls = turnUrl,
            Username = config["WebRtc:TurnUsername"],
            Credential = config["WebRtc:TurnCredential"]
        });
    }
    return Results.Ok(servers);
});

app.MapHub<ControlPlaneHub>($"/{ApiVersions.RoutePrefix}/hubs/control-plane");

app.Run();

/// <summary>
/// Partial Program class exposed for integration testing with WebApplicationFactory.
/// </summary>
public partial class Program;

public sealed record ResolvePairingCodeRequest(string Code);

public sealed record ListFilesRequest(string? Path);
public sealed record ExecuteCommandRequest(string Command);
public sealed record PowerActionRequest(string Action);
