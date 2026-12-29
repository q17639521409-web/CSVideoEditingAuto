using System.Text.Json;
using System.Text.Json.Serialization;
using CsVideoEditing;
using CsVideoEditing.Api;
using CsVideoEditing.Events;
using CsVideoEditing.Projects;

var builder = WebApplication.CreateBuilder(args);

var options = builder.Configuration.Get<AppOptions>() ?? new AppOptions();
var paths = AppPaths.Resolve(builder.Environment.ContentRootPath, options);

builder.WebHost.UseUrls($"http://127.0.0.1:{options.Port}");
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(paths);
builder.Services.AddSingleton<ProjectStore>();
builder.Services.AddSingleton<SseHub>();
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.PropertyNameCaseInsensitive = true;
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    o.SerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
});

var app = builder.Build();

app.UseErrorEnvelope();

app.MapHealthEndpoints();
app.MapProjectEndpoints();
app.MapEdlEndpoints();

app.Run();

public partial class Program { }