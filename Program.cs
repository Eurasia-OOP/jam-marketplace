using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using Serilog;
using SushiMarketplace.Api.Contracts;
using SushiMarketplace.Api.Data;
using SushiMarketplace.Api.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseSerilog((context, configuration) => configuration.ReadFrom.Configuration(context.Configuration)
    .WriteTo.Console());
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddDbContext<MarketplaceDbContext>(options => options.UseNpgsql(
    DatabaseBootstrap.ResolveConnectionString(builder.Configuration.GetConnectionString("Marketplace"))));
builder.Services.AddScoped<OrderLifecycle>();

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseDefaultFiles();
app.UseStaticFiles();

await DatabaseBootstrap.MigrateAndSeedAsync(app.Services);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
    .WithTags("System")
    .WithSummary("Health check");

app.MapGet("/products", async (MarketplaceDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Products.AsNoTracking().OrderBy(p => p.Name).ToListAsync(ct)))
    .WithTags("Products")
    .WithSummary("List products");

app.MapPost("/orders", async (CreateOrderRequest request, OrderLifecycle orders, CancellationToken ct) =>
{
    var result = await orders.CreateAsync(request, ct);
    return result.IsSuccess
        ? Results.Created($"/orders/{result.Value!.Id}", result.Value)
        : ToProblem(result.Error!);
})
    .WithTags("Orders")
    .WithSummary("Submit an order");

app.MapGet("/orders/{id:guid}", async (Guid id, OrderLifecycle orders, CancellationToken ct) =>
{
    var result = await orders.GetByIdAsync(id, ct);
    return result.IsSuccess
        ? Results.Ok(result.Value)
        : ToProblem(result.Error!);
})
    .WithTags("Orders")
    .WithSummary("Get an order and its replayable event history");

foreach (var action in OrderLifecycle.Actions)
{
    var routeAction = action;
    app.MapPost($"/orders/{{id:guid}}/{routeAction}", async (
        Guid id,
        HttpRequest request,
        OrderLifecycle orders,
        CancellationToken ct) =>
    {
        var key = request.Headers["Idempotency-Key"].FirstOrDefault();
        var result = await orders.TransitionAsync(id, routeAction, key, ct);
        return result.IsSuccess
            ? Results.Ok(result.Value)
            : ToProblem(result.Error!);
    })
        .WithTags("Order transitions")
        .WithSummary($"Transition an order using {routeAction}");
}

app.Run();

static IResult ToProblem(OrderError error) =>
    Results.Problem(statusCode: error.StatusCode, title: error.Title, detail: error.Detail);

public partial class Program;
