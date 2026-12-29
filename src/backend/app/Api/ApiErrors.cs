using CsVideoEditing.Edl;

namespace CsVideoEditing.Api;

public record ErrorDetail(string Path, string Rule, string Reason);

public record ErrorBody(string Code, string Message, IReadOnlyList<ErrorDetail> Details);

public record ErrorEnvelope(ErrorBody Error);

/// <summary>业务异常：由中间件转换为统一错误信封（02-API契约 §1）。</summary>
public class ApiException : Exception
{
    public string Code { get; }
    public int HttpStatus { get; }
    public IReadOnlyList<ErrorDetail> Details { get; }

    public ApiException(string code, int httpStatus, string message, IReadOnlyList<ErrorDetail>? details = null)
        : base(message)
    {
        Code = code;
        HttpStatus = httpStatus;
        Details = details ?? [];
    }

    public static ApiException ProjectNotFound(string id) => new("PROJECT_NOT_FOUND", 404, $"项目不存在: {id}");
    public static ApiException JobNotFound(string id) => new("JOB_NOT_FOUND", 404, $"任务不存在: {id}");
    public static ApiException BadRequest(string message) => new("BAD_REQUEST", 400, message);
    public static ApiException FileNotFound(string path) => new("FILE_NOT_FOUND", 400, $"文件不存在: {path}");
    public static ApiException SourceUnsupported(string message) => new("SOURCE_UNSUPPORTED", 400, message);
    public static ApiException FfprobeFailed(string message) => new("FFPROBE_FAILED", 400, message);
    public static ApiException FfmpegMissing(string message) => new("FFMPEG_MISSING", 500, message);
    public static ApiException RenderFailed(string message) => new("RENDER_FAILED", 500, message);

    public static ApiException Validation(List<ValidationError> errors) =>
        new("EDL_VALIDATION", 422, $"EDL 校验失败：{errors.Count} 处错误",
            errors.Select(e => new ErrorDetail(e.Path, e.Rule, e.Reason)).ToList());
}

public static class ErrorEnvelopeMiddleware
{
    public static void UseErrorEnvelope(this WebApplication app)
    {
        app.Use(async (ctx, next) =>
        {
            try
            {
                await next();
            }
            catch (ApiException ex)
            {
                if (ctx.Response.HasStarted) throw;
                ctx.Response.StatusCode = ex.HttpStatus;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                await ctx.Response.WriteAsJsonAsync(new ErrorEnvelope(new ErrorBody(ex.Code, ex.Message, ex.Details)));
            }
            catch (Exception ex) when (ex is BadHttpRequestException or System.Text.Json.JsonException)
            {
                if (ctx.Response.HasStarted) throw;
                var logger = ctx.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("ErrorEnvelope");
                logger?.LogWarning(ex, "请求体解析失败 {Path}", ctx.Request.Path);
                ctx.Response.StatusCode = 400;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                await ctx.Response.WriteAsJsonAsync(new ErrorEnvelope(new ErrorBody("BAD_REQUEST", "请求体无法解析: " + ex.Message, [])));
            }
            catch (Exception ex)
            {
                var logger = ctx.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("ErrorEnvelope");
                logger?.LogError(ex, "未处理异常 {Path}", ctx.Request.Path);
                if (ctx.Response.HasStarted) throw;
                ctx.Response.StatusCode = 500;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                await ctx.Response.WriteAsJsonAsync(new ErrorEnvelope(new ErrorBody("INTERNAL_ERROR", ex.Message, [])));
            }
        });
    }
}