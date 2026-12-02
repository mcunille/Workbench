using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;

namespace Workbench.Api;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record SupplierInput(
    string? Name, string? ContactName, string? Email, string? Phone,
    string? Address, string? Notes, string? Website, SocialLink?[]? SocialLinks)
{
    public Dictionary<string, string[]> Validate(bool creating)
    {
        var errors = new Dictionary<string, string[]>();
        if ((creating || Name is not null) && string.IsNullOrWhiteSpace(Name))
        {
            errors["name"] = ["Enter a supplier name."];
        }

        (string Field, string? Value, int Limit)[] fields =
        [
            ("name", Name, 200), ("contactName", ContactName, 200), ("email", Email, 320), ("phone", Phone, 100),
            ("address", Address, 2000), ("website", Website, 2048), ("notes", Notes, 16000),
        ];
        foreach (var (field, value, limit) in fields)
        {
            if (value?.Trim().Length > limit)
            {
                errors[field] = [$"Use at most {limit} characters."];
            }
        }

        if (SocialLinks is { Length: > 20 } || SocialLinks?.Any(link => link is null ||
            string.IsNullOrWhiteSpace(link.Platform) || link.Platform.Trim().Length > 100 ||
            string.IsNullOrWhiteSpace(link.Url) || link.Url.Trim().Length > 2048) == true)
        {
            errors["socialLinks"] = ["Provide up to 20 links, each with a platform (100 characters) and a URL or handle (2048 characters)."];
        }

        return errors;
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record SocialLink(string Platform, string Url);

internal sealed record Supplier(
    Guid Id, string Name, string? ContactName, string? Email, string? Phone,
    string? Address, string? Notes, string? Website, SocialLink[] SocialLinks,
    DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc, DateTimeOffset? ArchivedAtUtc);

internal static class SupplierEndpoints
{
    public static void MapSuppliers(this WebApplication app)
    {
        var suppliers = app.MapGroup("/api/suppliers").WithTags("Suppliers").RequireAuthorization(BotAuthentication.TenantPolicy)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        suppliers.MapGet("", ListAsync).WithName("ListSuppliers")
            .WithSummary("Find suppliers by name. Status defaults to active and can be archived or all.")
            .Produces<List<Supplier>>().ProducesValidationProblem();
        suppliers.MapGet("/{id:guid}", GetAsync).WithName("GetSupplier")
            .WithSummary("Read a supplier by ID, including archived suppliers.")
            .Produces<Supplier>().ProducesProblem(StatusCodes.Status404NotFound);
        suppliers.MapPost("", CreateAsync).WithName("CreateSupplier")
            .WithSummary("Add a supplier. Only the name is required.")
            .Produces<Supplier>(StatusCodes.Status201Created).ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
        suppliers.MapPatch("/{id:guid}", UpdateAsync).WithName("UpdateSupplier")
            .WithSummary("Edit supplied fields. Omit fields to keep them. Use empty text or an empty link list to clear optional values.")
            .Produces<Supplier>().ProducesValidationProblem().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        suppliers.MapPost("/{id:guid}/archive", (Guid id, ClaimsPrincipal user, SupplierStore store, CancellationToken ct)
                => ChangeStatusAsync(id, true, user, store, ct))
            .WithName("ArchiveSupplier").WithSummary("Archive a supplier while retaining its ID and details.")
            .Produces<Supplier>().ProducesProblem(StatusCodes.Status404NotFound);
        suppliers.MapPost("/{id:guid}/restore", (Guid id, ClaimsPrincipal user, SupplierStore store, CancellationToken ct)
                => ChangeStatusAsync(id, false, user, store, ct))
            .WithName("RestoreSupplier").WithSummary("Make an archived supplier active again.")
            .Produces<Supplier>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> ListAsync(string? search, string? status, int? offset, int? limit,
        ClaimsPrincipal user, SupplierStore store, CancellationToken ct)
    {
        status ??= "active";
        if (status is not ("active" or "archived" or "all"))
        {
            return Invalid("status", "Use active, archived, or all.");
        }
        if (offset < 0 || limit is < 1 or > 100)
        {
            return Invalid("pagination", "Use a nonnegative offset and a limit from 1 to 100.");
        }
        search = search?.Trim();
        if (search?.Length > 200)
        {
            return Invalid("search", "Use at most 200 characters.");
        }

        return Results.Ok(await store.ListAsync(Tenant(user), search, status, offset ?? 0, limit ?? 100, ct));
    }

    private static async Task<IResult> GetAsync(Guid id, ClaimsPrincipal user, SupplierStore store, CancellationToken ct) =>
        Found(await store.FindAsync(Tenant(user), id, ct));

    private static async Task<IResult> CreateAsync(SupplierInput input, ClaimsPrincipal user, SupplierStore store, CancellationToken ct)
    {
        var errors = input.Validate(creating: true);
        if (errors.Count != 0)
        {
            return Results.ValidationProblem(errors);
        }

        try
        {
            var supplier = await store.CreateAsync(Tenant(user), input, ct);
            return Results.Created($"/api/suppliers/{supplier.Id}", supplier);
        }
        catch (SqlException ex) when (IsDuplicate(ex))
        {
            return NameConflict();
        }
    }

    private static async Task<IResult> UpdateAsync(Guid id, SupplierInput input, ClaimsPrincipal user, SupplierStore store, CancellationToken ct)
    {
        var errors = input.Validate(creating: false);
        if (errors.Count != 0)
        {
            return Results.ValidationProblem(errors);
        }

        try
        {
            return Found(await store.UpdateAsync(Tenant(user), id, input, ct));
        }
        catch (SqlException ex) when (IsDuplicate(ex))
        {
            return NameConflict();
        }
    }

    private static async Task<IResult> ChangeStatusAsync(Guid id, bool archive, ClaimsPrincipal user, SupplierStore store, CancellationToken ct)
    {
        try
        {
            return Found(await store.SetArchivedAsync(Tenant(user), id, archive, ct));
        }
        catch (SqlException ex) when (!archive && IsDuplicate(ex))
        {
            return NameConflict();
        }
    }

    private static Guid Tenant(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(BotAuthentication.TenantClaim)!);

    private static bool IsDuplicate(SqlException ex) => ex.Number is 2601 or 2627;

    private static IResult Found(Supplier? supplier) => supplier is null ? Results.NotFound() : Results.Ok(supplier);

    private static IResult NameConflict() => Results.Problem(
        title: "An active supplier already uses that name.", statusCode: StatusCodes.Status409Conflict);

    private static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
