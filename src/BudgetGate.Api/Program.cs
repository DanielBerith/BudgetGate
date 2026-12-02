using System.Text.Json.Serialization;
using BudgetGate.Api.Endpoints;
using BudgetGate.Api.Http;
using BudgetGate.Application;
using BudgetGate.Application.Abstractions;
using BudgetGate.Infrastructure;
using BudgetGate.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapOpenApi();

app.MapReferenceEndpoints();
app.MapBudgetEndpoints();
app.MapRequisitionEndpoints();
app.MapAuditEndpoints();

await app.Services.InitialiseDatabaseAsync();
await app.RunAsync();
