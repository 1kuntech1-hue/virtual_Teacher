using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;
using VirtualTeacher.Api.Data;
using VirtualTeacher.Api.Lms;

namespace VirtualTeacher.Api.Tenancy;

public static class LmsBatchEndpoints
{
    public static async Task<IResult> ListBatches(
        ApplicationDbContext db,
        CancellationToken ct)
    {
        var batches = await db.Batches.AsNoTracking()
            .OrderBy(x => x.Name)
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.Description,
                x.StartsOn,
                x.EndsOn,
                x.Status,
                x.CreatedAtUtc,
                x.UpdatedAtUtc
            })
            .ToListAsync(ct);

        return Results.Ok(batches);
    }

    public static async Task<IResult> GetBatch(
        Guid batchId,
        ApplicationDbContext db,
        CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking()
            .Where(x => x.Id == batchId)
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.Description,
                x.StartsOn,
                x.EndsOn,
                x.Status,
                x.CreatedAtUtc,
                x.UpdatedAtUtc
            })
            .SingleOrDefaultAsync(ct);

        return batch is null
            ? Results.NotFound(new { error = "Batch was not found in this institution." })
            : Results.Ok(batch);
    }

    public static async Task<IResult> CreateBatch(
        CreateLmsBatchRequest request,
        ApplicationDbContext db,
        CancellationToken ct)
    {
        var validation = Validate(request.Name, request.Description, request.StartsOn, request.EndsOn);
        if (validation is not null)
            return validation;

        var now = DateTimeOffset.UtcNow;
        var batch = new Batch
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Description = request.Description?.Trim() ?? "",
            StartsOn = request.StartsOn,
            EndsOn = request.EndsOn,
            Status = LmsStatuses.Planned,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        db.Batches.Add(batch);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsDuplicateKey(ex))
        {
            return Results.Conflict(new { error = "A batch with this name already exists in this institution." });
        }

        return Results.Created($"/api/v1/tenant/batches/{batch.Id}", ToResponse(batch));
    }

    public static async Task<IResult> UpdateBatch(
        Guid batchId,
        UpdateLmsBatchRequest request,
        ApplicationDbContext db,
        CancellationToken ct)
    {
        var validation = Validate(request.Name, request.Description, request.StartsOn, request.EndsOn);
        if (validation is not null)
            return validation;

        var batch = await db.Batches.SingleOrDefaultAsync(x => x.Id == batchId, ct);
        if (batch is null)
            return Results.NotFound(new { error = "Batch was not found in this institution." });

        batch.Name = request.Name.Trim();
        batch.Description = request.Description?.Trim() ?? "";
        batch.StartsOn = request.StartsOn;
        batch.EndsOn = request.EndsOn;
        batch.UpdatedAtUtc = DateTimeOffset.UtcNow;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsDuplicateKey(ex))
        {
            return Results.Conflict(new { error = "A batch with this name already exists in this institution." });
        }

        return Results.Ok(ToResponse(batch));
    }

    public static async Task<IResult> UpdateBatchStatus(
        Guid batchId,
        UpdateLmsBatchStatusRequest request,
        ApplicationDbContext db,
        CancellationToken ct)
    {
        var batch = await db.Batches.SingleOrDefaultAsync(x => x.Id == batchId, ct);
        if (batch is null)
            return Results.NotFound(new { error = "Batch was not found in this institution." });

        var allowed = request.Status is LmsStatuses.Planned or LmsStatuses.Active or LmsStatuses.Completed;
        if (!allowed)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["status"] = ["Batch status must be Planned, Active, or Completed."]
            });

        var validTransition =
            (batch.Status == LmsStatuses.Planned && (request.Status is LmsStatuses.Active or LmsStatuses.Completed)) ||
            (batch.Status == LmsStatuses.Active && request.Status == LmsStatuses.Completed);

        if (batch.Status == request.Status)
            return Results.Ok(ToResponse(batch));
        if (!validTransition)
            return Results.Conflict(new { error = $"Batch cannot transition from {batch.Status} to {request.Status}." });

        batch.Status = request.Status;
        batch.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToResponse(batch));
    }

    private static IResult? Validate(
        string? name,
        string? description,
        DateOnly? startsOn,
        DateOnly? endsOn)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 160)
            errors["name"] = ["Name is required and must be at most 160 characters."];

        if (description?.Length > 4000)
            errors["description"] = ["Description must be at most 4000 characters."];

        if (startsOn.HasValue && endsOn.HasValue && endsOn.Value < startsOn.Value)
            errors["endsOn"] = ["End date cannot be earlier than start date."];

        return errors.Count == 0 ? null : Results.ValidationProblem(errors);
    }

    private static bool IsDuplicateKey(DbUpdateException exception) =>
        exception.InnerException is MySqlException mysqlException &&
        mysqlException.Number == 1062;

    private static object ToResponse(Batch batch) => new
    {
        batch.Id,
        batch.Name,
        batch.Description,
        batch.StartsOn,
        batch.EndsOn,
        batch.Status,
        batch.CreatedAtUtc,
        batch.UpdatedAtUtc
    };
}

public sealed record CreateLmsBatchRequest(
    string Name,
    string? Description,
    DateOnly? StartsOn,
    DateOnly? EndsOn);

public sealed record UpdateLmsBatchRequest(
    string Name,
    string? Description,
    DateOnly? StartsOn,
    DateOnly? EndsOn);

public sealed record UpdateLmsBatchStatusRequest(string Status);
