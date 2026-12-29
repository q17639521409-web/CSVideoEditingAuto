using System.Text.Json;
using System.Text.Json.Serialization;
using CsVideoEditing;
using CsVideoEditing.Api;

var builder = WebApplication.CreateBuilder(args);

var options = builder.Configuration.Get<AppOptions>() ?? new AppOptions();
var paths = AppPaths.Resolve(builder.Environment.ContentRootPath, options);

builder.WebHost.UseUrls($"http://127.0.0.1:{options.Port}");
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(paths);
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.PropertyNameCaseInsensitive = true;
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

var app = builder.Build();

app.MapHealthEndpoints();

app.Run();

public partial class Program { }